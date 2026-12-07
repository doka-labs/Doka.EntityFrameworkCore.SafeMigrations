namespace Doka.EntityFrameworkCore.SafeMigrations.Sqlite.Tests;

/// <summary>Verifies which endings of a SQLite script generation count as the intended rejection.</summary>
public sealed class SqliteScriptRejectionTests
{
    private const string Guard =
        "System.NotSupportedException: doka_sm_script_unsupported: SQLite cannot express safe operations as a script.";

    private const string IdempotentMessage =
        "System.NotSupportedException: Generating idempotent scripts for migrations is not currently supported "
        + "for SQLite. See https://go.microsoft.com/fwlink/?LinkId=723262 for more information and examples.";

    private const string HistoryFrame =
        "   at Microsoft.EntityFrameworkCore.Sqlite.Migrations.Internal.SqliteHistoryRepository.GetEndIfScript()";

    /// <summary>The SafeMigrations guard with a failed exit and no script is the intended rejection.</summary>
    /// <param name="idempotent">Whether the call asked for an idempotent script.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Classify_SafeMigrationsGuardWithoutOutput_IsRejected(
        bool idempotent
    )
    {
        // Arrange
        const string output = "Build started...\n" + Guard + "\n   at Some.Frame()\n";

        // Act
        var outcome = SqliteScriptRejection.Classify(1, output, idempotent, outputFileHasContent: false);

        // Assert
        Assert.Equal(SqliteScriptRejectionOutcome.Rejected, outcome);
    }

    /// <summary>EF Core's own message with its history repository frame counts for an idempotent script only.</summary>
    /// <param name="idempotent">Whether the call asked for an idempotent script.</param>
    /// <param name="expected">The expected outcome.</param>
    [Theory]
    [InlineData(true, SqliteScriptRejectionOutcome.Rejected)]
    [InlineData(false, SqliteScriptRejectionOutcome.UnrelatedFailure)]
    public void Classify_EfCoreIdempotentMessage_CountsForIdempotentScriptsOnly(
        bool idempotent,
        SqliteScriptRejectionOutcome expected
    )
    {
        // Arrange
        const string output = IdempotentMessage + "\r\n" + HistoryFrame + "\r\n";

        // Act
        var outcome = SqliteScriptRejection.Classify(1, output, idempotent, outputFileHasContent: false);

        // Assert
        Assert.Equal(expected, outcome);
    }

    /// <summary>A failure that does not show the guard is not the intended rejection.</summary>
    /// <param name="output">The output of the failed call.</param>
    [Theory]
    [InlineData("error: Unable to create a DbContext of type 'SqliteToolingDbContext'.")]
    [InlineData("prefix_doka_sm_script_unsupported: glued to another word")]
    [InlineData(IdempotentMessage)]
    [InlineData(IdempotentMessage + " trailing text\n" + HistoryFrame)]
    [InlineData("at Microsoft.EntityFrameworkCore.Sqlite.Migrations.Internal.SqliteHistoryRepository.GetEndIfScript()")]
    public void Classify_FailureWithoutTheGuard_IsUnrelated(
        string output
    )
    {
        // Arrange
        var text = output;

        // Act
        var outcome = SqliteScriptRejection.Classify(1, text, idempotent: true, outputFileHasContent: false);

        // Assert
        Assert.Equal(SqliteScriptRejectionOutcome.UnrelatedFailure, outcome);
    }

    /// <summary>A successful call is a generated script even when the guard text appears in its output.</summary>
    [Fact]
    public void Classify_ExitCodeZero_IsAGeneratedScript()
    {
        // Arrange
        const string output = Guard;

        // Act
        var outcome = SqliteScriptRejection.Classify(0, output, idempotent: false, outputFileHasContent: false);

        // Assert
        Assert.Equal(SqliteScriptRejectionOutcome.GeneratedScript, outcome);
    }

    /// <summary>A guarded failure that left script text behind is reported as partial output.</summary>
    [Fact]
    public void Classify_GuardWithScriptTextLeftBehind_IsPartialOutput()
    {
        // Arrange
        const string output = Guard;

        // Act
        var outcome = SqliteScriptRejection.Classify(1, output, idempotent: false, outputFileHasContent: true);

        // Assert
        Assert.Equal(SqliteScriptRejectionOutcome.PartialOutput, outcome);
    }
}
