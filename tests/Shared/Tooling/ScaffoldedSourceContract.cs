namespace Doka.EntityFrameworkCore.SafeMigrations.Testing;

/// <summary>Compares the source of a scaffolded file with what it must and must not contain.</summary>
internal static partial class ScaffoldedSourceContract
{
    /// <summary>Lists every way a source misses an expectation.</summary>
    /// <param name="source">The source of the scaffolded file.</param>
    /// <param name="expectation">What the source must and must not contain.</param>
    /// <returns>One entry per violation; empty when the source meets the expectation.</returns>
    internal static IReadOnlyList<string> FindViolations(
        string source,
        ScaffoldedSourceExpectation expectation
    )
    {
        List<string> violations = [];

        violations.AddRange(
            expectation
                .Required
                .Where(text => !source.Contains(text, StringComparison.Ordinal))
                .Select(static text => "missing: " + text));

        violations.AddRange(
            expectation
                .Forbidden
                .Where(text => source.Contains(text, StringComparison.Ordinal))
                .Select(static text => "forbidden: " + text));

        var lines = source.Split('\n');

        violations.AddRange(
            from text in expectation.OnExactlyOneLine
            let count = lines.Count(line => line.Contains(text, StringComparison.Ordinal))
            where count != 1
            select $"expected on one line, found on {count}: {text}");

        if (expectation.FileScopedNamespace
            && !FileScopedNamespaceDeclaration().IsMatch(source))
        {
            violations.Add("missing: file-scoped namespace");
        }

        return violations;
    }

    [GeneratedRegex(@"^namespace [^\r\n{]+;\r?$", RegexOptions.CultureInvariant | RegexOptions.Multiline)]
    private static partial Regex FileScopedNamespaceDeclaration();
}
