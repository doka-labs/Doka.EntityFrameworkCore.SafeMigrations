namespace Doka.EntityFrameworkCore.SafeMigrations.PostgreSql;

/// <summary>
/// Generates guarded PostgreSQL SQL for the exact SafeMigrations envelope and
/// delegates every standard EF Core operation to Npgsql unchanged.
/// </summary>
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed partial class PostgreSqlSafeMigrationsSqlGenerator : IMigrationsSqlGenerator
{
    private readonly IPostgreSqlSafeMigrationsBaselineGenerator _baselineGenerator;
    private readonly PostgreSqlSafeMigrationCatalogSqlBuilder _catalogSqlBuilder;
    private readonly MigrationsSqlGeneratorDependencies? _dependencies;
    private readonly PostgreSqlSafeMigrationSqlExpressionRenderer _expressionRenderer;
    private readonly ISqlGenerationHelper _sqlGenerationHelper;
    private readonly IRelationalTypeMappingSource _typeMappingSource;

    /// <summary>Initializes the composed SafeMigrations generator.</summary>
    /// <param name="baselineGenerator">The configured standard PostgreSQL migrations SQL generator.</param>
    /// <param name="typeMappingSource">The provider relational type-mapping service.</param>
    /// <param name="sqlGenerationHelper">The provider SQL identifier-generation service.</param>
    public PostgreSqlSafeMigrationsSqlGenerator(
        IPostgreSqlSafeMigrationsBaselineGenerator baselineGenerator,
        IRelationalTypeMappingSource typeMappingSource,
        ISqlGenerationHelper sqlGenerationHelper
    )
    {
        ArgumentNullException.ThrowIfNull(baselineGenerator);
        ArgumentNullException.ThrowIfNull(typeMappingSource);
        ArgumentNullException.ThrowIfNull(sqlGenerationHelper);

        _baselineGenerator = baselineGenerator;
        _sqlGenerationHelper = sqlGenerationHelper;
        _typeMappingSource = typeMappingSource;
        _expressionRenderer = new PostgreSqlSafeMigrationSqlExpressionRenderer(typeMappingSource, sqlGenerationHelper);
        _catalogSqlBuilder = new PostgreSqlSafeMigrationCatalogSqlBuilder(typeMappingSource, sqlGenerationHelper);
    }

    // WHY: Keep the shipped constructor for standalone SQL rendering. Only a scoped
    // generator has the migration connection required for live catalog checks.
    internal PostgreSqlSafeMigrationsSqlGenerator(
        IPostgreSqlSafeMigrationsBaselineGenerator baselineGenerator,
        IRelationalTypeMappingSource typeMappingSource,
        ISqlGenerationHelper sqlGenerationHelper,
        MigrationsSqlGeneratorDependencies dependencies
    ) : this(baselineGenerator, typeMappingSource, sqlGenerationHelper)
    {
        _dependencies = dependencies;
    }

    /// <inheritdoc />
    public IReadOnlyList<MigrationCommand> Generate(
        IReadOnlyList<MigrationOperation> operations,
        IModel? model = null,
        MigrationsSqlGenerationOptions options = MigrationsSqlGenerationOptions.Default
    )
    {
        ArgumentNullException.ThrowIfNull(operations);

        List<MigrationCommand> commands = [];
        var identityContract = PostgreSqlSafeMigrationGenerationIdentityContract.Create(operations);

        // WHY: Preserve authored operation ordinals in guard generation and diagnostics.
        // ReSharper disable once ForCanBeConvertedToForeach
        // ReSharper disable once LoopCanBeConvertedToQuery
        for (var ordinal = 0; ordinal < operations.Count; ordinal++)
        {
            var operation = operations[ordinal];
            if (operation is SafeMigrationDesignTimeServicesRequiredOperation)
            {
                if (ordinal != 0)
                {
                    throw new InvalidOperationException(
                        "The SafeMigrations design-time-services guard must be the first migration operation.");
                }

                // WHY: EF Core also uses the runtime model differ to create
                // migration-history DDL. The marker must reach scaffolding but
                // has no runtime database effect.
                continue;
            }

            if (operation is SafeMigrationExtensionOperation extension)
            {
                var dependencies = _dependencies
                    ?? throw new InvalidOperationException("Migration extensions require a scoped migration provider.");

                commands.Add(
                    SafeMigrationExtensionCommand.Create(extension, dependencies, options, suppressTransaction: false));

                continue;
            }

            if (operation is not SafeMigrationOperation safeOperation)
            {
                commands.AddRange(_baselineGenerator.Generate([operation], model, options));
                continue;
            }

            var runtimePlan = identityContract.Build(_catalogSqlBuilder, safeOperation, ordinal);
            var baseline = RenderBaseline(safeOperation, runtimePlan, model, options);
            var repairBaseline = RenderRepairBaseline(safeOperation, runtimePlan, model, options);

            // AlterColumn already carries a reviewed old definition and uses
            // its baseline for both apply and repair. EnsureColumn requires the
            // separately synthesized repair operation for existing drift.
            var effectiveRepairBaseline = repairBaseline.Count > 0
                ? repairBaseline
                : safeOperation is { Policy: SafeMigrationPolicy.RepairIfSafe, Intent: AlterColumnIntent }
                && runtimePlan.RepairCapability == SafeMigrationRepairCapability.Safe
                    ? baseline
                    : [];

            if (baseline.Any(static command => command.TransactionSuppressed)
                || effectiveRepairBaseline.Any(static command => command.TransactionSuppressed))
            {
                throw new NotSupportedException(
                    SafeMigrationDiagnosticMessages.FormatRuntime(
                        safeOperation,
                        "doka_sm_unsupported",
                        ordinal,
                        "baseline_transaction_suppressed"));
            }

            var guardedSql = BuildGuardedSqlAtOrdinal(
                safeOperation,
                runtimePlan,
                baseline,
                effectiveRepairBaseline,
                ordinal,
                (options & MigrationsSqlGenerationOptions.Idempotent) != 0);

            var sqlOperation = new SqlOperation { Sql = guardedSql };
            commands.AddRange(_baselineGenerator.Generate([sqlOperation], model, options));
        }

        return commands.AsReadOnly();
    }

    private IReadOnlyList<MigrationCommand> RenderBaseline(
        SafeMigrationOperation operation,
        PostgreSqlSafeMigrationRuntimePlan runtimePlan,
        IModel? model,
        MigrationsSqlGenerationOptions options
    )
    {
        if (runtimePlan.IsStaticallyUnsupported)
        {
            return [];
        }

        switch (operation.Intent)
        {
            case EnsureIndexIntent index when RequiresCustomIndexSql(index.Definition):
                {
                    var sqlOperation = new SqlOperation { Sql = BuildCustomCreateIndexSql(index.Definition) };

                    return _baselineGenerator.Generate([sqlOperation], model, options);
                }
            case ModelManagedDataIntent modelManagedData:
                {
                    var sqlOperation = new SqlOperation
                    {
                        Sql = _catalogSqlBuilder.BuildModelManagedDataMutationSql(modelManagedData),
                    };

                    return _baselineGenerator.Generate([sqlOperation], model, options);
                }
        }

        var standardOperation = SafeMigrationStandardOperationFactory.Create(
            operation.Intent,
            _expressionRenderer.Render,
            static collation => collation.Schema is null
                ? collation.Name
                : null);

        List<MigrationOperation> operations = [standardOperation];
        NormalizeOwnedIntervalDefaults(standardOperation);
        foreach (var (table, schema, definition) in QualifiedColumnCollations(operation.Intent))
        {
            operations.Add(
                new SqlOperation
                {
                    Sql = BuildQualifiedColumnCollationSql(table, schema, definition),
                });
        }

        return _baselineGenerator.Generate(operations, model, options);
    }

    private IReadOnlyList<MigrationCommand> RenderRepairBaseline(
        SafeMigrationOperation operation,
        PostgreSqlSafeMigrationRuntimePlan runtimePlan,
        IModel? model,
        MigrationsSqlGenerationOptions options
    )
    {
        if (operation.Policy != SafeMigrationPolicy.RepairIfSafe
            || runtimePlan.RepairCapability != SafeMigrationRepairCapability.Safe
            || operation.Intent is not EnsureColumnIntent intent)
        {
            return [];
        }

        var repairOperation = SafeMigrationStandardOperationFactory.CreateStoreTypeRepair(
            intent,
            "text",
            _expressionRenderer.Render,
            static collation => collation.Schema is null
                ? collation.Name
                : null,
            PostgreSqlSafeMigrationColumnMetadata.CanSafelyConverge);

        NormalizeOwnedIntervalDefaults(repairOperation);
        if (intent.Definition.Collation?.Schema is null)
        {
            return _baselineGenerator.Generate([repairOperation], model, options);
        }

        // WHY: ALTER TYPE without COLLATE resets PostgreSQL's collation.
        // Npgsql renders unqualified identities itself; the qualified
        // repair needs the same companion statement as an ordinary apply.
        var collationOperation = new SqlOperation
        {
            Sql = BuildQualifiedColumnCollationSql(intent.Table, intent.Schema, intent.Definition),
        };

        return _baselineGenerator.Generate([repairOperation, collationOperation], model, options);
    }

    /// <summary>Corrects duration literals only on private operations synthesized from Safe intents.</summary>
    private void NormalizeOwnedIntervalDefaults(
        MigrationOperation operation
    )
    {
        // WHY: Npgsql's multi-field negative duration literal can give the time
        // field the opposite sign. These operations are fresh owned copies;
        // native EF operations and caller-owned migration objects remain untouched.
        switch (operation)
        {
            case ColumnOperation column:
                NormalizeColumn(column);
                if (operation is AlterColumnOperation alter)
                {
                    NormalizeColumn(alter.OldColumn);
                }

                return;
            case CreateTableOperation table:
                // WHY: This pass only reads the stable ordered collection by ordinal.
                // ReSharper disable once ForCanBeConvertedToForeach
                // ReSharper disable once LoopCanBeConvertedToQuery
                for (var memberIndex = 0; memberIndex < table.Columns.Count; memberIndex++)
                {
                    var member = table.Columns[memberIndex];
                    NormalizeColumn(member);
                }

                break;
        }

        return;

        void NormalizeColumn(
            ColumnOperation definition
        )
        {
            if (definition is not { DefaultValue: TimeSpan interval, DefaultValueSql: null })
            {
                return;
            }

            var mapping = _typeMappingSource.FindMapping(interval.GetType(), definition.ColumnType);
            if (mapping is null
                || !PostgreSqlTemporalLiteral.RequiresOwnedDefaultRendering(mapping, interval))
            {
                return;
            }

            definition.DefaultValue = null;
            definition.DefaultValueSql = PostgreSqlTemporalLiteral.RenderMapped(mapping, interval);
        }
    }

    private static IEnumerable<(string Table, string? Schema, ExpectedColumnDefinition Definition)>
        QualifiedColumnCollations(
            SafeMigrationIntent intent
        ) => intent switch
    {
        EnsureTableIntent value => value
            .Definition
            .Columns
            .Where(static definition => definition.Collation?.Schema is not null)
            .Select(definition => (value.Definition.Table, value.Definition.Schema, definition)),
        EnsureColumnIntent { Definition.Collation.Schema: not null } value =>
        [
            (value.Table, value.Schema, value.Definition),
        ],
        AlterColumnIntent { Definition.Collation.Schema: not null } value =>
        [
            (value.Table, value.Schema, value.Definition),
        ],
        _ => [],
    };

    private string BuildQualifiedColumnCollationSql(
        string table,
        string? schema,
        ExpectedColumnDefinition definition
    )
    {
        var mapping = _typeMappingSource.FindMapping(
                definition.ClrType,
                definition.StoreType,
                keyOrIndex: false,
                unicode: definition.IsUnicode,
                size: definition.MaxLength,
                rowVersion: definition.IsRowVersion,
                fixedLength: definition.IsFixedLength,
                precision: definition.Precision,
                scale: definition.Scale)
            ?? throw new NotSupportedException(
                "PostgreSQL has no type mapping for owner="
                + SafeMigrationDiagnosticMessages.BoundForDisplay(schema ?? "<unqualified>")
                + "."
                + SafeMigrationDiagnosticMessages.BoundForDisplay(table)
                + " column="
                + SafeMigrationDiagnosticMessages.BoundForDisplay(definition.Name)
                + "; next=Choose a supported explicit storage type and verify the model mapping.");

        var storeType = definition.StoreType ?? mapping.StoreType;

        return $"""
            ALTER TABLE {Qualified(table, schema)}
            ALTER COLUMN {_sqlGenerationHelper.DelimitIdentifier(definition.Name)}
            TYPE {storeType} COLLATE {Delimited(definition.Collation!)};
            """;
    }

    private static string BuildGuardedSql(
        SafeMigrationOperation operation,
        PostgreSqlSafeMigrationRuntimePlan runtimePlan,
        IReadOnlyList<MigrationCommand> baseline,
        IReadOnlyList<MigrationCommand> repairBaseline
    ) => BuildGuardedSqlAtOrdinal(operation, runtimePlan, baseline, repairBaseline, null);

    /// <summary>Renders native diagnostics with the known stream ordinal without inventing migration context.</summary>
    private static string BuildGuardedSqlAtOrdinal(
        SafeMigrationOperation operation,
        PostgreSqlSafeMigrationRuntimePlan runtimePlan,
        IReadOnlyList<MigrationCommand> baseline,
        IReadOnlyList<MigrationCommand> repairBaseline,
        int? ordinal,
        bool escapeAnonymousBody = false
    )
    {
        const string dataBlockedExpression = "doka_data_blocked";
        const string transitionEligibleExpression = "doka_transition_eligible";
        const string declarations = """

            DECLARE
                doka_state text;
                doka_action text;
                doka_repair_ok boolean;

            """;

        // WHY: Tag selection and the guarded row statement consume the same
        // immutable SQL text. Build it once without reusing observed evidence.
        var blockedExpression = runtimePlan.DataProbe?.BuildBlockedExpression() ?? string.Empty;
        var proofTable = runtimePlan.DataProbe?.QualifiedTable ?? runtimePlan.NullabilityDataProbe?.QualifiedTable;
        var requiresLockedRecheck = proofTable is not null
            || runtimePlan.ModelManagedDeleteLockTable is not null
            || runtimePlan.GeneratedDropLockSqlExpression is not null
            || runtimePlan.ColumnTransitionLockSqlExpression is not null;

        var hasObjectIdentityGuard = !StringComparer.Ordinal.Equals(runtimePlan.ObjectIdentityGuardExpression, "TRUE");
        var evaluationIndentation = requiresLockedRecheck
            ? "        "
            : "    ";

        var evaluationBodyIndentation = evaluationIndentation + "    ";
        var classificationIndentation = proofTable is null
            ? evaluationBodyIndentation
            : evaluationBodyIndentation + "    ";

        var diagnostic = new PostgreSqlSafeMigrationRuntimeDiagnostic(operation, ordinal);
        var tag = escapeAnonymousBody
            ? string.Empty
            : SelectDollarTag(
                baseline,
                repairBaseline,
                diagnostic.DelimiterContent,
                runtimePlan.ObjectIdentityGuardExpression,
                runtimePlan.PostExecutionObjectIdentityGuardExpression,
                runtimePlan.ObjectIdentityGuardFailureCodeExpression,
                runtimePlan.ModelManagedDeleteLockTable ?? string.Empty,
                runtimePlan.GeneratedDropLockSqlExpression ?? string.Empty,
                runtimePlan.GeneratedDropRuntimeGuardExpression ?? string.Empty,
                runtimePlan.ColumnTransitionLockSqlExpression ?? string.Empty,
                runtimePlan.ColumnTransitionRuntimeGuardExpression ?? string.Empty,
                runtimePlan.ColumnTransitionTargetCatalogGuardExpression ?? string.Empty,
                runtimePlan.PrerequisiteExpression,
                runtimePlan.StateEvaluationGuardExpression,
                runtimePlan.StateEvaluationGuardFailureExpression ?? string.Empty,
                runtimePlan.StateExpression,
                runtimePlan.RepairPrecondition,
                runtimePlan.DataProbe?.TransitionInvariantExpression ?? string.Empty,
                runtimePlan.DataProbe?.NarrowingExpression ?? string.Empty,
                blockedExpression,
                runtimePlan.DataProbe?.QualifiedTable ?? string.Empty,
                runtimePlan.NullabilityDataProbe?.NotNullContractExpression ?? string.Empty,
                runtimePlan.NullabilityDataProbe?.RepairInvariantExpression ?? string.Empty,
                runtimePlan.NullabilityDataProbe?.BlockedExpression ?? string.Empty,
                runtimePlan.NullabilityDataProbe?.QualifiedTable ?? string.Empty,
                runtimePlan.Postcondition,
                runtimePlan.ExecutionPostcondition ?? runtimePlan.Postcondition);

        // The selected dollar tag cannot occur in embedded SQL, so provider
        // output cannot terminate the anonymous block accidentally.
        // WHY: The unconditional header has an exact known length. Cover it
        // in the first buffer instead of growing several initial chunks;
        // the variable SQL body still grows normally without a size guess.
        var builder = new StringBuilder(checked("DO ".Length + tag.Length + declarations.Length))
            .Append(
                escapeAnonymousBody
                    ? string.Empty
                    : "DO ")
            .Append(tag)
            .Append(declarations)
            .Append(
                hasObjectIdentityGuard
                    ? """
                        doka_identity_schema pg_catalog.name := pg_catalog.current_schema();
                        doka_identity_failure text;

                    """
                    : string.Empty)
            .Append(
                proofTable is null
                    ? string.Empty
                    : "    doka_target_matches boolean := FALSE;\n")
            .Append(
                runtimePlan.DataProbe is null
                    ? string.Empty
                    : """
                        doka_data_probe_required boolean := FALSE;
                        doka_data_blocked boolean := FALSE;
                        doka_transition_eligible boolean := FALSE;

                    """)
            .Append(
                runtimePlan.NullabilityDataProbe is null
                    ? string.Empty
                    : """
                        doka_nullability_blocked boolean := FALSE;
                        doka_nullability_repair_eligible boolean := FALSE;
                        doka_complete_not_null boolean := FALSE;

                    """)
            .Append("BEGIN\n");

        if (requiresLockedRecheck)
        {
            // WHY: Only an applicable repair, source-frozen delete, or DROP acquires its
            // operation-owned fence. The second pass reruns every prerequisite,
            // identity, source, and dependency predicate; no live verdict from
            // before the acquisition can authorize a mutation afterwards.
            builder.Append("    FOR doka_evaluation_pass IN 1..2 LOOP\n");
        }

        if (hasObjectIdentityGuard)
        {
            // WHY: An unqualified alias must resolve to the proven native
            // owner before row evaluation or locks. A later classifier pass
            // cannot switch the command-local schema to accept another owner.
            AppendObjectIdentityGuardSql(builder, runtimePlan, diagnostic, evaluationIndentation);
        }

        builder
            .Append(evaluationIndentation)
            .Append("IF NOT COALESCE((")
            .Append(runtimePlan.PrerequisiteExpression)
            .Append("), FALSE) THEN\n")
            .Append(evaluationBodyIndentation)
            .Append("doka_state := 'prerequisite_missing';\n")
            .Append(evaluationBodyIndentation)
            .Append("doka_repair_ok := FALSE;\n");

        if (runtimePlan.StateEvaluationGuardFailureExpression is not null)
        {
            builder
                .Append(evaluationIndentation)
                .Append("ELSIF NOT COALESCE((")
                .Append(
                    runtimePlan.ColumnTransitionRuntimeGuardExpression
                    ?? runtimePlan.GeneratedDropRuntimeGuardExpression ?? runtimePlan.StateEvaluationGuardExpression)
                .Append("), FALSE) THEN\n");

            if (runtimePlan.ColumnTransitionTargetCatalogGuardExpression is not null)
            {
                // WHY: PostgreSQL checks relation privileges before CASE arms.
                // Admit equality metadata before binding the target fallback;
                // repair-only missing catalogs can still permit an exact no-op.
                builder
                    .Append(evaluationBodyIndentation)
                    .Append("IF NOT COALESCE((")
                    .Append(runtimePlan.ColumnTransitionTargetCatalogGuardExpression)
                    .Append("), FALSE) THEN\n")
                    .Append(evaluationBodyIndentation)
                    .Append("    doka_state := 'unsupported';\n")
                    .Append(evaluationBodyIndentation)
                    .Append("ELSE\n");
            }

            builder
                .Append(evaluationBodyIndentation)
                .Append("doka_state := (")
                .Append(runtimePlan.StateEvaluationGuardFailureExpression)
                .Append(");\n");

            if (runtimePlan.ColumnTransitionTargetCatalogGuardExpression is not null)
            {
                builder
                    .Append(evaluationBodyIndentation)
                    .Append("END IF;\n");
            }

            builder
                .Append(evaluationBodyIndentation)
                .Append("doka_repair_ok := FALSE;\n");
        }

        builder
            .Append(evaluationIndentation)
            .Append("ELSE\n");

        if (proofTable is not null)
        {
            // WHY: Exact target and complete NULL metadata are fresh in each
            // classifier pass, including the locked recheck. Matching leaves
            // need no repair qualification; parent-only NOT NULL still does.
            builder
                .Append(evaluationBodyIndentation)
                .Append("doka_target_matches := COALESCE((")
                .Append(runtimePlan.Postcondition)
                .Append("), FALSE);\n");

            if (runtimePlan.NullabilityDataProbe is not null)
            {
                builder
                    .Append(evaluationBodyIndentation)
                    .Append("doka_complete_not_null := COALESCE((")
                    .Append(runtimePlan.NullabilityDataProbe.NotNullContractExpression)
                    .Append("), FALSE);\n");
            }

            builder
                .Append(evaluationBodyIndentation)
                .Append("IF doka_target_matches")
                .Append(
                    runtimePlan.NullabilityDataProbe is null
                        ? string.Empty
                        : " AND doka_complete_not_null")
                .Append(" THEN\n")
                .Append(classificationIndentation)
                .Append("doka_state := 'matching';\n")
                .Append(classificationIndentation)
                .Append("doka_repair_ok := FALSE;\n")
                .Append(evaluationBodyIndentation)
                .Append("ELSE\n");
        }

        if (runtimePlan.DataProbe is not null)
        {
            AppendDataProbeEvaluationSql(
                builder,
                runtimePlan.DataProbe,
                blockedExpression,
                classificationIndentation);
        }

        if (runtimePlan.NullabilityDataProbe is not null)
        {
            AppendNullabilityDataProbeEvaluationSql(
                builder,
                runtimePlan,
                classificationIndentation,
                "doka_complete_not_null");
        }

        builder
            .Append(classificationIndentation)
            .Append("doka_state := (");

        runtimePlan.AppendStateExpression(
            builder,
            dataBlockedExpression,
            transitionEligibleExpression,
            proofTable is null
                ? null
                : runtimePlan.NullabilityDataProbe?.MatchingRequiresSourceContractProof != true
                    ? "doka_target_matches"
                    : "(doka_target_matches AND (doka_complete_not_null OR doka_nullability_repair_eligible))");

        builder
            .Append(");\n")
            .Append(classificationIndentation)
            .Append("doka_repair_ok := COALESCE((");

        runtimePlan.AppendRepairPrecondition(
            builder,
            dataBlockedExpression,
            transitionEligibleExpression);

        builder.Append("), FALSE);\n");
        if (proofTable is not null)
        {
            builder
                .Append(evaluationBodyIndentation)
                .Append("END IF;\n");
        }

        builder
            .Append(evaluationIndentation)
            .Append("END IF;\n")
            .Append(evaluationIndentation)
            .Append("doka_action := ");

        AppendActionCase(builder, operation, runtimePlan.RepairCapability);
        builder.Append(";\n");

        if (proofTable is not null)
        {
            builder
                .Append(evaluationIndentation)
                .Append("EXIT WHEN doka_action OPERATOR(pg_catalog.<>) 'repair' ")
                .Append("OR doka_evaluation_pass OPERATOR(pg_catalog.=) 2;\n");

            if (hasObjectIdentityGuard)
            {
                AppendObjectIdentityGuardSql(builder, runtimePlan, diagnostic, evaluationIndentation);
            }

            builder
                .Append(evaluationIndentation)
                .Append("LOCK TABLE ")
                .Append(proofTable)
                .Append(" IN ACCESS EXCLUSIVE MODE;\n")
                .Append("    END LOOP;\n");
        }
        else if (runtimePlan.ModelManagedDeleteLockTable is not null)
        {
            // WHY: EXCLUSIVE conflicts with the ROW SHARE held by native FK
            // checks, parent writes, and incoming FK additions, while ordinary
            // reads remain permitted. It uses existing DELETE privileges;
            // FOR UPDATE or locks on dependents would demand extra write rights.
            // Under transaction-snapshot isolation native RI crosschecks abort
            // on newly committed children; we never change the caller's level.
            builder
                .Append(evaluationIndentation)
                .Append("EXIT WHEN doka_action OPERATOR(pg_catalog.<>) 'apply' ")
                .Append("OR doka_evaluation_pass OPERATOR(pg_catalog.=) 2;\n");

            if (hasObjectIdentityGuard)
            {
                AppendObjectIdentityGuardSql(builder, runtimePlan, diagnostic, evaluationIndentation);
            }

            builder
                .Append(evaluationIndentation)
                .Append("LOCK TABLE ")
                .Append(runtimePlan.ModelManagedDeleteLockTable)
                .Append(" IN EXCLUSIVE MODE;\n")
                .Append("    END LOOP;\n");
        }
        else if (runtimePlan.ColumnTransitionLockSqlExpression is not null)
        {
            // WHY: A lossless integer value range does not freeze the source's
            // default, dependencies or owner epoch. Lock only an actual repair,
            // then repeat every source/identity check under a fresh snapshot.
            builder
                .Append(evaluationIndentation)
                .Append("EXIT WHEN doka_action OPERATOR(pg_catalog.<>) 'repair' ")
                .Append("OR doka_evaluation_pass OPERATOR(pg_catalog.=) 2;\n");

            if (hasObjectIdentityGuard)
            {
                AppendObjectIdentityGuardSql(builder, runtimePlan, diagnostic, evaluationIndentation);
            }

            builder
                .Append(evaluationIndentation)
                .Append("EXECUTE ")
                .Append(runtimePlan.ColumnTransitionLockSqlExpression)
                .Append(";\n    END LOOP;\n");
        }
        else if (runtimePlan.GeneratedDropLockSqlExpression is not null)
        {
            // WHY: PostgreSQL14 can silently remove a concurrently added
            // generated dependent. Reclassify under the same exclusive owner
            // lock required by DROP, using READ COMMITTED's fresh catalog view.
            // Missing/no-op or rejected operations never acquire this lock.
            builder
                .Append(evaluationIndentation)
                .Append("EXIT WHEN doka_action OPERATOR(pg_catalog.<>) 'apply' ")
                .Append("OR doka_evaluation_pass OPERATOR(pg_catalog.=) 2;\n");

            if (hasObjectIdentityGuard)
            {
                AppendObjectIdentityGuardSql(builder, runtimePlan, diagnostic, evaluationIndentation);
            }

            builder
                .Append(evaluationIndentation)
                .Append("EXECUTE ")
                .Append(runtimePlan.GeneratedDropLockSqlExpression)
                .Append(";\n    END LOOP;\n");
        }

        builder
            .Append("    IF doka_action OPERATOR(pg_catalog.=) 'reject_different' THEN\n")
            .Append("        RAISE EXCEPTION USING ERRCODE = 'P1001', MESSAGE = ");

        diagnostic.AppendMessage(builder, "doka_sm_different");
        builder
            .Append(";\n    ELSIF doka_action OPERATOR(pg_catalog.=) 'reject_unsupported' THEN\n")
            .Append("        RAISE EXCEPTION USING ERRCODE = 'P1002', MESSAGE = ");

        diagnostic.AppendMessage(builder, "doka_sm_unsupported", runtimePlan.UnsupportedCode);
        builder
            .Append(";\n    ELSIF doka_action OPERATOR(pg_catalog.=) 'reject_data_blocked' THEN\n")
            .Append("        RAISE EXCEPTION USING ERRCODE = 'P1003', MESSAGE = ");

        diagnostic.AppendMessage(builder, "doka_sm_data_blocked");
        builder
            .Append(";\n    ELSIF doka_action OPERATOR(pg_catalog.=) 'reject_prerequisite_missing' THEN\n")
            .Append("        RAISE EXCEPTION USING ERRCODE = 'P1004', MESSAGE = ");

        diagnostic.AppendMessage(builder, "doka_sm_prerequisite_missing");
        builder
            .Append(";\n    ELSIF doka_action OPERATOR(pg_catalog.=) 'apply' ")
            .Append("OR doka_action OPERATOR(pg_catalog.=) 'repair' THEN\n")
            .Append("        IF doka_action OPERATOR(pg_catalog.=) 'apply' THEN\n");

        AppendActionSql(builder, baseline, indentation: "            ");

        builder.Append("        ELSE\n");
        AppendActionSql(builder, repairBaseline, indentation: "            ");

        builder.Append("        END IF;\n");
        if (hasObjectIdentityGuard)
        {
            // WHY: Native baselines can invoke functions or triggers that alter
            // search_path or introduce a temporary shadow. Recheck surviving
            // bindings, not names legitimately consumed by DROP or RENAME,
            // before a postcondition can accidentally certify another object.
            builder
                .Append("        IF pg_catalog.current_schema() IS DISTINCT FROM doka_identity_schema ")
                .Append("OR NOT COALESCE((")
                .Append(runtimePlan.PostExecutionObjectIdentityGuardExpression)
                .Append("), FALSE) THEN\n")
                .Append("            RAISE EXCEPTION USING ERRCODE = 'P1005', MESSAGE = ");

            diagnostic.AppendMessage(builder, "doka_sm_postcondition", "schema_identity_changed_during_execution");
            builder
                .Append(", DETAIL = 'schema_identity_changed_during_execution';\n")
                .Append("        END IF;\n");
        }

        builder
            .Append("        IF NOT COALESCE((\n")
            .Append("            ")
            .Append(runtimePlan.ExecutionPostcondition ?? runtimePlan.Postcondition)
            .Append('\n')
            .Append("        ), FALSE) THEN\n")
            .Append("            RAISE EXCEPTION USING ERRCODE = 'P1005', MESSAGE = ");

        diagnostic.AppendMessage(builder, "doka_sm_postcondition");
        builder.Append(
            """
            ;
                    END IF;
                END IF;
            END

            """);

        if (escapeAnonymousBody)
        {
            // WHY: EF's relational idempotent script writer indents every
            // physical command line, including lines inside SQL literals.
            // Encode this same anonymous body as one E literal so CASE catalog
            // text, defaults, comments and captured payloads remain byte exact.
            return RenderEscapedAnonymousBlock(builder);
        }

        builder
            .Append(tag)
            .Append(';');

        return builder.ToString();
    }

    /// <summary>Encodes one unchanged anonymous body without physical newlines or outer dollar delimiters.</summary>
    /// <param name="body">The complete PL/pgSQL body, without a surrounding DO literal.</param>
    /// <returns>A single-line DO command whose decoded body retains every original character.</returns>
    private static string RenderEscapedAnonymousBlock(
        StringBuilder body
    )
    {
        var length = checked("DO E'".Length + body.Length + "';".Length);
        foreach (var chunk in body.GetChunks())
        {
            foreach (var character in chunk.Span)
            {
                length = checked(length
                    + character switch
                    {
                        '\\' or '\'' or '\r' or '\n' => 1, '$' => 3, _ => 0,
                    });
            }
        }

        // WHY: A two-pass chunk walk writes one final string without copying
        // the large body first. Doubling quotes works with backslash_quote=off;
        // octal dollars cannot terminate EF's enclosing dollar-quoted block.
        return string.Create(
            length,
            body,
            static (destination, source) =>
            {
                "DO E'"
                    .AsSpan()
                    .CopyTo(destination);

                var offset = "DO E'".Length;
                foreach (var chunk in source.GetChunks())
                {
                    foreach (var character in chunk.Span)
                    {
                        switch (character)
                        {
                            case '\\':
                                destination[offset++] = '\\';
                                destination[offset++] = '\\';
                                break;
                            case '\'':
                                destination[offset++] = '\'';
                                destination[offset++] = '\'';
                                break;
                            case '\r':
                            case '\n':
                                destination[offset++] = '\\';
                                destination[offset++] = character == '\r'
                                    ? 'r'
                                    : 'n';

                                break;
                            case '$':
                                destination[offset++] = '\\';
                                destination[offset++] = '0';
                                destination[offset++] = '4';
                                destination[offset++] = '4';
                                break;
                            default:
                                destination[offset++] = character;
                                break;
                        }
                    }
                }

                destination[offset++] = '\'';
                destination[offset] = ';';
            });
    }

    /// <summary>Reproves the frozen command-local owner before classification or stateful acquisition.</summary>
    /// <param name="builder">The destination containing the command-local schema declaration.</param>
    /// <param name="runtimePlan">The native owner predicate and precise failure diagnostic.</param>
    /// <param name="diagnostic">The cached, payload-free authored identity formatter.</param>
    /// <param name="indentation">The current classifier or lock branch indentation.</param>
    private static void AppendObjectIdentityGuardSql(
        StringBuilder builder,
        PostgreSqlSafeMigrationRuntimePlan runtimePlan,
        PostgreSqlSafeMigrationRuntimeDiagnostic diagnostic,
        string indentation
    )
    {
        builder
            .Append(indentation)
            .Append("IF pg_catalog.current_schema() IS DISTINCT FROM doka_identity_schema OR NOT COALESCE((")
            .Append(runtimePlan.ObjectIdentityGuardExpression)
            .Append("), FALSE) THEN\n")
            .Append(indentation)
            .Append("    doka_identity_failure := (")
            .Append(runtimePlan.ObjectIdentityGuardFailureCodeExpression)
            .Append(");\n")
            .Append(indentation)
            .Append("    RAISE EXCEPTION USING ERRCODE = 'P1002', MESSAGE = ");

        // WHY: Npgsql hides Detail by default. Keep the exact code there, but
        // also expose it in bounded MessageText without evaluating its catalog
        // expression twice or enabling disclosure of unrelated error details.
        diagnostic.AppendMessage(builder, "doka_sm_unsupported", maximumLength: 1960);
        builder
            .Append(" || E'; provider_code=' || pg_catalog.left(doka_identity_failure, 64), ")
            .Append("DETAIL = doka_identity_failure;\n")
            .Append(indentation)
            .Append("END IF;\n");
    }

    /// <summary>Appends freshly evaluated narrowing evidence using the operation's already-rendered row SQL.</summary>
    /// <param name="builder">The operation-owned final guard buffer.</param>
    /// <param name="dataProbe">The catalog-qualified narrowing proof definition.</param>
    /// <param name="blockedExpression">The immutable SQL also inspected during dollar-tag selection.</param>
    /// <param name="indentation">The unchanged indentation inside the current classifier pass.</param>
    private static void AppendDataProbeEvaluationSql(
        StringBuilder builder,
        PostgreSqlSafeMigrationDataProbe dataProbe,
        string blockedExpression,
        string indentation
    )
    {
        var transitionInvariant = dataProbe.TransitionInvariantExpression
            ?? throw new InvalidOperationException("The runtime plan has no transition evidence.");

        // WHY: Resolve the catalog-only transition first. PostgreSQL must not
        // plan a row query against a missing or unrelated target relation.
        builder
            .Append(indentation)
            .Append("doka_transition_eligible := COALESCE((")
            .Append(transitionInvariant)
            .Append("), FALSE);\n")
            .Append(indentation)
            .Append("doka_data_probe_required := doka_transition_eligible AND COALESCE((")
            .Append(dataProbe.NarrowingExpression)
            .Append("), FALSE);\n")
            .Append(indentation)
            .Append("doka_data_blocked := FALSE;\n")
            .Append(indentation)
            .Append("IF doka_data_probe_required THEN\n")
            .Append(indentation)
            .Append("    doka_data_blocked := COALESCE((")
            .Append(blockedExpression)
            .Append("), FALSE);\n")
            .Append(indentation)
            .Append("END IF;\n");
    }

    /// <summary>Materializes one fresh, catalog-qualified NULL proof for both runtime decisions.</summary>
    /// <param name="builder">The operation-owned final guard buffer.</param>
    /// <param name="runtimePlan">The reviewed plan containing the fresh source and row proofs.</param>
    /// <param name="indentation">The unchanged indentation for this classifier branch.</param>
    /// <param name="notNullContractExpression">The complete NOT NULL verdict evaluated in this pass.</param>
    private static void AppendNullabilityDataProbeEvaluationSql(
        StringBuilder builder,
        PostgreSqlSafeMigrationRuntimePlan runtimePlan,
        string indentation,
        string notNullContractExpression
    )
    {
        var proof = runtimePlan.NullabilityDataProbe
            ?? throw new InvalidOperationException("The runtime plan has no nullability data probe.");

        // WHY: attnotnull can be unvalidated on PostgreSQL 18, and a parent
        // declaration alone need not cover descendants. Only a fresh proof
        // suppresses the row query; a second evaluation runs under the lock.
        builder
            .Append(indentation)
            .Append("doka_nullability_repair_eligible := COALESCE((");

        runtimePlan.AppendNullabilityRepairInvariantExpression(builder);

        builder
            .Append("), FALSE);\n")
            .Append(indentation)
            .Append("doka_nullability_blocked := FALSE;\n")
            .Append(indentation)
            .Append("IF doka_nullability_repair_eligible AND NOT COALESCE((")
            .Append(notNullContractExpression)
            .Append("), FALSE) THEN\n")
            .Append(indentation)
            .Append("    doka_nullability_blocked := COALESCE((")
            .Append(proof.BlockedExpression)
            .Append("), FALSE);\n")
            .Append(indentation)
            .Append("END IF;\n");
    }

    /// <summary>Appends terminated provider baselines without rewriting quoted multiline content.</summary>
    /// <param name="builder">The operation-owned final guard buffer.</param>
    /// <param name="commands">The ordered provider commands for one action branch.</param>
    /// <param name="indentation">The first-line and safe ordinary-line indentation.</param>
    private static void AppendActionSql(
        StringBuilder builder,
        IReadOnlyList<MigrationCommand> commands,
        string indentation
    )
    {
        if (commands.Count == 0)
        {
            builder
                .Append(indentation)
                .Append("NULL;\n");

            return;
        }

        // WHY: Flattening both baseline lists creates two chunk chains and
        // complete SQL strings. Preserve each command directly: trim trailing
        // whitespace, terminate, and indent only where literal bytes stay intact.
        // ReSharper disable once ForCanBeConvertedToForeach
        // ReSharper disable once LoopCanBeConvertedToQuery
        for (var index = 0; index < commands.Count; index++)
        {
            AppendIndentedLines(
                builder,
                commands[index]
                    .CommandText
                    .AsSpan()
                    .TrimEnd(),
                indentation);
        }
    }

    /// <summary>Appends every canonical policy decision without a second action-case buffer or string.</summary>
    /// <param name="builder">The operation-owned final guard buffer.</param>
    /// <param name="operation">The intent and policy evaluated for every observed state.</param>
    /// <param name="repairCapability">The provider-proven repair boundary.</param>
    private static void AppendActionCase(
        StringBuilder builder,
        SafeMigrationOperation operation,
        SafeMigrationRepairCapability repairCapability
    )
    {
        // WHY: Policy dispatch must not invoke an application TEXT equality
        // overload while rejecting that same unsupported source binding.
        // Searched CASE permits explicit native operators; simple CASE does not.
        builder.Append("CASE ");
        foreach (var state in Enum.GetValues<SafeMigrationObservedState>())
        {
            var action = SafeMigrationDecisionPlanner.PlanAction(
                operation.Intent.Kind,
                state,
                operation.Policy,
                repairCapability);

            builder
                .Append("WHEN doka_state OPERATOR(pg_catalog.=) '")
                .Append(StateCode(state))
                .Append("' THEN ");

            if (action == SafeMigrationAction.Repair)
            {
                builder
                    .Append("CASE WHEN doka_repair_ok THEN 'repair' ")
                    .Append("ELSE 'reject_different' END ");
            }
            else
            {
                builder
                    .Append('\'')
                    .Append(ActionCode(action))
                    .Append("' ");
            }
        }

        builder.Append("ELSE 'reject_unsupported' END");
    }

    private static string StateCode(
        SafeMigrationObservedState state
    ) => state switch
    {
        SafeMigrationObservedState.Missing => "missing",
        SafeMigrationObservedState.Matching => "matching",
        SafeMigrationObservedState.Different => "different",
        SafeMigrationObservedState.Unsupported => "unsupported",
        SafeMigrationObservedState.DataBlocked => "data_blocked",
        SafeMigrationObservedState.PrerequisiteMissing => "prerequisite_missing",
        SafeMigrationObservedState.TransitionReady => "transition_ready",
        _ => throw new ArgumentOutOfRangeException(nameof(state)),
    };

    private static string ActionCode(
        SafeMigrationAction action
    ) => action switch
    {
        SafeMigrationAction.Apply => "apply",
        SafeMigrationAction.NoOp => "no_op",
        SafeMigrationAction.Repair => "repair",
        SafeMigrationAction.RejectDifferent => "reject_different",
        SafeMigrationAction.RejectUnsupported => "reject_unsupported",
        SafeMigrationAction.RejectDataBlocked => "reject_data_blocked",
        SafeMigrationAction.RejectPrerequisiteMissing => "reject_prerequisite_missing",
        SafeMigrationAction.ValidateAtRuntime => throw new InvalidOperationException(
            "A report-only runtime-validation action cannot generate migration SQL."),
        _ => throw new ArgumentOutOfRangeException(nameof(action)),
    };

    /// <summary>Selects a delimiter for guards that embed expressions but no baseline command lists.</summary>
    /// <param name="sqlParts">The SQL expressions embedded into the anonymous block.</param>
    /// <returns>The first legacy candidate without an embedded-text collision.</returns>
    private static string SelectDollarTag(
        params ReadOnlySpan<string> sqlParts
    ) => SelectDollarTag([], [], sqlParts);

    /// <summary>Selects a delimiter absent from every original provider command and guard expression.</summary>
    /// <param name="baseline">The ordered commands for the apply branch.</param>
    /// <param name="repairBaseline">The ordered commands for the repair branch.</param>
    /// <param name="sqlParts">The catalog and row-proof text embedded into the anonymous block.</param>
    /// <returns>The first legacy candidate without a rendered-text collision.</returns>
    private static string SelectDollarTag(
        IReadOnlyList<MigrationCommand> baseline,
        IReadOnlyList<MigrationCommand> repairBaseline,
        params ReadOnlySpan<string> sqlParts
    )
    {
        // WHY: Try deterministic suffixes until the whole SQL scope has no tag collision.
        // ReSharper disable once ForCanBeConvertedToForeach
        // ReSharper disable once LoopCanBeConvertedToQuery
        for (var suffix = 0;; suffix++)
        {
            var tag = suffix == 0
                ? "$doka_safe_migration$"
                : $"$doka_safe_migration_{suffix}$";

            // WHY: Command separators are newlines and added semicolons;
            // neither can form a dollar tag across command boundaries.
            // Raw command scans cover every tag in their trimmed output.
            var collision = HasDollarTagCollision(baseline, tag)
                || HasDollarTagCollision(repairBaseline, tag);

            foreach (var sql in sqlParts)
            {
                if (sql.Contains(tag, StringComparison.Ordinal))
                {
                    collision = true;
                    break;
                }
            }

            if (!collision)
            {
                return tag;
            }
        }
    }

    /// <summary>Checks original provider text without flattening either action's command list.</summary>
    /// <param name="commands">The ordered provider commands embedded into the guard.</param>
    /// <param name="tag">The candidate delimiter for the anonymous block.</param>
    /// <returns>Whether a provider command contains the candidate tag.</returns>
    private static bool HasDollarTagCollision(
        IReadOnlyList<MigrationCommand> commands,
        string tag
    )
    {
        // WHY: Scan completed command snapshots without an interface enumerator.
        // ReSharper disable once ForCanBeConvertedToForeach
        // ReSharper disable once LoopCanBeConvertedToQuery
        for (var index = 0; index < commands.Count; index++)
        {
            if (commands[index]
                .CommandText
                .Contains(tag, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Appends one trimmed command while retaining interior CRLF and existing terminators.</summary>
    /// <param name="builder">The operation-owned final guard buffer.</param>
    /// <param name="sql">The provider command with trailing whitespace already removed.</param>
    /// <param name="indentation">The prefix, repeated only when no quoted multiline content exists.</param>
    private static void AppendIndentedLines(
        StringBuilder builder,
        ReadOnlySpan<char> sql,
        string indentation
    )
    {
        if (sql.IndexOf('\n') >= 0
            && sql.IndexOfAny('\'', '"', '$') >= 0)
        {
            // WHY: Indentation is not whitespace outside a multiline literal
            // or quoted identifier. Keep provider SQL intact rather than parse
            // it or silently change defaults, comments or authored payloads.
            builder
                .Append(indentation)
                .Append(sql);

            if (sql[^1] != ';')
            {
                builder.Append(';');
            }

            builder.Append('\n');

            return;
        }

        var start = 0;
        while (start <= sql.Length)
        {
            var relativeNewline = sql[start..]
                .IndexOf('\n');

            var newline = relativeNewline < 0
                ? -1
                : start + relativeNewline;

            var length = newline < 0
                ? sql.Length - start
                : newline - start;

            builder
                .Append(indentation)
                .Append(sql.Slice(start, length));

            if (newline < 0
                && (sql.IsEmpty || sql[^1] != ';'))
            {
                builder.Append(';');
            }

            builder.Append('\n');

            if (newline < 0)
            {
                return;
            }

            start = newline + 1;
        }
    }
}
