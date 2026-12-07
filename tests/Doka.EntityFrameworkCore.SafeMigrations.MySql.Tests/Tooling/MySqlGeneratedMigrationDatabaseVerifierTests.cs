namespace Doka.EntityFrameworkCore.SafeMigrations.MySql.Tests;

/// <summary>Checks the readback of the scaffolded initial migration against a complete and damaged database.</summary>
public sealed class MySqlGeneratedMigrationDatabaseVerifierTests : MySqlIntegrationTestBase
{
    private const string MigrationId = "20990101000000_Initial";
    private const string IndexName = "IX_scaffolding_generated_nodes_HasDescendants_LeftBound_RightBo~";

    private const string CompleteDatabase =
        $"""
        CREATE TABLE `__EFMigrationsHistory` (
            `MigrationId` varchar(150) NOT NULL PRIMARY KEY, `ProductVersion` varchar(32) NOT NULL);
        INSERT INTO `__EFMigrationsHistory` VALUES ('{MigrationId}', '10.0.0');
        CREATE TABLE `scaffolding_users` (
            `Id` int NOT NULL PRIMARY KEY, `TenantId` int NOT NULL, `Email` varchar(320) NOT NULL);
        INSERT INTO `scaffolding_users` VALUES (1, 7, 'administrator@example.test');
        CREATE TABLE `scaffolding_generated_nodes` (
            `Id` int NOT NULL PRIMARY KEY,
            `LeftBound` bigint NOT NULL,
            `RightBound` bigint NOT NULL,
            `HasDescendants` tinyint(1) AS (`Id` >= 0 AND `RightBound` > CASE
                WHEN `LeftBound` = 9223372036854775807 THEN `LeftBound` ELSE `LeftBound` + 1 END) VIRTUAL,
            CONSTRAINT `ck_scaffolding_generated_bounds` CHECK (`RightBound` > `LeftBound`));
        CREATE INDEX `{IndexName}`
            ON `scaffolding_generated_nodes` (`HasDescendants`, `LeftBound`, `RightBound`);
        CREATE TABLE `scaffolding_work_items` (`Id` int NOT NULL PRIMARY KEY, `Discriminator` int NOT NULL);
        CREATE TABLE `scaffolding_attributed_work_items` (
            `Id` int NOT NULL PRIMARY KEY, `AttributedDiscriminator` varchar(32) NOT NULL);
        CREATE TABLE `scaffolding_cycle_left` (`Id` int NOT NULL PRIMARY KEY, `RightId` int NULL);
        CREATE TABLE `scaffolding_cycle_right` (
            `Id` int NOT NULL PRIMARY KEY,
            `LeftId` int NULL,
            CONSTRAINT `FK_cycle_right_left` FOREIGN KEY (`LeftId`) REFERENCES `scaffolding_cycle_left` (`Id`));
        ALTER TABLE `scaffolding_cycle_left` ADD CONSTRAINT `FK_cycle_left_right`
            FOREIGN KEY (`RightId`) REFERENCES `scaffolding_cycle_right` (`Id`);
        """;

    private const string DropIndex = $"DROP INDEX `{IndexName}` ON `scaffolding_generated_nodes`;";

    /// <summary>Uses the assembly-owned engine fixture.</summary>
    /// <param name="fixture">The assembly-owned MySQL or MariaDB container fixture.</param>
    public MySqlGeneratedMigrationDatabaseVerifierTests(
        MySqlEngineContainerFixture fixture
    ) : base(fixture) { }

    /// <summary>Supplies one damage per case with the facts the readback must miss afterwards.</summary>
    public static TheoryData<string, string> Damages => new()
    {
        { "DELETE FROM `scaffolding_users`;", "seed_row" },
        { "INSERT INTO `__EFMigrationsHistory` VALUES ('20990101000001_Second', '10.0.0');", "migration_history" },
        { "UPDATE `__EFMigrationsHistory` SET `MigrationId` = '20990101000000_Other';", "migration_history" },
        {
            DropIndex
            + "ALTER TABLE `scaffolding_generated_nodes` DROP COLUMN `HasDescendants`;"
            + "ALTER TABLE `scaffolding_generated_nodes` ADD COLUMN `HasDescendants` tinyint(1) NOT NULL DEFAULT 0;"
            + $"CREATE INDEX `{IndexName}` ON `scaffolding_generated_nodes` (`HasDescendants`, `LeftBound`, `RightBound`);",
            "generated_column,generated_values"
        },
        {
            DropIndex
            + $"CREATE INDEX `{IndexName}` ON `scaffolding_generated_nodes` (`LeftBound`, `HasDescendants`, `RightBound`);",
            "composite_index"
        },
        {
            DropIndex
            + $"CREATE UNIQUE INDEX `{IndexName}` ON `scaffolding_generated_nodes` (`HasDescendants`, `LeftBound`, `RightBound`);",
            "composite_index"
        },
        {
            "ALTER TABLE `scaffolding_generated_nodes` DROP CONSTRAINT `ck_scaffolding_generated_bounds`;",
            "check_constraint,check_enforcement"
        },
        {
            "ALTER TABLE `scaffolding_generated_nodes` DROP CONSTRAINT `ck_scaffolding_generated_bounds`;"
            + "ALTER TABLE `scaffolding_generated_nodes` ADD CONSTRAINT `ck_scaffolding_generated_bounds` "
            + "CHECK (`RightBound` >= `LeftBound`);",
            "check_enforcement"
        },
        { "ALTER TABLE `scaffolding_work_items` DROP COLUMN `Discriminator`;", "discriminator_columns" },
        { "ALTER TABLE `scaffolding_cycle_left` DROP FOREIGN KEY `FK_cycle_left_right`;", "cyclic_foreign_keys" },
    };

    /// <summary>A complete database shows every fact, and the probe rows of the readback do not stay.</summary>
    [Fact]
    public async Task CompleteDatabaseShowsEveryFactAndKeepsNoProbeRows()
    {
        // Arrange
        var database = await CreateDatabaseAsync(TestContext.Current.CancellationToken);
        await ExecuteSqlAsync(database, CompleteDatabase, TestContext.Current.CancellationToken);

        // Act
        var violations = await MySqlGeneratedMigrationDatabaseVerifier.FindViolationsAsync(
            database,
            MigrationId,
            IndexName,
            TestContext.Current.CancellationToken);

        var rows = await ScalarIntAsync(
            database,
            "SELECT COUNT(*) FROM `scaffolding_generated_nodes`;",
            TestContext.Current.CancellationToken);

        // Assert
        Assert.Empty(violations);
        Assert.Equal(0, rows);
    }

    /// <summary>Each damage is reported as exactly the facts it removes.</summary>
    /// <param name="damage">The statements that damage the complete database.</param>
    /// <param name="missingFacts">The facts the readback must miss, separated by commas.</param>
    [Theory]
    [MemberData(nameof(Damages))]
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
        var violations = await MySqlGeneratedMigrationDatabaseVerifier.FindViolationsAsync(
            database,
            MigrationId,
            IndexName,
            TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(missingFacts.Split(','), violations);
    }

    /// <summary>Another index name than the one of the migration does not count as the index.</summary>
    [Fact]
    public async Task IndexUnderAnotherNameIsMissed()
    {
        // Arrange
        var database = await CreateDatabaseAsync(TestContext.Current.CancellationToken);
        await ExecuteSqlAsync(database, CompleteDatabase, TestContext.Current.CancellationToken);

        // Act
        var violations = await MySqlGeneratedMigrationDatabaseVerifier.FindViolationsAsync(
            database,
            MigrationId,
            "IX_scaffolding_generated_nodes_Other",
            TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(["composite_index"], violations);
    }
}
