namespace Doka.EntityFrameworkCore.SafeMigrations;

/// <summary>Executes one validated group using the migration connection and its original command logger.</summary>
internal sealed class SafeMigrationExtensionCommand : MigrationCommand
{
    private readonly IReadOnlyList<MigrationCommand> _commands;
    private readonly DbContext _context;
    private readonly SafeMigrationExtensionPlan _plan;

    private SafeMigrationExtensionCommand(
        SafeMigrationExtensionOperation operation,
        MigrationsSqlGeneratorDependencies dependencies,
        bool suppressTransaction
    ) : base(
        dependencies
            .CommandBuilderFactory
            .Create()
            .Build(),
        dependencies.CurrentContext.Context,
        dependencies.Logger,
        transactionSuppressed: suppressTransaction)
    {
        _context = dependencies.CurrentContext.Context;
        _plan = new SafeMigrationExtensionPlan(_context, operation);

        var builder = new MigrationCommandListBuilder(dependencies);

        // WHY: Build in fingerprint order without allocating an interface enumerator.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < _plan.Commands.Count; index++)
        {
            // WHY: The handler owns statement boundaries. In particular a compound trigger body may
            // contain semicolons and must reach the driver as one complete command.
            builder
                .Append(_plan.Commands[index])
                .EndCommand(suppressTransaction);
        }

        _commands = builder.GetCommandList();
    }

    /// <summary>Rejects offline scripts before allocating a command or resolving a live handler.</summary>
    internal static SafeMigrationExtensionCommand Create(
        SafeMigrationExtensionOperation operation,
        MigrationsSqlGeneratorDependencies dependencies,
        MigrationsSqlGenerationOptions options,
        bool suppressTransaction
    ) => (options & MigrationsSqlGenerationOptions.Script) == 0
        ? new SafeMigrationExtensionCommand(operation, dependencies, suppressTransaction)
        : throw new NotSupportedException("Guarded migration extensions require online execution.");

    /// <inheritdoc />
    public override int ExecuteNonQuery(
        IRelationalConnection connection,
        IReadOnlyDictionary<string, object?>? parameterValues = null
    )
    {
        RequireConnection(connection);
        if (_plan.Handler is not ISynchronousSafeMigrationExtension handler)
        {
            throw new NotSupportedException(
                $"Extension '{_plan.Handler.ContractId}' requires asynchronous migration execution.");
        }

        if (!RequiresExecution(handler.Inspect(_plan.Operation, _context)))
        {
            return 0;
        }

        handler.ValidatePrerequisites(_plan.Operation, _context);

        // WHY: Execute the indexed command list in order without an interface enumerator.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < _commands.Count; index++)
        {
            _commands[index]
                .ExecuteNonQuery(connection, parameterValues);
        }

        Confirm(handler.Inspect(_plan.Operation, _context));

        return 0;
    }

    /// <inheritdoc />
    public override async Task<int> ExecuteNonQueryAsync(
        IRelationalConnection connection,
        IReadOnlyDictionary<string, object?>? parameterValues = null,
        CancellationToken cancellationToken = default
    )
    {
        cancellationToken.ThrowIfCancellationRequested();

        RequireConnection(connection);
        var before = await _plan
            .InspectAsync(_context, cancellationToken)
            .ConfigureAwait(false);

        if (!RequiresExecution(before))
        {
            return 0;
        }

        await _plan
            .Handler
            .ValidatePrerequisitesAsync(_plan.Operation, _context, cancellationToken)
            .ConfigureAwait(false);

        // WHY: Nontransactional DDL can commit individual statements. On failure, a new attempt
        // must read the actual catalog and reject partial ownership before issuing any more commands.
        // WHY: Keep only the index across awaits instead of retaining an interface enumerator.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < _commands.Count; index++)
        {
            await _commands[index]
                .ExecuteNonQueryAsync(connection, parameterValues, cancellationToken)
                .ConfigureAwait(false);
        }

        var after = await _plan
            .InspectAsync(_context, cancellationToken)
            .ConfigureAwait(false);

        Confirm(after);

        return 0;
    }

    private void RequireConnection(
        IRelationalConnection connection
    )
    {
        ArgumentNullException.ThrowIfNull(connection);
        if (!ReferenceEquals(connection.DbConnection, _context.Database.GetDbConnection()))
        {
            throw new InvalidOperationException("Extension inspection and migration must share a connection.");
        }
    }

    private bool RequiresExecution(
        SafeMigrationExtensionEvidence observed
    ) => _plan.Decide(observed.State) switch
    {
        SafeMigrationAction.NoOp => false,
        SafeMigrationAction.Apply => true,
        _ => throw _plan.Failure(observed),
    };

    private void Confirm(
        SafeMigrationExtensionEvidence after
    )
    {
        if (after.State != _plan.Target)
        {
            throw _plan.Failure(after);
        }
    }
}
