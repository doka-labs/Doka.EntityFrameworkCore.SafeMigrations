namespace Doka.EntityFrameworkCore.SafeMigrations.Tests;

/// <summary>Verifies that only the native identity of the expected server family is accepted.</summary>
public sealed class ServerIdentityTests
{
    private const string MySqlAnswer = "9.7.4\tMySQL Community Server - GPL";
    private const string MariaDbAnswer = "12.3.3-MariaDB-ubu2404\tUbuntu 24.04";

    private const string PostgreSqlAnswer =
        "PostgreSQL 18.4 (Debian 18.4-1.pgdg13+1) on aarch64-unknown-linux-gnu, 64-bit";

    /// <summary>The version of each family is read in the form its image tag uses.</summary>
    /// <param name="engine">The expected family.</param>
    /// <param name="answer">What the server reports.</param>
    /// <param name="version">The version to read.</param>
    [Theory]
    [InlineData("mysql", MySqlAnswer, "9.7.4")]
    [InlineData("mariadb", MariaDbAnswer, "12.3.3")]
    [InlineData("mariadb", "11.4.14-MariaDB\tmariadb.org binary distribution", "11.4.14")]
    [InlineData("postgres", PostgreSqlAnswer, "18.4")]
    [InlineData("postgres", "PostgreSQL 18.4", "18.4")]
    [InlineData("sqlserver", "17:17.0.1000.1", "17")]
    [InlineData("sqlserver", "16:16.0.4236.2", "16")]
    public void ReadVersion_ReturnsTheVersionOfTheExpectedFamily(
        string engine,
        string answer,
        string version
    )
    {
        // Arrange
        var expected = version;

        // Act
        var read = ServerIdentity.ReadVersion(engine, answer);

        // Assert
        Assert.Equal(expected, read);
    }

    /// <summary>An answer of another family or in another form is rejected.</summary>
    /// <param name="engine">The expected family.</param>
    /// <param name="answer">What the server reports.</param>
    [Theory]
    [InlineData("mysql", MariaDbAnswer)]
    [InlineData("mariadb", MySqlAnswer)]
    [InlineData("postgres", MySqlAnswer)]
    [InlineData("mysql", "9.7.4\tPercona Server")]
    [InlineData("mysql", "9.7.4-unknown\tMySQL Community Server - GPL")]
    [InlineData("mysql", "invalid\tMySQL Community Server - GPL")]
    [InlineData("mariadb", "12.3.3-unknown\tUbuntu 24.04")]
    [InlineData("postgres", "PostgreSQL 18.4invalid")]
    [InlineData("mysql", MySqlAnswer + "\n" + MySqlAnswer)]
    [InlineData("mysql", "9.7.4\t")]
    [InlineData("mysql", "\tMySQL Community Server - GPL")]
    [InlineData("mysql", MySqlAnswer + "\textra")]
    [InlineData("mysql", MySqlAnswer + "\u001b[31m")]
    [InlineData("postgres", "PostgreSQL\t18.4")]
    [InlineData("sqlserver", "17:16.0.4236.2")]
    [InlineData("sqlserver", "17:17.0.1000")]
    [InlineData("sqlserver", "17:17.0.invalid.1")]
    [InlineData("sqlserver", ":17.0.1000.1")]
    [InlineData("sqlserver", "17:17.0.1000.1\n17:17.0.1000.1")]
    [InlineData("sqlserver", "17:17.0.1000.1\u001b[31m")]
    [InlineData("sqlserver", "17\t17.0.1000.1")]
    [InlineData("sqlserver", "")]
    [InlineData("mysql", "")]
    [InlineData("mariadb", "")]
    [InlineData("postgres", "")]
    public void ReadVersion_RejectsAnotherFamilyOrForm(
        string engine,
        string answer
    )
    {
        // Arrange
        var input = answer;

        // Act
        var exception = Record.Exception(() => ServerIdentity.ReadVersion(engine, input));

        // Assert
        Assert.IsType<FormatException>(exception);
    }

    /// <summary>A rejected answer is not repeated in the message.</summary>
    [Fact]
    public void ReadVersion_DoesNotRepeatARejectedAnswer()
    {
        // Arrange
        const string answer = "9.7.4\tdo-not-log-secret";

        // Act
        var exception = Record.Exception(() => ServerIdentity.ReadVersion("mysql", answer));

        // Assert
        var failure = Assert.IsType<FormatException>(exception);
        Assert.DoesNotContain("do-not-log-secret", failure.Message, StringComparison.Ordinal);
    }

    /// <summary>An engine the tests do not know is a mistake of the caller, not a wrong server.</summary>
    [Fact]
    public void ReadVersion_RejectsAnUnknownEngine()
    {
        // Arrange
        const string engine = "oracle";

        // Act
        var exception = Record.Exception(() => ServerIdentity.ReadVersion(engine, MySqlAnswer));

        // Assert
        Assert.IsType<ArgumentOutOfRangeException>(exception);
    }
}
