namespace Doka.EntityFrameworkCore.SafeMigrations.MySql.Tests;

/// <summary>Verifies that a scaffolded change of model-managed data applies, rolls back and replays.</summary>
[Collection(MySqlEfToolingTestGroup.Name)]
public sealed class MySqlEfToolingDataTransitionTests : MySqlIntegrationTestBase
{
    private readonly MySqlEfToolingArtifacts _artifacts;

    /// <summary>Receives the server and the products of the shared tools run.</summary>
    /// <param name="fixture">The shared database server.</param>
    /// <param name="artifacts">The shared tooling artifacts.</param>
    public MySqlEfToolingDataTransitionTests(
        MySqlEngineContainerFixture fixture,
        MySqlEfToolingArtifacts artifacts
    ) : base(fixture)
    {
        _artifacts = artifacts;
    }

    /// <summary>The strict transition applies, rolls back to its baseline, applies again and replays.</summary>
    [Fact]
    public async Task StrictDataTransitionAppliesRollsBackAndReplays()
    {
        // Arrange
        var run = await _artifacts.GetRunAsync(Fixture, TestContext.Current.CancellationToken);
        var generated = run.Generated["Strict"];
        var database = await CreateDatabaseAsync(TestContext.Current.CancellationToken);
        List<string> states = [];

        // Act
        foreach (var target in (string?[])[null, generated.TransitionBaselineName, null, null])
        {
            var update = await UpdateAsync(run, generated, database, target, TestContext.Current.CancellationToken);
            states.Add(
                update.ExitCode == 0
                    ? await MySqlToolingDatabaseState.ReadTransitionAsync(
                        database,
                        TestContext.Current.CancellationToken)
                    : update.Output);
        }

        // Assert
        Assert.Equal(
            [
                MySqlToolingDatabaseState.TransitionTarget,
                MySqlToolingDatabaseState.TransitionSource,
                MySqlToolingDatabaseState.TransitionTarget,
                MySqlToolingDatabaseState.TransitionTarget,
            ],
            states);
    }

    /// <summary>The legacy transition applies and replays.</summary>
    [Fact]
    public async Task LegacyDataTransitionAppliesAndReplays()
    {
        // Arrange
        var run = await _artifacts.GetRunAsync(Fixture, TestContext.Current.CancellationToken);
        var generated = run.Generated["Legacy"];
        var database = await CreateDatabaseAsync(TestContext.Current.CancellationToken);
        List<string> states = [];

        // Act
        foreach (var target in (string?[])[null, null])
        {
            var update = await UpdateAsync(run, generated, database, target, TestContext.Current.CancellationToken);
            states.Add(
                update.ExitCode == 0
                    ? await MySqlToolingDatabaseState.ReadTransitionAsync(
                        database,
                        TestContext.Current.CancellationToken)
                    : update.Output);
        }

        // Assert
        Assert.Equal(
            [MySqlToolingDatabaseState.TransitionTarget, MySqlToolingDatabaseState.TransitionTarget],
            states);
    }

    /// <summary>The legacy transition refuses to roll back and leaves data and model at the target state.</summary>
    [Fact]
    public async Task LegacyDataTransitionRefusesToRollBack()
    {
        // Arrange
        var run = await _artifacts.GetRunAsync(Fixture, TestContext.Current.CancellationToken);
        var generated = run.Generated["Legacy"];
        var database = await CreateDatabaseAsync(TestContext.Current.CancellationToken);
        EfToolingWorkspace.RequireSuccess(
            await UpdateAsync(run, generated, database, target: null, TestContext.Current.CancellationToken),
            "update Legacy");

        // Act
        var rollback = await UpdateAsync(
            run,
            generated,
            database,
            generated.TransitionBaselineName,
            TestContext.Current.CancellationToken);

        var state = await MySqlToolingDatabaseState.ReadTransitionAsync(
            database,
            TestContext.Current.CancellationToken);

        // Assert
        Assert.NotEqual(0, rollback.ExitCode);
        Assert.Equal(MySqlToolingDatabaseState.TransitionTarget, state);
    }

    private static Task<TestProcessResult> UpdateAsync(
        EfToolingRun run,
        EfToolingGeneratedMode generated,
        string database,
        string? target,
        CancellationToken cancellationToken
    ) => run.RunEfAsync(
        target is null
            ? ["database", "update", .. run.ContextArguments(generated.TransitionContext)]
            : ["database", "update", target, .. run.ContextArguments(generated.TransitionContext)],
        database,
        "target",
        ownershipState: null,
        cancellationToken);
}
