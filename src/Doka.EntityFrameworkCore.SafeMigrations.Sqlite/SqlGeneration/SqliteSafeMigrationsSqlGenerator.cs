namespace Doka.EntityFrameworkCore.SafeMigrations.Sqlite;

/// <summary>
/// Composes the standard EF Core SQLite generator with transactionally guarded
/// SafeMigrations commands for live migration and bundle execution.
/// </summary>
[PublicAPI]
public sealed class SqliteSafeMigrationsSqlGenerator : IMigrationsSqlGenerator
{
    private readonly SqliteSafeMigrationProviderAnalyzer _analyzer;
    private readonly ISqliteSafeMigrationsBaselineGenerator _baselineGenerator;
    private readonly MigrationsSqlGeneratorDependencies _dependencies;
    private readonly SqliteSafeMigrationExecutionState _executionState;
    private readonly SqliteSafeMigrationSqlExpressionRenderer _expressionRenderer;

    /// <summary>Initializes the composed SQLite SafeMigrations generator.</summary>
    /// <param name="baselineGenerator">The configured standard SQLite migrations SQL generator.</param>
    /// <param name="analyzer">The provider live-state analyzer.</param>
    /// <param name="executionState">The scoped runtime catalog cache.</param>
    /// <param name="dependencies">The EF Core SQL-generator dependencies.</param>
    internal SqliteSafeMigrationsSqlGenerator(
        ISqliteSafeMigrationsBaselineGenerator baselineGenerator,
        ISafeMigrationProviderAnalyzer analyzer,
        SqliteSafeMigrationExecutionState executionState,
        MigrationsSqlGeneratorDependencies dependencies
    )
    {
        ArgumentNullException.ThrowIfNull(baselineGenerator);
        ArgumentNullException.ThrowIfNull(analyzer);
        ArgumentNullException.ThrowIfNull(executionState);
        ArgumentNullException.ThrowIfNull(dependencies);

        _baselineGenerator = baselineGenerator;
        _analyzer = analyzer as SqliteSafeMigrationProviderAnalyzer
            ?? throw new InvalidOperationException("The SQLite SafeMigrations analyzer registration is inconsistent.");

        _executionState = executionState;
        _dependencies = dependencies;
        _expressionRenderer = new SqliteSafeMigrationSqlExpressionRenderer(
            dependencies.TypeMappingSource,
            dependencies.SqlGenerationHelper);
    }

    /// <inheritdoc />
    public IReadOnlyList<MigrationCommand> Generate(
        IReadOnlyList<MigrationOperation> operations,
        IModel? model = null,
        MigrationsSqlGenerationOptions options = MigrationsSqlGenerationOptions.Default
    )
    {
        ArgumentNullException.ThrowIfNull(operations);

        // WHY: SafeMigrations decisions require the live SQLite catalog. Emitting
        // partial script SQL before reaching a safe operation would be unsafe.
        if ((options & MigrationsSqlGenerationOptions.Script) != 0
            && operations.Any(static operation => operation is SafeMigrationOperation))
        {
            // WHY: Report the rejected script operation at its original stream ordinal.
            // ReSharper disable once ForCanBeConvertedToForeach
            // ReSharper disable once LoopCanBeConvertedToQuery
            for (var ordinal = 0; ordinal < operations.Count; ordinal++)
            {
                if (operations[ordinal] is SafeMigrationOperation safeOperation)
                {
                    throw new NotSupportedException(
                        SafeMigrationDiagnosticMessages.FormatRuntime(
                            safeOperation,
                            "doka_sm_script_unsupported",
                            ordinal));
                }
            }
        }

        SafeMigrationExpectedIndexTransitions.Validate(operations);
        var runtimeModel = _dependencies.CurrentContext.Context.Model;
        var effectiveModel = ReferenceEquals(model, runtimeModel)
            ? _dependencies.CurrentContext.Context.GetService<IDesignTimeModel>()
                .Model
            : model;

        var result = new List<MigrationCommand>(operations.Count);

        // WHY: Advance structural batch boundaries while retaining original stream ordinals for diagnostics.
        // ReSharper disable once ForCanBeConvertedToForeach
        // ReSharper disable once LoopCanBeConvertedToQuery
        for (var ordinal = 0; ordinal < operations.Count;)
        {
            var operation = operations[ordinal];
            if (operation is SafeMigrationDesignTimeServicesRequiredOperation)
            {
                if (ordinal != 0)
                {
                    throw new InvalidOperationException(
                        "The SafeMigrations design-time-services guard must be the first migration operation.");
                }

                ordinal++;
                continue;
            }

            // WHY: SQLite implements several ALTER operations by rebuilding the
            // table. Keeping adjacent structural operations together preserves
            // their order while limiting each table to one atomic rebuild.
            if (SqliteSafeMigrationOperationClassifier.CanParticipateInStructuralBatch(operation))
            {
                List<MigrationOperation> structuralOperations = [];

                // WHY: Batch-local positions lose preceding provider and safe
                // segments. Retain the original supplied-stream origin for errors.
                var firstOperationOrdinal = ordinal;
                while (ordinal < operations.Count
                    && SqliteSafeMigrationOperationClassifier.CanParticipateInStructuralBatch(
                        operations[ordinal]))
                {
                    structuralOperations.Add(operations[ordinal]);
                    ordinal++;
                }

                if (structuralOperations.Any(static candidate => candidate is SafeMigrationOperation))
                {
                    var rebuildArtifacts = SqliteRebuildArtifactContract.FromModel(
                        effectiveModel,
                        structuralOperations);

                    result.Add(
                        new SqliteSafeMigrationBatchCommand(
                            structuralOperations.AsReadOnly(),
                            _baselineGenerator,
                            _analyzer,
                            _executionState,
                            _expressionRenderer,
                            rebuildArtifacts,
                            effectiveModel,
                            options,
                            CreatePlaceholder(
                                $"-- SQLite SafeMigrations structural batch: {structuralOperations.Count}"),
                            _dependencies.CurrentContext.Context,
                            _dependencies.Logger,
                            firstOperationOrdinal));
                }
                else
                {
                    var commands = _baselineGenerator.Generate(structuralOperations, effectiveModel, options);

                    // WHY: The provider has already returned an ordered indexed command snapshot.
                    // ReSharper disable once ForCanBeConvertedToForeach
                    // ReSharper disable once LoopCanBeConvertedToQuery
                    for (var commandIndex = 0; commandIndex < commands.Count; commandIndex++)
                    {
                        var command = commands[commandIndex];
                        result.Add(WrapProviderCommand(command, invalidatesCatalog: true));
                    }
                }

                continue;
            }

            if (operation is SafeMigrationExtensionOperation extension)
            {
                var command = SafeMigrationExtensionCommand.Create(
                    extension,
                    _dependencies,
                    options,
                    suppressTransaction: false);

                // WHY: Extension DDL can invalidate a previously observed table even on a failed attempt.
                result.Add(WrapProviderCommand(command, invalidatesCatalog: true));
                ordinal++;

                continue;
            }

            if (operation is not SafeMigrationOperation safeOperation)
            {
                List<MigrationOperation> providerOperations = [];
                while (ordinal < operations.Count
                    && operations[ordinal] is not SafeMigrationOperation
                    && operations[ordinal] is not SafeMigrationExtensionOperation
                    && operations[ordinal] is not SafeMigrationDesignTimeServicesRequiredOperation
                    && !SqliteSafeMigrationOperationClassifier.CanParticipateInStructuralBatch(
                        operations[ordinal]))
                {
                    providerOperations.Add(operations[ordinal]);
                    ordinal++;
                }

                var invalidatesCatalog = providerOperations.Any(InvalidatesCatalog);
                var commands = _baselineGenerator.Generate(providerOperations, effectiveModel, options);

                // WHY: The provider has already returned an ordered indexed command snapshot.
                // ReSharper disable once ForCanBeConvertedToForeach
                // ReSharper disable once LoopCanBeConvertedToQuery
                for (var commandIndex = 0; commandIndex < commands.Count; commandIndex++)
                {
                    var command = commands[commandIndex];
                    result.Add(WrapProviderCommand(command, invalidatesCatalog));
                }

                continue;
            }

            var applyCommands = RenderBaseline(safeOperation, effectiveModel, options, ordinal);
            ValidateBaseline(safeOperation, applyCommands, ordinal);
            var operationArtifacts = SqliteRebuildArtifactContract.FromOperations([safeOperation]);

            result.Add(
                new SqliteSafeMigrationCommand(
                    safeOperation,
                    applyCommands,
                    _analyzer,
                    _executionState,
                    operationArtifacts,
                    CreatePlaceholder(safeOperation),
                    _dependencies.CurrentContext.Context,
                    _dependencies.Logger,
                    ordinal));

            ordinal++;
        }

        return result.AsReadOnly();
    }

    private IReadOnlyList<MigrationCommand> RenderBaseline(
        SafeMigrationOperation operation,
        IModel? model,
        MigrationsSqlGenerationOptions options,
        int operationOrdinal
    )
    {
        // WHY: Independent early exits have different structural prerequisites, not one common dispatch contract.
        // ReSharper disable once ConvertIfStatementToSwitchStatement
        if (operation.Intent is ModelManagedDataIntent or EnsureSchemaIntent or DropSchemaIntent or RenameIndexIntent)
        {
            return [];
        }

        if (operation.Intent is EnsureColumnIntent column
            && (column.Definition.ComputedColumnSql is not null || column.Definition.ComputedExpression is not null))
        {
            return [CreateCommand(RenderGeneratedColumn(operation, operationOrdinal))];
        }

        if (operation.Intent is EnsureIndexIntent index
            && RequiresCustomIndexSql(index.Definition))
        {
            return [CreateCommand(RenderExpressionIndex(index.Definition))];
        }

        var standardOperation = SafeMigrationStandardOperationFactory.Create(
            operation.Intent,
            _expressionRenderer.Render,
            static collation => collation.Schema is null
                ? collation.Name
                : null);

        return _baselineGenerator.Generate([standardOperation], model, options, guardedOperations: []);
    }

    private SqliteInvalidatingMigrationCommand WrapProviderCommand(
        MigrationCommand command,
        bool invalidatesCatalog
    ) => new(
        command,
        _executionState,
        invalidatesCatalog,
        CreatePlaceholder(command.CommandText),
        _dependencies.CurrentContext.Context,
        _dependencies.Logger);

    private static bool InvalidatesCatalog(
        MigrationOperation operation
    ) => operation is not InsertDataOperation and not UpdateDataOperation and not DeleteDataOperation;

    private IRelationalCommand CreatePlaceholder(
        SafeMigrationOperation operation
    ) => CreatePlaceholder($"-- SQLite SafeMigrations: {operation.Intent.Kind} {operation.Intent.ObjectName}");

    private IRelationalCommand CreatePlaceholder(
        string text
    ) => _dependencies
        .CommandBuilderFactory
        .Create()
        .Append(text)
        .Build();

    private MigrationCommand CreateCommand(
        string commandText
    ) => new(
        _dependencies
            .CommandBuilderFactory
            .Create()
            .Append(commandText)
            .Build(),
        _dependencies.CurrentContext.Context,
        _dependencies.Logger,
        transactionSuppressed: false);

    private string RenderGeneratedColumn(
        SafeMigrationOperation operation,
        int operationOrdinal
    )
    {
        var intent = (EnsureColumnIntent)operation.Intent;
        var definition = intent.Definition;
        var storeType = definition.StoreType
            ?? _dependencies.TypeMappingSource.FindMapping(
                    definition.ClrType,
                    storeTypeName: null,
                    keyOrIndex: false,
                    unicode: definition.IsUnicode,
                    size: definition.MaxLength,
                    rowVersion: definition.IsRowVersion,
                    fixedLength: definition.IsFixedLength,
                    precision: definition.Precision,
                    scale: definition.Scale)
                ?.StoreType
            ?? throw new NotSupportedException(
                SafeMigrationDiagnosticMessages.FormatRuntime(
                    operation,
                    "doka_sm_unsupported",
                    operationOrdinal,
                    "column_type_mapping"));

        var expression = definition.CapturedComputedSql
            ?? (definition.ComputedExpression is null
                ? definition.ComputedColumnSql!
                : _expressionRenderer.Render(definition.ComputedExpression));

        var collation = definition.Collation is null
            ? string.Empty
            : " COLLATE " + _dependencies.SqlGenerationHelper.DelimitIdentifier(definition.Collation.Name);

        var nullability = definition.IsNullable
            ? string.Empty
            : " NOT NULL";

        var storage = definition.IsStored == true
            ? "STORED"
            : "VIRTUAL";

        var tableSql = _dependencies.SqlGenerationHelper.DelimitIdentifier(intent.Table);
        var columnSql = _dependencies.SqlGenerationHelper.DelimitIdentifier(definition.Name);

        return $"""
            ALTER TABLE {tableSql}
            ADD {columnSql} {storeType}{collation}{nullability}
            GENERATED ALWAYS AS ({expression}) {storage};
            """;
    }

    private string RenderExpressionIndex(
        ExpectedIndexDefinition definition
    )
    {
        var keys = definition.Keys.Select(key =>
        {
            var value = key.Column is not null
                ? _dependencies.SqlGenerationHelper.DelimitIdentifier(key.Column)
                : "("
                + _expressionRenderer.Render(key.StructuredExpression ?? SafeMigrationSql.Opaque(key.Expression!))
                + ")";

            if (key.Collation is not null)
            {
                value += " COLLATE " + _dependencies.SqlGenerationHelper.DelimitIdentifier(key.Collation.Name);
            }

            if (key.SortOrder == SafeMigrationIndexSortOrder.Descending)
            {
                value += " DESC";
            }

            return value;
        });

        var filter = definition.StructuredFilter is null
            ? definition.Filter
            : _expressionRenderer.Render(definition.StructuredFilter);

        var uniqueness = definition.Unique
            ? "UNIQUE "
            : string.Empty;

        var filterSql = filter is null
            ? string.Empty
            : " WHERE " + filter;

        return $"""
            CREATE {uniqueness}INDEX {_dependencies.SqlGenerationHelper.DelimitIdentifier(definition.Name)}
            ON {_dependencies.SqlGenerationHelper.DelimitIdentifier(definition.Table)} (
                {string.Join(", ", keys)}
            ){filterSql};
            """;
    }

    private static bool RequiresCustomIndexSql(
        ExpectedIndexDefinition definition
    ) => definition.Keys.Any(static key =>
        key.Expression is not null || key.StructuredExpression is not null || key.Collation is not null);

    private static void ValidateBaseline(
        SafeMigrationOperation operation,
        IReadOnlyList<MigrationCommand> commands,
        int operationOrdinal
    )
    {
        // WHY: Traverse the stable ordered source by ordinal without materializing another collection.
        // ReSharper disable once ForCanBeConvertedToForeach
        // ReSharper disable once LoopCanBeConvertedToQuery
        for (var commandIndex = 0; commandIndex < commands.Count; commandIndex++)
        {
            var command = commands[commandIndex];
            if (command.TransactionSuppressed
                && !command
                    .CommandText
                    .AsSpan()
                    .Trim()
                    .StartsWith("PRAGMA foreign_keys", StringComparison.OrdinalIgnoreCase))
            {
                throw new NotSupportedException(
                    SafeMigrationDiagnosticMessages.FormatRuntime(
                        operation,
                        "doka_sm_unsupported",
                        operationOrdinal,
                        "baseline_transaction_suppressed"));
            }
        }
    }
}
