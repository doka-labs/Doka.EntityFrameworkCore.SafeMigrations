namespace Doka.EntityFrameworkCore.SafeMigrations.PackageConsumer.Tests;

/// <summary>Packs the five packages once and builds isolated consumers against them.</summary>
/// <remarks>
/// WHY: Only a consumer that sees nothing but the packages shows what a package really delivers: its
/// dependencies, its build assets and its public API. The consumers get their own directory with a handful of
/// configuration files, their own package feed and their own global packages folder, so neither the sources
/// nor a package cache of the machine can stand in for a package.
/// </remarks>
[UsedImplicitly]
public sealed class PackedPackages : IAsyncDisposable
{
    private const string NuGetOrg = "https://api.nuget.org/v3/index.json";
    private const string AttributeName = "Microsoft.EntityFrameworkCore.Design.DesignTimeServicesReferenceAttribute";
    private const string ConsumerRoot = "eng/package-consumer";

    private static readonly string[] s_packages =
    [
        "Doka.EntityFrameworkCore.SafeMigrations",
        "Doka.EntityFrameworkCore.SafeMigrations.MySql",
        "Doka.EntityFrameworkCore.SafeMigrations.PostgreSql",
        "Doka.EntityFrameworkCore.SafeMigrations.Sqlite",
        "Doka.EntityFrameworkCore.SafeMigrations.SqlServer",
    ];

    // WHY: These are all the files a consumer gets from the repository. Central package versions, the sources
    // and the tests stay out, so a consumer resolves every version from the packages alone.
    private static readonly string[] s_stagedFiles =
    [
        "dotnet-tools.json",
        ".editorconfig",
        "Directory.Build.props",
        "NuGet.config",
        "global.json",
        "eng/Directory.Build.props",
        ConsumerRoot + "/Directory.Build.props",
        ConsumerRoot + "/BuildOnlyAnnotationMetadata.cs",
        ConsumerRoot + "/GeneratedExpressionConsumerContract.cs",
    ];

    private readonly ConcurrentDictionary<(string Provider, string Profile), Lazy<Task<ConsumerCell>>> _cells = new();

    private readonly ConcurrentDictionary<(string Provider, string Profile), Lazy<Task<IncrementalConsumer>>>
        _incremental = new();

    private readonly string _repositoryRoot = EfToolingCommand.FindRepositoryRoot();
    private readonly Lazy<Task<SplitConsumer>> _split;
    private readonly Lazy<Task<PackedPackagesStaging>> _staging;

    /// <summary>Creates the fixture without packing anything.</summary>
    public PackedPackages()
    {
        // WHY: The shared work runs without the token of the test that happens to ask first; a canceled test
        // stops waiting, and the next test finds the work complete instead of half done.
        _staging = new Lazy<Task<PackedPackagesStaging>>(() => StageAsync(CancellationToken.None));
        _split = new Lazy<Task<SplitConsumer>>(() => BuildSplitAsync(CancellationToken.None));
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (!_staging.IsValueCreated)
        {
            return;
        }

        // WHY: The directory is removed after the shared work ended, whether it succeeded or not; a consumer
        // still restoring into it would otherwise recreate it.
        var pending = _cells
            .Values
            .Select(static cell => (Task)cell.Value)
            .Concat(_incremental.Values.Select(static cell => (Task)cell.Value))
            .Concat(
                _split.IsValueCreated
                    ? [_split.Value]
                    : [])
            .Append(_staging.Value);

        await Task.WhenAll(
            pending.Select(static task => task.ContinueWith(
                static _ => { },
                CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default)));

        if (_staging.Value.IsCompletedSuccessfully)
        {
            Directory.Delete((await _staging.Value).Root, recursive: true);
        }
    }

    /// <summary>Packs the packages and stages the configuration on the first call.</summary>
    /// <param name="cancellationToken">Cancels the wait of this caller; the shared work keeps going.</param>
    /// <returns>The staging directory and what was read from the packages.</returns>
    internal Task<PackedPackagesStaging> GetStagingAsync(
        CancellationToken cancellationToken
    ) => _staging.Value.WaitAsync(cancellationToken);

    /// <summary>Restores, builds, runs and scaffolds one consumer on the first call for its cell.</summary>
    /// <param name="provider">The database adapter of the consumer.</param>
    /// <param name="profile">The design-time profile of the consumer.</param>
    /// <param name="cancellationToken">Cancels the wait of this caller; the shared work keeps going.</param>
    /// <returns>What happened in each step.</returns>
    internal Task<ConsumerCell> GetCellAsync(
        string provider,
        string profile,
        CancellationToken cancellationToken
    ) => _cells
        .GetOrAdd(
            (provider, profile),
            key => new Lazy<Task<ConsumerCell>>(() => BuildCellAsync(
                key.Provider,
                key.Profile,
                CancellationToken.None)))
        .Value
        .WaitAsync(cancellationToken);

    /// <summary>Builds one consumer three times in the same output paths on the first call for its cell.</summary>
    /// <param name="provider">The database adapter of the consumer.</param>
    /// <param name="profile">The design-time profile of the middle build.</param>
    /// <param name="cancellationToken">Cancels the wait of this caller; the shared work keeps going.</param>
    /// <returns>What happened in each build.</returns>
    internal Task<IncrementalConsumer> GetIncrementalAsync(
        string provider,
        string profile,
        CancellationToken cancellationToken
    ) => _incremental
        .GetOrAdd(
            (provider, profile),
            key => new Lazy<Task<IncrementalConsumer>>(() => BuildIncrementalAsync(
                key.Provider,
                key.Profile,
                CancellationToken.None)))
        .Value
        .WaitAsync(cancellationToken);

    /// <summary>Builds and scaffolds the consumer whose migrations live in a second project, on the first call.</summary>
    /// <param name="cancellationToken">Cancels the wait of this caller; the shared work keeps going.</param>
    /// <returns>What happened in each step.</returns>
    internal Task<SplitConsumer> GetSplitAsync(
        CancellationToken cancellationToken
    ) => _split.Value.WaitAsync(cancellationToken);

    private static string[] Properties(
        PackedPackagesStaging staging,
        string profile
    ) =>
    [
        "-p:SafeMigrationsPackageVersion=" + staging.Version,
        "-p:EfCorePackageVersion=" + staging.EfCoreVersion,
        "-p:SafeMigrationsPackageConsumerMode=Package",
        "-p:SafeMigrationsEfToolingReference=" + profile,
    ];

    private static string[] RestoreArguments(
        PackedPackagesStaging staging,
        string project,
        string[] properties
    ) =>
    [
        "restore",
        project,
        "--packages",
        staging.Packages,
        "--source",
        staging.Feed,
        "--source",
        NuGetOrg,
        "--use-lock-file",
        "--disable-parallel",
        .. properties,
    ];

    private static string[] BuildArguments(
        string project,
        string[] properties
    ) =>
    [
        "build",
        project,
        "--configuration",
        EfToolingCommand.Configuration,
        "--no-restore",
        "--disable-build-servers",
        .. properties,
    ];

    private static string[] RunArguments(
        string project,
        string[] properties,
        bool expectDesignReference
    ) =>
    [
        "run",
        "--project",
        project,
        "--configuration",
        EfToolingCommand.Configuration,
        "--no-build",
        "--no-restore",
        .. properties,
        .. expectDesignReference
            ? (string[])["--", "--expect-design-reference"]
            : [],
    ];

    private static Task<TestProcessResult> RunDotNetAsync(
        PackedPackagesStaging staging,
        IReadOnlyList<string> arguments,
        IReadOnlyDictionary<string, string?>? environment,
        CancellationToken cancellationToken
    ) => RunDotNetAsync(staging.Root, arguments, environment, cancellationToken);

    private static Task<TestProcessResult> RunDotNetAsync(
        string workingDirectory,
        IReadOnlyList<string> arguments,
        IReadOnlyDictionary<string, string?>? environment,
        CancellationToken cancellationToken
    )
    {
        // WHY: The consumers build under the strict rules of a release build, including the audit of the
        // restored packages, also when the tests run on a developer machine.
        Dictionary<string, string?> childEnvironment = new(StringComparer.Ordinal)
        {
            ["ContinuousIntegrationBuild"] = "true",
        };

        foreach (var (name, value) in environment ?? new Dictionary<string, string?>())
        {
            childEnvironment[name] = value;
        }

        return TestProcess.RunAsync(
            Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet",
            arguments,
            workingDirectory,
            childEnvironment,
            standardInput: null,
            cancellationToken);
    }

    private static async Task<string> ReadPropertyAsync(
        PackedPackagesStaging staging,
        string project,
        string property,
        string[] properties,
        CancellationToken cancellationToken
    )
    {
        var result = EfToolingCommand.RequireSuccess(
            await RunDotNetAsync(
                staging,
                [
                    "msbuild",
                    project,
                    "-p:Configuration=" + EfToolingCommand.Configuration,
                    "-getProperty:" + property,
                    .. properties,
                ],
                environment: null,
                cancellationToken),
            "dotnet msbuild -getProperty:" + property);

        return result
            .Output
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Last();
    }

    private static async Task<int> CountDesignReferencesAsync(
        PackedPackagesStaging staging,
        string project,
        string[] properties,
        CancellationToken cancellationToken
    )
    {
        var file = await ReadPropertyAsync(
            staging,
            project,
            "GeneratedAssemblyInfoFile",
            properties,
            cancellationToken);

        var lines = await File.ReadAllLinesAsync(file, cancellationToken);

        // WHY: MSBuild may split a long attribute argument over several string literals, so only the attribute
        // itself is counted here. The compiled consumer checks the exact arguments when it runs.
        return lines.Count(static line => line.Contains(AttributeName, StringComparison.Ordinal));
    }

    private static string[] SourcesIn(
        string directory
    ) => Directory.Exists(directory)
        ? Directory.GetFiles(directory, "*.cs", SearchOption.AllDirectories)
        : [];

    private static string? MigrationIn(
        string directory,
        string migrationName
    ) => SourcesIn(directory)
        .SingleOrDefault(file => file.EndsWith($"_{migrationName}.cs", StringComparison.Ordinal));

    private static void CopyDirectory(
        string source,
        string target
    )
    {
        Directory.CreateDirectory(target);

        foreach (var file in Directory.GetFiles(source))
        {
            File.Copy(file, Path.Combine(target, Path.GetFileName(file)));
        }

        foreach (var directory in Directory.GetDirectories(source))
        {
            CopyDirectory(directory, Path.Combine(target, Path.GetFileName(directory)));
        }
    }

    private async Task<PackedPackagesStaging> StageAsync(
        CancellationToken cancellationToken
    )
    {
        var root = Directory
            .CreateTempSubdirectory("safemigrations-consumer-")
            .FullName;

        try
        {
            var feed = Directory
                .CreateDirectory(Path.Combine(root, "feed"))
                .FullName;

            // WHY: A version no feed and no package cache can know makes sure the consumers get these files.
            var version = $"0.0.0-test-{Guid.NewGuid():N}";

            foreach (var package in s_packages)
            {
                EfToolingCommand.RequireSuccess(
                    await RunDotNetAsync(
                        _repositoryRoot,
                        [
                            "pack",
                            $"src/{package}/{package}.csproj",
                            "--configuration",
                            EfToolingCommand.Configuration,
                            "--no-build",
                            "--no-restore",
                            "--output",
                            feed,
                            "-p:PackageVersion=" + version,
                        ],
                        environment: null,
                        cancellationToken),
                    "dotnet pack " + package);
            }

            var coreNuspec = await ReadCoreNuspecAsync(feed, version, cancellationToken);

            if (!EfCoreDependencyRange.TryReadLowerBound(coreNuspec, out var efCoreVersion))
            {
                throw new InvalidOperationException(
                    "The core package does not declare a bounded EF Core dependency range.");
            }

            foreach (var file in s_stagedFiles)
            {
                var target = Path.Combine(root, file);
                Directory.CreateDirectory(Path.GetDirectoryName(target) ?? root);
                File.Copy(Path.Combine(_repositoryRoot, file), target);
            }

            EfToolingCommand.RequireSuccess(
                await RunDotNetAsync(
                    root,
                    [
                        "tool", "restore", "--tool-manifest", Path.Combine(root, "dotnet-tools.json"),
                        "--disable-parallel",
                    ],
                    environment: null,
                    cancellationToken),
                "dotnet tool restore");

            return new PackedPackagesStaging(
                root,
                feed,
                Path.Combine(root, "packages"),
                version,
                coreNuspec,
                efCoreVersion,
                await ReadPinnedVersionsAsync(cancellationToken));
        }
        catch
        {
            Directory.Delete(root, recursive: true);

            throw;
        }
    }

    private static async Task<string> ReadCoreNuspecAsync(
        string feed,
        string version,
        CancellationToken cancellationToken
    )
    {
        await using var package = File.OpenRead(Path.Combine(feed, $"{s_packages[0]}.{version}.nupkg"));
        await using var archive = new ZipArchive(package, ZipArchiveMode.Read);
        var entry = archive.GetEntry(s_packages[0] + ".nuspec")
            ?? throw new InvalidOperationException("The core package contains no manifest.");

        await using var stream = await entry.OpenAsync(cancellationToken);
        using var reader = new StreamReader(stream, Encoding.UTF8);

        return await reader.ReadToEndAsync(cancellationToken);
    }

    private async Task<Dictionary<string, string>> ReadPinnedVersionsAsync(
        CancellationToken cancellationToken
    )
    {
        var central = XDocument.Parse(
            await File.ReadAllTextAsync(Path.Combine(_repositoryRoot, "Directory.Packages.props"), cancellationToken));

        return ConsumerAssetsContract
            .PinnedPackages
            .ToDictionary(
                static id => id,
                id => (string?)central
                        .Descendants("PackageVersion")
                        .Single(element => (string?)element.Attribute("Include") == id)
                        .Attribute("Version")
                    ?? throw new InvalidOperationException($"{id} has no central version."),
                StringComparer.Ordinal);
    }

    private string StageConsumer(
        PackedPackagesStaging staging,
        string provider,
        string directoryName
    )
    {
        var source = Path.Combine(_repositoryRoot, ConsumerRoot, provider);
        var target = Directory
            .CreateDirectory(Path.Combine(staging.Root, ConsumerRoot, directoryName))
            .FullName;

        // WHY: The consumer gets its project file and all of its sources, not only the entry point; a lock
        // file of the source build stays behind because the package graph is another one.
        foreach (var file in Directory
            .GetFiles(source, "*.cs")
            .Append(Path.Combine(source, PackageConsumerProfile.ProjectFile(provider))))
        {
            File.Copy(file, Path.Combine(target, Path.GetFileName(file)));
        }

        return Path.Combine(target, PackageConsumerProfile.ProjectFile(provider));
    }

    private async Task<ConsumerCell> BuildCellAsync(
        string provider,
        string profile,
        CancellationToken cancellationToken
    )
    {
        var staging = await _staging.Value;
        var project = StageConsumer(staging, provider, $"{provider}-{profile}");
        var properties = Properties(staging, profile);
        var restore = RestoreArguments(staging, project, properties);
        var designTime = PackageConsumerProfile.RegistersDesignTimeServices(profile);
        var cell = new ConsumerCell
        {
            Restore = await RunDotNetAsync(staging, restore, environment: null, cancellationToken),
        };

        if (cell.Restore.ExitCode != 0)
        {
            return cell;
        }

        cell.AssetsFile = await ReadPropertyAsync(staging, project, "ProjectAssetsFile", properties, cancellationToken);
        cell.Build = await RunDotNetAsync(
            staging,
            BuildArguments(project, properties),
            environment: null,
            cancellationToken);

        if (cell.Build.ExitCode != 0)
        {
            return cell;
        }

        cell.Run = await RunDotNetAsync(
            staging,
            RunArguments(project, properties, designTime),
            environment: null,
            cancellationToken);

        var migrationName = $"Package{profile}ScaffoldingProbe";
        var scaffoldingDirectory = Path.Combine(Path.GetDirectoryName(project) ?? staging.Root, "ScaffoldingProbe");

        // WHY: The EF Core tools evaluate the project themselves and take no MSBuild properties. MSBuild reads
        // environment variables as properties, so the profile reaches the tools this way.
        cell.Scaffold = await RunDotNetAsync(
            staging,
            EfToolingCommand.EfArguments(
            [
                "migrations",
                "add",
                migrationName,
                "--project",
                project,
                "--context",
                "PackageScaffoldingDbContext",
                "--output-dir",
                "ScaffoldingProbe",
            ]),
            new Dictionary<string, string?>(StringComparer.Ordinal)
            {
                ["SafeMigrationsPackageConsumerMode"] = "Package",
                ["SafeMigrationsEfToolingReference"] = profile,
            },
            cancellationToken);

        cell.ScaffoldedSources = SourcesIn(scaffoldingDirectory);
        cell.Migration = MigrationIn(scaffoldingDirectory, migrationName);

        if (cell.Migration is not null)
        {
            cell.BuildAfterScaffold = await RunDotNetAsync(
                staging,
                BuildArguments(project, properties),
                environment: null,
                cancellationToken);
        }

        return cell;
    }

    private async Task<IncrementalConsumer> BuildIncrementalAsync(
        string provider,
        string profile,
        CancellationToken cancellationToken
    )
    {
        var staging = await _staging.Value;
        var project = StageConsumer(staging, provider, $"{provider}-Incremental-{profile}");

        // WHY: One fixed name keeps all three builds in the same output and intermediate paths. Clean builds
        // would not show a registration that an earlier build left behind.
        var artifactsName = $"{provider}.Incremental.{profile}";
        var consumer = new IncrementalConsumer();

        foreach (var reference in (string[])[PackageConsumerProfile.None, profile, PackageConsumerProfile.None])
        {
            string[] properties = [.. Properties(staging, reference), "-p:ArtifactsProjectName=" + artifactsName];
            var restore = await RunDotNetAsync(
                staging,
                [.. RestoreArguments(staging, project, properties), "--force-evaluate"],
                environment: null,
                cancellationToken);

            if (restore.ExitCode != 0)
            {
                consumer.Steps.Add(
                    new IncrementalStep(reference, restore, Build: null, DesignReferenceCount: null, Run: null));

                break;
            }

            var build = await RunDotNetAsync(
                staging,
                BuildArguments(project, properties),
                environment: null,
                cancellationToken);

            if (build.ExitCode != 0)
            {
                consumer.Steps.Add(
                    new IncrementalStep(reference, restore, build, DesignReferenceCount: null, Run: null));

                break;
            }

            var designTime = PackageConsumerProfile.RegistersDesignTimeServices(reference);
            consumer.Steps.Add(
                new IncrementalStep(
                    reference,
                    restore,
                    build,
                    await CountDesignReferencesAsync(staging, project, properties, cancellationToken),
                    await RunDotNetAsync(
                        staging,
                        RunArguments(project, properties, designTime),
                        environment: null,
                        cancellationToken)));

            if (!designTime)
            {
                continue;
            }

            var migrationName = $"Incremental{profile}ScaffoldingProbe";
            consumer.Scaffold = await RunDotNetAsync(
                staging,
                EfToolingCommand.EfArguments(
                [
                    "migrations",
                    "add",
                    migrationName,
                    "--project",
                    project,
                    "--context",
                    "PackageScaffoldingDbContext",
                    "--output-dir",
                    "IncrementalScaffoldingProbe",
                ]),
                new Dictionary<string, string?>(StringComparer.Ordinal)
                {
                    ["ArtifactsProjectName"] = artifactsName,
                    ["SafeMigrationsPackageConsumerMode"] = "Package",
                    ["SafeMigrationsEfToolingReference"] = reference,
                    ["SafeMigrationsPackageVersion"] = staging.Version,
                    ["EfCorePackageVersion"] = staging.EfCoreVersion,
                },
                cancellationToken);

            consumer.Migration = MigrationIn(
                Path.Combine(Path.GetDirectoryName(project) ?? staging.Root, "IncrementalScaffoldingProbe"),
                migrationName);
        }

        return consumer;
    }

    private async Task<SplitConsumer> BuildSplitAsync(
        CancellationToken cancellationToken
    )
    {
        var staging = await _staging.Value;
        var root = Path.Combine(staging.Root, ConsumerRoot, "MySqlSplit");
        CopyDirectory(Path.Combine(_repositoryRoot, ConsumerRoot, "MySqlSplit"), root);
        var target = Path.Combine(
            root,
            "MigrationsTarget",
            "Doka.EntityFrameworkCore.SafeMigrations.MySql.SplitTarget.csproj");

        var startup = Path.Combine(
            root,
            "Generator",
            "Doka.EntityFrameworkCore.SafeMigrations.MySql.SplitGenerator.csproj");

        string[] properties =
        [
            "-p:SafeMigrationsPackageVersion=" + staging.Version,
            "-p:EfCorePackageVersion=" + staging.EfCoreVersion,
            "-p:SafeMigrationsPackageConsumerMode=Package",
            "-p:SafeMigrationsSplitBuildAssets=Enabled",
        ];

        var restore = RestoreArguments(staging, startup, properties);
        var consumer = new SplitConsumer
        {
            Restore = await RunDotNetAsync(staging, restore, environment: null, cancellationToken),
        };

        if (consumer.Restore.ExitCode != 0)
        {
            return consumer;
        }

        consumer.Build = await RunDotNetAsync(
            staging,
            BuildArguments(startup, properties),
            environment: null,
            cancellationToken);

        if (consumer.Build.ExitCode != 0)
        {
            return consumer;
        }

        const string migrationName = "SplitPackageScaffoldingProbe";
        consumer.Scaffold = await RunDotNetAsync(
            staging,
            EfToolingCommand.EfArguments(
            [
                "migrations",
                "add",
                migrationName,
                "--project",
                target,
                "--startup-project",
                startup,
                "--context",
                "SplitPackageDbContext",
                "--output-dir",
                "ScaffoldingProbe",
            ]),
            new Dictionary<string, string?>(StringComparer.Ordinal)
            {
                ["SafeMigrationsPackageConsumerMode"] = "Package",
                ["SafeMigrationsSplitBuildAssets"] = "Enabled",
                ["SafeMigrationsPackageVersion"] = staging.Version,
                ["EfCorePackageVersion"] = staging.EfCoreVersion,
            },
            cancellationToken);

        consumer.Migration = MigrationIn(Path.Combine(root, "MigrationsTarget", "ScaffoldingProbe"), migrationName);

        if (consumer.Migration is not null)
        {
            consumer.BuildAfterScaffold = await RunDotNetAsync(
                staging,
                BuildArguments(startup, properties),
                environment: null,
                cancellationToken);
        }

        return consumer;
    }
}
