namespace Doka.EntityFrameworkCore.SafeMigrations.MySql;

internal sealed partial class MySqlSafeMigrationCatalogSqlBuilder
{
    // WHY: This is immutable grammar data, not per-operation proof state. Keeping its canonical
    // order avoids repeating the array allocation while preserving Literal parameter registration.
    private static readonly string[] s_backfillCharacterSets =
    [
        "ascii",
        "latin1",
        "utf8",
        "utf8mb3",
        "utf8mb4",
        "ucs2",
        "utf16",
        "utf16le",
        "utf32",
    ];

    private readonly MySqlSafeMigrationSqlExpressionRenderer _expressionRenderer;
    private readonly Dictionary<string, string> _identifierScratch = new(StringComparer.Ordinal);

    private readonly List<MySqlCatalogParameterValue> _parameterScratch = [];
    private readonly ISqlGenerationHelper _sqlGenerationHelper;
    private readonly RelationalTypeMapping _stringMapping;
    private readonly IRelationalTypeMappingSource _typeMappingSource;

    private readonly Dictionary<MySqlCatalogParameterValue, string> _valueScratch =
        new(MySqlCatalogParameterValueComparer.Instance);

    private List<MySqlSafeMigrationBinaryDefaultProof>? _binaryDefaultProofs;
    private Dictionary<string, string>? _identifierMarkers;
    private List<MySqlCatalogParameterValue>? _parameterValues;
    private bool _renderValuesInline;
    private Dictionary<MySqlCatalogParameterValue, string>? _valueMarkers;

    public MySqlSafeMigrationCatalogSqlBuilder(
        IRelationalTypeMappingSource typeMappingSource,
        ISqlGenerationHelper sqlGenerationHelper
    )
    {
        ArgumentNullException.ThrowIfNull(typeMappingSource);
        ArgumentNullException.ThrowIfNull(sqlGenerationHelper);

        _typeMappingSource = typeMappingSource;
        _sqlGenerationHelper = sqlGenerationHelper;
        _expressionRenderer = new MySqlSafeMigrationSqlExpressionRenderer(typeMappingSource, sqlGenerationHelper);
        _stringMapping = typeMappingSource.FindMapping(typeof(string))
            ?? throw new InvalidOperationException("The MySQL provider has no string type mapping.");
    }

    public MySqlSafeMigrationRuntimePlan Build(
        SafeMigrationOperation operation,
        MySqlMigrationOperationContext context,
        IReadOnlyList<ExpectedIndexDefinition>? expectedUniqueIndexes = null,
        SafeMigrationExpectedTableConstraints? expectedTableConstraints = null,
        bool includeAnalysisEvidence = true,
        bool includeTransitionEvidence = true,
        bool parameterizeValues = true,
        IReadOnlyList<string>? requiredDatabaseQualifiers = null,
        bool requiresNullFreeBackfill = false,
        MySqlTableContractAlternative? nativeTableAlternative = null,
        string? nativeNullFreeBackfillCondition = null,
        MySqlGeneratedColumnDependencyContract? generatedColumnDependency = null,
        MySqlGeneratedColumnDependencyContract? foldedGeneratedColumnDependency = null,
        bool bindFoldedGeneratedColumnDependency = false,
        MySqlGeneratedColumnDependencyContract? generatedColumnModelCandidate = null,
        MySqlGeneratedColumnDependencyContract? foldedGeneratedColumnModelCandidate = null,
        bool requiresPrimaryKeyReplacementRows = false,
        MySqlColumnRenameContract? columnRename = null
    )
    {
        ArgumentNullException.ThrowIfNull(operation);
        ArgumentNullException.ThrowIfNull(context);

        if (_parameterValues is not null)
        {
            throw new InvalidOperationException(
                "The MySQL catalog plan builder does not support reentrant generation.");
        }

        // WHY: These are scoped scratch containers, not evidence caches. Reusing
        // empty capacity avoids per-operation buckets, while finally clears all
        // identifiers, default/row values and parameters before the next call.
        _identifierMarkers = _identifierScratch;
        _valueMarkers = _valueScratch;
        _parameterValues = _parameterScratch;
        _renderValuesInline = !parameterizeValues;
        try
        {
            var featureFailure = operation
                .GetAnnotations()
                .Any()
                ? "operation_annotation"
                : GetUnsupportedFeature(operation.Intent, context.Features, context.ServerVersion);

            var plan = featureFailure is not null
                ? Unsupported(featureFailure)
                : operation.Intent switch
                {
                    EnsureSchemaIntent => BuildEnsureSchema(),
                    DropSchemaIntent => BuildDropSchema(),
                    EnsureTableIntent value => BuildEnsureTable(
                        value,
                        context.ServerVersion.IsMariaDb,
                        expectedUniqueIndexes,
                        expectedTableConstraints,
                        nativeTableAlternative),
                    DropTableIntent value => BuildDropTable(value),
                    RenameTableIntent value => BuildRenameTable(value),
                    EnsureColumnIntent value => BuildEnsureColumn(
                        value,
                        context.ServerVersion.IsMariaDb,
                        operation.Policy == SafeMigrationPolicy.RepairIfSafe,
                        includeAnalysisEvidence,
                        includeTransitionEvidence,
                        Supported(context.Features, MySqlMigrationFeature.CheckConstraints)),
                    DropColumnIntent value => BuildDropColumn(
                        value,
                        context.ServerVersion.IsMariaDb,
                        columnRename,
                        generatedColumnDependency,
                        foldedGeneratedColumnDependency,
                        bindFoldedGeneratedColumnDependency,
                        generatedColumnModelCandidate,
                        foldedGeneratedColumnModelCandidate),
                    RenameColumnIntent value => BuildRenameColumn(
                        value,
                        context.ServerVersion.IsMariaDb,
                        columnRename,
                        generatedColumnDependency,
                        foldedGeneratedColumnDependency,
                        bindFoldedGeneratedColumnDependency,
                        generatedColumnModelCandidate,
                        foldedGeneratedColumnModelCandidate),
                    AlterColumnIntent value => BuildAlterColumn(
                        value,
                        context.ServerVersion.IsMariaDb,
                        operation.Policy == SafeMigrationPolicy.RepairIfSafe,
                        includeAnalysisEvidence,
                        includeTransitionEvidence,
                        requiresNullFreeBackfill,
                        nativeNullFreeBackfillCondition),
                    EnsureIndexIntent value => BuildEnsureIndex(value, context.ServerVersion.IsMariaDb),
                    DropIndexIntent value => BuildDropIndex(value, context.ServerVersion.IsMariaDb),
                    RenameIndexIntent value => BuildRenameIndex(value),
                    EnsurePrimaryKeyIntent value => BuildEnsurePrimaryKey(value, requiresPrimaryKeyReplacementRows),
                    DropPrimaryKeyIntent value => BuildDropPrimaryKey(value),
                    EnsureUniqueConstraintIntent value => BuildEnsureUniqueConstraint(value),
                    DropUniqueConstraintIntent value => BuildDropUniqueConstraint(value),
                    EnsureCheckConstraintIntent value => BuildEnsureCheckConstraint(
                        value,
                        context.ServerVersion),
                    DropCheckConstraintIntent value => BuildDropCheckConstraint(value),
                    EnsureForeignKeyIntent value => BuildEnsureForeignKey(value, context.ServerVersion),
                    DropForeignKeyIntent value => BuildDropForeignKey(value),
                    EnsureModelManagedDataIntent value => BuildEnsureModelManagedData(
                        value,
                        context.ServerVersion.IsMariaDb),
                    UpdateModelManagedDataIntent value => BuildUpdateModelManagedData(
                        value,
                        context.ServerVersion.IsMariaDb),
                    DeleteModelManagedDataIntent value => BuildDeleteModelManagedData(
                        value,
                        context.ServerVersion.IsMariaDb),
                    _ => throw new ArgumentOutOfRangeException(
                        nameof(operation),
                        operation.Intent.GetType()
                            .FullName,
                        "Unknown SafeMigrations intent type."),
                };

            if (featureFailure is null)
            {
                plan = plan with
                {
                    PrerequisiteExpression = operation.Intent is EnsureColumnIntent column
                    && (RequiresNativeRequiredColumnAddOwnerQualification(column.Definition)
                        || column.Definition.ComputedExpression is not null)
                        ? plan.PrerequisiteExpression
                        : BuildPrerequisiteExpression(operation.Intent),
                    RequiresLazyStateEvaluation = RequiresLazyStateEvaluation(
                        operation.Intent,
                        plan.RepairCapability)
                    || plan.RequiresDataProbe
                    || plan.NullabilityDataProbe is not null,
                };

                plan = ApplyNativeEnumModeQualification(operation.Intent, plan);
                plan = ApplyGeneratedIdentityDependencyQualification(
                    operation.Intent,
                    plan,
                    context.ServerVersion.IsMariaDb);

                plan = ApplyCapturedSourceIdentifierQualification(
                    operation.Intent,
                    plan,
                    context.ServerVersion.IsMariaDb);
            }

            // Identity qualification has precedence over feature and catalog
            // classification. A foreign database may never reach prerequisite,
            // data, or target SQL merely because another reason also rejects it.
            plan = ApplyCurrentDatabaseQualification(
                operation.Intent,
                plan,
                requiredDatabaseQualifiers);

            return plan with
            {
                // WHY: Retain fluent materialization and its existing snapshot
                // ownership rather than replacing this boundary with a spread.
                // ReSharper disable once UseCollectionExpression
                ParameterValues = _parameterValues.ToArray(),

                // WHY: Retain fluent materialization and its existing snapshot
                // ownership rather than replacing this boundary with a spread.
                // ReSharper disable once UseCollectionExpression
                BinaryDefaultProofs = _binaryDefaultProofs?.ToArray() ?? [],
                RequiresLazyStateEvaluation = plan.RequiresLazyStateEvaluation || _binaryDefaultProofs is not null,
            };
        }
        finally
        {
            // WHY: The returned plan has its own parameter snapshot. Even an
            // exception or rejected nested Build must leave no payload references
            // in scratch storage and must restore the active-scope sentinel.
            _identifierScratch.Clear();
            _valueScratch.Clear();
            _parameterScratch.Clear();
            _identifierMarkers = null;
            _valueMarkers = null;
            _parameterValues = null;
            _renderValuesInline = false;
            _binaryDefaultProofs = null;
        }
    }

    private string BuildPrerequisiteExpression(
        SafeMigrationIntent intent
    ) => intent switch
    {
        EnsureColumnIntent value => TableAndColumnsExist(value.Table, SafeMigrationPrerequisiteColumns.Local(value)),
        AlterColumnIntent value => TableAndColumnsExist(value.Table, SafeMigrationPrerequisiteColumns.Local(value)),
        EnsureIndexIntent value =>
            TableAndColumnsExist(value.Definition.Table, SafeMigrationPrerequisiteColumns.Local(value)),
        EnsurePrimaryKeyIntent value => TableAndColumnsExist(
            value.Definition.Table,
            SafeMigrationPrerequisiteColumns.Local(value)),
        EnsureUniqueConstraintIntent value => TableAndColumnsExist(
            value.Definition.Table,
            SafeMigrationPrerequisiteColumns.Local(value)),
        EnsureCheckConstraintIntent value => TableAndColumnsExist(
            value.Definition.Table,
            SafeMigrationPrerequisiteColumns.Local(value)),
        EnsureForeignKeyIntent value => $"({TableAndColumnsExist(
            value.Definition.Table,
            SafeMigrationPrerequisiteColumns.Local(value))}) "
            + $"AND ({TableAndColumnsExist(
                value.Definition.PrincipalTable,
                SafeMigrationPrerequisiteColumns.Principal(value))}) "
            + $"AND ({ForeignKeyDataBindingPrerequisites(value.Definition)})",
        ModelManagedDataIntent value => BuildModelManagedDataPrerequisite(value),
        _ => "TRUE",
    };

    private string TableAndColumnsExist(
        string table,
        IReadOnlyList<string> columns
    )
    {
        var tableExists = BaseTableExists(table);
        if (columns.Count == 0)
        {
            return tableExists;
        }

        return $"""
            ({tableExists}) AND ((SELECT COUNT(DISTINCT c.COLUMN_NAME)
            FROM INFORMATION_SCHEMA.COLUMNS c
            WHERE c.TABLE_SCHEMA = DATABASE() AND c.TABLE_NAME = {Literal(table)}
            AND c.COLUMN_NAME IN ({string.Join(", ", columns.Select(Literal))}))
            = {columns.Count.ToString(CultureInfo.InvariantCulture)})
            """;
    }

    private static bool RequiresLazyStateEvaluation(
        SafeMigrationIntent intent,
        SafeMigrationRepairCapability repairCapability
    ) => intent switch
    {
        EnsureColumnIntent value => !SafeMigrationColumnRepairHelper.CanSafelyAddMissingColumn(value.Definition)
            || (repairCapability == SafeMigrationRepairCapability.Safe && !value.Definition.IsNullable),
        AlterColumnIntent value => value.OldDefinition is not null
            && SafeMigrationColumnRepairHelper.CanSafelyAlterColumn(value.OldDefinition, value.Definition)
            && value.OldDefinition.IsNullable
            && !value.Definition.IsNullable,

        // Index classification now reads physical key widths for every index,
        // not only row data for unique indexes. Defer both probes until the
        // prerequisite guard has proved that every referenced column exists.
        EnsureIndexIntent => true,
        EnsurePrimaryKeyIntent => true,
        EnsureUniqueConstraintIntent => true,
        EnsureCheckConstraintIntent => true,
        EnsureForeignKeyIntent => true,
        ModelManagedDataIntent => true,
        _ => false,
    };

    private string? GetUnsupportedFeature(
        SafeMigrationIntent intent,
        MySqlMigrationFeatureSet features,
        MySqlServerVersion serverVersion
    ) => GetUnsupportedSqlExpressionFeature(intent)
        ?? GetUnsupportedCapturedExpressionFeature(intent, serverVersion.IsMariaDb)
        ?? GetUnsupportedColumnFeature(intent, features, serverVersion)
        ?? GetUnsupportedTableFeature(intent, features)
        ?? GetUnsupportedIndexFeature(intent, features) ?? GetUnsupportedCheckConstraintFeature(intent, features);

    /// <summary>Validates captured source before consulting AST-derived native displays or dependency proofs.</summary>
    private static string? GetUnsupportedCapturedExpressionFeature(
        SafeMigrationIntent intent,
        bool isMariaDb
    ) => intent switch
    {
        EnsureColumnIntent value => CapturedColumnFeature(value.Definition, isMariaDb),
        AlterColumnIntent value => CapturedColumnFeature(value.Definition, isMariaDb)
            ?? (value.OldDefinition is null
                ? null
                : CapturedColumnFeature(value.OldDefinition, isMariaDb)),
        EnsureCheckConstraintIntent value => MySqlCapturedExpressionContract.GetUnsupportedFeature(
            value.Definition.CapturedSql,
            value.Definition.Expression,
            isMariaDb),
        EnsureTableIntent value => CapturedTableFeature(value.Definition, isMariaDb),
        _ => null,
    };

    /// <summary>Retains a no-allocation fast path for ordinary noncaptured column definitions.</summary>
    private static string? CapturedColumnFeature(
        ExpectedColumnDefinition definition,
        bool isMariaDb
    ) => MySqlCapturedExpressionContract.GetUnsupportedFeature(
        definition.CapturedComputedSql,
        definition.ComputedExpression,
        isMariaDb);

    /// <summary>Validates complete contracts directly rather than materializing single-item traversal arrays.</summary>
    private static string? CapturedTableFeature(
        ExpectedTableDefinition table,
        bool isMariaDb
    )
    {
        // WHY: Index this stable list while preserving its order and ownership.
        // ReSharper disable once ForCanBeConvertedToForeach
        // ReSharper disable once LoopCanBeConvertedToQuery
        for (var columnIndex = 0; columnIndex < table.Columns.Count; columnIndex++)
        {
            var column = table.Columns[columnIndex];

            var failure = MySqlCapturedExpressionContract.GetUnsupportedFeature(
                column.CapturedComputedSql,
                column.ComputedExpression,
                isMariaDb);

            if (failure is not null)
            {
                return failure;
            }
        }

        // WHY: Index this stable list while preserving its order and ownership.
        // ReSharper disable once ForCanBeConvertedToForeach
        // ReSharper disable once LoopCanBeConvertedToQuery
        for (var checkIndex = 0; checkIndex < table.CheckConstraints.Count; checkIndex++)
        {
            var check = table.CheckConstraints[checkIndex];

            var failure = MySqlCapturedExpressionContract.GetUnsupportedFeature(
                check.CapturedSql,
                check.Expression,
                isMariaDb);

            if (failure is not null)
            {
                return failure;
            }
        }

        return null;
    }

    private string? GetUnsupportedSqlExpressionFeature(
        SafeMigrationIntent intent
    )
    {
        var expressions = intent switch
        {
            EnsureTableIntent value => value
                .Definition
                .Columns
                .SelectMany(ColumnExpressions)
                .Concat(value.Definition.CheckConstraints.Select(CheckExpression)),
            EnsureColumnIntent value => ColumnExpressions(value.Definition),
            AlterColumnIntent value => ColumnExpressions(value.Definition)
                .Concat(
                    value.OldDefinition is null
                        ? []
                        : ColumnExpressions(value.OldDefinition)),
            EnsureIndexIntent value => IndexExpressions(value.Definition),
            EnsureCheckConstraintIntent value => [CheckExpression(value.Definition)],
            _ => [],
        };

        foreach (var expression in expressions)
        {
            if (expression is SafeMigrationSqlOpaqueExpression { FollowsIdentifierRename: true })
            {
                return "opaque_expression_rename_projection";
            }

            if (!SafeMigrationSqlExpressionInspector.IsStructurallyComparable(expression))
            {
                return "opaque_sql_expression";
            }

            var providerFeature = _expressionRenderer.GetUnsupportedFeature(expression);
            if (providerFeature is not null)
            {
                return providerFeature;
            }
        }

        return null;
    }

    private static IEnumerable<SafeMigrationSqlExpression> ColumnExpressions(
        ExpectedColumnDefinition definition
    )
    {
        if (definition.ComputedColumnSql is not null)
        {
            yield return SafeMigrationSql.Opaque(definition.ComputedColumnSql);
        }
        else if (definition.ComputedExpression is not null)
        {
            yield return definition.ComputedExpression;
        }

        if (definition.DefaultValue is { Kind: SafeMigrationDefaultValueKind.Sql } defaultValue)
        {
            yield return defaultValue.StructuredExpression ?? SafeMigrationSql.Opaque(defaultValue.SqlExpression!);
        }
    }

    private static IEnumerable<SafeMigrationSqlExpression> IndexExpressions(
        ExpectedIndexDefinition definition
    )
    {
        if (definition.Filter is not null)
        {
            yield return SafeMigrationSql.Opaque(definition.Filter);
        }
        else if (definition.StructuredFilter is not null)
        {
            yield return definition.StructuredFilter;
        }

        // WHY: Index this stable list while preserving its order and ownership.
        // ReSharper disable once ForCanBeConvertedToForeach
        // ReSharper disable once LoopCanBeConvertedToQuery
        for (var keyIndex = 0; keyIndex < definition.Keys.Count; keyIndex++)
        {
            var key = definition.Keys[keyIndex];

            if (key.Expression is not null)
            {
                yield return SafeMigrationSql.Opaque(key.Expression);
            }
            else if (key.StructuredExpression is not null)
            {
                yield return key.StructuredExpression;
            }
        }
    }

    private static SafeMigrationSqlExpression CheckExpression(
        ExpectedCheckConstraintDefinition definition
    ) => definition.Expression ?? SafeMigrationSql.Opaque(definition.Sql!);

    private static bool Supported(
        MySqlMigrationFeatureSet features,
        MySqlMigrationFeature feature
    ) => features.GetSupport(feature) != MySqlMigrationFeatureSupport.Unsupported;

    private static MySqlSafeMigrationRuntimePlan Plan(
        string stateExpression,
        string postcondition,
        SafeMigrationRepairCapability repairCapability = SafeMigrationRepairCapability.None,
        string repairPrecondition = "FALSE"
    ) => new(stateExpression, postcondition, repairCapability, repairPrecondition);

    private static string ResolveMatchingObjectName(
        string exactMatch,
        string expectedName,
        string semanticCandidates
    ) => $"""
        CASE WHEN ({exactMatch})
        THEN {expectedName}
        ELSE (SELECT CASE WHEN COUNT(*) = 1
        THEN MIN(candidate_name) ELSE NULL END
        FROM ({semanticCandidates}) AS doka_sm_semantic_candidates) END
        """;

    private static MySqlSafeMigrationRuntimePlan Unsupported(
        string code
    ) => new("'unsupported'", "FALSE", SafeMigrationRepairCapability.None, "FALSE", code)
    {
        IsStaticallyUnsupported = true,
    };

    private string Literal(
        string value
    )
    {
        if (_renderValuesInline)
        {
            if (_identifierMarkers is null)
            {
                throw new InvalidOperationException("No MySQL catalog plan generation is active.");
            }

            if (_identifierMarkers.TryGetValue(value, out var renderedLiteral))
            {
                return renderedLiteral;
            }

            renderedLiteral = _stringMapping.GenerateSqlLiteral(value);
            _identifierMarkers.Add(value, renderedLiteral);

            return renderedLiteral;
        }

        if (_identifierMarkers is null
            || _parameterValues is null)
        {
            throw new InvalidOperationException("No MySQL catalog plan generation is active.");
        }

        if (_identifierMarkers.TryGetValue(value, out var existingMarker))
        {
            return existingMarker;
        }

        var marker = MySqlCatalogSqlTemplate.Marker(_parameterValues.Count);
        _parameterValues.Add(new MySqlCatalogParameterValue(value, StoreType: null));
        _identifierMarkers.Add(value, marker);

        return marker;
    }

    private string ValueLiteral(
        object? value,
        string storeType
    )
    {
        if (_renderValuesInline)
        {
            if (_valueMarkers is null)
            {
                throw new InvalidOperationException("No MySQL catalog plan generation is active.");
            }

            var inlineValue = new MySqlCatalogParameterValue(value, storeType);
            if (_valueMarkers.TryGetValue(inlineValue, out var renderedLiteral))
            {
                return renderedLiteral;
            }

            var mapping = MySqlCatalogTypeMapping.Resolve(_typeMappingSource, value, storeType);

            renderedLiteral = mapping.GenerateSqlLiteral(value);
            _valueMarkers.Add(inlineValue, renderedLiteral);

            return renderedLiteral;
        }

        if (_valueMarkers is null
            || _parameterValues is null)
        {
            throw new InvalidOperationException("No MySQL catalog plan generation is active.");
        }

        var parameter = new MySqlCatalogParameterValue(value, storeType);
        if (!_valueMarkers.TryGetValue(parameter, out var marker))
        {
            marker = MySqlCatalogSqlTemplate.Marker(_parameterValues.Count);
            _parameterValues.Add(parameter);
            _valueMarkers.Add(parameter, marker);
        }

        return marker;
    }

    private string Delimited(
        string identifier
    ) => _sqlGenerationHelper.DelimitIdentifier(identifier);

    private string Delimited(
        string identifier,
        string? schema
    ) => _sqlGenerationHelper.DelimitIdentifier(identifier, schema);
}
