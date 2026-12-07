namespace Doka.EntityFrameworkCore.SafeMigrations.PackageConsumer.Tests;

/// <summary>Describes the isolated directory in which consumers restore and build against the packed packages.</summary>
/// <param name="Root">The directory that holds the staged configuration and the consumers.</param>
/// <param name="Feed">The directory that holds the packed packages.</param>
/// <param name="Packages">The global packages folder of the consumers.</param>
/// <param name="Version">The version the packages were packed with.</param>
/// <param name="CoreNuspec">The manifest of the core package.</param>
/// <param name="EfCoreVersion">The lowest EF Core version the core package accepts.</param>
/// <param name="PinnedVersions">The centrally reviewed version of each pinned package.</param>
internal sealed record PackedPackagesStaging(
    string Root,
    string Feed,
    string Packages,
    string Version,
    string CoreNuspec,
    string EfCoreVersion,
    IReadOnlyDictionary<string, string> PinnedVersions
);
