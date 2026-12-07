namespace Doka.EntityFrameworkCore.SafeMigrations.SqlServer.Tests;

/// <summary>Verifies what the EF Core tools scaffold, script and bundle for the SQL Server tooling contexts.</summary>
/// <remarks>These checks need no server, so they run on every host.</remarks>
[Collection(SqlServerEfToolingTestGroup.Name)]
public sealed class SqlServerEfToolingScaffoldingTests
{
    private static readonly ScaffoldedSourceExpectation s_modelContent = new(
        [
            "migrationBuilder.EnsureModelManagedDataFromModel(",
            "includedColumns: [\"DisplayName\"]",
            "scaffolding_generated_nodes",
            "HasDescendants",
            "CASE WHEN",
            "ck_scaffolding_generated_bounds",
        ],

        // WHY: The included columns are consumed by the scaffolder; the provider annotation left on the
        // operation would be applied a second time.
        ["migrationBuilder.CreateTable(", "\"SqlServer:Include\""]);

    private static readonly ScaffoldedSourceExpectation s_strictTables = new(
        ["migrationBuilder.CreateTableIfNotExists(", "migrationBuilder.DropTableIfExists("],
        []);

    private static readonly ScaffoldedSourceExpectation s_legacyConvergence = new(
        ["migrationBuilder.ConvergeTableFromModel(", "SafeMigrationPolicy.RepairIfSafe"],
        ["migrationBuilder.DropTableIfExists("]);

    private readonly SqlServerEfToolingArtifacts _artifacts;

    /// <summary>Receives the products of the shared tools run.</summary>
    /// <param name="artifacts">The shared tooling artifacts.</param>
    public SqlServerEfToolingScaffoldingTests(
        SqlServerEfToolingArtifacts artifacts
    )
    {
        _artifacts = artifacts;
    }

    /// <summary>Supplies both scaffolding modes.</summary>
    public static TheoryData<string> Modes => [.. SqlServerEfToolingRun.Modes];

    /// <summary>Supplies both scaffolding modes with each form of a migration script.</summary>
    public static TheoryData<string, string> ModesAndVariants => new(
        SqlServerEfToolingRun.Modes.SelectMany(static mode
            => SqlServerEfToolingRun.ScriptVariants.Select(variant => (mode, variant))));

    /// <summary>The tools scaffold the strict and the legacy migration.</summary>
    [Fact]
    public async Task EfCliScaffoldsStrictAndLegacyMigrations()
    {
        // Arrange
        var run = await _artifacts.GetRunAsync(TestContext.Current.CancellationToken);

        // Act
        var files = SqlServerEfToolingRun
            .Modes
            .Select(mode => run.Generated[mode].Migration)
            .ToArray();

        // Assert
        Assert.Equal(
            2,
            files
                .Distinct(StringComparer.Ordinal)
                .Count());

        Assert.All(files, static file => Assert.True(File.Exists(file), file));
    }

    /// <summary>The migration keeps model-managed data, included columns and the generated expression.</summary>
    /// <param name="mode">The scaffolding mode.</param>
    [Theory]
    [MemberData(nameof(Modes))]
    public async Task ScaffoldedMigrationKeepsModelDataIncludedColumnsAndGeneratedExpressions(
        string mode
    )
    {
        // Arrange
        var run = await _artifacts.GetRunAsync(TestContext.Current.CancellationToken);

        // Act
        var violations = await FindViolationsAsync(
            run.Generated[mode].Migration,
            s_modelContent,
            TestContext.Current.CancellationToken);

        // Assert
        Assert.Empty(violations);
    }

    /// <summary>The strict migration creates and drops its tables with the safe operations.</summary>
    [Fact]
    public async Task StrictMigrationCreatesAndDropsTablesSafely()
    {
        // Arrange
        var run = await _artifacts.GetRunAsync(TestContext.Current.CancellationToken);

        // Act
        var violations = await FindViolationsAsync(
            run.Generated["strict"].Migration,
            s_strictTables,
            TestContext.Current.CancellationToken);

        // Assert
        Assert.Empty(violations);
    }

    /// <summary>The legacy migration converges its tables and its rollback does not drop them.</summary>
    [Fact]
    public async Task LegacyMigrationConvergesWithoutDroppingTheTable()
    {
        // Arrange
        var run = await _artifacts.GetRunAsync(TestContext.Current.CancellationToken);

        // Act
        var violations = await FindViolationsAsync(
            run.Generated["legacy"].Migration,
            s_legacyConvergence,
            TestContext.Current.CancellationToken);

        // Assert
        Assert.Empty(violations);
    }

    /// <summary>Both scaffolded migrations are part of the assembly the workspace built afterwards.</summary>
    [Fact]
    public async Task ScaffoldedMigrationsCompileWithTheTestProject()
    {
        // Arrange
        var run = await _artifacts.GetRunAsync(TestContext.Current.CancellationToken);
        var assembly = ScaffoldedMigrationAssembly.PathOf(run.WorkspaceRoot, SqlServerEfToolingRun.ProjectName);

        // Act
        var operationCounts = SqlServerEfToolingRun
            .Modes
            .Select(mode => ScaffoldedMigrationAssembly
                .ReadUpOperations(
                    assembly,
                    run.Generated[mode].MigrationName,
                    "Microsoft.EntityFrameworkCore.SqlServer")
                .Count)
            .ToArray();

        // Assert
        Assert.Equal(2, operationCounts.Length);
        Assert.All(operationCounts, static count => Assert.NotEqual(0, count));
    }

    /// <summary>The tools write both script forms, and the idempotent one guards its statements.</summary>
    /// <param name="mode">The scaffolding mode.</param>
    /// <param name="variant">The form of the script.</param>
    [Theory]
    [MemberData(nameof(ModesAndVariants))]
    public async Task MigrationScriptsAreProducedAndTheIdempotentOneIsGuarded(
        string mode,
        string variant
    )
    {
        // Arrange
        var run = await _artifacts.GetRunAsync(TestContext.Current.CancellationToken);
        var script = run
            .Generated[mode]
            .Scripts[variant];

        // Act
        var sql = File.Exists(script.File)
            ? await File.ReadAllTextAsync(script.File, TestContext.Current.CancellationToken)
            : string.Empty;

        // Assert
        Assert.True(script.Generation.ExitCode == 0, script.Generation.Output);
        Assert.NotEqual(string.Empty, sql);
        Assert.True(
            variant != "idempotent" || sql.Contains("IF NOT EXISTS", StringComparison.Ordinal),
            "The idempotent script guards no statement with the migration history.");
    }

    /// <summary>The tools build a migration bundle for each mode.</summary>
    /// <param name="mode">The scaffolding mode.</param>
    [Theory]
    [MemberData(nameof(Modes))]
    public async Task MigrationBundleIsBuilt(
        string mode
    )
    {
        // Arrange
        var run = await _artifacts.GetRunAsync(TestContext.Current.CancellationToken);
        var generated = run.Generated[mode];

        // Act
        var build = Assert.IsType<TestProcessResult>(generated.BundleBuild);

        // Assert
        Assert.True(build.ExitCode == 0, build.Output);
        Assert.True(File.Exists(generated.Bundle), generated.Bundle);
    }

    /// <summary>The tools work in a copy; the checked-out tree is the same before the run and now.</summary>
    [Fact]
    public async Task ToolingLeavesTheSourceTreeUnchanged()
    {
        // Arrange
        var run = await _artifacts.GetRunAsync(TestContext.Current.CancellationToken);

        // Act
        var now = await EfToolingWorkspace.ReadSourceTreeStateAsync(
            EfToolingWorkspace.FindRepositoryRoot(),
            TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(run.SourceTreeBefore, now);
    }

    private static async Task<IReadOnlyList<string>> FindViolationsAsync(
        string file,
        ScaffoldedSourceExpectation expectation,
        CancellationToken cancellationToken
    ) => ScaffoldedSourceContract.FindViolations(await File.ReadAllTextAsync(file, cancellationToken), expectation);
}
