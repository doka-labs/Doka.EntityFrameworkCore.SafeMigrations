namespace Doka.EntityFrameworkCore.SafeMigrations.SqlServer.Tests;

/// <summary>Verifies that the scaffolded migration reaches a SQL Server database through every transport.</summary>
[Collection(SqlServerEfToolingTestGroup.Name)]
public sealed class SqlServerEfToolingDeploymentTests : SqlServerIntegrationTestBase
{
    private readonly SqlServerEfToolingArtifacts _artifacts;

    /// <summary>Receives the server and the products of the shared tools run.</summary>
    /// <param name="fixture">The shared database server.</param>
    /// <param name="artifacts">The shared tooling artifacts.</param>
    public SqlServerEfToolingDeploymentTests(
        SqlServerContainerFixture fixture,
        SqlServerEfToolingArtifacts artifacts
    ) : base(fixture)
    {
        _artifacts = artifacts;
    }

    /// <summary>Supplies both scaffolding modes.</summary>
    public static TheoryData<string> Modes => [.. SqlServerEfToolingRun.Modes];

    /// <summary>
    /// <c>dotnet ef database update</c> creates the missing database and applies the migration, and a second
    /// call changes nothing.
    /// </summary>
    /// <param name="mode">The scaffolding mode.</param>
    [SqlServerLiveTheory]
    [MemberData(nameof(Modes))]
    public async Task DatabaseUpdateAppliesAndReplays(
        string mode
    )
    {
        // Arrange
        var run = await _artifacts.GetRunAsync(TestContext.Current.CancellationToken);
        var generated = run.Generated[mode];
        var database = SqlServerEfToolingRun.ToolConnectionString(
            await Fixture.ReserveDatabaseAsync(TestContext.Current.CancellationToken));

        string[] update = ["database", "update", .. SqlServerEfToolingRun.ContextArguments(generated)];

        // Act
        var apply = await run.RunEfAsync(update, database, TestContext.Current.CancellationToken);
        var afterApply = await FindViolationsAsync(generated, database, TestContext.Current.CancellationToken);
        var replay = await run.RunEfAsync(update, database, TestContext.Current.CancellationToken);
        var afterReplay = await FindViolationsAsync(generated, database, TestContext.Current.CancellationToken);

        // Assert
        Assert.True(apply.ExitCode == 0, apply.Output);
        Assert.Empty(afterApply);
        Assert.True(replay.ExitCode == 0, replay.Output);
        Assert.Empty(afterReplay);
    }

    /// <summary>
    /// The migration bundle creates the missing database and applies the migration, and a second run changes
    /// nothing.
    /// </summary>
    /// <param name="mode">The scaffolding mode.</param>
    [SqlServerLiveTheory]
    [MemberData(nameof(Modes))]
    public async Task BundleAppliesAndReplays(
        string mode
    )
    {
        // Arrange
        var run = await _artifacts.GetRunAsync(TestContext.Current.CancellationToken);
        var generated = run.Generated[mode];
        var database = SqlServerEfToolingRun.ToolConnectionString(
            await Fixture.ReserveDatabaseAsync(TestContext.Current.CancellationToken));

        // Act
        var apply = await run.RunBundleAsync(generated.Bundle, database, TestContext.Current.CancellationToken);
        var afterApply = await FindViolationsAsync(generated, database, TestContext.Current.CancellationToken);
        var replay = await run.RunBundleAsync(generated.Bundle, database, TestContext.Current.CancellationToken);
        var afterReplay = await FindViolationsAsync(generated, database, TestContext.Current.CancellationToken);

        // Assert
        Assert.True(apply.ExitCode == 0, apply.Output);
        Assert.Empty(afterApply);
        Assert.True(replay.ExitCode == 0, replay.Output);
        Assert.Empty(afterReplay);
    }

    /// <summary><c>sqlcmd</c> applies the plain migration script to an empty database.</summary>
    /// <remarks>
    /// WHY: Generating a script does not show that its batch boundaries execute. A plain script applies once;
    /// only an idempotent script promises a replay over its own history.
    /// </remarks>
    /// <param name="mode">The scaffolding mode.</param>
    [SqlServerLiveTheory]
    [MemberData(nameof(Modes))]
    public async Task NormalScriptAppliesOnceThroughSqlcmd(
        string mode
    )
    {
        // Arrange
        var run = await _artifacts.GetRunAsync(TestContext.Current.CancellationToken);
        var generated = run.Generated[mode];
        var sql = await File.ReadAllTextAsync(generated.Scripts["normal"].File, TestContext.Current.CancellationToken);
        var database = await CreateDatabaseAsync(TestContext.Current.CancellationToken);

        // Act
        var client = await Fixture.RunClientScriptAsync(database, sql, TestContext.Current.CancellationToken);
        var violations = await FindViolationsAsync(generated, database, TestContext.Current.CancellationToken);

        // Assert
        Assert.True(client.ExitCode == 0, client.Output);
        Assert.Empty(violations);
    }

    /// <summary><c>sqlcmd</c> runs the idempotent script twice with the same result.</summary>
    /// <param name="mode">The scaffolding mode.</param>
    [SqlServerLiveTheory]
    [MemberData(nameof(Modes))]
    public async Task IdempotentScriptAppliesTwiceThroughSqlcmd(
        string mode
    )
    {
        // Arrange
        var run = await _artifacts.GetRunAsync(TestContext.Current.CancellationToken);
        var generated = run.Generated[mode];
        var sql = await File.ReadAllTextAsync(
            generated.Scripts["idempotent"].File,
            TestContext.Current.CancellationToken);

        var database = await CreateDatabaseAsync(TestContext.Current.CancellationToken);

        // Act
        var apply = await Fixture.RunClientScriptAsync(database, sql, TestContext.Current.CancellationToken);
        var afterApply = await FindViolationsAsync(generated, database, TestContext.Current.CancellationToken);
        var replay = await Fixture.RunClientScriptAsync(database, sql, TestContext.Current.CancellationToken);
        var afterReplay = await FindViolationsAsync(generated, database, TestContext.Current.CancellationToken);

        // Assert
        Assert.True(apply.ExitCode == 0, apply.Output);
        Assert.Empty(afterApply);
        Assert.True(replay.ExitCode == 0, replay.Output);
        Assert.Empty(afterReplay);
    }

    /// <summary><c>sqlcmd</c> stops at a failed batch and reports the failure through its exit code.</summary>
    [SqlServerLiveFact]
    public async Task SqlcmdStopsAtAFailedBatch()
    {
        // Arrange
        var database = await CreateDatabaseAsync(TestContext.Current.CancellationToken);
        const string script = """
            CREATE TABLE dbo.before_failure (id int NOT NULL PRIMARY KEY);
            GO
            THROW 51000, N'expected script failure', 1;
            GO
            CREATE TABLE dbo.after_failure (id int NOT NULL PRIMARY KEY);
            GO
            """;

        // Act
        var client = await Fixture.RunClientScriptAsync(database, script, TestContext.Current.CancellationToken);
        var created = await ScalarIntAsync(
            database,
            "SELECT COUNT(*) FROM sys.tables WHERE name IN (N'before_failure', N'after_failure');",
            TestContext.Current.CancellationToken);

        // Assert
        Assert.NotEqual(0, client.ExitCode);
        Assert.Contains("expected script failure", client.Output, StringComparison.Ordinal);
        Assert.Equal(1, created);
    }

    /// <summary><c>sqlcmd</c> runs with quoted identifiers on, as an index on a computed column requires.</summary>
    [SqlServerLiveFact]
    public async Task SqlcmdRunsWithQuotedIdentifiersEnabled()
    {
        // Arrange
        var database = await CreateDatabaseAsync(TestContext.Current.CancellationToken);
        const string script = """
            CREATE TABLE dbo.quoted_probe (id int NOT NULL PRIMARY KEY, doubled AS (id * 2));
            GO
            CREATE INDEX IX_quoted_probe_doubled ON dbo.quoted_probe (doubled);
            GO
            """;

        // Act
        var client = await Fixture.RunClientScriptAsync(database, script, TestContext.Current.CancellationToken);
        var indexes = await ScalarIntAsync(
            database,
            "SELECT COUNT(*) FROM sys.indexes WHERE name = N'IX_quoted_probe_doubled';",
            TestContext.Current.CancellationToken);

        // Assert
        Assert.True(client.ExitCode == 0, client.Output);
        Assert.Equal(1, indexes);
    }

    private static Task<IReadOnlyList<string>> FindViolationsAsync(
        SqlServerEfToolingMode generated,
        string database,
        CancellationToken cancellationToken
    ) => SqlServerGeneratedMigrationDatabaseVerifier.FindViolationsAsync(
        database,
        generated.HistoryTable,
        generated.MigrationId,
        cancellationToken);
}
