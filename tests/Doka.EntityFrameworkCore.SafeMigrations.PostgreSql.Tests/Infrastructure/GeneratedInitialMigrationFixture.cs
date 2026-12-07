namespace Doka.EntityFrameworkCore.SafeMigrations.PostgreSql.Tests;

/// <summary>Runs the lifecycle of each scaffolded initial migration once without imposing test-method order.</summary>
internal sealed class GeneratedInitialMigrationFixture
{
    private readonly Lazy<Task<GeneratedInitialMigrationObservation>> _legacy;
    private readonly Lazy<Task<GeneratedInitialMigrationObservation>> _strict;

    /// <summary>Creates the fixture around the once-only initializer of a mode.</summary>
    /// <param name="initialize">The once-only profile initializer and its independent fixture-owned token.</param>
    internal GeneratedInitialMigrationFixture(
        Func<bool, CancellationToken, Task<GeneratedInitialMigrationObservation>> initialize
    )
    {
        ArgumentNullException.ThrowIfNull(initialize);

        _strict = new Lazy<Task<GeneratedInitialMigrationObservation>>(() => initialize(false, CancellationToken.None));
        _legacy = new Lazy<Task<GeneratedInitialMigrationObservation>>(() => initialize(true, CancellationToken.None));
    }

    /// <summary>Gets the once-only lifecycle observation, retaining setup failures for every dependent fact.</summary>
    /// <param name="legacy">Selects the independently provisioned legacy rather than strict schema.</param>
    /// <param name="cancellationToken">Cancels this observer without abandoning the shared initializer.</param>
    /// <returns>The captured initial application, replay and verification evidence.</returns>
    internal Task<GeneratedInitialMigrationObservation> GetInitializedAsync(
        bool legacy,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();

        // WHY: The first selected fact owns setup, not a particular method order. Lazy also
        // retains a fault instead of retrying a partially applied schema behind another fact.
        var initialization = (legacy
            ? _legacy
            : _strict).Value;

        // WHY: Cancel only this observer; the retained initialization still owns schema mutation
        // and must finish independently so another fact cannot race a second setup or cleanup.
        return cancellationToken.CanBeCanceled
            ? initialization.WaitAsync(cancellationToken)
            : initialization;
    }

    /// <summary>Analyzes, applies, replays and verifies a scaffolded initial migration on an empty database.</summary>
    /// <param name="connectionString">The empty database the migration was scaffolded for.</param>
    /// <param name="migrationName">The scaffolded migration, used to name the runs.</param>
    /// <param name="operations">The operations of the scaffolded migration.</param>
    /// <param name="createContext">Creates the context of the mode, owned and disposed by this method.</param>
    /// <param name="cancellationToken">Cancels the analysis and the execution.</param>
    /// <returns>The reports of the first analysis, the replay and the verification.</returns>
    internal static async Task<GeneratedInitialMigrationObservation> ObserveAsync(
        string connectionString,
        string migrationName,
        IReadOnlyList<MigrationOperation> operations,
        Func<string, DbContext> createContext,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();

        await using var context = createContext(connectionString);
        var runner = context.GetService<ISafeMigrationRunner>();
        var preflight = await runner.AnalyzeAsync(
            context,
            operations,
            new SafeMigrationRunOptions($"generated-initial-{migrationName}"),
            cancellationToken);

        // WHY: Preserve rejection-before-execution even when a discriminator fact initializes the fixture.
        AssertReady(preflight);
        await ExecuteOperationsAsync(context, operations, cancellationToken: cancellationToken);
        var replay = await runner.AnalyzeAsync(
            context,
            operations,
            new SafeMigrationRunOptions($"generated-initial-{migrationName}-replay"),
            cancellationToken);

        AssertReady(replay);
        await ExecuteOperationsAsync(context, operations, cancellationToken: cancellationToken);
        var postflight = await runner.VerifyAsync(
            context,
            operations,
            new SafeMigrationRunOptions($"generated-initial-{migrationName}-postflight"),
            cancellationToken);

        var seedCount = await ScalarIntAsync(
            context,
            "SELECT COUNT(*) FROM \"scaffolding_users\" "
            + "WHERE \"Id\" = 1 AND \"TenantId\" = 7 AND \"Email\" = 'administrator@example.test';",
            cancellationToken: cancellationToken);

        return new GeneratedInitialMigrationObservation(
            preflight,
            replay,
            postflight,
            seedCount);
    }

    /// <summary>Reports every blocking operation instead of hiding setup failure behind a dependent query.</summary>
    internal static void AssertReady(
        SafeMigrationRunReport report
    )
    {
        if (report.Status == SafeMigrationReportStatus.Ready)
        {
            return;
        }

        var blockers = report
            .Assessments
            .Where(static assessment => assessment.Action is
                SafeMigrationAction.RejectDifferent
                or SafeMigrationAction.RejectUnsupported
                or SafeMigrationAction.RejectDataBlocked
                or SafeMigrationAction.RejectPrerequisiteMissing)
            .Select(static assessment =>
                $"{assessment.Ordinal}: {assessment.OperationKind} {assessment.ObjectName}; "
                + $"state={assessment.ObservedState}; action={assessment.Action}; "
                + $"analysis={assessment.AnalysisCode}; decision={assessment.DecisionCode}")
            .ToArray();

        Assert.Fail(
            "Generated initial migration preflight was blocked:"
            + Environment.NewLine
            + string.Join(Environment.NewLine, blockers));
    }

    /// <summary>Runs the generated operation stream without replacing the provider's native commands.</summary>
    /// <param name="context">The configured fixture context.</param>
    /// <param name="operations">The ordered fixture migration operations.</param>
    /// <param name="cancellationToken">Cancels the owned operation before and during asynchronous work.</param>
    /// <returns>The asynchronous fixture operation or observation.</returns>
    internal static async Task ExecuteOperationsAsync(
        DbContext context,
        IReadOnlyList<MigrationOperation> operations,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();

        var generator = context.GetService<IMigrationsSqlGenerator>();
        var commands = generator.Generate(operations, context.Model);
        var connection = context.GetService<IRelationalConnection>();

        foreach (var command in commands)
        {
            _ = await command.ExecuteNonQueryAsync(connection, cancellationToken: cancellationToken);
        }
    }

    /// <summary>Reads the source-controlled seed without retaining a connection outside its setup context.</summary>
    /// <param name="context">The configured fixture context.</param>
    /// <param name="sql">The source-controlled fixture SQL.</param>
    /// <param name="cancellationToken">Cancels the owned operation before and during asynchronous work.</param>
    /// <returns>The asynchronous fixture operation or observation.</returns>
    private static async Task<int> ScalarIntAsync(
        DbContext context,
        string sql,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();

        var connection = context.Database.GetDbConnection();
        if (connection.State != ConnectionState.Open)
        {
            await connection.OpenAsync(cancellationToken);
        }

        await using var command = connection.CreateCommand();
        command.CommandText = sql;

        return Convert.ToInt32(
            await command.ExecuteScalarAsync(cancellationToken),
            CultureInfo.InvariantCulture);
    }
}

/// <summary>
/// Retains the immutable evidence of one lifecycle of a scaffolded initial migration.
/// </summary>
/// <param name="Preflight">The initial analysis before schema application.</param>
/// <param name="Replay">The matching analysis after initial application.</param>
/// <param name="Postflight">The verification after an idempotent replay.</param>
/// <param name="SeedCount">The count of the expected source-controlled seed row.</param>
internal sealed record GeneratedInitialMigrationObservation(
    SafeMigrationRunReport Preflight,
    SafeMigrationRunReport Replay,
    SafeMigrationRunReport Postflight,
    int SeedCount
);
