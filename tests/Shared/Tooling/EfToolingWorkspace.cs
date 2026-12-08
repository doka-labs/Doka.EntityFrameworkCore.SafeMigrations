namespace Doka.EntityFrameworkCore.SafeMigrations.Testing;

/// <summary>Owns one temporary copy of the repository in which the EF Core tools scaffold, build and run.</summary>
/// <remarks>
/// WHY: <c>dotnet ef migrations add</c> writes source files into the project it scaffolds for, and the next
/// command needs them compiled. Working in a copy keeps the checked-out tree unchanged.
/// </remarks>
internal sealed class EfToolingWorkspace : IAsyncDisposable
{
    /// <summary>The build configuration of the running test assembly, used for every command in the copy.</summary>
#if DEBUG
    internal const string Configuration = "Debug";
#else
    internal const string Configuration = "Release";
#endif

    private const string SolutionFile = "Doka.EntityFrameworkCore.SafeMigrations.slnx";

    private static readonly HashSet<string> s_excludedDirectories =
    [
        with(StringComparer.Ordinal),
        ".git",
        "artifacts",
        "bin",
        "obj",
        "TestResults",
        "BenchmarkDotNet.Artifacts",
        ".fastembed_cache",
        ".idea",
        ".vs",
    ];

    private EfToolingWorkspace(
        string root
    )
    {
        Root = root;
    }

    /// <summary>Gets the root directory of the copy.</summary>
    public string Root { get; }

    /// <summary>Copies the repository that contains the running test assembly.</summary>
    /// <param name="cancellationToken">The token to observe while the tree is copied.</param>
    /// <returns>The workspace that owns the copy.</returns>
    public static Task<EfToolingWorkspace> CreateAsync(
        CancellationToken cancellationToken
    ) => CreateAsync(FindRepositoryRoot(), cancellationToken);

    /// <summary>Copies a source tree without version control data, build output and editor state.</summary>
    /// <param name="sourceRoot">The root directory of the tree to copy.</param>
    /// <param name="cancellationToken">The token to observe while the tree is copied.</param>
    /// <returns>The workspace that owns the copy.</returns>
    internal static async Task<EfToolingWorkspace> CreateAsync(
        string sourceRoot,
        CancellationToken cancellationToken
    )
    {
        var root = Directory.CreateTempSubdirectory("safemigrations-tooling-");
        var workspace = new EfToolingWorkspace(root.FullName);

        try
        {
            await CopyAsync(new DirectoryInfo(sourceRoot), root, cancellationToken);
        }
        catch
        {
            await workspace.DisposeAsync();

            throw;
        }

        return workspace;
    }

    /// <summary>Finds the repository that contains the running test assembly.</summary>
    /// <returns>The directory that holds the solution file.</returns>
    /// <exception cref="DirectoryNotFoundException">No parent directory holds the solution file.</exception>
    internal static string FindRepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory);
            directory is not null;
            directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, SolutionFile)))
            {
                return directory.FullName;
            }
        }

        throw new DirectoryNotFoundException("Unable to locate the repository root of the running test assembly.");
    }

    /// <summary>Returns the arguments of one EF Core tools call in the copy.</summary>
    /// <param name="arguments">The arguments after <c>dotnet ef</c>.</param>
    /// <returns>The arguments for the <c>dotnet</c> host.</returns>
    internal static IReadOnlyList<string> EfArguments(
        IReadOnlyList<string> arguments
    ) =>
    [
        "tool",
        "run",
        "dotnet-ef",
        "--",
        .. arguments,

        // WHY: Every call uses what the workspace built. A call that built on its own would hide a missing
        // rebuild after a scaffolded migration, and another configuration would test other assemblies.
        "--configuration",
        Configuration,
        "--no-build",
    ];

    /// <summary>Reads which files of a checked-out tree differ from its last commit.</summary>
    /// <param name="repositoryRoot">The root of the checked-out repository.</param>
    /// <param name="cancellationToken">The token to observe while Git runs.</param>
    /// <returns>The porcelain status of the tree, including untracked files.</returns>
    internal static async Task<string> ReadSourceTreeStateAsync(
        string repositoryRoot,
        CancellationToken cancellationToken
    )
    {
        var result = await TestProcess.RunAsync(
            "git",
            ["status", "--porcelain", "--untracked-files=all"],
            repositoryRoot,
            environment: null,
            standardInput: null,
            cancellationToken);

        return RequireSuccess(result, "git status")
            .Output;
    }

    /// <summary>Restores and builds a project of the copy and restores the tools of its manifest.</summary>
    /// <param name="projectRelativePath">The project file, relative to the repository root.</param>
    /// <param name="cancellationToken">The token to observe while the commands run.</param>
    /// <returns>A task that completes when the project is built and the tools are restored.</returns>
    public async Task PrepareAsync(
        string projectRelativePath,
        CancellationToken cancellationToken
    )
    {
        RequireSuccess(
            await RunDotNetAsync(
                [
                    "restore",
                    projectRelativePath,
                    "--disable-parallel",
                    "--disable-build-servers",
                    "-m:1",
                    "/nodeReuse:false",
                ],
                environment: null,
                cancellationToken),
            "dotnet restore");

        await BuildAsync(projectRelativePath, cancellationToken);
        RequireSuccess(
            await RunDotNetAsync(
                ["tool", "restore", "--tool-manifest", Path.Combine(Root, "dotnet-tools.json"), "--disable-parallel"],
                environment: null,
                cancellationToken),
            "dotnet tool restore");
    }

    /// <summary>Builds a project of the copy, for example after a migration was scaffolded into it.</summary>
    /// <param name="projectRelativePath">The project file, relative to the repository root.</param>
    /// <param name="cancellationToken">The token to observe while the build runs.</param>
    /// <returns>A task that completes when the project is built.</returns>
    public async Task BuildAsync(
        string projectRelativePath,
        CancellationToken cancellationToken
    ) => RequireSuccess(
        await RunDotNetAsync(
            [
                "build",
                projectRelativePath,
                "--configuration",
                Configuration,
                "--no-restore",
                "--disable-build-servers",
                "-m:1",
                "/nodeReuse:false",
            ],
            environment: null,
            cancellationToken),
        "dotnet build");

    /// <summary>Runs the EF Core tools of the tool manifest in the copy.</summary>
    /// <param name="arguments">The arguments after <c>dotnet ef</c>.</param>
    /// <param name="environment">Environment variables for the tools; a null value removes a variable.</param>
    /// <param name="cancellationToken">The token to observe while the tools run.</param>
    /// <returns>The exit code and the output of the tools; the caller decides what a failure means.</returns>
    public Task<TestProcessResult> RunEfAsync(
        IReadOnlyList<string> arguments,
        IReadOnlyDictionary<string, string?>? environment,
        CancellationToken cancellationToken
    ) => RunDotNetAsync(EfArguments(arguments), environment, cancellationToken);

    /// <summary>Returns the one file a tool generated in a directory of the copy.</summary>
    /// <param name="directoryRelativePath">The directory, relative to the repository root.</param>
    /// <param name="fileNameSuffix">The end of the file name, for example <c>_Initial.cs</c>.</param>
    /// <returns>The full path of the file.</returns>
    /// <exception cref="InvalidOperationException">No file or more than one file matches.</exception>
    public string FindGenerated(
        string directoryRelativePath,
        string fileNameSuffix
    )
    {
        var directory = Path.Combine(Root, directoryRelativePath);
        var matches = Directory.Exists(directory)
            ? Directory.GetFiles(directory, "*" + fileNameSuffix, SearchOption.TopDirectoryOnly)
            : [];

        return matches is [var file]
            ? file
            : throw new InvalidOperationException(
                $"Expected exactly one generated file ending in {fileNameSuffix} in {directoryRelativePath}, "
                + $"found {matches.Length}.");
    }

    /// <summary>Returns the migration identifier a generated migration file carries in its name.</summary>
    /// <param name="file">The generated migration file.</param>
    /// <returns>The file name without its extension.</returns>
    public static string MigrationId(
        string file
    ) => Path.GetFileNameWithoutExtension(file);

    /// <inheritdoc />
    public ValueTask DisposeAsync()
    {
        // WHY: A copy that cannot be removed is reported; a silently kept copy would fill the runner's disk.
        if (Directory.Exists(Root))
        {
            Directory.Delete(Root, recursive: true);
        }

        return ValueTask.CompletedTask;
    }

    /// <summary>Returns a result whose program succeeded, or reports the program's output.</summary>
    /// <param name="result">The result of the program.</param>
    /// <param name="command">The command, for the failure message.</param>
    /// <returns>The same result.</returns>
    /// <exception cref="InvalidOperationException">The program did not exit with code 0.</exception>
    internal static TestProcessResult RequireSuccess(
        TestProcessResult result,
        string command
    ) => result.ExitCode == 0
        ? result
        : throw new InvalidOperationException(
            $"{command} exited with code {result.ExitCode}:{Environment.NewLine}{result.Output}");

    private static async Task CopyAsync(
        DirectoryInfo source,
        DirectoryInfo target,
        CancellationToken cancellationToken
    )
    {
        foreach (var file in source.EnumerateFiles())
        {
            cancellationToken.ThrowIfCancellationRequested();
            await using var input = file.OpenRead();
            await using var output = File.Create(Path.Combine(target.FullName, file.Name));
            await input.CopyToAsync(output, cancellationToken);
        }

        foreach (var directory in source.EnumerateDirectories())
        {
            // WHY: A linked directory can point outside the tree; the tools need only the files of the tree.
            if (s_excludedDirectories.Contains(directory.Name)
                || directory.LinkTarget is not null)
            {
                continue;
            }

            await CopyAsync(directory, target.CreateSubdirectory(directory.Name), cancellationToken);
        }
    }

    private Task<TestProcessResult> RunDotNetAsync(
        IReadOnlyList<string> arguments,
        IReadOnlyDictionary<string, string?>? environment,
        CancellationToken cancellationToken
    ) => TestProcess.RunAsync(
        Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet",
        arguments,
        Root,
        environment,
        standardInput: null,
        cancellationToken);
}
