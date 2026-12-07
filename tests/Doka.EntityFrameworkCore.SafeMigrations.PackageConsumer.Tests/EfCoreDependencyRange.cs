namespace Doka.EntityFrameworkCore.SafeMigrations.PackageConsumer.Tests;

/// <summary>Reads the EF Core version range the core package declares.</summary>
internal static partial class EfCoreDependencyRange
{
    private const string Dependency = "Microsoft.EntityFrameworkCore.Relational";

    /// <summary>Reads the lower bound of a range with an inclusive lower and an exclusive upper bound.</summary>
    /// <remarks>
    /// WHY: Without an upper bound a consumer could resolve the next EF Core minor version, whose internal
    /// services the package was never built against.
    /// </remarks>
    /// <param name="nuspec">The package manifest.</param>
    /// <param name="lowerBound">The lowest EF Core version the package accepts.</param>
    /// <returns>False when the manifest declares no such dependency or another form of range.</returns>
    internal static bool TryReadLowerBound(
        string nuspec,
        out string lowerBound
    )
    {
        var versions = XDocument
            .Parse(nuspec)
            .Descendants()
            .Where(static element => element.Name.LocalName == "dependency"
                && (string?)element.Attribute("id") == Dependency)
            .Select(static element => (string?)element.Attribute("version") ?? string.Empty)
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        var match = versions is [var version]
            ? BoundedRange()
                .Match(version)
            : Match.Empty;

        lowerBound = match.Groups["lower"].Value;

        return match.Success;
    }

    [GeneratedRegex(
        @"^\[(?<lower>[0-9]+\.[0-9]+\.[0-9]+),\s*[0-9]+\.[0-9]+\.[0-9]+\)$",
        RegexOptions.CultureInvariant)]
    private static partial Regex BoundedRange();
}
