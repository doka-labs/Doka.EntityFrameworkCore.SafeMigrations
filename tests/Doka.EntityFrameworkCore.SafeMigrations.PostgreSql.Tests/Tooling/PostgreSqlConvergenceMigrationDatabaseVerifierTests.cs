namespace Doka.EntityFrameworkCore.SafeMigrations.PostgreSql.Tests;

/// <summary>Checks the readback of the convergence migration against a complete and damaged database.</summary>
public sealed class PostgreSqlConvergenceMigrationDatabaseVerifierTests : PostgreSqlIntegrationTestBase
{
    private const string CompleteDatabase =
        $"""
        CREATE TABLE "__ApplicationDbContextMigrationsHistory" (
            "MigrationId" varchar(150) NOT NULL PRIMARY KEY, "ProductVersion" varchar(32) NOT NULL);
        INSERT INTO "__ApplicationDbContextMigrationsHistory"
            VALUES ('{CoreConvergenceMigration.MigrationIdentifier}', '10.0.0');
        CREATE TABLE pipeline_probe ("Id" integer NOT NULL PRIMARY KEY);
        CREATE TABLE pipeline_state ("Id" integer NOT NULL PRIMARY KEY, payload varchar(80) NOT NULL);
        """;

    /// <summary>Uses the assembly-owned container fixture.</summary>
    /// <param name="fixture">The assembly-owned PostgreSQL container fixture.</param>
    public PostgreSqlConvergenceMigrationDatabaseVerifierTests(
        PostgreSqlContainerFixture fixture
    ) : base(fixture) { }

    /// <summary>A complete database shows every fact, and the probe rows of the readback do not stay.</summary>
    [Fact]
    public async Task CompleteDatabaseShowsEveryFactAndKeepsNoProbeRows()
    {
        // Arrange
        var database = await CreateDatabaseAsync(TestContext.Current.CancellationToken);
        await ExecuteSqlAsync(database, CompleteDatabase, TestContext.Current.CancellationToken);

        // Act
        var violations = await PostgreSqlConvergenceMigrationDatabaseVerifier.FindViolationsAsync(
            database,
            TestContext.Current.CancellationToken);

        var rows = await ScalarIntAsync(
            database,
            "SELECT (SELECT COUNT(*) FROM pipeline_probe) + (SELECT COUNT(*) FROM pipeline_state);",
            TestContext.Current.CancellationToken);

        // Assert
        Assert.Empty(violations);
        Assert.Equal(0, rows);
    }

    /// <summary>Each damage is reported as exactly the facts it removes.</summary>
    /// <param name="damage">The statements that damage the complete database.</param>
    /// <param name="missingFacts">The facts the readback must miss, separated by commas.</param>
    [Theory]
    [InlineData("DELETE FROM \"__ApplicationDbContextMigrationsHistory\";", "migration_history")]
    [InlineData(
        "UPDATE \"__ApplicationDbContextMigrationsHistory\" SET \"MigrationId\" = '20990101000000_Other';",
        "migration_history")]
    [InlineData("ALTER TABLE pipeline_state ALTER COLUMN payload TYPE varchar(40);", "columns")]
    [InlineData("ALTER TABLE pipeline_state ALTER COLUMN payload DROP NOT NULL;", "columns")]
    [InlineData("DROP TABLE pipeline_probe;", "columns,stored_values")]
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
        var violations = await PostgreSqlConvergenceMigrationDatabaseVerifier.FindViolationsAsync(
            database,
            TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(missingFacts.Split(','), violations);
    }
}
