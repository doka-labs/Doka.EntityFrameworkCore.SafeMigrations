namespace Doka.EntityFrameworkCore.SafeMigrations.PackageConsumer.Tests;

/// <content>Checks what the EF Core tools scaffold in a consumer, or why they refuse.</content>
public sealed partial class PackageConsumerTests
{
    private const string SafeMigrationsImport = "using Doka.EntityFrameworkCore.SafeMigrations;";

    private static readonly ScaffoldedSourceExpectation s_safeSource = new(
        ["migrationBuilder.EnsureModelManagedDataFromModel(", SafeMigrationsImport],
        [
            "migrationBuilder.CreateTable(",
            "migrationBuilder.InsertData(",
            "migrationBuilder.UpdateData(",
            "migrationBuilder.DeleteData(",
            "new[] {",
        ])
    {
        FileScopedNamespace = true,
    };

    private static readonly ScaffoldedSourceExpectation s_convergingTables = new(
        [
            "migrationBuilder.ConvergeTableFromModel(",
            "policy: global::Doka.EntityFrameworkCore.SafeMigrations.SafeMigrationPolicy.RepairIfSafe",
            "IsActive = table.Column<bool>",
            "columns: [\"Id\", \"IsActive\", \"Name\"]",
            "throw new global::System.NotSupportedException(",
        ],
        ["migrationBuilder.DropTableIfExists("]);

    private static readonly ScaffoldedSourceExpectation s_createdTables = new(
        ["migrationBuilder.CreateTableIfNotExists(", "migrationBuilder.DropTableIfExists("],
        []);

    /// <summary>Without a design-time package the EF Core tools refuse and leave no source behind.</summary>
    /// <param name="provider">The database adapter of the consumer.</param>
    [Theory]
    [MemberData(nameof(Providers))]
    public async Task RuntimeOnlyConsumerCannotScaffoldAndLeavesNoSource(
        string provider
    )
    {
        // Arrange
        var packages = _packages;

        // Act
        var cell = await packages.GetCellAsync(
            provider,
            PackageConsumerProfile.None,
            TestContext.Current.CancellationToken);

        // Assert
        var scaffold = Assert.IsType<TestProcessResult>(cell.Scaffold);
        Assert.NotEqual(0, scaffold.ExitCode);
        Assert.Contains(
            "doesn't reference Microsoft.EntityFrameworkCore.Design",
            scaffold.Output,
            StringComparison.Ordinal);

        Assert.Empty(cell.ScaffoldedSources);
    }

    /// <summary>
    /// Without the build assets of the package, the plain EF Core design services are stopped before they
    /// write an unsafe migration.
    /// </summary>
    /// <param name="provider">The database adapter of the consumer.</param>
    [Theory]
    [MemberData(nameof(Providers))]
    public async Task ConsumerWithoutSafeBuildAssetsIsStoppedByTheDesignTimeGuard(
        string provider
    )
    {
        // Arrange
        var packages = _packages;

        // Act
        var cell = await packages.GetCellAsync(
            provider,
            PackageConsumerProfile.DesignWithoutSafeBuildAssets,
            TestContext.Current.CancellationToken);

        // Assert
        var scaffold = Assert.IsType<TestProcessResult>(cell.Scaffold);
        Assert.NotEqual(0, scaffold.ExitCode);
        Assert.Contains(
            "SafeMigrationDesignTimeServicesRequiredOperation",
            scaffold.Output,
            StringComparison.Ordinal);

        Assert.Empty(cell.ScaffoldedSources);
    }

    /// <summary>With a design-time package the tools scaffold a migration of safe operations only.</summary>
    /// <param name="provider">The database adapter of the consumer.</param>
    /// <param name="profile">The design-time profile of the consumer.</param>
    [Theory]
    [MemberData(nameof(DesignTimeCells))]
    public async Task DesignTimeConsumerScaffoldsSafeMigrations(
        string provider,
        string profile
    )
    {
        // Arrange
        var cell = await _packages.GetCellAsync(provider, profile, TestContext.Current.CancellationToken);
        var scaffold = Assert.IsType<TestProcessResult>(cell.Scaffold);
        var migration = Assert.IsType<string>(cell.Migration);

        // Act
        var source = await File.ReadAllTextAsync(migration, TestContext.Current.CancellationToken);
        var violations = ScaffoldedSourceContract
            .FindViolations(source, s_safeSource)
            .Concat(ScaffoldedSourceContract.FindViolations(source, TablesOf(provider)))
            .ToArray();

        // Assert
        Assert.True(scaffold.ExitCode == 0, scaffold.Output);
        Assert.Empty(violations);
    }

    /// <summary>The scaffolded migration compiles in the consumer under the release build rules.</summary>
    /// <param name="provider">The database adapter of the consumer.</param>
    /// <param name="profile">The design-time profile of the consumer.</param>
    [Theory]
    [MemberData(nameof(DesignTimeCells))]
    public async Task ScaffoldedMigrationCompilesInTheConsumer(
        string provider,
        string profile
    )
    {
        // Arrange
        var packages = _packages;

        // Act
        var cell = await packages.GetCellAsync(provider, profile, TestContext.Current.CancellationToken);

        // Assert
        var build = Assert.IsType<TestProcessResult>(cell.BuildAfterScaffold);
        Assert.True(build.ExitCode == 0, build.Output);
    }

    /// <summary>The design-time registration appears and disappears with the tooling reference.</summary>
    /// <param name="provider">The database adapter of the consumer.</param>
    /// <param name="profile">The design-time profile of the middle build.</param>
    [Theory]
    [MemberData(nameof(DesignTimeCells))]
    public async Task DesignTimeRegistrationFollowsTheToolingReferenceAcrossIncrementalBuilds(
        string provider,
        string profile
    )
    {
        // Arrange
        var expectation = new ScaffoldedSourceExpectation(
            [
                provider == "MySql"
                    ? "migrationBuilder.ConvergeTableFromModel("
                    : "migrationBuilder.CreateTableIfNotExists(",
                SafeMigrationsImport,
            ],
            ["migrationBuilder.CreateTable("]);

        // Act
        var consumer = await _packages.GetIncrementalAsync(provider, profile, TestContext.Current.CancellationToken);
        var failedSteps = consumer
            .Steps
            .Where(static step => step is not { Restore.ExitCode: 0, Build.ExitCode: 0, Run.ExitCode: 0 })
            .Select(static step => $"{step.Reference}: {(step.Run ?? step.Build ?? step.Restore).Output}")
            .ToArray();

        var source = consumer.Migration is { } migration
            ? await File.ReadAllTextAsync(migration, TestContext.Current.CancellationToken)
            : string.Empty;

        // Assert
        Assert.Empty(failedSteps);
        Assert.Equal([0, 1, 0], consumer.Steps.Select(static step => step.DesignReferenceCount));
        var scaffold = Assert.IsType<TestProcessResult>(consumer.Scaffold);
        Assert.True(scaffold.ExitCode == 0, scaffold.Output);
        Assert.Empty(ScaffoldedSourceContract.FindViolations(source, expectation));
    }

    /// <summary>
    /// The tools scaffold a safe migration into a project that has no design-time package, when another
    /// project starts them.
    /// </summary>
    [Fact]
    public async Task SplitMySqlConsumerScaffoldsIntoTheMigrationsProject()
    {
        // Arrange
        var expectation = new ScaffoldedSourceExpectation(
            ["migrationBuilder.ConvergeTableFromModel(", SafeMigrationsImport],
            ["migrationBuilder.CreateTable("]);

        // Act
        var consumer = await _packages.GetSplitAsync(TestContext.Current.CancellationToken);
        var source = consumer.Migration is { } migration
            ? await File.ReadAllTextAsync(migration, TestContext.Current.CancellationToken)
            : string.Empty;

        // Assert
        var scaffold = Assert.IsType<TestProcessResult>(consumer.Scaffold ?? consumer.Build ?? consumer.Restore);
        Assert.True(scaffold.ExitCode == 0, scaffold.Output);
        Assert.Empty(ScaffoldedSourceContract.FindViolations(source, expectation));
        var rebuild = Assert.IsType<TestProcessResult>(consumer.BuildAfterScaffold);
        Assert.True(rebuild.ExitCode == 0, rebuild.Output);
    }

    private static ScaffoldedSourceExpectation TablesOf(
        string provider
    ) => provider == "MySql"
        ? s_convergingTables
        : s_createdTables;
}
