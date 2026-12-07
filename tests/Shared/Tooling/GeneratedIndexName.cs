namespace Doka.EntityFrameworkCore.SafeMigrations.Testing;

/// <summary>Reads the name EF Core gave the composite index of the generated-nodes table.</summary>
/// <remarks>
/// WHY: The convention name has 66 characters. EF Core shortens it to the limit of the provider and ends it
/// with a tilde, so the scaffolded migration is the only place that knows the real name.
/// </remarks>
internal static partial class GeneratedIndexName
{
    /// <summary>Returns the one index name a scaffolded migration declares for the generated-nodes table.</summary>
    /// <param name="source">The source of the scaffolded migration.</param>
    /// <returns>The index name.</returns>
    /// <exception cref="InvalidOperationException">The source declares no such name or more than one.</exception>
    internal static string Read(
        string source
    )
    {
        var names = Declaration()
            .Matches(source)
            .Select(static match => match.Groups["name"].Value)
            .ToArray();

        return names is [var name]
            ? name
            : throw new InvalidOperationException(
                $"Expected exactly one index name of scaffolding_generated_nodes, found {names.Length}.");
    }

    [GeneratedRegex(
        """^[ \t]*name: "(?<name>IX_scaffolding_generated_nodes_[A-Za-z0-9_~]+)"[^\r\n]*\r?$""",
        RegexOptions.CultureInvariant | RegexOptions.Multiline)]
    private static partial Regex Declaration();
}
