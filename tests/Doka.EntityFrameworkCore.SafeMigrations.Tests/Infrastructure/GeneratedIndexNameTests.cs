namespace Doka.EntityFrameworkCore.SafeMigrations.Tests;

/// <summary>Verifies how the name of the generated-nodes index is read from a scaffolded migration.</summary>
public sealed class GeneratedIndexNameTests
{
    private const string ConventionName = "IX_scaffolding_generated_nodes_HasDescendants_LeftBound_RightBound";

    /// <summary>A name shortened to the limit of a provider is returned with its closing tilde.</summary>
    /// <param name="limit">The longest identifier the provider allows.</param>
    [Theory]
    [InlineData(63)]
    [InlineData(64)]
    public void Read_ReturnsTheShortenedNameOfTheProvider(
        int limit
    )
    {
        // Arrange
        var name = ConventionName[..(limit - 1)] + "~";
        var source =
            $"            migrationBuilder.CreateIndex(\n                name: \"{name}\",\n                table: \"t\");\n";

        // Act
        var read = GeneratedIndexName.Read(source);

        // Assert
        Assert.Equal(name, read);
    }

    /// <summary>A source without the index, with two of them or with another name form is rejected.</summary>
    /// <param name="source">The migration source.</param>
    /// <param name="found">How many names the message reports.</param>
    [Theory]
    [InlineData("", 0)]
    [InlineData("name: \"IX_other_table_Column\",\n", 0)]
    [InlineData("name: \"IX_scaffolding_generated_nodes_a b\",\n", 0)]
    [InlineData("name: \"IX_scaffolding_generated_nodes_A\",\nname: \"IX_scaffolding_generated_nodes_A\",\n", 2)]
    public void Read_RejectsAMissingAmbiguousOrMalformedName(
        string source,
        int found
    )
    {
        // Arrange
        var expected = $"found {found}.";

        // Act
        var exception = Record.Exception(() => GeneratedIndexName.Read(source));

        // Assert
        var failure = Assert.IsType<InvalidOperationException>(exception);
        Assert.EndsWith(expected, failure.Message, StringComparison.Ordinal);
    }
}
