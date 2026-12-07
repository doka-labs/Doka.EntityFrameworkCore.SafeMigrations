namespace Doka.EntityFrameworkCore.SafeMigrations.PostgreSql.Tests;

/// <summary>Verifies that two migration lineages share one database without touching each other.</summary>
[Collection(PostgreSqlEfToolingTestGroup.Name)]
public sealed class PostgreSqlEfToolingOwnershipTests : PostgreSqlIntegrationTestBase
{
    private static readonly string[] s_coreMutations =
    [
        "CREATE TABLE IF NOT EXISTS \"ownership_core_roles\"",
        "INSERT INTO \"ownership_core_roles\"",
        "UPDATE \"ownership_core_roles\"",
        "DELETE FROM \"ownership_core_roles\"",
    ];

    private readonly PostgreSqlEfToolingArtifacts _artifacts;

    /// <summary>Receives the server and the products of the shared tools run.</summary>
    /// <param name="fixture">The shared database server.</param>
    /// <param name="artifacts">The shared tooling artifacts.</param>
    public PostgreSqlEfToolingOwnershipTests(
        PostgreSqlContainerFixture fixture,
        PostgreSqlEfToolingArtifacts artifacts
    ) : base(fixture)
    {
        _artifacts = artifacts;
    }

    /// <summary>Supplies both ownership lineages.</summary>
    public static TheoryData<string> Lineages => ["Core", "Custom"];

    /// <summary>After scaffolding, the target model of a lineage has no change the migrations do not cover.</summary>
    /// <param name="lineage">The ownership lineage.</param>
    [Theory]
    [MemberData(nameof(Lineages))]
    public async Task OwnershipModelsHaveNoPendingChangesAfterScaffolding(
        string lineage
    )
    {
        // Arrange
        var run = await _artifacts.GetRunAsync(Fixture, TestContext.Current.CancellationToken);
        var database = await CreateDatabaseAsync(TestContext.Current.CancellationToken);

        // Act
        var result = await run.RunEfAsync(
            ["migrations", "has-pending-model-changes", .. run.OwnershipArguments(lineage)],
            database,
            dataState: null,
            "target",
            TestContext.Current.CancellationToken);

        // Assert
        Assert.True(result.ExitCode == 0, result.Output);
    }

    /// <summary>The source model differs from the scaffolded target, and the tools report that.</summary>
    /// <param name="lineage">The ownership lineage.</param>
    [Theory]
    [MemberData(nameof(Lineages))]
    public async Task OwnershipModelReportsPendingChangesForTheSourceState(
        string lineage
    )
    {
        // Arrange
        var run = await _artifacts.GetRunAsync(Fixture, TestContext.Current.CancellationToken);
        var database = await CreateDatabaseAsync(TestContext.Current.CancellationToken);

        // Act
        var result = await run.RunEfAsync(
            ["migrations", "has-pending-model-changes", .. run.OwnershipArguments(lineage)],
            database,
            dataState: null,
            "source",
            TestContext.Current.CancellationToken);

        // Assert
        Assert.NotEqual(0, result.ExitCode);
    }

    /// <summary>Both lineages apply into one database, each with its own rows and its own history.</summary>
    [Fact]
    public async Task CoreAndCustomLineagesApplyIntoOneDatabase()
    {
        // Arrange
        var run = await _artifacts.GetRunAsync(Fixture, TestContext.Current.CancellationToken);
        var database = await CreateDatabaseAsync(TestContext.Current.CancellationToken);

        // Act
        var core = await UpdateAsync(run, "Core", database, target: null, TestContext.Current.CancellationToken);
        var custom = await UpdateAsync(run, "Custom", database, target: null, TestContext.Current.CancellationToken);
        var state = await PostgreSqlToolingDatabaseState.ReadOwnershipAsync(
            database,
            TestContext.Current.CancellationToken);

        // Assert
        Assert.True(core.ExitCode == 0, core.Output);
        Assert.True(custom.ExitCode == 0, custom.Output);
        Assert.Equal(PostgreSqlToolingDatabaseState.OwnershipTarget, state);
    }

    /// <summary>Rolling the custom lineage back leaves the Core lineage alone, and it applies again.</summary>
    [Fact]
    public async Task CustomRollbackLeavesTheCoreLineageUntouchedAndReapplies()
    {
        // Arrange
        var run = await _artifacts.GetRunAsync(Fixture, TestContext.Current.CancellationToken);
        var database = await CreateDatabaseAsync(TestContext.Current.CancellationToken);
        EfToolingWorkspace.RequireSuccess(
            await UpdateAsync(run, "Core", database, target: null, TestContext.Current.CancellationToken),
            "update Core");

        EfToolingWorkspace.RequireSuccess(
            await UpdateAsync(run, "Custom", database, target: null, TestContext.Current.CancellationToken),
            "update Custom");

        // Act
        var rollback = await UpdateAsync(run, "Custom", database, "0", TestContext.Current.CancellationToken);
        var afterRollback = await PostgreSqlToolingDatabaseState.ReadOwnershipAfterCustomRollbackAsync(
            database,
            TestContext.Current.CancellationToken);

        var reapply = await UpdateAsync(run, "Custom", database, target: null, TestContext.Current.CancellationToken);
        var afterReapply = await PostgreSqlToolingDatabaseState.ReadOwnershipAsync(
            database,
            TestContext.Current.CancellationToken);

        // Assert
        Assert.True(rollback.ExitCode == 0, rollback.Output);
        Assert.Equal(PostgreSqlToolingDatabaseState.OwnershipCoreOnly, afterRollback);
        Assert.True(reapply.ExitCode == 0, reapply.Output);
        Assert.Equal(PostgreSqlToolingDatabaseState.OwnershipTarget, afterReapply);
    }

    /// <summary>The script of the custom lineage contains no statement that changes a Core object.</summary>
    [Fact]
    public async Task CustomOwnershipScriptNeverMutatesTheCoreLineage()
    {
        // Arrange
        var run = await _artifacts.GetRunAsync(Fixture, TestContext.Current.CancellationToken);
        var script = Assert.IsType<EfToolingScript>(run.CustomOwnershipScript);

        // Act
        var sql = await File.ReadAllTextAsync(script.File, TestContext.Current.CancellationToken);

        // Assert
        Assert.True(script.Generation.ExitCode == 0, script.Generation.Output);
        Assert.Contains("ownership_custom_profiles", sql, StringComparison.Ordinal);
        Assert.All(s_coreMutations, statement => Assert.DoesNotContain(statement, sql, StringComparison.Ordinal));
    }

    /// <summary>The server's own client runs the custom script on top of a Core lineage the tools applied.</summary>
    [Fact]
    public async Task CustomOwnershipScriptAppliesOverAnEfAppliedCoreLineage()
    {
        // Arrange
        var run = await _artifacts.GetRunAsync(Fixture, TestContext.Current.CancellationToken);
        var script = Assert.IsType<EfToolingScript>(run.CustomOwnershipScript);
        var sql = await File.ReadAllTextAsync(script.File, TestContext.Current.CancellationToken);
        var database = await CreateDatabaseAsync(TestContext.Current.CancellationToken);
        EfToolingWorkspace.RequireSuccess(
            await UpdateAsync(run, "Core", database, target: null, TestContext.Current.CancellationToken),
            "update Core");

        // Act
        var client = await Fixture.RunClientScriptAsync(database, sql, TestContext.Current.CancellationToken);
        var state = await PostgreSqlToolingDatabaseState.ReadOwnershipAsync(
            database,
            TestContext.Current.CancellationToken);

        // Assert
        Assert.True(client.ExitCode == 0, client.Output);
        Assert.Equal(PostgreSqlToolingDatabaseState.OwnershipTarget, state);
    }

    private static Task<TestProcessResult> UpdateAsync(
        EfToolingRun run,
        string lineage,
        string database,
        string? target,
        CancellationToken cancellationToken
    ) => run.RunEfAsync(
        target is null
            ? ["database", "update", .. run.OwnershipArguments(lineage)]
            : ["database", "update", target, .. run.OwnershipArguments(lineage)],
        database,
        dataState: null,
        "target",
        cancellationToken);
}
