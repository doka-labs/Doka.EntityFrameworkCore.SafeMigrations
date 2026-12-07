namespace Doka.EntityFrameworkCore.SafeMigrations.Sqlite.Tests;

/// <summary>Verifies that SQL script generation for SQLite ends through the capability guard.</summary>
[Collection(SqliteEfToolingTestGroup.Name)]
public sealed class SqliteEfToolingScriptTests
{
    private readonly SqliteEfToolingArtifacts _artifacts;

    /// <summary>Receives the products of the shared tools run.</summary>
    /// <param name="artifacts">The shared tooling artifacts.</param>
    public SqliteEfToolingScriptTests(
        SqliteEfToolingArtifacts artifacts
    )
    {
        _artifacts = artifacts;
    }

    /// <summary>Supplies both scaffolding modes, each for a normal and an idempotent script.</summary>
    public static TheoryData<string, bool> Cases => new()
    {
        { "Strict", false },
        { "Strict", true },
        { "Legacy", false },
        { "Legacy", true },
    };

    /// <summary>SQLite cannot express the safe operations as a static script; the tools say so and leave no file.</summary>
    /// <param name="mode">The scaffolding mode.</param>
    /// <param name="idempotent">Whether an idempotent script was requested.</param>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task ScriptGenerationIsRejectedByTheCapabilityGuardWithoutPartialOutput(
        string mode,
        bool idempotent
    )
    {
        // Arrange
        var run = await _artifacts.GetRunAsync(TestContext.Current.CancellationToken);
        var script = run.Scripts[(mode, idempotent)];

        // Act
        var outcome = SqliteScriptRejection.Classify(
            script.Result.ExitCode,
            script.Result.Output,
            idempotent,
            script.OutputFileHasContent);

        // Assert
        Assert.True(outcome == SqliteScriptRejectionOutcome.Rejected, $"{outcome}: {script.Result.Output}");
    }
}
