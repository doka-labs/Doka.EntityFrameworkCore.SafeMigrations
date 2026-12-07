namespace Doka.EntityFrameworkCore.SafeMigrations.SqlServer.Tests;

/// <summary>Checks the readback of the scaffolded migration against a complete and damaged database.</summary>
public sealed class SqlServerGeneratedMigrationDatabaseVerifierTests : SqlServerIntegrationTestBase
{
    private const string HistoryTable = "__SqlServerSafeMigrationsHistory";
    private const string MigrationId = "20990101000000_Initial";
    private const string Nodes = "dbo.scaffolding_generated_nodes";
    private const string NodesIndex = "IX_scaffolding_generated_nodes_HasDescendants_LeftBound_RightBound";

    private const string Computed =
        "CONVERT(bit, CASE WHEN [RightBound] > CASE WHEN [LeftBound] = 9223372036854775807 "
        + "THEN [LeftBound] ELSE [LeftBound] + 1 END THEN 1 ELSE 0 END)";

    private const string CompleteDatabase =
        $"""
        CREATE TABLE dbo.[{HistoryTable}] (
            MigrationId nvarchar(150) NOT NULL PRIMARY KEY, ProductVersion nvarchar(32) NOT NULL);
        INSERT INTO dbo.[{HistoryTable}] VALUES (N'{MigrationId}', N'10.0.0');
        CREATE TABLE dbo.scaffolding_users (
            Id int NOT NULL PRIMARY KEY, Email nvarchar(320) NOT NULL, DisplayName nvarchar(120) NOT NULL);
        INSERT INTO dbo.scaffolding_users VALUES (1, N'administrator@example.test', N'Administrator');
        CREATE UNIQUE INDEX IX_scaffolding_users_Email ON dbo.scaffolding_users (Email) INCLUDE (DisplayName);
        CREATE TABLE {Nodes} (
            Id int NOT NULL PRIMARY KEY,
            LeftBound bigint NOT NULL,
            RightBound bigint NOT NULL,
            HasDescendants AS {Computed},
            CONSTRAINT ck_scaffolding_generated_bounds CHECK ([RightBound] > [LeftBound]));
        CREATE INDEX {NodesIndex} ON {Nodes} (HasDescendants, LeftBound, RightBound);
        """;

    private const string DropNodesIndex = $"DROP INDEX {NodesIndex} ON {Nodes};";
    private const string DropCheck = $"ALTER TABLE {Nodes} DROP CONSTRAINT ck_scaffolding_generated_bounds;";

    /// <summary>Uses the assembly-owned container fixture.</summary>
    /// <param name="fixture">The assembly-owned SQL Server container fixture.</param>
    public SqlServerGeneratedMigrationDatabaseVerifierTests(
        SqlServerContainerFixture fixture
    ) : base(fixture) { }

    /// <summary>Supplies one damage per case with the facts the readback must miss afterwards.</summary>
    public static TheoryData<string, string> Damages => new()
    {
        { "UPDATE dbo.scaffolding_users SET DisplayName = N'Other';", "seed_row" },
        { $"INSERT INTO dbo.[{HistoryTable}] VALUES (N'20990101000001_Second', N'10.0.0');", "migration_history" },
        { $"UPDATE dbo.[{HistoryTable}] SET MigrationId = N'20990101000000_Other';", "migration_history" },
        {
            "DROP INDEX IX_scaffolding_users_Email ON dbo.scaffolding_users;"
            + "CREATE UNIQUE INDEX IX_scaffolding_users_Email ON dbo.scaffolding_users (Email);",
            "included_index"
        },
        {
            DropNodesIndex
            + $"ALTER TABLE {Nodes} DROP COLUMN HasDescendants;"
            + $"ALTER TABLE {Nodes} ADD HasDescendants bit NOT NULL CONSTRAINT df_nodes_descendants DEFAULT 0;"
            + $"CREATE INDEX {NodesIndex} ON {Nodes} (HasDescendants, LeftBound, RightBound);",
            "generated_columns,generated_values"
        },
        {
            DropNodesIndex + $"CREATE INDEX {NodesIndex} ON {Nodes} (LeftBound, HasDescendants, RightBound);",
            "computed_index"
        },
        {
            DropNodesIndex + $"CREATE UNIQUE INDEX {NodesIndex} ON {Nodes} (HasDescendants, LeftBound, RightBound);",
            "computed_index"
        },
        { DropCheck, "check_constraint,check_enforcement" },
        {
            DropCheck
            + $"ALTER TABLE {Nodes} ADD CONSTRAINT ck_scaffolding_generated_bounds CHECK ([RightBound] >= [LeftBound]);",
            "check_enforcement"
        },

        // WHY: A constraint that was added without checking the existing rows still rejects new rows, but the
        // server does not trust it, and it is not the constraint a migration creates.
        {
            DropCheck
            + $"ALTER TABLE {Nodes} WITH NOCHECK ADD CONSTRAINT ck_scaffolding_generated_bounds "
            + "CHECK ([RightBound] > [LeftBound]);",
            "check_constraint"
        },
    };

    /// <summary>A complete database shows every fact, and the probe rows of the readback do not stay.</summary>
    [SqlServerLiveFact]
    public async Task CompleteDatabaseShowsEveryFactAndKeepsNoProbeRows()
    {
        // Arrange
        var database = await CreateDatabaseAsync(TestContext.Current.CancellationToken);
        await ExecuteSqlAsync(database, CompleteDatabase, TestContext.Current.CancellationToken);

        // Act
        var violations = await SqlServerGeneratedMigrationDatabaseVerifier.FindViolationsAsync(
            database,
            HistoryTable,
            MigrationId,
            TestContext.Current.CancellationToken);

        var rows = await ScalarIntAsync(
            database,
            $"SELECT COUNT(*) FROM {Nodes};",
            TestContext.Current.CancellationToken);

        // Assert
        Assert.Empty(violations);
        Assert.Equal(0, rows);
    }

    /// <summary>Each damage is reported as exactly the facts it removes.</summary>
    /// <param name="damage">The statements that damage the complete database.</param>
    /// <param name="missingFacts">The facts the readback must miss, separated by commas.</param>
    [SqlServerLiveTheory]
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
        var violations = await SqlServerGeneratedMigrationDatabaseVerifier.FindViolationsAsync(
            database,
            HistoryTable,
            MigrationId,
            TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(missingFacts.Split(','), violations);
    }

    /// <summary>The history of another context does not count as the history of this one.</summary>
    [SqlServerLiveFact]
    public async Task HistoryInAnotherTableIsMissed()
    {
        // Arrange
        var database = await CreateDatabaseAsync(TestContext.Current.CancellationToken);
        await ExecuteSqlAsync(database, CompleteDatabase, TestContext.Current.CancellationToken);

        // Act
        var violations = await SqlServerGeneratedMigrationDatabaseVerifier.FindViolationsAsync(
            database,
            "__SqlServerLegacySafeMigrationsHistory",
            MigrationId,
            TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(["migration_history"], violations);
    }
}
