namespace Doka.EntityFrameworkCore.SafeMigrations.Testing;

/// <summary>Owns one temporary copy of the repository in which the EF Core tools scaffold, build and run.</summary>
/// <remarks>
/// WHY: <c>dotnet ef migrations add</c> writes source files into the project it scaffolds for, and the next
/// command needs them compiled. Working in a copy keeps the checked-out tree unchanged.
/// </remarks>
internal sealed class EfToolingWorkspace : IAsyncDisposable
{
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

        return EfToolingCommand.RequireSuccess(result, "git status")
            .Output;
    }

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
}
