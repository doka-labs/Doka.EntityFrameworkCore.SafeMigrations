namespace Doka.EntityFrameworkCore.SafeMigrations.Testing;

/// <summary>Runs the EF Core tools once against the tooling contexts of a database adapter.</summary>
/// <remarks>
/// WHY: Ten scaffolded migrations, three builds, ten scripts and three bundles take minutes, and every check
/// looks at their products. One run serves all tests of a group; no test depends on another test, only on
/// these products.
/// </remarks>
internal sealed class EfToolingSession : IAsyncDisposable
{
    private readonly SharedContainerStartup _startup;
    private EfToolingInputs? _inputs;
    private EfToolingRun? _run;
    private EfToolingWorkspace? _workspace;

    /// <summary>Creates the session without starting the tools.</summary>
    public EfToolingSession()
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
    /// <param name="inputs">The project and the server of the run; the first caller decides.</param>
    /// <param name="cancellationToken">Cancels the wait of this caller; the shared run keeps going.</param>
    /// <returns>The products of the run.</returns>
    internal async Task<EfToolingRun> GetRunAsync(
        EfToolingInputs inputs,
        CancellationToken cancellationToken
    )
    {
        _ = Interlocked.CompareExchange(ref _inputs, inputs, null);
        await _startup.EnsureStartedAsync(cancellationToken);

        return _run ?? throw new InvalidOperationException("The tooling run did not produce its products.");
    }

    private async Task RunAsync(
        CancellationToken cancellationToken
    )
    {
        var inputs = _inputs ?? throw new InvalidOperationException("The tooling run has no inputs.");
        var sourceTreeBefore = await EfToolingWorkspace.ReadSourceTreeStateAsync(
            EfToolingCommand.FindRepositoryRoot(),
            cancellationToken);

        var workspace = await EfToolingWorkspace.CreateAsync(EfToolingCommand.FindRepositoryRoot(), cancellationToken);
        _workspace = workspace;
        var run = new EfToolingRun(workspace, inputs)
        {
            SourceTreeBefore = sourceTreeBefore,
        };

        await workspace.PrepareAsync(run.Project, cancellationToken);
        var toolingDatabase = await inputs.CreateDatabaseAsync(cancellationToken);

        foreach (var mode in EfToolingRun.Modes)
        {
            run.Generated[mode].Database = await inputs.CreateDatabaseAsync(cancellationToken);
        }

        await ScaffoldAsync(workspace, run, toolingDatabase, cancellationToken);
        CollectScaffoldedFiles(workspace, run);
        await GenerateScriptsAsync(run, toolingDatabase, cancellationToken);

        // WHY: The bundles come last. Publishing a bundle for a runtime identifier changes the lock files of
        // the copy, and a build after that would fail the locked restore; every later call uses --no-build.
        await BuildBundlesAsync(run, toolingDatabase, cancellationToken);
        _run = run;
    }

    private static async Task ScaffoldAsync(
        EfToolingWorkspace workspace,
        EfToolingRun run,
        string toolingDatabase,
        CancellationToken cancellationToken
    )
    {
        foreach (var mode in EfToolingRun.Modes)
        {
            var generated = run.Generated[mode];
            await AddMigrationAsync(
                run,
                generated.InitialMigrationName,
                run.ContextArguments(generated.Context),
                $"ScaffoldingProbes/{run.Engine}/{mode}",
                generated.Database,
                dataState: null,
                ownershipState: null,
                cancellationToken);
        }

        foreach (var mode in EfToolingRun.Modes)
        {
            var generated = run.Generated[mode];
            await AddMigrationAsync(
                run,
                generated.TransitionBaselineName,
                run.ContextArguments(generated.TransitionContext),
                $"ScaffoldingProbes/{run.Engine}/{mode}DataTransition",
                toolingDatabase,
                "source",
                ownershipState: null,
                cancellationToken);
        }

        foreach (var lineage in (string[])["Core", "Custom"])
        {
            await AddMigrationAsync(
                run,
                lineage + "OwnershipBaseline",
                run.OwnershipArguments(lineage),
                "Migrations/" + run.Engine,
                toolingDatabase,
                dataState: null,
                "source",
                cancellationToken);
        }

        // WHY: A transition is a difference against the model snapshot of its baseline. The snapshot must be
        // compiled first; against an empty model the tools would not pair updated and deleted rows.
        await workspace.BuildAsync(run.Project, cancellationToken);

        foreach (var mode in EfToolingRun.Modes)
        {
            var generated = run.Generated[mode];
            await AddMigrationAsync(
                run,
                mode + "DataTransitionProbe",
                run.ContextArguments(generated.TransitionContext),
                $"ScaffoldingProbes/{run.Engine}/{mode}DataTransition",
                toolingDatabase,
                "target",
                ownershipState: null,
                cancellationToken);
        }

        foreach (var lineage in (string[])["Core", "Custom"])
        {
            await AddMigrationAsync(
                run,
                lineage + "OwnershipTransition",
                run.OwnershipArguments(lineage),
                "Migrations/" + run.Engine,
                toolingDatabase,
                dataState: null,
                "target",
                cancellationToken);
        }

        // WHY: The repository builds with warnings as errors and the recommended analyzers, so this build is
        // the check that every scaffolded source compiles under the rules of the repository.
        await workspace.BuildAsync(run.Project, cancellationToken);
    }

    private static void CollectScaffoldedFiles(
        EfToolingWorkspace workspace,
        EfToolingRun run
    )
    {
        var probes = $"tests/{run.ProjectName}/ScaffoldingProbes/{run.Engine}/";

        foreach (var mode in EfToolingRun.Modes)
        {
            var generated = run.Generated[mode];
            generated.InitialMigration = workspace.FindGenerated(
                probes + mode,
                $"_{generated.InitialMigrationName}.cs");

            generated.Snapshot = workspace.FindGenerated(probes + mode, "ModelSnapshot.cs");
            generated.TransitionBaseline = workspace.FindGenerated(
                probes + mode + "DataTransition",
                $"_{generated.TransitionBaselineName}.cs");

            generated.TransitionProbe = workspace.FindGenerated(
                probes + mode + "DataTransition",
                $"_{mode}DataTransitionProbe.cs");

            generated.MigrationId = EfToolingWorkspace.MigrationId(generated.InitialMigration);
            generated.IndexName = GeneratedIndexName.Read(File.ReadAllText(generated.InitialMigration));
        }

        foreach (var lineage in (string[])["Core", "Custom"])
        {
            var directory = EfToolingRun.OwnershipDirectory(lineage) + "Migrations/" + run.Engine;
            run.Ownership[(lineage, "Baseline")] =
                workspace.FindGenerated(directory, $"_{lineage}OwnershipBaseline.cs");

            run.Ownership[(lineage, "Transition")] = workspace.FindGenerated(
                directory,
                $"_{lineage}OwnershipTransition.cs");

            run.Ownership[(lineage, "Snapshot")] = workspace.FindGenerated(directory, "ModelSnapshot.cs");
        }
    }

    private static async Task GenerateScriptsAsync(
        EfToolingRun run,
        string toolingDatabase,
        CancellationToken cancellationToken
    )
    {
        foreach (var mode in EfToolingRun.Modes)
        {
            var generated = run.Generated[mode];

            foreach (var variant in EfToolingRun.ScriptVariants)
            {
                generated.Scripts[variant] = await GenerateScriptAsync(
                    run,
                    run.ContextArguments(generated.Context),
                    variant,
                    $"generated-{mode.ToLowerInvariant()}-{variant}.sql",
                    generated.Database,
                    ownershipState: null,
                    cancellationToken);
            }
        }

        foreach (var variant in EfToolingRun.ScriptVariants)
        {
            run.FixedScripts[variant] = await GenerateScriptAsync(
                run,
                run.ContextArguments(EfToolingRun.FixedContext),
                variant,
                $"migration-{variant}.sql",
                toolingDatabase,
                ownershipState: null,
                cancellationToken);
        }

        run.CustomOwnershipScript = await GenerateScriptAsync(
            run,
            run.OwnershipArguments("Custom"),
            "normal",
            "ownership-custom.sql",
            toolingDatabase,
            "target",
            cancellationToken);
    }

    private static async Task BuildBundlesAsync(
        EfToolingRun run,
        string toolingDatabase,
        CancellationToken cancellationToken
    )
    {
        foreach (var mode in EfToolingRun.Modes)
        {
            var generated = run.Generated[mode];
            generated.Bundle = Path.Combine(run.WorkspaceRoot, $"generated-{mode.ToLowerInvariant()}-efbundle");
            generated.BundleBuild = await run.RunEfAsync(
                [
                    "migrations",
                    "bundle",
                    .. run.ContextArguments(generated.Context),
                    "--output",
                    generated.Bundle,
                    "--force",
                    "--verbose",
                ],
                generated.Database,
                dataState: null,
                ownershipState: null,
                cancellationToken);
        }

        run.FixedBundle = Path.Combine(run.WorkspaceRoot, "efbundle");
        run.FixedBundleBuild = await run.RunEfAsync(
            [
                "migrations",
                "bundle",
                .. run.ContextArguments(EfToolingRun.FixedContext),
                "--output",
                run.FixedBundle,
                "--force",
                "--verbose",
            ],
            toolingDatabase,
            dataState: null,
            ownershipState: null,
            cancellationToken);
    }

    private static async Task AddMigrationAsync(
        EfToolingRun run,
        string name,
        string[] target,
        string outputDirectory,
        string connectionString,
        string? dataState,
        string? ownershipState,
        CancellationToken cancellationToken
    ) => EfToolingCommand.RequireSuccess(
        await run.RunEfAsync(
            ["migrations", "add", name, .. target, "--output-dir", outputDirectory],
            connectionString,
            dataState,
            ownershipState,
            cancellationToken),
        $"dotnet ef migrations add {name}");

    private static async Task<EfToolingScript> GenerateScriptAsync(
        EfToolingRun run,
        string[] target,
        string variant,
        string fileName,
        string connectionString,
        string? ownershipState,
        CancellationToken cancellationToken
    )
    {
        var file = Path.Combine(run.WorkspaceRoot, fileName);
        List<string> arguments = ["migrations", "script", .. target, "--output", file];

        if (variant != "normal")
        {
            arguments.Add("--idempotent");
        }

        if (variant == "no-transactions")
        {
            arguments.Add("--no-transactions");
        }

        var result = await run.RunEfAsync(
            arguments,
            connectionString,
            dataState: null,
            ownershipState,
            cancellationToken);

        return new EfToolingScript(result, file);
    }
}
