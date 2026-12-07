namespace Doka.EntityFrameworkCore.SafeMigrations.Sqlite.Tests;

/// <summary>Verifies what <c>dotnet ef migrations add</c> scaffolds for the SQLite tooling contexts.</summary>
[Collection(SqliteEfToolingTestGroup.Name)]
public sealed partial class SqliteEfToolingScaffoldingTests
{
    private readonly SqliteEfToolingArtifacts _artifacts;

    /// <summary>Receives the products of the shared tools run.</summary>
    /// <param name="artifacts">The shared tooling artifacts.</param>
    public SqliteEfToolingScaffoldingTests(
        SqliteEfToolingArtifacts artifacts
    )
    {
        _artifacts = artifacts;
    }

    /// <summary>Supplies both scaffolding modes.</summary>
    public static TheoryData<string> Modes => [.. SqliteEfToolingRun.Modes];

    /// <summary>The tools scaffold an initial migration and a column transition for both contexts.</summary>
    [Fact]
    public async Task EfCliScaffoldsInitialAndTransitionMigrations()
    {
        // Arrange
        var run = await _artifacts.GetRunAsync(TestContext.Current.CancellationToken);

        // Act
        var files = SqliteEfToolingRun
            .Modes
            .SelectMany(mode => (string[])[run.InitialMigrations[mode], run.TransitionMigrations[mode]])
            .ToArray();

        // Assert
        Assert.Equal(
            4,
            files
                .Distinct(StringComparer.Ordinal)
                .Count());

        Assert.All(files, static file => Assert.True(File.Exists(file), file));
    }

    /// <summary>The column transition uses the safe column operations, each indented as a statement of Up.</summary>
    /// <param name="mode">The scaffolding mode.</param>
    [Theory]
    [MemberData(nameof(Modes))]
    public async Task ColumnTransitionUsesSafeColumnOperationsWithCanonicalIndentation(
        string mode
    )
    {
        // Arrange
        var run = await _artifacts.GetRunAsync(TestContext.Current.CancellationToken);

        // Act
        var source = await File.ReadAllTextAsync(run.TransitionMigrations[mode], TestContext.Current.CancellationToken);

        // Assert
        Assert.Matches(FirstOperationWithCanonicalIndentation(), source);
        Assert.Contains("migrationBuilder.AddColumnIfNotExistsFromModel(", source, StringComparison.Ordinal);
        Assert.Contains("migrationBuilder.DropColumnIfExists(", source, StringComparison.Ordinal);
        Assert.Contains("migrationBuilder.RenameColumnIfExists(", source, StringComparison.Ordinal);
    }

    /// <summary>The strict initial migration creates its tables and model-managed data with safe operations.</summary>
    [Fact]
    public async Task StrictInitialMigrationCreatesTablesAndModelManagedDataSafely()
    {
        // Arrange
        var run = await _artifacts.GetRunAsync(TestContext.Current.CancellationToken);

        // Act
        var source = await File.ReadAllTextAsync(
            run.InitialMigrations["Strict"],
            TestContext.Current.CancellationToken);

        // Assert
        Assert.Contains("migrationBuilder.CreateTableIfNotExists(", source, StringComparison.Ordinal);
        Assert.Contains("migrationBuilder.EnsureModelManagedDataFromModel(", source, StringComparison.Ordinal);
        Assert.Contains("using Doka.EntityFrameworkCore.SafeMigrations;", source, StringComparison.Ordinal);
        Assert.DoesNotContain("migrationBuilder.ConvergeTableFromModel(", source, StringComparison.Ordinal);
    }

    /// <summary>The legacy initial migration converges its tables and model-managed data with safe operations.</summary>
    [Fact]
    public async Task LegacyInitialMigrationConvergesTablesAndModelManagedDataSafely()
    {
        // Arrange
        var run = await _artifacts.GetRunAsync(TestContext.Current.CancellationToken);

        // Act
        var source = await File.ReadAllTextAsync(
            run.InitialMigrations["Legacy"],
            TestContext.Current.CancellationToken);

        // Assert
        Assert.Contains("migrationBuilder.ConvergeTableFromModel(", source, StringComparison.Ordinal);
        Assert.Contains("migrationBuilder.EnsureModelManagedDataFromModel(", source, StringComparison.Ordinal);
        Assert.Contains("using Doka.EntityFrameworkCore.SafeMigrations;", source, StringComparison.Ordinal);
        Assert.DoesNotContain("migrationBuilder.CreateTableIfNotExists(", source, StringComparison.Ordinal);
    }

    /// <summary>The initial migration carries the generated column, its expression and its check constraint.</summary>
    /// <param name="mode">The scaffolding mode.</param>
    [Theory]
    [MemberData(nameof(Modes))]
    public async Task InitialMigrationCarriesTheGeneratedExpressionContract(
        string mode
    )
    {
        // Arrange
        var run = await _artifacts.GetRunAsync(TestContext.Current.CancellationToken);

        // Act
        var source = await File.ReadAllTextAsync(run.InitialMigrations[mode], TestContext.Current.CancellationToken);

        // Assert
        Assert.Contains("scaffolding_generated_nodes", source, StringComparison.Ordinal);
        Assert.Contains("HasDescendants", source, StringComparison.Ordinal);
        Assert.Contains("CASE WHEN", source, StringComparison.Ordinal);
        Assert.Contains("ck_scaffolding_generated_bounds", source, StringComparison.Ordinal);
    }

    /// <summary>No scaffolded migration falls back to the plain EF Core table and data operations.</summary>
    /// <param name="mode">The scaffolding mode.</param>
    [Theory]
    [MemberData(nameof(Modes))]
    public async Task InitialMigrationNeverFallsBackToPlainEfOperations(
        string mode
    )
    {
        // Arrange
        var run = await _artifacts.GetRunAsync(TestContext.Current.CancellationToken);

        // Act
        var source = await File.ReadAllTextAsync(run.InitialMigrations[mode], TestContext.Current.CancellationToken);

        // Assert
        Assert.DoesNotContain("migrationBuilder.CreateTable(", source, StringComparison.Ordinal);
        Assert.DoesNotContain("migrationBuilder.InsertData(", source, StringComparison.Ordinal);
    }

    /// <summary>The tools work in a copy; the checked-out tree is the same before and after the run.</summary>
    [Fact]
    public async Task ToolingLeavesTheSourceTreeUnchanged()
    {
        // Arrange
        var run = await _artifacts.GetRunAsync(TestContext.Current.CancellationToken);

        // Act
        var after = run.SourceTreeAfter;

        // Assert
        Assert.Equal(run.SourceTreeBefore, after);
    }

    [GeneratedRegex(
        @"^        migrationBuilder\.DropColumnIfExists\(",
        RegexOptions.CultureInvariant | RegexOptions.Multiline)]
    private static partial Regex FirstOperationWithCanonicalIndentation();
}
