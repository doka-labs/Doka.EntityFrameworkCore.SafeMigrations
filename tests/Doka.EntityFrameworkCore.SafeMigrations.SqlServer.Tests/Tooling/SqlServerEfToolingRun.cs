namespace Doka.EntityFrameworkCore.SafeMigrations.SqlServer.Tests;

/// <summary>Holds what one run of the EF Core tools produced and runs further tools calls in its workspace.</summary>
internal sealed class SqlServerEfToolingRun
{
    /// <summary>The name of the test project the tools scaffold for.</summary>
    internal const string ProjectName = "Doka.EntityFrameworkCore.SafeMigrations.SqlServer.Tests";

    /// <summary>The test project file, relative to the workspace root.</summary>
    internal const string Project = $"tests/{ProjectName}/{ProjectName}.csproj";

    private const string ConnectionVariable = "SAFE_MIGRATIONS_CONNECTION_STRING";

    /// <summary>The two scaffolding modes of the tooling contexts.</summary>
    internal static readonly string[] Modes = ["strict", "legacy"];

    /// <summary>The two forms of a migration script.</summary>
    internal static readonly string[] ScriptVariants = ["normal", "idempotent"];

    private readonly EfToolingWorkspace _workspace;

    /// <summary>Creates the holder for a run in a workspace.</summary>
    /// <param name="workspace">The workspace the tools run in.</param>
    internal SqlServerEfToolingRun(
        EfToolingWorkspace workspace
    )
    {
        _workspace = workspace;
    }

    /// <summary>Gets the root directory of the workspace.</summary>
    public string WorkspaceRoot => _workspace.Root;

    /// <summary>Gets the products of each scaffolding mode.</summary>
    public Dictionary<string, SqlServerEfToolingMode> Generated { get; } = new(StringComparer.Ordinal)
    {
        ["strict"] = new SqlServerEfToolingMode(
            nameof(SqlServerSafeMigrationScaffoldingDbContext),
            "SqlServerStrictScaffoldingProbe",
            "__SqlServerSafeMigrationsHistory"),
        ["legacy"] = new SqlServerEfToolingMode(
            nameof(SqlServerLegacySafeMigrationScaffoldingDbContext),
            "SqlServerLegacyScaffoldingProbe",
            "__SqlServerLegacySafeMigrationsHistory"),
    };

    /// <summary>Gets the state of the checked-out tree before the first tools call.</summary>
    public string SourceTreeBefore { get; init; } = string.Empty;

    /// <summary>Returns a connection string with the limits the tools and a bundle need.</summary>
    /// <remarks>
    /// WHY: SqlClient uses the connect timeout for requests to the transaction manager, which includes the
    /// commits that create the history table; the command timeout alone does not cover them. The 120 seconds
    /// bound a hang, as for the live test commands; no check depends on how long a call takes.
    /// </remarks>
    /// <param name="connectionString">A connection string of the fixture.</param>
    /// <returns>The connection string with both limits set.</returns>
    internal static string ToolConnectionString(
        string connectionString
    ) => new SqlConnectionStringBuilder(connectionString)
    {
        ConnectTimeout = 120,
        CommandTimeout = 120,
    }.ConnectionString;

    /// <summary>Returns the arguments that select the context of a mode.</summary>
    /// <param name="mode">The products of the mode.</param>
    /// <returns>The arguments.</returns>
    internal static string[] ContextArguments(
        SqlServerEfToolingMode mode
    ) => ["--project", Project, "--context", mode.Context];

    /// <summary>Runs the EF Core tools in the workspace.</summary>
    /// <param name="arguments">The arguments after <c>dotnet ef</c>.</param>
    /// <param name="connectionString">The database the design-time factories connect to.</param>
    /// <param name="cancellationToken">The token to observe while the tools run.</param>
    /// <returns>The exit code and the output of the tools.</returns>
    internal Task<TestProcessResult> RunEfAsync(
        IReadOnlyList<string> arguments,
        string connectionString,
        CancellationToken cancellationToken
    ) => _workspace.RunEfAsync(arguments, ToolEnvironment(connectionString), cancellationToken);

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
        ToolEnvironment(connectionString),
        standardInput: null,
        cancellationToken);

    private static Dictionary<string, string?> ToolEnvironment(
        string connectionString
    ) => new(StringComparer.Ordinal)
    {
        [ConnectionVariable] = connectionString,
    };
}
