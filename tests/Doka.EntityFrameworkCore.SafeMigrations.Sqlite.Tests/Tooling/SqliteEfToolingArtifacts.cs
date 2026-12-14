namespace Doka.EntityFrameworkCore.SafeMigrations.Sqlite.Tests;

/// <summary>Runs the EF Core tools once against the SQLite tooling contexts and keeps what they produced.</summary>
/// <remarks>
/// WHY: Scaffolding, three builds and two bundles take minutes, and every check looks at their products. One
/// run serves all tests of the group; no test depends on another test, only on these products.
/// </remarks>
[UsedImplicitly]
public sealed class SqliteEfToolingArtifacts : IAsyncDisposable
{
    private const string Project =
        "tests/Doka.EntityFrameworkCore.SafeMigrations.Sqlite.Tests/"
        + "Doka.EntityFrameworkCore.SafeMigrations.Sqlite.Tests.csproj";

    private const string ConnectionVariable = "SAFE_MIGRATIONS_SQLITE_CONNECTION_STRING";
    private const string StateVariable = "SAFE_MIGRATIONS_SQLITE_TOOLING_STATE";
    private readonly SharedContainerStartup _startup;
    private SqliteEfToolingRun? _run;
    private EfToolingWorkspace? _workspace;

    /// <summary>Creates the artifacts without starting the tools.</summary>
    public SqliteEfToolingArtifacts()
    {
        _startup = new SharedContainerStartup(RunAsync);
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        var started = await _startup.SettleAsync(CancellationToken.None);
        _startup.Dispose();

        // WHY: Only a requested startup can have created the workspace copy.
        if (started && _workspace is { } workspace)
        {
            await workspace.DisposeAsync();
        }
    }

    /// <summary>Returns the context type of a scaffolding mode.</summary>
    /// <param name="mode">The mode, <c>Strict</c> or <c>Legacy</c>.</param>
    /// <returns>The name of the tooling context.</returns>
    private static string ContextOf(
        string mode
    ) => mode == "Strict"
        ? nameof(SqliteToolingDbContext)
        : nameof(SqliteLegacyToolingDbContext);

    /// <summary>Runs the tools on the first call and returns their products to every caller.</summary>
    /// <param name="cancellationToken">Cancels the wait of this caller; the shared run keeps going.</param>
    /// <returns>The products of the run.</returns>
    internal async Task<SqliteEfToolingRun> GetRunAsync(
        CancellationToken cancellationToken
    )
    {
        await _startup.EnsureStartedAsync(cancellationToken);

        return _run ?? throw new InvalidOperationException("The SQLite tooling run did not produce its products.");
    }

    private static string ConnectionString(
        string databaseFile
    ) => $"Data Source={databaseFile};Foreign Keys=True";

    private static Dictionary<string, string?> ToolEnvironment(
        string databaseFile,
        string? state
    ) => new(StringComparer.Ordinal)
    {
        [ConnectionVariable] = ConnectionString(databaseFile),

        // WHY: The model of the tooling contexts follows this variable. A value of the developer's shell must
        // not decide which model the tools see, so the source state removes it explicitly.
        [StateVariable] = state,
    };

    private async Task RunAsync(
        CancellationToken cancellationToken
    )
    {
        var run = new SqliteEfToolingRun
        {
            SourceTreeBefore = await EfToolingWorkspace.ReadSourceTreeStateAsync(
                EfToolingCommand.FindRepositoryRoot(),
                cancellationToken),
        };

        var workspace = await EfToolingWorkspace.CreateAsync(EfToolingCommand.FindRepositoryRoot(), cancellationToken);
        _workspace = workspace;
        run.WorkspaceRoot = workspace.Root;
        var databases = Directory
            .CreateDirectory(Path.Combine(workspace.Root, "databases"))
            .FullName;

        await workspace.PrepareAsync(Project, cancellationToken);

        foreach (var mode in SqliteEfToolingRun.Modes)
        {
            run.CliDatabases[mode] = Path.Combine(databases, mode.ToLowerInvariant() + "-cli.db");
            run.BundleDatabases[mode] = Path.Combine(databases, mode.ToLowerInvariant() + "-bundle.db");
            await AddMigrationAsync(workspace, mode, $"Sqlite{mode}ToolingProbe", state: null, cancellationToken);
            run.InitialMigrations[mode] = workspace.FindGenerated(
                OutputDirectory(mode),
                $"_Sqlite{mode}ToolingProbe.cs");
        }

        // WHY: The transition is a difference against the model snapshot of the initial migration, so that
        // snapshot must be compiled before the tools run again.
        await workspace.BuildAsync(Project, cancellationToken);

        foreach (var mode in SqliteEfToolingRun.Modes)
        {
            await AddMigrationAsync(workspace, mode, $"Sqlite{mode}ColumnTransition", "target", cancellationToken);
            run.TransitionMigrations[mode] = workspace.FindGenerated(
                OutputDirectory(mode),
                $"_Sqlite{mode}ColumnTransition.cs");
        }

        await workspace.BuildAsync(Project, cancellationToken);

        foreach (var mode in SqliteEfToolingRun.Modes)
        {
            string[] update = ["database", "update", "--project", Project, "--context", ContextOf(mode)];
            var environment = ToolEnvironment(run.CliDatabases[mode], "target");
            run.DatabaseUpdates[mode] =
            [
                await workspace.RunEfAsync(update, environment, cancellationToken),
                await workspace.RunEfAsync(update, environment, cancellationToken),
            ];
        }

        foreach (var mode in SqliteEfToolingRun.Modes)
        {
            var bundle = Path.Combine(workspace.Root, $"sqlite-{mode.ToLowerInvariant()}-migration-bundle");
            run.Bundles[mode] = bundle;
            run.BundleBuilds[mode] = await workspace.RunEfAsync(
                [
                    "migrations", "bundle", "--project", Project, "--context", ContextOf(mode), "--verbose", "--output",
                    bundle,
                ],
                ToolEnvironment(run.CliDatabases[mode], "target"),
                cancellationToken);

            run.BundleRuns[mode] =
            [
                await RunBundleAsync(workspace, bundle, run.BundleDatabases[mode], cancellationToken),
                await RunBundleAsync(workspace, bundle, run.BundleDatabases[mode], cancellationToken),
            ];
        }

        foreach (var mode in SqliteEfToolingRun.Modes)
        {
            foreach (var idempotent in (bool[])[false, true])
            {
                run.Scripts[(mode, idempotent)] = await GenerateScriptAsync(
                    workspace,
                    mode,
                    idempotent,
                    run.CliDatabases[mode],
                    cancellationToken);
            }
        }

        run.SourceTreeAfter = await EfToolingWorkspace.ReadSourceTreeStateAsync(
            EfToolingCommand.FindRepositoryRoot(),
            cancellationToken);

        _run = run;
    }

    private static string OutputDirectory(
        string mode
    ) => $"tests/Doka.EntityFrameworkCore.SafeMigrations.Sqlite.Tests/ScaffoldingProbes/Sqlite/{mode}";

    private static async Task AddMigrationAsync(
        EfToolingWorkspace workspace,
        string mode,
        string name,
        string? state,
        CancellationToken cancellationToken
    ) => EfToolingCommand.RequireSuccess(
        await workspace.RunEfAsync(
            [
                "migrations",
                "add",
                name,
                "--project",
                Project,
                "--context",
                ContextOf(mode),
                "--output-dir",
                $"ScaffoldingProbes/Sqlite/{mode}",
            ],
            ToolEnvironment(Path.Combine(workspace.Root, "databases", mode.ToLowerInvariant() + "-cli.db"), state),
            cancellationToken),
        $"dotnet ef migrations add {name}");

    private static Task<TestProcessResult> RunBundleAsync(
        EfToolingWorkspace workspace,
        string bundle,
        string databaseFile,
        CancellationToken cancellationToken
    ) => TestProcess.RunAsync(
        bundle,
        ["--connection", ConnectionString(databaseFile)],
        workspace.Root,
        ToolEnvironment(databaseFile, "target"),
        standardInput: null,
        cancellationToken);

    private static async Task<SqliteEfToolingScript> GenerateScriptAsync(
        EfToolingWorkspace workspace,
        string mode,
        bool idempotent,
        string databaseFile,
        CancellationToken cancellationToken
    )
    {
        var output = Path.Combine(
            workspace.Root,
            mode.ToLowerInvariant()
            + (idempotent
                ? "-idempotent"
                : string.Empty)
            + "-unsupported.sql");

        List<string> arguments = ["migrations", "script", "--project", Project, "--context", ContextOf(mode)];

        if (idempotent)
        {
            arguments.Add("--idempotent");
        }

        arguments.AddRange(["--output", output]);
        var result = await workspace.RunEfAsync(arguments, ToolEnvironment(databaseFile, "target"), cancellationToken);

        return new SqliteEfToolingScript(result, File.Exists(output) && new FileInfo(output).Length != 0);
    }
}
