namespace Doka.EntityFrameworkCore.SafeMigrations.Tests;

/// <summary>Verifies that the source contract reports each kind of deviation and nothing else.</summary>
public sealed class ScaffoldedSourceContractTests
{
    private const string Source =
        "using Doka.EntityFrameworkCore.SafeMigrations;\n"
        + "namespace Probes;\n"
        + "public class Probe\n"
        + "{\n"
        + "    void Up() => migrationBuilder.CreateTableIfNotExists(\n"
        + "}\n";

    private static readonly ScaffoldedSourceExpectation s_expectation = new(
        ["migrationBuilder.CreateTableIfNotExists("],
        ["migrationBuilder.CreateTable("])
    {
        OnExactlyOneLine = ["using Doka.EntityFrameworkCore.SafeMigrations;"],
        FileScopedNamespace = true,
    };

    /// <summary>A source that meets every part of the expectation has no violation.</summary>
    [Fact]
    public void FindViolations_AcceptsAConformingSource()
    {
        // Arrange
        var source = Source;

        // Act
        var violations = ScaffoldedSourceContract.FindViolations(source, s_expectation);

        // Assert
        Assert.Empty(violations);
    }

    /// <summary>Each deviation is reported on its own with the text it concerns.</summary>
    /// <param name="oldText">The text of the conforming source to replace.</param>
    /// <param name="newText">The replacement that breaks one part of the expectation.</param>
    /// <param name="violation">The one violation to report.</param>
    [Theory]
    [InlineData(
        "CreateTableIfNotExists(",
        "CreateTableSafely(",
        "missing: migrationBuilder.CreateTableIfNotExists(")]
    [InlineData(
        "void Up()",
        "void Down() => migrationBuilder.CreateTable(x); void Up()",
        "forbidden: migrationBuilder.CreateTable(")]
    [InlineData(
        "namespace Probes;",
        "namespace Probes;\nusing Doka.EntityFrameworkCore.SafeMigrations;",
        "expected on one line, found on 2: using Doka.EntityFrameworkCore.SafeMigrations;")]
    [InlineData(
        "using Doka.EntityFrameworkCore.SafeMigrations;\n",
        "",
        "expected on one line, found on 0: using Doka.EntityFrameworkCore.SafeMigrations;")]
    [InlineData("namespace Probes;", "namespace Probes {", "missing: file-scoped namespace")]
    public void FindViolations_ReportsEachDeviationOnItsOwn(
        string oldText,
        string newText,
        string violation
    )
    {
        // Arrange
        var source = Source.Replace(oldText, newText, StringComparison.Ordinal);

        // Act
        var violations = ScaffoldedSourceContract.FindViolations(source, s_expectation);

        // Assert
        Assert.Equal([violation], violations);
    }
}
