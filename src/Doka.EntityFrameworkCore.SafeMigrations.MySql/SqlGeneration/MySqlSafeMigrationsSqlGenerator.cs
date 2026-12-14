namespace Doka.EntityFrameworkCore.SafeMigrations.MySql;

/// <summary>
/// Carries one complete ordered migration contract across Doka's
/// per-operation handler calls while delegating SQL rendering unchanged.
/// </summary>
internal sealed class MySqlSafeMigrationsSqlGenerator : IMigrationsSqlGenerator
{
    private readonly MigrationsSqlGeneratorDependencies? _dependencies;
    private readonly MySqlSafeMigrationPlanCapture _planCapture;
    private readonly IMigrationsSqlGenerator _providerGenerator;

    public MySqlSafeMigrationsSqlGenerator(
        IMigrationsSqlGenerator providerGenerator,
        MySqlSafeMigrationPlanCapture planCapture,
        MigrationsSqlGeneratorDependencies? dependencies = null
    )
    {
        ArgumentNullException.ThrowIfNull(providerGenerator);
        ArgumentNullException.ThrowIfNull(planCapture);

        _providerGenerator = providerGenerator;
        _planCapture = planCapture;
        _dependencies = dependencies;
    }

    public IReadOnlyList<MigrationCommand> Generate(
        IReadOnlyList<MigrationOperation> operations,
        IModel? model = null,
        MigrationsSqlGenerationOptions options = MigrationsSqlGenerationOptions.Default
    )
    {
        ArgumentNullException.ThrowIfNull(operations);

        if (_planCapture.IsActive
            || _planCapture.HasGenerationContract)
        {
            return _providerGenerator.Generate(operations, model, options);
        }

        var generatedCandidates = MySqlGeneratedColumnModelCandidates.CaptureTargets(
            operations,
            null,
            model,
            _dependencies?.CurrentContext.Context.GetService<IModelRuntimeInitializer>());

        using var generation = _planCapture.BeginGeneration(operations, generatedCandidates);
        var commands = GenerateOrdered(operations, model, options);
        if ((options & MigrationsSqlGenerationOptions.Script) != 0)
        {
            return commands;
        }

        MigrationCommand[]? decorated = null;
        IRelationalCommand? metadataCommand = null;

        // WHY: Keep execution wrappers and provider command slots in the original command order.
        // ReSharper disable once ForCanBeConvertedToForeach
        // ReSharper disable once LoopCanBeConvertedToQuery
        for (var index = 0; index < commands.Count; index++)
        {
            var command = commands[index];
            var diagnostic = _planCapture.FindRuntimeDiagnostic(command.CommandText);
            if (diagnostic is null)
            {
                continue;
            }

            var dependencies = _dependencies
                ?? throw new InvalidOperationException(
                    "MySQL runtime diagnostics require the registered EF migrations command services.");

            // WHY: The native scoped command remains the execution owner.
            // A shared empty base command avoids duplicating every SQL payload.
            // WHY: Retain fluent materialization and its existing snapshot
            // ownership rather than replacing this boundary with a spread.
            // ReSharper disable once UseCollectionExpression
            decorated ??= commands.ToArray();
            metadataCommand ??= dependencies
                .CommandBuilderFactory
                .Create()
                .Build();

            decorated[index] = new MySqlSafeMigrationDiagnosticCommand(
                command,
                diagnostic,
                dependencies,
                metadataCommand);
        }

        return decorated ?? commands;
    }

    /// <summary>Keeps one catalog contract across extension command boundaries.</summary>
    private IReadOnlyList<MigrationCommand> GenerateOrdered(
        IReadOnlyList<MigrationOperation> operations,
        IModel? model,
        MigrationsSqlGenerationOptions options
    )
    {
        if (!operations.Any(static operation => operation is SafeMigrationExtensionOperation))
        {
            return _providerGenerator.Generate(operations, model, options);
        }

        var dependencies = _dependencies
            ?? throw new InvalidOperationException("Migration extensions require a scoped migration provider.");

        List<MigrationCommand> result = [];
        List<MigrationOperation> pending = [];
        var start = 0;
        for (var index = 0; index < operations.Count; index++)
        {
            var operation = operations[index];
            if (operation is SafeMigrationExtensionOperation extension)
            {
                Flush();

                // WHY: MySQL and MariaDB DDL implicitly commit even inside an EF migration.
                result.Add(
                    SafeMigrationExtensionCommand.Create(extension, dependencies, options, suppressTransaction: true));

                start = index + 1;
            }
            else
            {
                pending.Add(operation);
            }
        }

        Flush();

        return result;

        void Flush()
        {
            if (pending.Count == 0)
            {
                return;
            }

            // WHY: The native generator numbers each segment from zero. Restore the original
            // stream coordinates for the shared diagnostic catalog, even after a failed segment.
            _planCapture.SegmentStart = start;

            try
            {
                result.AddRange(_providerGenerator.Generate(pending, model, options));
            }
            finally
            {
                _planCapture.SegmentStart = 0;
            }

            pending.Clear();
        }
    }
}
