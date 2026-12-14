namespace Doka.EntityFrameworkCore.SafeMigrations.Testing;

/// <summary>Builds and checks the commands that run the EF Core tools against a copy of the repository.</summary>
/// <remarks>
/// The package consumer tests run the tools in their own staging directories and use only these commands; the
/// other test applications also use the copy that <c>EfToolingWorkspace</c> owns.
/// </remarks>
internal static class EfToolingCommand
{
    /// <summary>The build configuration of the running test assembly, used for every command in the copy.</summary>
#if DEBUG
    internal const string Configuration = "Debug";
#else
    internal const string Configuration = "Release";
#endif

    private const string SolutionFile = "Doka.EntityFrameworkCore.SafeMigrations.slnx";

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
}
