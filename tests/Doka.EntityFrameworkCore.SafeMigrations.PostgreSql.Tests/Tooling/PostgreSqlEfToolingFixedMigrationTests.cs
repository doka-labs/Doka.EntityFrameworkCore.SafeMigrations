namespace Doka.EntityFrameworkCore.SafeMigrations.PostgreSql.Tests;

/// <summary>Verifies that the hand-written convergence migration reaches a database through every transport.</summary>
[Collection(PostgreSqlEfToolingTestGroup.Name)]
public sealed class PostgreSqlEfToolingFixedMigrationTests : PostgreSqlIntegrationTestBase
{
    private readonly PostgreSqlEfToolingArtifacts _artifacts;

    /// <summary>Receives the server and the products of the shared tools run.</summary>
    /// <param name="fixture">The shared database server.</param>
    /// <param name="artifacts">The shared tooling artifacts.</param>
    public PostgreSqlEfToolingFixedMigrationTests(
        PostgreSqlContainerFixture fixture,
        PostgreSqlEfToolingArtifacts artifacts
    ) : base(fixture)
    {
        _artifacts = artifacts;
    }

    /// <summary>Supplies each form of a migration script.</summary>
    public static TheoryData<string> Variants => [.. EfToolingRun.ScriptVariants];

    /// <summary>Supplies each script form that may run twice.</summary>
    public static TheoryData<string> ReplayableVariants => [.. EfToolingRun.ScriptVariants.Skip(1)];

    /// <summary><c>dotnet ef database update</c> applies the migration, and a second call changes nothing.</summary>
    [Fact]
    public async Task DatabaseUpdateAppliesAndReplaysTheConvergenceMigration()
    {
        // Arrange
        var run = await _artifacts.GetRunAsync(Fixture, TestContext.Current.CancellationToken);
        var database = await CreateDatabaseAsync(TestContext.Current.CancellationToken);
        string[] update = ["database", "update", .. run.ContextArguments(EfToolingRun.FixedContext)];

        // Act
        var apply = await run.RunEfAsync(update, database, null, null, TestContext.Current.CancellationToken);
        var afterApply = await PostgreSqlConvergenceMigrationDatabaseVerifier.FindViolationsAsync(
            database,
            TestContext.Current.CancellationToken);

        var replay = await run.RunEfAsync(update, database, null, null, TestContext.Current.CancellationToken);
        var afterReplay = await PostgreSqlConvergenceMigrationDatabaseVerifier.FindViolationsAsync(
            database,
            TestContext.Current.CancellationToken);

        // Assert
        Assert.True(apply.ExitCode == 0, apply.Output);
        Assert.Empty(afterApply);
        Assert.True(replay.ExitCode == 0, replay.Output);
        Assert.Empty(afterReplay);
    }

    /// <summary>The tools write every form of the migration script.</summary>
    /// <param name="variant">The form of the script.</param>
    [Theory]
    [MemberData(nameof(Variants))]
    public async Task ConvergenceMigrationScriptsAreProduced(
        string variant
    )
    {
        // Arrange
        var run = await _artifacts.GetRunAsync(Fixture, TestContext.Current.CancellationToken);

        // Act
        var script = run.FixedScripts[variant];

        // Assert
        Assert.True(script.Generation.ExitCode == 0, script.Generation.Output);
        Assert.True(File.Exists(script.File), script.File);
        Assert.NotEqual(0, new FileInfo(script.File).Length);
    }

    /// <summary>The server's own client applies the plain migration script to an empty database.</summary>
    [Fact]
    public async Task NormalScriptAppliesTheConvergenceMigrationOnce()
    {
        // Arrange
        var run = await _artifacts.GetRunAsync(Fixture, TestContext.Current.CancellationToken);
        var sql = await File.ReadAllTextAsync(run.FixedScripts["normal"].File, TestContext.Current.CancellationToken);
        var database = await CreateDatabaseAsync(TestContext.Current.CancellationToken);

        // Act
        var client = await Fixture.RunClientScriptAsync(database, sql, TestContext.Current.CancellationToken);
        var violations = await PostgreSqlConvergenceMigrationDatabaseVerifier.FindViolationsAsync(
            database,
            TestContext.Current.CancellationToken);

        // Assert
        Assert.True(client.ExitCode == 0, client.Output);
        Assert.Empty(violations);
    }

    /// <summary>The server's own client runs an idempotent script twice with the same result.</summary>
    /// <param name="variant">The form of the script.</param>
    [Theory]
    [MemberData(nameof(ReplayableVariants))]
    public async Task IdempotentScriptAppliesTheConvergenceMigrationTwice(
        string variant
    )
    {
        // Arrange
        var run = await _artifacts.GetRunAsync(Fixture, TestContext.Current.CancellationToken);
        var sql = await File.ReadAllTextAsync(run.FixedScripts[variant].File, TestContext.Current.CancellationToken);
        var database = await CreateDatabaseAsync(TestContext.Current.CancellationToken);

        // Act
        var apply = await Fixture.RunClientScriptAsync(database, sql, TestContext.Current.CancellationToken);
        var afterApply = await PostgreSqlConvergenceMigrationDatabaseVerifier.FindViolationsAsync(
            database,
            TestContext.Current.CancellationToken);

        var replay = await Fixture.RunClientScriptAsync(database, sql, TestContext.Current.CancellationToken);
        var afterReplay = await PostgreSqlConvergenceMigrationDatabaseVerifier.FindViolationsAsync(
            database,
            TestContext.Current.CancellationToken);

        // Assert
        Assert.True(apply.ExitCode == 0, apply.Output);
        Assert.Empty(afterApply);
        Assert.True(replay.ExitCode == 0, replay.Output);
        Assert.Empty(afterReplay);
    }

    /// <summary>The migration bundle applies the migration, and a second run changes nothing.</summary>
    [Fact]
    public async Task BundleAppliesAndReplaysTheConvergenceMigration()
    {
        // Arrange
        var run = await _artifacts.GetRunAsync(Fixture, TestContext.Current.CancellationToken);
        var build = Assert.IsType<TestProcessResult>(run.FixedBundleBuild);
        var database = await CreateDatabaseAsync(TestContext.Current.CancellationToken);

        // Act
        var apply = await run.RunBundleAsync(run.FixedBundle, database, TestContext.Current.CancellationToken);
        var afterApply = await PostgreSqlConvergenceMigrationDatabaseVerifier.FindViolationsAsync(
            database,
            TestContext.Current.CancellationToken);

        var replay = await run.RunBundleAsync(run.FixedBundle, database, TestContext.Current.CancellationToken);
        var afterReplay = await PostgreSqlConvergenceMigrationDatabaseVerifier.FindViolationsAsync(
            database,
            TestContext.Current.CancellationToken);

        // Assert
        Assert.True(build.ExitCode == 0, build.Output);
        Assert.True(apply.ExitCode == 0, apply.Output);
        Assert.Empty(afterApply);
        Assert.True(replay.ExitCode == 0, replay.Output);
        Assert.Empty(afterReplay);
    }
}
