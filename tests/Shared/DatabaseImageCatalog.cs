// WHY: The linked test and benchmark assemblies consume different image families and parser entry points.
// ReSharper disable UnusedType.Global
// ReSharper disable UnusedMember.Global
// ReSharper disable MemberCanBePrivate.Global

namespace Doka.EntityFrameworkCore.SafeMigrations.Testing;

/// <summary>Resolves fixture and benchmark images from the embedded <c>docker/compose.yml</c>.</summary>
internal static class DatabaseImageCatalog
{
    /// <summary>Identifies the same embedded catalog in each consuming test or benchmark assembly.</summary>
    internal const string ResourceName = "Doka.SafeMigrations.DatabaseImages";

    /// <summary>Identifies the existing default native family for MySQL-provider qualification.</summary>
    internal const string DefaultMySqlEngine = "mariadb";

    /// <summary>Identifies the reviewed default MariaDB version without changing its native defaults.</summary>
    internal const string DefaultMySqlVersion = "12.3.4";

    /// <summary>Identifies the existing default PostgreSQL qualification version.</summary>
    internal const string DefaultPostgreSqlVersion = "18.7";

    /// <summary>Identifies the existing default supported x64 SQL Server target.</summary>
    internal const string DefaultSqlServerTarget = "sqlserver2022";

    private static readonly Dictionary<string, string> s_images = ReadManifest();

    /// <summary>Gets an exact image reference for one declared native qualification target.</summary>
    /// <param name="target">The canonical FROM-stage target.</param>
    /// <returns>The tagged, digest-pinned image reference.</returns>
    internal static string GetImage(
        string target
    ) => s_images.TryGetValue(target, out var image)
        ? image
        : throw new InvalidOperationException("The requested database image target is not declared.");

    /// <summary>Preserves explicit image/version overrides while pinning catalog-supported defaults.</summary>
    /// <param name="repository">The existing fixture's native repository identity.</param>
    /// <param name="version">The selected native version or tag.</param>
    /// <param name="configuredImage">An explicit user image override, or null to resolve the version.</param>
    /// <returns>The explicit override, canonical pinned reference, or explicit unlisted-version tag.</returns>
    internal static string Resolve(
        string repository,
        string version,
        string? configuredImage
    )
    {
        if (!string.IsNullOrWhiteSpace(configuredImage))
        {
            return configuredImage.Trim();
        }

        var tagged = repository + ":" + version;

        // WHY: Keep direct dictionary-value enumeration and stop at the first exact tagged image.
        // ReSharper disable once ForeachCanBePartlyConvertedToQueryUsingAnotherGetEnumerator
        foreach (var image in s_images.Values)
        {
            if (image
                .AsSpan(0, image.IndexOf('@'))
                .SequenceEqual(tagged))
            {
                return image;
            }
        }

        // WHY: Existing fixture version overrides may deliberately exercise a
        // not-yet-listed engine. Only explicit image/version selection opts out
        // of the reviewed default; it must not be replaced by another version.
        return tagged;
    }

    /// <summary>Reads the image of every service of a Compose file as data.</summary>
    /// <param name="reader">The text of <c>docker/compose.yml</c>.</param>
    /// <returns>The image reference of each service, by service name.</returns>
    /// <exception cref="InvalidOperationException">
    /// A service has no image, more than one image, a build section, an invalid name, or an image reference that
    /// is not a tagged SHA-256 pin; or the file declares no service.
    /// </exception>
    internal static Dictionary<string, string> Parse(
        TextReader reader
    )
    {
        const string invalid =
            "docker/compose.yml requires uniquely named services that each pin exactly one tagged SHA-256 image.";

        Dictionary<string, string> images = new(StringComparer.Ordinal);
        var inServices = false;
        string? service = null;

        while (reader.ReadLine() is { } line)
        {
            var entry = line.Trim();

            if (entry.Length == 0
                || entry.StartsWith('#'))
            {
                continue;
            }

            if (line[0] != ' ')
            {
                RequireImage(service, images, invalid);
                service = null;
                inServices = entry == "services:";

                continue;
            }

            if (!inServices)
            {
                continue;
            }

            if (line.StartsWith("  ", StringComparison.Ordinal)
                && line[2] != ' ')
            {
                RequireImage(service, images, invalid);
                service = entry.EndsWith(':')
                    ? entry[..^1]
                    : throw new InvalidOperationException(invalid);

                if (!IsTarget(service)
                    || images.ContainsKey(service))
                {
                    throw new InvalidOperationException(invalid);
                }

                continue;
            }

            // WHY: Only keys of the service itself count; the same words deeper in a service are its own data.
            if (!line.StartsWith("    ", StringComparison.Ordinal)
                || line[4] == ' ')
            {
                continue;
            }

            if (entry.StartsWith("build:", StringComparison.Ordinal))
            {
                throw new InvalidOperationException(invalid);
            }

            if (!entry.StartsWith("image:", StringComparison.Ordinal))
            {
                continue;
            }

            var image = entry["image:".Length..]
                .Trim();

            if (service is null
                || !IsImage(image)
                || !images.TryAdd(service, image))
            {
                throw new InvalidOperationException(invalid);
            }
        }

        RequireImage(service, images, invalid);

        return images.Count == 0
            ? throw new InvalidOperationException("docker/compose.yml must pin the image of at least one service.")
            : images;
    }

    private static void RequireImage(
        string? service,
        Dictionary<string, string> images,
        string message
    )
    {
        if (service is not null
            && !images.ContainsKey(service))
        {
            throw new InvalidOperationException(message);
        }
    }

    /// <summary>Loads the reviewed catalog linked into the actual consuming assembly.</summary>
    /// <returns>The validated immutable-by-ownership target map.</returns>
    private static Dictionary<string, string> ReadManifest()
    {
        using var stream = typeof(DatabaseImageCatalog).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException("The consuming assembly does not embed its database image catalog.");

        using var reader = new StreamReader(stream);

        return Parse(reader);
    }

    /// <summary>Recognizes only explicit lowercase/alphanumeric qualification-stage names.</summary>
    /// <param name="value">The authored stage name.</param>
    /// <returns>Whether the name is a bounded data identity rather than an expression.</returns>
    private static bool IsTarget(
        string value
    ) => value.Length > 0
        && value[0] is >= 'a' and <= 'z'
        && value.All(static character => character is >= 'a' and <= 'z' or >= '0' and <= '9');

    /// <summary>Recognizes the shared tagged-reference grammar without mutable or expression forms.</summary>
    /// <param name="value">The authored native image reference.</param>
    /// <returns>Whether a tag and exact lowercase SHA-256 digest are present.</returns>
    private static bool IsImage(
        string value
    )
    {
        const string marker = "@sha256:";
        var separator = value.IndexOf(marker, StringComparison.Ordinal);
        var tag = value.LastIndexOf(
            ':',
            separator < 0
                ? value.Length - 1
                : separator);

        if (separator <= 0
            || value.Length - separator - marker.Length != 64
            || tag <= 0
            || tag == separator - 1
            || value[0] is not (>= 'a' and <= 'z' or >= '0' and <= '9'))
        {
            return false;
        }

        // WHY: Validation depends on each character's position relative to the tag and digest boundaries.
        // ReSharper disable once LoopCanBeConvertedToQuery
        for (var index = 0; index < value.Length; index++)
        {
            var character = value[index];
            var valid = index < tag
                ? character is >= 'a' and <= 'z' or >= '0' and <= '9' or '.' or '/' or '_' or '-'
                : index == tag
                || (index >= separator && index < separator + marker.Length)
                || (index < separator
                    ? character is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9' or '.' or '_' or '-'
                    : character is >= 'a' and <= 'f' or >= '0' and <= '9');

            if (!valid)
            {
                return false;
            }
        }

        return value[tag + 1] is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9';
    }
}
