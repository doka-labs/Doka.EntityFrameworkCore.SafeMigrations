namespace Doka.EntityFrameworkCore.SafeMigrations.PostgreSql.Tests;

/// <summary>Runs the EF Core tools once against the PostgreSQL tooling contexts and keeps what they produced.</summary>
[UsedImplicitly]
public sealed class PostgreSqlEfToolingArtifacts : IAsyncDisposable
{
    private const string ProjectName = "Doka.EntityFrameworkCore.SafeMigrations.PostgreSql.Tests";

    private static readonly IReadOnlyDictionary<string, string?> s_engineEnvironment =
        new Dictionary<string, string?>(StringComparer.Ordinal);

    private readonly GeneratedInitialMigrationFixture _generatedLifecycle;
    private readonly EfToolingSession _session = new();
    private PostgreSqlContainerFixture? _fixture;

    /// <summary>Creates the artifacts without starting the tools.</summary>
    public PostgreSqlEfToolingArtifacts()
    {
        _generatedLifecycle = new GeneratedInitialMigrationFixture(ObserveGeneratedLifecycleAsync);
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync() => _session.DisposeAsync();

    /// <summary>Runs the tools on the first call and returns their products to every caller.</summary>
    /// <param name="fixture">The started database server the tools work against.</param>
    /// <param name="cancellationToken">Cancels the wait of this caller; the shared run keeps going.</param>
    /// <returns>The products of the run.</returns>
    internal Task<EfToolingRun> GetRunAsync(
        PostgreSqlContainerFixture fixture,
        CancellationToken cancellationToken
    ) => _session.GetRunAsync(
        new EfToolingInputs(ProjectName, "postgres", s_engineEnvironment, fixture.CreateDatabaseAsync),
        cancellationToken);

    /// <summary>Returns the lifecycle a scaffolded initial migration went through on its empty database.</summary>
    /// <param name="fixture">The started database server.</param>
    /// <param name="legacy">Whether the legacy mode is meant instead of the strict mode.</param>
    /// <param name="cancellationToken">Cancels the wait of this caller; the shared lifecycle keeps going.</param>
    /// <returns>The reports of the first analysis, the replay and the verification.</returns>
    internal Task<GeneratedInitialMigrationObservation> GetGeneratedLifecycleAsync(
        PostgreSqlContainerFixture fixture,
        bool legacy,
        CancellationToken cancellationToken
    )
    {
        _ = Interlocked.CompareExchange(ref _fixture, fixture, null);

        return _generatedLifecycle.GetInitializedAsync(legacy, cancellationToken);
    }

    /// <summary>Empties the database of a mode, applies the scaffolded initial migration and opens a context.</summary>
    /// <param name="fixture">The started database server.</param>
    /// <param name="legacy">Whether the legacy mode is meant instead of the strict mode.</param>
    /// <param name="cancellationToken">Cancels the tools run, the reset or the application.</param>
    /// <returns>A context on the migrated database; the caller disposes it.</returns>
    internal async Task<DbContext> CreateAppliedGeneratedContextAsync(
        PostgreSqlContainerFixture fixture,
        bool legacy,
        CancellationToken cancellationToken
    )
    {
        var run = await GetRunAsync(fixture, cancellationToken);
        var generated = run.Generated[ModeOf(legacy)];
        await fixture.RecreateDatabaseAsync(generated.Database, cancellationToken);
        var context = CreateContext(legacy, generated.Database);

        try
        {
            await GeneratedInitialMigrationFixture.ExecuteOperationsAsync(
                context,
                ReadOperations(run, generated, context),
                cancellationToken);
        }
        catch
        {
            await context.DisposeAsync();

            throw;
        }

        return context;
    }

    private static string ModeOf(
        bool legacy
    ) => legacy
        ? "Legacy"
        : "Strict";

    private static DbContext CreateContext(
        bool legacy,
        string connectionString
    ) => legacy
        ? new LegacySafeMigrationScaffoldingDbContext(connectionString)
        : new StrictSafeMigrationScaffoldingDbContext(connectionString);

    private static IReadOnlyList<MigrationOperation> ReadOperations(
        EfToolingRun run,
        EfToolingGeneratedMode generated,
        DbContext context
    ) => ScaffoldedMigrationAssembly.ReadUpOperations(
        ScaffoldedMigrationAssembly.PathOf(run.WorkspaceRoot, ProjectName),
        generated.InitialMigrationName,
        context.Database.ProviderName
        ?? throw new InvalidOperationException("The scaffolding context has no database provider."));

    private async Task<GeneratedInitialMigrationObservation> ObserveGeneratedLifecycleAsync(
        bool legacy,
        CancellationToken cancellationToken
    )
    {
        var fixture = _fixture
            ?? throw new InvalidOperationException("The lifecycle was requested without a database server.");

        var run = await GetRunAsync(fixture, cancellationToken);
        var generated = run.Generated[ModeOf(legacy)];
        await fixture.RecreateDatabaseAsync(generated.Database, cancellationToken);
        IReadOnlyList<MigrationOperation> operations;

        await using (var context = CreateContext(legacy, generated.Database))
        {
            operations = ReadOperations(run, generated, context);
        }

        return await GeneratedInitialMigrationFixture.ObserveAsync(
            generated.Database,
            generated.InitialMigrationName,
            operations,
            connectionString => CreateContext(legacy, connectionString),
            cancellationToken);
    }
}
