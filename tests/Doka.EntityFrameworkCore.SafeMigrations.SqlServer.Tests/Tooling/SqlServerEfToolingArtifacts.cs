namespace Doka.EntityFrameworkCore.SafeMigrations.SqlServer.Tests;

/// <summary>Runs the EF Core tools once against the SQL Server tooling contexts and keeps what they produced.</summary>
/// <remarks>
/// WHY: Scaffolding, two builds, four scripts and two bundles take minutes, and every check looks at their
/// products. None of these steps opens a connection, so the run needs no server and its products can be
/// checked on every host; only applying them needs SQL Server.
/// </remarks>
[UsedImplicitly]
public sealed class SqlServerEfToolingArtifacts : IAsyncDisposable
{
    // WHY: The design-time factories require a connection string, but scaffolding, script generation and
    // bundle building never open it. The port has no listener, so an unexpected connection fails at once.
    private const string UnopenedConnection =
        "Server=127.0.0.1,1;Database=safemigrations_tooling;User ID=sa;Password=unopened;TrustServerCertificate=True";

    private readonly SharedContainerStartup _startup;
    private SqlServerEfToolingRun? _run;
    private EfToolingWorkspace? _workspace;

    /// <summary>Creates the artifacts without starting the tools.</summary>
    public SqlServerEfToolingArtifacts()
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

    /// <summary>Runs the tools on the first call and returns their products to every caller.</summary>
    /// <param name="cancellationToken">Cancels the wait of this caller; the shared run keeps going.</param>
    /// <returns>The products of the run.</returns>
    internal async Task<SqlServerEfToolingRun> GetRunAsync(
        CancellationToken cancellationToken
    )
    {
        await _startup.EnsureStartedAsync(cancellationToken);

        return _run ?? throw new InvalidOperationException("The SQL Server tooling run did not produce its products.");
    }

    private async Task RunAsync(
        CancellationToken cancellationToken
    )
    {
        var sourceTreeBefore = await EfToolingWorkspace.ReadSourceTreeStateAsync(
            EfToolingCommand.FindRepositoryRoot(),
            cancellationToken);

        var workspace = await EfToolingWorkspace.CreateAsync(EfToolingCommand.FindRepositoryRoot(), cancellationToken);
        _workspace = workspace;
        var run = new SqlServerEfToolingRun(workspace)
        {
            SourceTreeBefore = sourceTreeBefore,
        };

        await workspace.PrepareAsync(SqlServerEfToolingRun.Project, cancellationToken);

        foreach (var mode in SqlServerEfToolingRun.Modes)
        {
            var generated = run.Generated[mode];
            EfToolingCommand.RequireSuccess(
                await run.RunEfAsync(
                    [
                        "migrations",
                        "add",
                        generated.MigrationName,
                        .. SqlServerEfToolingRun.ContextArguments(generated),
                        "--output-dir",
                        "ScaffoldingProbe/" + mode,
                    ],
                    UnopenedConnection,
                    cancellationToken),
                $"dotnet ef migrations add {generated.MigrationName}");

            generated.Migration = workspace.FindGenerated(
                $"tests/{SqlServerEfToolingRun.ProjectName}/ScaffoldingProbe/{mode}",
                $"_{generated.MigrationName}.cs");

            generated.MigrationId = EfToolingWorkspace.MigrationId(generated.Migration);
        }

        // WHY: The repository builds with warnings as errors and the recommended analyzers, so this build is
        // the check that every scaffolded source compiles under the rules of the repository.
        await workspace.BuildAsync(SqlServerEfToolingRun.Project, cancellationToken);

        foreach (var mode in SqlServerEfToolingRun.Modes)
        {
            var generated = run.Generated[mode];

            foreach (var variant in SqlServerEfToolingRun.ScriptVariants)
            {
                var file = Path.Combine(workspace.Root, $"{mode}-migration-{variant}.sql");
                List<string> arguments =
                [
                    "migrations",
                    "script",
                    .. SqlServerEfToolingRun.ContextArguments(generated),
                    "--output",
                    file,
                ];

                if (variant == "idempotent")
                {
                    arguments.Add("--idempotent");
                }

                generated.Scripts[variant] = new EfToolingScript(
                    await run.RunEfAsync(arguments, UnopenedConnection, cancellationToken),
                    file);
            }
        }

        // WHY: The bundles come last. Publishing a bundle for a runtime identifier changes the lock files of
        // the copy, and a build after that would fail the locked restore; every later call uses --no-build.
        foreach (var mode in SqlServerEfToolingRun.Modes)
        {
            var generated = run.Generated[mode];
            generated.Bundle = Path.Combine(workspace.Root, $"sqlserver-{mode}-migration-bundle");
            generated.BundleBuild = await run.RunEfAsync(
                [
                    "migrations",
                    "bundle",
                    .. SqlServerEfToolingRun.ContextArguments(generated),
                    "--output",
                    generated.Bundle,
                ],
                UnopenedConnection,
                cancellationToken);
        }

        _run = run;
    }
}
