namespace Doka.EntityFrameworkCore.SafeMigrations.PackageConsumer.Tests;

/// <summary>Compares the package graph a consumer resolved with what its adapter and profile allow.</summary>
internal static class ConsumerAssetsContract
{
    private const string Core = "Doka.EntityFrameworkCore.SafeMigrations";
    private const string DesignPackage = "Microsoft.EntityFrameworkCore.Design";
    private const string ToolsPackage = "Microsoft.EntityFrameworkCore.Tools";

    private static readonly Dictionary<string, string[]> s_providerPackages = new(StringComparer.Ordinal)
    {
        ["MySql"] = [Core + ".MySql", "Doka.EntityFrameworkCore.MySql", "MySqlConnector"],
        ["PostgreSql"] = [Core + ".PostgreSql", "Npgsql.EntityFrameworkCore.PostgreSQL"],
        ["Sqlite"] =
        [
            Core + ".Sqlite",
            "Microsoft.EntityFrameworkCore.Sqlite",
            "Microsoft.EntityFrameworkCore.Sqlite.Core",
        ],
        ["SqlServer"] = [Core + ".SqlServer", "Microsoft.EntityFrameworkCore.SqlServer", "Microsoft.Data.SqlClient"],
    };

    // WHY: A consumer has no central version pin. The package itself must make the consumer resolve the
    // patched version of these dependencies, so they are checked in the resolved graph, not in the manifest.
    private static readonly Dictionary<string, string[]> s_pinnedPackages = new(StringComparer.Ordinal)
    {
        ["MySql"] = ["MySqlConnector"],
        ["PostgreSql"] = [],
        ["Sqlite"] = [],
        ["SqlServer"] = ["System.Security.Cryptography.Pkcs", "Microsoft.Data.SqlClient"],
    };

    /// <summary>Gets the packages whose resolved version must equal the centrally reviewed one.</summary>
    internal static IReadOnlyList<string> PinnedPackages { get; } =
    [
        .. s_pinnedPackages
            .Values
            .SelectMany(static packages => packages),
    ];

    /// <summary>Reads the resolved libraries of a <c>project.assets.json</c> file.</summary>
    /// <param name="assetsJson">The content of the assets file.</param>
    /// <returns>The kind of each library, by <c>id/version</c>.</returns>
    internal static Dictionary<string, string> ReadLibraries(
        string assetsJson
    )
    {
        using var document = JsonDocument.Parse(assetsJson);

        return document
            .RootElement
            .GetProperty("libraries")
            .EnumerateObject()
            .ToDictionary(
                static library => library.Name,
                static library => library
                        .Value
                        .GetProperty("type")
                        .GetString()
                    ?? string.Empty,
                StringComparer.Ordinal);
    }

    /// <summary>Lists every way a resolved graph deviates from what the consumer may contain.</summary>
    /// <param name="provider">The database adapter of the consumer.</param>
    /// <param name="profile">The design-time profile of the consumer.</param>
    /// <param name="libraries">The kind of each resolved library, by <c>id/version</c>.</param>
    /// <param name="pinnedVersions">The centrally reviewed version of each pinned package.</param>
    /// <returns>One entry per violation; empty when the graph is what the consumer may contain.</returns>
    internal static IReadOnlyList<string> FindViolations(
        string provider,
        string profile,
        IReadOnlyDictionary<string, string> libraries,
        IReadOnlyDictionary<string, string> pinnedVersions
    )
    {
        List<string> violations = [];
        var ids = libraries
            .Keys
            .Select(static key => key[..key.IndexOf('/', StringComparison.Ordinal)])
            .ToHashSet(StringComparer.Ordinal);

        // WHY: A project library means a project reference slipped in, and the consumer would no longer prove
        // anything about the packages.
        violations.AddRange(
            libraries
                .Where(static library => library.Value != "package")
                .Select(static library => $"not a package: {library.Key}"));

        violations.AddRange(
            s_providerPackages[provider]
                .Prepend(Core)
                .Where(id => !ids.Contains(id))
                .Select(static id => "missing: " + id));

        violations.AddRange(
            s_providerPackages
                .Where(entry => entry.Key != provider)
                .SelectMany(static entry => entry.Value)
                .Where(ids.Contains)
                .Select(static id => "foreign adapter package: " + id));

        var design = profile is PackageConsumerProfile.Design
            or PackageConsumerProfile.DesignWithoutSafeBuildAssets
            or PackageConsumerProfile.Tools;

        var tools = profile is PackageConsumerProfile.Tools;

        if (ids.Contains(DesignPackage) != design)
        {
            violations.Add($"{DesignPackage}: expected {(design ? "present" : "absent")}");
        }

        if (ids.Contains(ToolsPackage) != tools)
        {
            violations.Add($"{ToolsPackage}: expected {(tools ? "present" : "absent")}");
        }

        violations.AddRange(
            s_pinnedPackages[provider]
                .Select(id => id + "/" + pinnedVersions[id])
                .Where(key => !libraries.ContainsKey(key))
                .Select(static key => "not at the reviewed version: " + key));

        return violations;
    }
}
