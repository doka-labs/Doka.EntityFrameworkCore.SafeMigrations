namespace Doka.EntityFrameworkCore.SafeMigrations.Sqlite.Tests;

/// <summary>Verifies that the EF Core tools and a migration bundle create, apply and replay the migrations.</summary>
[Collection(SqliteEfToolingTestGroup.Name)]
public sealed class SqliteEfToolingDeploymentTests
{
    private readonly SqliteEfToolingArtifacts _artifacts;

    /// <summary>Receives the products of the shared tools run.</summary>
    /// <param name="artifacts">The shared tooling artifacts.</param>
    public SqliteEfToolingDeploymentTests(
        SqliteEfToolingArtifacts artifacts
    )
    {
        _artifacts = artifacts;
    }

    /// <summary>Supplies both scaffolding modes.</summary>
    public static TheoryData<string> Modes => [.. SqliteEfToolingRun.Modes];

    /// <summary><c>database update</c> creates the missing database file, applies and replays to the target state.</summary>
    /// <param name="mode">The scaffolding mode.</param>
    [Theory]
    [MemberData(nameof(Modes))]
    public async Task DatabaseUpdateCreatesAppliesAndReplays(
        string mode
    )
    {
        // Arrange
        var run = await _artifacts.GetRunAsync(TestContext.Current.CancellationToken);
        var updates = run.DatabaseUpdates[mode];

        // Act
        var violation = VerifyTargetState(run, mode, run.CliDatabases[mode]);

        // Assert
        Assert.All(updates, static update => Assert.True(update.ExitCode == 0, update.Output));
        Assert.Null(violation);
    }

    /// <summary>The tools build a migration bundle for the context.</summary>
    /// <param name="mode">The scaffolding mode.</param>
    [Theory]
    [MemberData(nameof(Modes))]
    public async Task BundleIsProduced(
        string mode
    )
    {
        // Arrange
        var run = await _artifacts.GetRunAsync(TestContext.Current.CancellationToken);

        // Act
        var build = run.BundleBuilds[mode];

        // Assert
        Assert.True(build.ExitCode == 0, build.Output);
        Assert.True(File.Exists(run.Bundles[mode]), run.Bundles[mode]);
    }

    /// <summary>The bundle creates the missing database file, applies and replays to the target state.</summary>
    /// <param name="mode">The scaffolding mode.</param>
    [Theory]
    [MemberData(nameof(Modes))]
    public async Task BundleCreatesAppliesAndReplays(
        string mode
    )
    {
        // Arrange
        var run = await _artifacts.GetRunAsync(TestContext.Current.CancellationToken);
        var runs = run.BundleRuns[mode];

        // Act
        var violation = VerifyTargetState(run, mode, run.BundleDatabases[mode]);

        // Assert
        Assert.All(runs, static bundleRun => Assert.True(bundleRun.ExitCode == 0, bundleRun.Output));
        Assert.Null(violation);
    }

    /// <summary>The readback opens an existing file only; a missing database is rejected, not created.</summary>
    [Fact]
    public async Task MissingDatabaseFileIsRejectedInsteadOfCreated()
    {
        // Arrange
        var run = await _artifacts.GetRunAsync(TestContext.Current.CancellationToken);
        var missing = run.CliDatabases["Strict"] + ".missing";

        // Act
        var violation = VerifyTargetState(run, "Strict", missing);

        // Assert
        Assert.IsType<SqliteException>(violation);
        Assert.False(File.Exists(missing));
    }

    private static Exception? VerifyTargetState(
        SqliteEfToolingRun run,
        string mode,
        string databaseFile
    )
    {
        // WHY: ReadWrite opens an existing file only, so a tool that created nothing cannot pass through an
        // empty database made by the readback itself.
        var connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = databaseFile,
            Mode = SqliteOpenMode.ReadWrite,
            ForeignKeys = true,
            Pooling = false,
        }.ConnectionString;

        return Record.Exception(() =>
        {
            using var connection = new SqliteConnection(connectionString);
            connection.Open();
            ToolingDatabaseVerifier.Verify(
                connection,
                EfToolingWorkspace.MigrationId(run.InitialMigrations[mode]),
                EfToolingWorkspace.MigrationId(run.TransitionMigrations[mode]));
        });
    }
}
