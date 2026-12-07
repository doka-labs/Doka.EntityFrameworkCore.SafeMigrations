namespace Doka.EntityFrameworkCore.SafeMigrations.MySql.Tests;

/// <summary>Checks the readback of the convergence migration against a complete and damaged database.</summary>
public sealed class MySqlConvergenceMigrationDatabaseVerifierTests : MySqlIntegrationTestBase
{
    private const string CompleteDatabase =
        $"""
        CREATE TABLE `__ApplicationDbContextMigrationsHistory` (
            `MigrationId` varchar(150) NOT NULL PRIMARY KEY, `ProductVersion` varchar(32) NOT NULL);
        INSERT INTO `__ApplicationDbContextMigrationsHistory`
            VALUES ('{CoreConvergenceMigration.MigrationIdentifier}', '10.0.0');
        CREATE TABLE `pipeline_probe` (`Id` int NOT NULL PRIMARY KEY);
        CREATE TABLE `pipeline_state` (`Id` int NOT NULL PRIMARY KEY, `payload` varchar(80) NOT NULL);
        """;

    /// <summary>Uses the assembly-owned engine fixture.</summary>
    /// <param name="fixture">The assembly-owned MySQL or MariaDB container fixture.</param>
    public MySqlConvergenceMigrationDatabaseVerifierTests(
        MySqlEngineContainerFixture fixture
    ) : base(fixture) { }

    /// <summary>A complete database shows every fact, and the probe rows of the readback do not stay.</summary>
    [Fact]
    public async Task CompleteDatabaseShowsEveryFactAndKeepsNoProbeRows()
    {
        // Arrange
        var database = await CreateDatabaseAsync(TestContext.Current.CancellationToken);
        await ExecuteSqlAsync(database, CompleteDatabase, TestContext.Current.CancellationToken);

        // Act
        var violations = await MySqlConvergenceMigrationDatabaseVerifier.FindViolationsAsync(
            database,
            TestContext.Current.CancellationToken);

        var rows = await ScalarIntAsync(
            database,
            "SELECT (SELECT COUNT(*) FROM `pipeline_probe`) + (SELECT COUNT(*) FROM `pipeline_state`);",
            TestContext.Current.CancellationToken);

        // Assert
        Assert.Empty(violations);
        Assert.Equal(0, rows);
    }

    /// <summary>Each damage is reported as exactly the facts it removes.</summary>
    /// <param name="damage">The statements that damage the complete database.</param>
    /// <param name="missingFacts">The facts the readback must miss, separated by commas.</param>
    [Theory]
    [InlineData("DELETE FROM `__ApplicationDbContextMigrationsHistory`;", "migration_history")]
    [InlineData(
        "UPDATE `__ApplicationDbContextMigrationsHistory` SET `MigrationId` = '20990101000000_Other';",
        "migration_history")]
    [InlineData("ALTER TABLE `pipeline_state` MODIFY `payload` varchar(40) NOT NULL;", "columns")]
    [InlineData("ALTER TABLE `pipeline_state` MODIFY `payload` varchar(80) NULL;", "columns")]
    [InlineData("DROP TABLE `pipeline_probe`;", "columns,stored_values")]
    public async Task DamagedDatabaseMissesExactlyTheDamagedFacts(
        string damage,
        string missingFacts
    )
    {
        // Arrange
        var database = await CreateDatabaseAsync(TestContext.Current.CancellationToken);
        await ExecuteSqlAsync(database, CompleteDatabase, TestContext.Current.CancellationToken);
        await ExecuteSqlAsync(database, damage, TestContext.Current.CancellationToken);

        // Act
        var violations = await MySqlConvergenceMigrationDatabaseVerifier.FindViolationsAsync(
            database,
            TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(missingFacts.Split(','), violations);
    }
}
