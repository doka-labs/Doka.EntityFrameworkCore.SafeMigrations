namespace Doka.EntityFrameworkCore.SafeMigrations.Testing;

/// <summary>Holds what a tooling run produced for one scaffolding mode.</summary>
/// <param name="mode">The mode, <c>Strict</c> or <c>Legacy</c>.</param>
internal sealed class EfToolingGeneratedMode(
    string mode
)
{
    /// <summary>Gets the context whose initial migration the tools scaffolded.</summary>
    public string Context { get; } = mode + "SafeMigrationScaffoldingDbContext";

    /// <summary>Gets the context whose data transition the tools scaffolded.</summary>
    public string TransitionContext { get; } = mode + "SafeMigrationDataTransitionScaffoldingDbContext";

    /// <summary>Gets the name of the migration the data transition starts from.</summary>
    public string TransitionBaselineName { get; } = mode + "DataTransitionBaseline";

    /// <summary>Gets the name of the scaffolded initial migration.</summary>
    public string InitialMigrationName { get; } = mode + "ScaffoldingProbe";

    /// <summary>Gets the database the initial migration was scaffolded against.</summary>
    /// <remarks>
    /// WHY: The MySQL context uses the database of its connection as the default schema, so the scaffolded
    /// migration carries this name and applies only to this database.
    /// </remarks>
    public string Database { get; set; } = string.Empty;

    /// <summary>Gets the scaffolded initial migration file.</summary>
    public string InitialMigration { get; set; } = string.Empty;

    /// <summary>Gets the model snapshot file of the initial migration.</summary>
    public string Snapshot { get; set; } = string.Empty;

    /// <summary>Gets the scaffolded baseline migration file of the data transition.</summary>
    public string TransitionBaseline { get; set; } = string.Empty;

    /// <summary>Gets the scaffolded data transition migration file.</summary>
    public string TransitionProbe { get; set; } = string.Empty;

    /// <summary>Gets the identifier of the initial migration.</summary>
    public string MigrationId { get; set; } = string.Empty;

    /// <summary>Gets the name the initial migration gives the composite index of the generated-nodes table.</summary>
    public string IndexName { get; set; } = string.Empty;

    /// <summary>Gets the migration scripts of the initial migration by variant.</summary>
    public Dictionary<string, EfToolingScript> Scripts { get; } = new(StringComparer.Ordinal);

    /// <summary>Gets the result of building the migration bundle.</summary>
    public TestProcessResult? BundleBuild { get; set; }

    /// <summary>Gets the migration bundle file.</summary>
    public string Bundle { get; set; } = string.Empty;
}
