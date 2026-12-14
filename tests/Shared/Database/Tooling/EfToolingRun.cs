namespace Doka.EntityFrameworkCore.SafeMigrations.Testing;

/// <summary>Holds what one run of the EF Core tools produced and runs further tools calls in its workspace.</summary>
internal sealed class EfToolingRun
{
    /// <summary>The context with the hand-written convergence migration.</summary>
    internal const string FixedContext = "SafeMigrationDbContext";

    private const string ConnectionVariable = "SAFE_MIGRATIONS_CONNECTION_STRING";
    private const string DataStateVariable = "SAFE_MIGRATIONS_MODEL_MANAGED_DATA_STATE";
    private const string OwnershipStateVariable = "SAFE_MIGRATIONS_OWNERSHIP_STATE";
    private const string OwnershipRoot = "eng/ef-ownership/";
    private const string OwnershipPrefix = "Doka.EntityFrameworkCore.SafeMigrations.EfOwnership.";

    /// <summary>The two scaffolding modes of the tooling contexts.</summary>
    internal static readonly string[] Modes = ["Strict", "Legacy"];

    /// <summary>The three forms of a migration script.</summary>
    internal static readonly string[] ScriptVariants = ["normal", "idempotent", "no-transactions"];

    private readonly EfToolingInputs _inputs;
    private readonly EfToolingWorkspace _workspace;

    /// <summary>Creates the holder for a run in a workspace.</summary>
    /// <param name="workspace">The workspace the tools run in.</param>
    /// <param name="inputs">The project and the server of the run.</param>
    internal EfToolingRun(
        EfToolingWorkspace workspace,
        EfToolingInputs inputs
    )
    {
        _workspace = workspace;
        _inputs = inputs;

        foreach (var mode in Modes)
        {
            Generated[mode] = new EfToolingGeneratedMode(mode);
        }
    }

    /// <summary>Gets the root directory of the workspace.</summary>
    public string WorkspaceRoot => _workspace.Root;

    /// <summary>Gets the server family of the run.</summary>
    public string Engine => _inputs.Engine;

    /// <summary>Gets the name of the test project the tools scaffold for.</summary>
    public string ProjectName => _inputs.ProjectName;

    /// <summary>Gets the test project file, relative to the workspace root.</summary>
    public string Project => $"tests/{ProjectName}/{ProjectName}.csproj";

    /// <summary>Gets the products of each scaffolding mode.</summary>
    public Dictionary<string, EfToolingGeneratedMode> Generated { get; } = new(StringComparer.Ordinal);

    /// <summary>Gets the scaffolded files of each ownership lineage by lineage and kind.</summary>
    /// <remarks>The lineage is <c>Core</c> or <c>Custom</c>; the kind is Baseline, Transition or Snapshot.</remarks>
    public Dictionary<(string Lineage, string Kind), string> Ownership { get; } = [];

    /// <summary>Gets the migration script of the custom ownership lineage.</summary>
    public EfToolingScript? CustomOwnershipScript { get; set; }

    /// <summary>Gets the scripts of the hand-written convergence migration by variant.</summary>
    public Dictionary<string, EfToolingScript> FixedScripts { get; } = new(StringComparer.Ordinal);

    /// <summary>Gets the result of building the bundle of the hand-written convergence migration.</summary>
    public TestProcessResult? FixedBundleBuild { get; set; }

    /// <summary>Gets the bundle file of the hand-written convergence migration.</summary>
    public string FixedBundle { get; set; } = string.Empty;

    /// <summary>Gets the state of the checked-out tree before the first tools call.</summary>
    public string SourceTreeBefore { get; init; } = string.Empty;

    /// <summary>Returns the directory of an ownership project, relative to the workspace root.</summary>
    /// <param name="lineage">The lineage, <c>Core</c> or <c>Custom</c>.</param>
    /// <returns>The directory with a trailing separator.</returns>
    internal static string OwnershipDirectory(
        string lineage
    ) => OwnershipRoot + lineage + "/";

    /// <summary>Returns the assembly name of an ownership project.</summary>
    /// <param name="lineage">The lineage, <c>Core</c> or <c>Custom</c>.</param>
    /// <returns>The assembly name.</returns>
    internal static string OwnershipProjectName(
        string lineage
    ) => OwnershipPrefix + lineage;

    /// <summary>Returns the arguments that select a context of the test project.</summary>
    /// <param name="context">The context type name.</param>
    /// <returns>The arguments.</returns>
    internal string[] ContextArguments(
        string context
    ) => ["--project", Project, "--context", context];

    /// <summary>Returns the arguments that select the context of an ownership lineage.</summary>
    /// <remarks>
    /// WHY: The migrations of a lineage live in its own project while the design-time factories live in the
    /// test project, so the lineage project is the target and the test project the startup project.
    /// </remarks>
    /// <param name="lineage">The lineage, <c>Core</c> or <c>Custom</c>.</param>
    /// <returns>The arguments.</returns>
    internal string[] OwnershipArguments(
        string lineage
    ) =>
    [
        "--project",
        OwnershipDirectory(lineage) + OwnershipProjectName(lineage) + ".csproj",
        "--startup-project",
        Project,
        "--context",
        lineage + "OwnershipDbContext",
    ];

    /// <summary>Runs the EF Core tools in the workspace.</summary>
    /// <param name="arguments">The arguments after <c>dotnet ef</c>.</param>
    /// <param name="connectionString">The database the design-time factories connect to.</param>
    /// <param name="dataState">The state of the data transition model, <c>source</c>, <c>target</c> or null.</param>
    /// <param name="ownershipState">The state of the ownership model, <c>source</c>, <c>target</c> or null.</param>
    /// <param name="cancellationToken">The token to observe while the tools run.</param>
    /// <returns>The exit code and the output of the tools.</returns>
    internal Task<TestProcessResult> RunEfAsync(
        IReadOnlyList<string> arguments,
        string connectionString,
        string? dataState,
        string? ownershipState,
        CancellationToken cancellationToken
    ) => _workspace.RunEfAsync(
        arguments,
        ToolEnvironment(connectionString, dataState, ownershipState),
        cancellationToken);

    /// <summary>Runs a migration bundle against a database.</summary>
    /// <param name="bundle">The bundle file.</param>
    /// <param name="connectionString">The database to migrate.</param>
    /// <param name="cancellationToken">The token to observe while the bundle runs.</param>
    /// <returns>The exit code and the output of the bundle.</returns>
    internal Task<TestProcessResult> RunBundleAsync(
        string bundle,
        string connectionString,
        CancellationToken cancellationToken
    ) => TestProcess.RunAsync(
        bundle,
        ["--connection", connectionString],
        WorkspaceRoot,
        ToolEnvironment(connectionString, dataState: null, ownershipState: null),
        standardInput: null,
        cancellationToken);

    private Dictionary<string, string?> ToolEnvironment(
        string connectionString,
        string? dataState,
        string? ownershipState
    )
    {
        // WHY: The models of the tooling contexts follow the two state variables. A value of the developer's
        // shell must not decide which model the tools see, so an unset state removes the variable.
        Dictionary<string, string?> environment = new(_inputs.EngineEnvironment, StringComparer.Ordinal)
        {
            [ConnectionVariable] = connectionString,
            [DataStateVariable] = dataState,
            [OwnershipStateVariable] = ownershipState,
        };

        return environment;
    }
}
