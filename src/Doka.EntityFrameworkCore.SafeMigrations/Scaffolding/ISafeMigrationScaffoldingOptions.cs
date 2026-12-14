namespace Doka.EntityFrameworkCore.SafeMigrations;

/// <summary>
/// Exposes the design-time scaffolding mode stored in a provider options extension.
/// </summary>
internal interface ISafeMigrationScaffoldingOptions
{
    /// <summary>Gets the exact EF provider name for guarded online commands.</summary>
    string ExtensionProviderName { get; }

    /// <summary>Gets the mode frozen into newly scaffolded migrations.</summary>
    SafeMigrationScaffoldingMode ScaffoldingMode { get; }

    /// <summary>Gets the policy frozen into legacy-convergence table operations.</summary>
    SafeMigrationPolicy LegacyConvergencePolicy { get; }

    /// <summary>Gets whether excluded tables also exclude model-managed-data differences.</summary>
    bool ExcludeModelManagedDataForExcludedTablesEnabled { get; }
}
