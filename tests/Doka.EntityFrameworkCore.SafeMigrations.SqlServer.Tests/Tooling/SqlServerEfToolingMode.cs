namespace Doka.EntityFrameworkCore.SafeMigrations.SqlServer.Tests;

/// <summary>Holds what a tooling run produced for one scaffolding mode.</summary>
/// <param name="context">The context whose migration the tools scaffolded.</param>
/// <param name="migrationName">The name of the scaffolded migration.</param>
/// <param name="historyTable">The migration history table of the context.</param>
internal sealed class SqlServerEfToolingMode(
    string context,
    string migrationName,
    string historyTable
)
{
    /// <summary>Gets the context whose migration the tools scaffolded.</summary>
    public string Context { get; } = context;

    /// <summary>Gets the name of the scaffolded migration.</summary>
    public string MigrationName { get; } = migrationName;

    /// <summary>Gets the migration history table of the context.</summary>
    public string HistoryTable { get; } = historyTable;

    /// <summary>Gets the scaffolded migration file.</summary>
    public string Migration { get; set; } = string.Empty;

    /// <summary>Gets the identifier of the scaffolded migration.</summary>
    public string MigrationId { get; set; } = string.Empty;

    /// <summary>Gets the migration scripts by variant, <c>normal</c> or <c>idempotent</c>.</summary>
    public Dictionary<string, EfToolingScript> Scripts { get; } = new(StringComparer.Ordinal);

    /// <summary>Gets the result of building the migration bundle.</summary>
    public TestProcessResult? BundleBuild { get; set; }

    /// <summary>Gets the migration bundle file.</summary>
    public string Bundle { get; set; } = string.Empty;
}
