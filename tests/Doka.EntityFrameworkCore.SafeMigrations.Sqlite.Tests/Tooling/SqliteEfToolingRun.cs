namespace Doka.EntityFrameworkCore.SafeMigrations.Sqlite.Tests;

/// <summary>Holds what one run of the EF Core tools against the SQLite tooling contexts produced.</summary>
internal sealed class SqliteEfToolingRun
{
    /// <summary>The two scaffolding modes of the tooling contexts.</summary>
    internal static readonly string[] Modes = ["Strict", "Legacy"];

    /// <summary>Gets the generated initial migration file of each mode.</summary>
    public Dictionary<string, string> InitialMigrations { get; } = new(StringComparer.Ordinal);

    /// <summary>Gets the generated column transition file of each mode.</summary>
    public Dictionary<string, string> TransitionMigrations { get; } = new(StringComparer.Ordinal);

    /// <summary>Gets the database file each mode's <c>database update</c> calls created.</summary>
    public Dictionary<string, string> CliDatabases { get; } = new(StringComparer.Ordinal);

    /// <summary>Gets the two <c>database update</c> results of each mode, the apply and its replay.</summary>
    public Dictionary<string, TestProcessResult[]> DatabaseUpdates { get; } = new(StringComparer.Ordinal);

    /// <summary>Gets the migration bundle file of each mode.</summary>
    public Dictionary<string, string> Bundles { get; } = new(StringComparer.Ordinal);

    /// <summary>Gets the result of building each mode's bundle.</summary>
    public Dictionary<string, TestProcessResult> BundleBuilds { get; } = new(StringComparer.Ordinal);

    /// <summary>Gets the database file each mode's bundle created.</summary>
    public Dictionary<string, string> BundleDatabases { get; } = new(StringComparer.Ordinal);

    /// <summary>Gets the two bundle run results of each mode, the apply and its replay.</summary>
    public Dictionary<string, TestProcessResult[]> BundleRuns { get; } = new(StringComparer.Ordinal);

    /// <summary>Gets how script generation ended, by mode and by whether an idempotent script was requested.</summary>
    public Dictionary<(string Mode, bool Idempotent), SqliteEfToolingScript> Scripts { get; } = [];

    /// <summary>Gets the root directory of the workspace the tools ran in.</summary>
    public string WorkspaceRoot { get; set; } = string.Empty;

    /// <summary>Gets the state of the checked-out tree before the first tools call.</summary>
    public string SourceTreeBefore { get; init; } = string.Empty;

    /// <summary>Gets the state of the checked-out tree after the last tools call.</summary>
    public string SourceTreeAfter { get; set; } = string.Empty;
}
