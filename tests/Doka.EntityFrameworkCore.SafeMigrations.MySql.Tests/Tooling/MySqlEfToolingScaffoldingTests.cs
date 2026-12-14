namespace Doka.EntityFrameworkCore.SafeMigrations.MySql.Tests;

/// <summary>Verifies what <c>dotnet ef migrations add</c> scaffolds for the MySQL tooling contexts.</summary>
[Collection(MySqlEfToolingTestGroup.Name)]
public sealed class MySqlEfToolingScaffoldingTests : MySqlIntegrationTestBase
{
    /// <summary>The rule for the current-database schema and the index prefixes of the MySQL adapter.</summary>
    private static readonly ScaffoldedSourceExpectation s_schemaAndIndexPrefixes = new(
        ["migrationBuilder.EnsureSchemaExists(", "prefixLengths: [0, 64]"],

        // WHY: The index prefix annotation is consumed by the scaffolder; left on the operation it would be
        // applied a second time.
        ["migrationBuilder.EnsureSchema(", "Doka:MySql:IndexPrefixLength"]);

    private readonly MySqlEfToolingArtifacts _artifacts;

    /// <summary>Receives the server and the products of the shared tools run.</summary>
    /// <param name="fixture">The shared database server.</param>
    /// <param name="artifacts">The shared tooling artifacts.</param>
    public MySqlEfToolingScaffoldingTests(
        MySqlEngineContainerFixture fixture,
        MySqlEfToolingArtifacts artifacts
    ) : base(fixture)
    {
        _artifacts = artifacts;
    }

    /// <summary>Supplies both scaffolding modes.</summary>
    public static TheoryData<string> Modes => [.. EfToolingRun.Modes];

    /// <summary>Supplies both ownership lineages with both of their migrations.</summary>
    public static TheoryData<string, string> OwnershipMigrations => new()
    {
        { "Core", "Baseline" },
        { "Core", "Transition" },
        { "Custom", "Baseline" },
        { "Custom", "Transition" },
    };

    /// <summary>The tools scaffold all ten migrations, and each ownership migration lands in its own project.</summary>
    [Fact]
    public async Task EfCliScaffoldsEveryProbeMigrationIntoItsTargetProject()
    {
        // Arrange
        var run = await _artifacts.GetRunAsync(Fixture, TestContext.Current.CancellationToken);
        var expected = EfToolingRun
            .Modes
            .Select(mode => run.Generated[mode])
            .SelectMany(static generated => (string[])
            [
                generated.InitialMigration,
                generated.Snapshot,
                generated.TransitionBaseline,
                generated.TransitionProbe,
            ])
            .Concat(run.Ownership.Values)
            .ToArray();

        // Act
        var ownershipMigrations = Directory
            .EnumerateFiles(run.WorkspaceRoot, "*_C*Ownership*.cs", SearchOption.AllDirectories)
            .Where(static file => !file.EndsWith(".Designer.cs", StringComparison.Ordinal))
            .Select(file => Path
                .GetRelativePath(run.WorkspaceRoot, file)
                .Replace('\\', '/'))
            .Order(StringComparer.Ordinal)
            .ToArray();

        // Assert
        Assert.Equal(
            14,
            expected
                .Distinct(StringComparer.Ordinal)
                .Count());

        Assert.All(expected, static file => Assert.True(File.Exists(file), file));
        Assert.Equal(4, ownershipMigrations.Length);
        Assert.All(
            ownershipMigrations,
            file =>
            {
                // WHY: The target project decides where a migration goes, not the startup project.
                var lineage = Path
                    .GetFileName(file)
                    .Contains("_Core", StringComparison.Ordinal)
                    ? "Core"
                    : "Custom";

                Assert.StartsWith(
                    EfToolingRun.OwnershipDirectory(lineage) + "Migrations/" + run.Engine + "/",
                    file,
                    StringComparison.Ordinal);
            });
    }

    /// <summary>A migration of an ownership lineage touches only the tables of its own lineage.</summary>
    /// <param name="lineage">The ownership lineage.</param>
    /// <param name="kind">The migration of the lineage.</param>
    [Theory]
    [MemberData(nameof(OwnershipMigrations))]
    public async Task OwnershipMigrationsContainOnlyOperationsOfTheirLineage(
        string lineage,
        string kind
    )
    {
        // Arrange
        var run = await _artifacts.GetRunAsync(Fixture, TestContext.Current.CancellationToken);
        var expectation = lineage == "Core"
            ? ScaffoldedSourceExpectations.CoreOwnershipMigration
            : ScaffoldedSourceExpectations.CustomOwnershipMigration;

        // Act
        var violations = await FindViolationsAsync(
            run.Ownership[(lineage, kind)],
            expectation,
            TestContext.Current.CancellationToken);

        // Assert
        Assert.Empty(violations);
    }

    /// <summary>The custom snapshot keeps the inherited Core table as metadata excluded from migrations.</summary>
    [Fact]
    public async Task CustomOwnershipSnapshotKeepsInheritedMetadata()
    {
        // Arrange
        var run = await _artifacts.GetRunAsync(Fixture, TestContext.Current.CancellationToken);

        // Act
        var violations = await FindViolationsAsync(
            run.Ownership[("Custom", "Snapshot")],
            ScaffoldedSourceExpectations.CustomOwnershipSnapshot,
            TestContext.Current.CancellationToken);

        // Assert
        Assert.Empty(violations);
    }

    /// <summary>The strict initial migration creates and drops its tables with the safe operations only.</summary>
    [Fact]
    public async Task StrictInitialMigrationUsesSafeTableOperations()
    {
        // Arrange
        var run = await _artifacts.GetRunAsync(Fixture, TestContext.Current.CancellationToken);

        // Act
        var violations = await FindViolationsAsync(
            run.Generated["Strict"].InitialMigration,
            ScaffoldedSourceExpectations.StrictInitialTables,
            TestContext.Current.CancellationToken);

        // Assert
        Assert.Empty(violations);
    }

    /// <summary>The legacy initial migration converges its tables and refuses a destructive rollback.</summary>
    [Fact]
    public async Task LegacyInitialMigrationConvergesWithoutDestructiveRollback()
    {
        // Arrange
        var run = await _artifacts.GetRunAsync(Fixture, TestContext.Current.CancellationToken);

        // Act
        var violations = await FindViolationsAsync(
            run.Generated["Legacy"].InitialMigration,
            ScaffoldedSourceExpectations.LegacyInitialConvergence,
            TestContext.Current.CancellationToken);

        // Assert
        Assert.Empty(violations);
    }

    /// <summary>The snapshot keeps both discriminator hierarchies with their stored values.</summary>
    /// <param name="mode">The scaffolding mode.</param>
    [Theory]
    [MemberData(nameof(Modes))]
    public async Task ScaffoldingSnapshotsKeepDiscriminatorMetadata(
        string mode
    )
    {
        // Arrange
        var run = await _artifacts.GetRunAsync(Fixture, TestContext.Current.CancellationToken);

        // Act
        var violations = await FindViolationsAsync(
            run.Generated[mode].Snapshot,
            ScaffoldedSourceExpectations.DiscriminatorSnapshot,
            TestContext.Current.CancellationToken);

        // Assert
        Assert.Empty(violations);
    }

    /// <summary>Members the source model ignores appear in no source scaffolded from that model.</summary>
    /// <param name="mode">The scaffolding mode.</param>
    [Theory]
    [MemberData(nameof(Modes))]
    public async Task IgnoredModelMembersDoNotLeakIntoScaffoldedSource(
        string mode
    )
    {
        // Arrange
        var run = await _artifacts.GetRunAsync(Fixture, TestContext.Current.CancellationToken);
        var generated = run.Generated[mode];

        // Act
        var initial = await FindViolationsAsync(
            generated.InitialMigration,
            ScaffoldedSourceExpectations.IgnoredTransitionMembers,
            TestContext.Current.CancellationToken);

        var baseline = await FindViolationsAsync(
            generated.TransitionBaseline,
            ScaffoldedSourceExpectations.IgnoredTransitionMembers,
            TestContext.Current.CancellationToken);

        // Assert
        Assert.Empty(initial);
        Assert.Empty(baseline);
    }

    /// <summary>The data transition uses the model-managed data and safe column operations, imported once.</summary>
    /// <param name="mode">The scaffolding mode.</param>
    [Theory]
    [MemberData(nameof(Modes))]
    public async Task DataTransitionMigrationUsesModelManagedOperations(
        string mode
    )
    {
        // Arrange
        var run = await _artifacts.GetRunAsync(Fixture, TestContext.Current.CancellationToken);

        // Act
        var violations = await FindViolationsAsync(
            run.Generated[mode].TransitionProbe,
            ScaffoldedSourceExpectations.DataTransition,
            TestContext.Current.CancellationToken);

        // Assert
        Assert.Empty(violations);
    }

    /// <summary>The rollback of the legacy data transition is rejected in the scaffolded source itself.</summary>
    [Fact]
    public async Task LegacyDataTransitionRejectsRollbackInSource()
    {
        // Arrange
        var run = await _artifacts.GetRunAsync(Fixture, TestContext.Current.CancellationToken);

        // Act
        var violations = await FindViolationsAsync(
            run.Generated["Legacy"].TransitionProbe,
            ScaffoldedSourceExpectations.LegacyRollbackRejection,
            TestContext.Current.CancellationToken);

        // Assert
        Assert.Empty(violations);
    }

    /// <summary>The initial migration carries the generated column, both hierarchies and safe constraints.</summary>
    /// <param name="mode">The scaffolding mode.</param>
    [Theory]
    [MemberData(nameof(Modes))]
    public async Task InitialMigrationCarriesGeneratedExpressionHierarchyAndSafeConstraints(
        string mode
    )
    {
        // Arrange
        var run = await _artifacts.GetRunAsync(Fixture, TestContext.Current.CancellationToken);

        // Act
        var violations = await FindViolationsAsync(
            run.Generated[mode].InitialMigration,
            ScaffoldedSourceExpectations.InitialModelContent(mySql: true),
            TestContext.Current.CancellationToken);

        // Assert
        Assert.Empty(violations);
    }

    /// <summary>The initial migration source passes the analyzers and keeps the identity strategy of the provider.</summary>
    /// <param name="mode">The scaffolding mode.</param>
    [Theory]
    [MemberData(nameof(Modes))]
    public async Task InitialMigrationSourceIsAnalyzerCompatibleAndKeepsProviderIdentity(
        string mode
    )
    {
        // Arrange
        var run = await _artifacts.GetRunAsync(Fixture, TestContext.Current.CancellationToken);

        // Act
        var violations = await FindViolationsAsync(
            run.Generated[mode].InitialMigration,
            ScaffoldedSourceExpectations.InitialSourceForm(mySql: true),
            TestContext.Current.CancellationToken);

        // Assert
        Assert.Empty(violations);
    }

    /// <summary>The initial migration ensures the current database as schema and renders the index prefixes.</summary>
    /// <param name="mode">The scaffolding mode.</param>
    [Theory]
    [MemberData(nameof(Modes))]
    public async Task InitialMigrationQualifiesTheCurrentDatabaseAndProjectsIndexPrefixes(
        string mode
    )
    {
        // Arrange
        var run = await _artifacts.GetRunAsync(Fixture, TestContext.Current.CancellationToken);

        // Act
        var violations = await FindViolationsAsync(
            run.Generated[mode].InitialMigration,
            s_schemaAndIndexPrefixes,
            TestContext.Current.CancellationToken);

        // Assert
        Assert.Empty(violations);
    }

    /// <summary>Every scaffolded migration is part of the assemblies the workspace built afterwards.</summary>
    [Fact]
    public async Task ScaffoldedMigrationsCompileWithTheTestProject()
    {
        // Arrange
        var run = await _artifacts.GetRunAsync(Fixture, TestContext.Current.CancellationToken);
        var testAssembly = ScaffoldedMigrationAssembly.PathOf(run.WorkspaceRoot, run.ProjectName);
        var migrations = EfToolingRun
            .Modes
            .SelectMany(mode => (string[])
            [
                mode + "ScaffoldingProbe",
                mode + "DataTransitionBaseline",
                mode + "DataTransitionProbe",
            ])
            .Select(name => (Assembly: testAssembly, Name: name))
            .Concat(
                from lineage in (string[])["Core", "Custom"]
                from kind in (string[])["Baseline", "Transition"]
                select (
                    Assembly: ScaffoldedMigrationAssembly.PathOf(
                        run.WorkspaceRoot,
                        EfToolingRun.OwnershipProjectName(lineage)), Name: lineage + "Ownership" + kind))
            .ToArray();

        // Act
        var operationCounts = migrations
            .Select(static migration => ScaffoldedMigrationAssembly.ReadUpOperations(
                    migration.Assembly,
                    migration.Name,
                    "Doka.EntityFrameworkCore.MySql")
                .Count)
            .ToArray();

        // Assert
        Assert.Equal(10, operationCounts.Length);
        Assert.All(operationCounts, static count => Assert.NotEqual(0, count));
    }

    /// <summary>The tools work in a copy; the checked-out tree is the same before the run and now.</summary>
    [Fact]
    public async Task ToolingLeavesTheSourceTreeUnchanged()
    {
        // Arrange
        var run = await _artifacts.GetRunAsync(Fixture, TestContext.Current.CancellationToken);

        // Act
        var now = await EfToolingWorkspace.ReadSourceTreeStateAsync(
            EfToolingCommand.FindRepositoryRoot(),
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
