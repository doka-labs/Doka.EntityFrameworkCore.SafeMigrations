namespace Doka.EntityFrameworkCore.SafeMigrations.Testing;

/// <summary>Builds a workspace copy and runs the EF Core tools in it.</summary>
/// <remarks>The core unit tests check the copy itself and do not compile these commands.</remarks>
internal static class EfToolingWorkspaceBuild
{
    /// <summary>Restores and builds a project of the copy and restores the tools of its manifest.</summary>
    /// <param name="workspace">The workspace whose copy is used.</param>
    /// <param name="projectRelativePath">The project file, relative to the repository root.</param>
    /// <param name="cancellationToken">The token to observe while the commands run.</param>
    /// <returns>A task that completes when the project is built and the tools are restored.</returns>
    public static async Task PrepareAsync(
        this EfToolingWorkspace workspace,
        string projectRelativePath,
        CancellationToken cancellationToken
    )
    {
        EfToolingCommand.RequireSuccess(
            await RunDotNetAsync(
                workspace,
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

        await workspace.BuildAsync(projectRelativePath, cancellationToken);
        EfToolingCommand.RequireSuccess(
            await RunDotNetAsync(
                workspace,
                [
                    "tool",
                    "restore",
                    "--tool-manifest",
                    Path.Combine(workspace.Root, "dotnet-tools.json"),
                    "--disable-parallel",
                ],
                environment: null,
                cancellationToken),
            "dotnet tool restore");
    }

    /// <summary>Builds a project of the copy, for example after a migration was scaffolded into it.</summary>
    /// <param name="workspace">The workspace whose copy is used.</param>
    /// <param name="projectRelativePath">The project file, relative to the repository root.</param>
    /// <param name="cancellationToken">The token to observe while the build runs.</param>
    /// <returns>A task that completes when the project is built.</returns>
    public static async Task BuildAsync(
        this EfToolingWorkspace workspace,
        string projectRelativePath,
        CancellationToken cancellationToken
    ) => EfToolingCommand.RequireSuccess(
        await RunDotNetAsync(
            workspace,
            [
                "build",
                projectRelativePath,
                "--configuration",
                EfToolingCommand.Configuration,
                "--no-restore",
                "--disable-build-servers",
                "-m:1",
                "/nodeReuse:false",
            ],
            environment: null,
            cancellationToken),
        "dotnet build");

    /// <summary>Runs the EF Core tools of the tool manifest in the copy.</summary>
    /// <param name="workspace">The workspace whose copy is used.</param>
    /// <param name="arguments">The arguments after <c>dotnet ef</c>.</param>
    /// <param name="environment">Environment variables for the tools; a null value removes a variable.</param>
    /// <param name="cancellationToken">The token to observe while the tools run.</param>
    /// <returns>The exit code and the output of the tools; the caller decides what a failure means.</returns>
    public static Task<TestProcessResult> RunEfAsync(
        this EfToolingWorkspace workspace,
        IReadOnlyList<string> arguments,
        IReadOnlyDictionary<string, string?>? environment,
        CancellationToken cancellationToken
    ) => RunDotNetAsync(workspace, EfToolingCommand.EfArguments(arguments), environment, cancellationToken);

    private static Task<TestProcessResult> RunDotNetAsync(
        EfToolingWorkspace workspace,
        IReadOnlyList<string> arguments,
        IReadOnlyDictionary<string, string?>? environment,
        CancellationToken cancellationToken
    ) => TestProcess.RunAsync(
        Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet",
        arguments,
        workspace.Root,
        environment,
        standardInput: null,
        cancellationToken);
}
