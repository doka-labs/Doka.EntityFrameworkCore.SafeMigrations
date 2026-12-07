namespace Doka.EntityFrameworkCore.SafeMigrations.MySql.Tests;

/// <summary>Protects native expression display normalization without changing token meaning.</summary>
public sealed class MySqlExpressionCanonicalizerTests
{
    /// <summary>AND must not remove parentheses that determine the meaning of an inner OR group.</summary>
    [Fact]
    public void CatalogDisplayCandidatesRetainRequiredOrGroupsUnderAnd()
    {
        // Arrange
        const string expression = "(`a` IS NULL OR `b` IS NULL OR `c` IS NULL) AND (`d` IS NULL OR `e` IS NULL)";
        const string different = "`a` is null or `b` is null or `c` is null and `d` is null or `e` is null";

        // Act
        var candidates = MySqlExpressionCanonicalizer.BuildCatalogDisplayCandidates(
            expression,
            includeMySqlEncodedDisplay: false);

        // Assert
        Assert.DoesNotContain(different, candidates, StringComparer.Ordinal);
        Assert.Contains(
            "(`a` is null or `b` is null or `c` is null) and (`d` is null or `e` is null)",
            candidates,
            StringComparer.Ordinal);
    }

    /// <summary>CASE conditions retain Boolean boundaries, including nested and quoted keyword tokens.</summary>
    [Fact]
    public void CatalogDisplayCandidatesDoNotRegroupBooleanConditionsInsideCase()
    {
        // Arrange
        const string expression = "case when `CASE` = 1 and `value` = 'END or THEN' "
            + "then case when `value` is null or `value` = '' then 0 else 1 end else 0 end";

        // Act
        var candidates = MySqlExpressionCanonicalizer.BuildCatalogDisplayCandidates(
            expression,
            includeMySqlEncodedDisplay: false);

        // Assert
        Assert.Equal(new[] { expression, "(" + expression + ")" }, candidates);
    }

    /// <summary>Each Boolean term remains exact when reused by multiple display candidates.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CatalogDisplayCandidates_PreserveMultipleTermsAndQuotedBooleanWords(
        bool includeEncodedDisplay
    )
    {
        // Arrange
        const string expression = "`a` = 'x or y' AND `b` = 'and' OR `c` IS NULL";
        const string normalized = "`a` = 'x or y' and `b` = 'and' or `c` is null";

        // Act
        var candidates = MySqlExpressionCanonicalizer.BuildCatalogDisplayCandidates(expression, includeEncodedDisplay);

        // Assert
        Assert.Equal(normalized, candidates[0]);
        Assert.Contains("((`a` = 'x or y') and (`b` = 'and') or (`c` is null))", candidates, StringComparer.Ordinal);
        Assert.Equal(
            candidates.Count,
            candidates
                .Distinct(StringComparer.Ordinal)
                .Count());
    }

    /// <summary>
    /// Preserves identifier, string-literal, and Boolean token boundaries in native catalog display candidates.
    /// </summary>
    [Fact]
    public void CatalogDisplayCandidates_PreserveIdentifiersStringsAndBooleanBoundaries()
    {
        // Arrange
        const string identifier = "`Co``de\\'_\u00fc`";

        // Act
        var candidates = MySqlExpressionCanonicalizer.BuildCatalogDisplayCandidates(
            $"(({identifier} IS NULL) OR ({identifier} <> ''))",
            includeMySqlEncodedDisplay: false);

        // Assert
        Assert.Contains($"{identifier} is null or {identifier} <> ''", candidates, StringComparer.Ordinal);
    }

    /// <summary>Removes only complete balanced outer parentheses from catalog expressions.</summary>
    [Fact]
    public void CatalogDisplayCandidates_RemoveOnlyBalancedOuterParentheses()
    {
        // Arrange
        const string expression = "((`a` + `b`) * `c`)";

        // Act
        var candidates = MySqlExpressionCanonicalizer.BuildCatalogDisplayCandidates(
            expression,
            includeMySqlEncodedDisplay: false);

        // Assert
        Assert.Contains("(`a` + `b`) * `c`", candidates, StringComparer.Ordinal);
        Assert.DoesNotContain("`a` + `b`) * `c", candidates, StringComparer.Ordinal);
    }

    /// <summary>
    /// Adds encoded native catalog display candidates without replacing the canonical logical candidate.
    /// </summary>
    [Fact]
    public void CatalogDisplayCandidates_AddMySqlEncodedMetadataWithoutReplacingCanonicalCandidate()
    {
        // Arrange
        const string identifier = "`Co``de\\'_\u00fc`";

        // Act
        var candidates = MySqlExpressionCanonicalizer.BuildCatalogDisplayCandidates(
            $"{identifier} IS NULL OR {identifier} <> ''",
            includeMySqlEncodedDisplay: true);

        var renderedIdentifier = "`Co``de" + new string('\\', 3) + "'_\u00c3\u00bc`";

        // Assert
        Assert.Contains($"{identifier} is null or {identifier} <> ''", candidates, StringComparer.Ordinal);
        Assert.Contains(
            $"(({renderedIdentifier} is null) or ({renderedIdentifier} <> _utf8mb4\\'\\'))",
            candidates,
            StringComparer.Ordinal);
    }
}
