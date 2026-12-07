namespace Doka.EntityFrameworkCore.SafeMigrations.PostgreSql.Tests;

/// <summary>Verifies that the scaffolded initial migration reaches a database through every transport.</summary>
[Collection(PostgreSqlEfToolingTestGroup.Name)]
public sealed class PostgreSqlEfToolingGeneratedMigrationTests : PostgreSqlIntegrationTestBase
{
    private readonly PostgreSqlEfToolingArtifacts _artifacts;

    /// <summary>Receives the server and the products of the shared tools run.</summary>
    /// <param name="fixture">The shared database server.</param>
    /// <param name="artifacts">The shared tooling artifacts.</param>
    public PostgreSqlEfToolingGeneratedMigrationTests(
        PostgreSqlContainerFixture fixture,
        PostgreSqlEfToolingArtifacts artifacts
    ) : base(fixture)
    {
        _artifacts = artifacts;
    }

    /// <summary>Supplies both scaffolding modes.</summary>
    public static TheoryData<string> Modes => [.. EfToolingRun.Modes];

    /// <summary>Supplies both scaffolding modes with each form of a migration script.</summary>
    public static TheoryData<string, string> ModesAndVariants => new(
        EfToolingRun.Modes.SelectMany(static mode => EfToolingRun.ScriptVariants.Select(variant => (mode, variant))));

    /// <summary>Supplies both scaffolding modes with each script form that may run twice.</summary>
    public static TheoryData<string, string> ModesAndReplayableVariants => new(
        EfToolingRun.Modes.SelectMany(static mode => EfToolingRun
            .ScriptVariants
            .Skip(1)
            .Select(variant => (mode, variant))));

    /// <summary><c>dotnet ef database update</c> applies the migration, and a second call changes nothing.</summary>
    /// <param name="mode">The scaffolding mode.</param>
    [Theory]
    [MemberData(nameof(Modes))]
    public async Task DatabaseUpdateAppliesAndReplaysTheGeneratedMigration(
        string mode
    )
    {
        // Arrange
        var run = await _artifacts.GetRunAsync(Fixture, TestContext.Current.CancellationToken);
        var generated = run.Generated[mode];
        await Fixture.RecreateDatabaseAsync(generated.Database, TestContext.Current.CancellationToken);
        string[] update = ["database", "update", .. run.ContextArguments(generated.Context)];

        // Act
        var apply = await run.RunEfAsync(update, generated.Database, null, null, TestContext.Current.CancellationToken);
        var afterApply = await FindViolationsAsync(generated, TestContext.Current.CancellationToken);
        var replay = await run.RunEfAsync(
            update,
            generated.Database,
            null,
            null,
            TestContext.Current.CancellationToken);

        var afterReplay = await FindViolationsAsync(generated, TestContext.Current.CancellationToken);

        // Assert
        Assert.True(apply.ExitCode == 0, apply.Output);
        Assert.Empty(afterApply);
        Assert.True(replay.ExitCode == 0, replay.Output);
        Assert.Empty(afterReplay);
    }

    /// <summary>The tools write every form of the migration script.</summary>
    /// <param name="mode">The scaffolding mode.</param>
    /// <param name="variant">The form of the script.</param>
    [Theory]
    [MemberData(nameof(ModesAndVariants))]
    public async Task GeneratedMigrationScriptsAreProduced(
        string mode,
        string variant
    )
    {
        // Arrange
        var run = await _artifacts.GetRunAsync(Fixture, TestContext.Current.CancellationToken);

        // Act
        var script = run
            .Generated[mode]
            .Scripts[variant];

        // Assert
        Assert.True(script.Generation.ExitCode == 0, script.Generation.Output);
        Assert.True(File.Exists(script.File), script.File);
        Assert.NotEqual(0, new FileInfo(script.File).Length);
    }

    /// <summary>The migration bundle applies the migration, and a second run changes nothing.</summary>
    /// <param name="mode">The scaffolding mode.</param>
    [Theory]
    [MemberData(nameof(Modes))]
    public async Task BundleAppliesAndReplaysTheGeneratedMigration(
        string mode
    )
    {
        // Arrange
        var run = await _artifacts.GetRunAsync(Fixture, TestContext.Current.CancellationToken);
        var generated = run.Generated[mode];
        var build = Assert.IsType<TestProcessResult>(generated.BundleBuild);
        await Fixture.RecreateDatabaseAsync(generated.Database, TestContext.Current.CancellationToken);

        // Act
        var apply = await run.RunBundleAsync(
            generated.Bundle,
            generated.Database,
            TestContext.Current.CancellationToken);

        var afterApply = await FindViolationsAsync(generated, TestContext.Current.CancellationToken);
        var replay = await run.RunBundleAsync(
            generated.Bundle,
            generated.Database,
            TestContext.Current.CancellationToken);

        var afterReplay = await FindViolationsAsync(generated, TestContext.Current.CancellationToken);

        // Assert
        Assert.True(build.ExitCode == 0, build.Output);
        Assert.True(apply.ExitCode == 0, apply.Output);
        Assert.Empty(afterApply);
        Assert.True(replay.ExitCode == 0, replay.Output);
        Assert.Empty(afterReplay);
    }

    /// <summary>The server's own client applies the plain migration script to an empty database.</summary>
    /// <param name="mode">The scaffolding mode.</param>
    [Theory]
    [MemberData(nameof(Modes))]
    public async Task NormalScriptAppliesTheGeneratedMigrationOnce(
        string mode
    )
    {
        // Arrange
        var run = await _artifacts.GetRunAsync(Fixture, TestContext.Current.CancellationToken);
        var generated = run.Generated[mode];
        var sql = await File.ReadAllTextAsync(generated.Scripts["normal"].File, TestContext.Current.CancellationToken);
        await Fixture.RecreateDatabaseAsync(generated.Database, TestContext.Current.CancellationToken);

        // Act
        var client = await Fixture.RunClientScriptAsync(generated.Database, sql, TestContext.Current.CancellationToken);
        var violations = await FindViolationsAsync(generated, TestContext.Current.CancellationToken);

        // Assert
        Assert.True(client.ExitCode == 0, client.Output);
        Assert.Empty(violations);
    }

    /// <summary>The server's own client runs an idempotent script twice with the same result.</summary>
    /// <param name="mode">The scaffolding mode.</param>
    /// <param name="variant">The form of the script.</param>
    [Theory]
    [MemberData(nameof(ModesAndReplayableVariants))]
    public async Task IdempotentScriptAppliesTheGeneratedMigrationTwice(
        string mode,
        string variant
    )
    {
        // Arrange
        var run = await _artifacts.GetRunAsync(Fixture, TestContext.Current.CancellationToken);
        var generated = run.Generated[mode];
        var sql = await File.ReadAllTextAsync(generated.Scripts[variant].File, TestContext.Current.CancellationToken);
        await Fixture.RecreateDatabaseAsync(generated.Database, TestContext.Current.CancellationToken);

        // Act
        var apply = await Fixture.RunClientScriptAsync(generated.Database, sql, TestContext.Current.CancellationToken);
        var afterApply = await FindViolationsAsync(generated, TestContext.Current.CancellationToken);
        var replay = await Fixture.RunClientScriptAsync(generated.Database, sql, TestContext.Current.CancellationToken);
        var afterReplay = await FindViolationsAsync(generated, TestContext.Current.CancellationToken);

        // Assert
        Assert.True(apply.ExitCode == 0, apply.Output);
        Assert.Empty(afterApply);
        Assert.True(replay.ExitCode == 0, replay.Output);
        Assert.Empty(afterReplay);
    }

    private static Task<IReadOnlyList<string>> FindViolationsAsync(
        EfToolingGeneratedMode generated,
        CancellationToken cancellationToken
    ) => PostgreSqlGeneratedMigrationDatabaseVerifier.FindViolationsAsync(
        generated.Database,
        generated.MigrationId,
        generated.IndexName,
        cancellationToken);
}
