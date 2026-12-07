namespace Doka.EntityFrameworkCore.SafeMigrations.SqlServer.Tests;

/// <summary>Verifies identity SQL Server contracts against isolated databases.</summary>
public sealed class SqlServerSafeMigrationIdentityIntegrationTests : SqlServerSafeMigrationIntegrationTests
{
    private const string RestrictedLoginPassword = "SafeMigrations_Login_2026!";

    /// <summary>Creates the feature suite with the assembly-owned SQL Server fixture.</summary>
    /// <param name="fixture">The shared fixture providing a database per test.</param>
    public SqlServerSafeMigrationIdentityIntegrationTests(
        SqlServerContainerFixture fixture
    ) : base(fixture) { }

    /// <summary>
    /// Rejects an unqualified operation when the principal's default schema is not dbo.
    /// </summary>
    [SqlServerLiveFact]
    public async Task NonDboPrincipal_UnqualifiedOperationFailsClosed()
    {
        // Arrange
        var connectionString = await CreateDatabaseAsync(cancellationToken: CancellationToken.None);
        var login = $"sm_user_{Guid.NewGuid():N}";
        await ExecuteSqlAsync(
            connectionString,
            "CREATE SCHEMA application;",
            cancellationToken: CancellationToken.None);

        await ExecuteSqlAsync(
            connectionString,
            $"CREATE LOGIN [{login}] WITH PASSWORD = '{RestrictedLoginPassword}', CHECK_POLICY = OFF;",
            cancellationToken: CancellationToken.None);

        await ExecuteSqlAsync(
            connectionString,
            $"CREATE USER [{login}] FOR LOGIN [{login}] WITH DEFAULT_SCHEMA = application;",
            cancellationToken: CancellationToken.None);

        await ExecuteSqlAsync(
            connectionString,
            $"GRANT VIEW DEFINITION TO [{login}];",
            cancellationToken: CancellationToken.None);

        var userConnectionString = new SqlConnectionStringBuilder(connectionString)
        {
            UserID = login,
            Password = RestrictedLoginPassword,
        }.ConnectionString;

        await using var context = CreateContext(userConnectionString);
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.DropTableIfExists("absent_table");

        // Act
        var report = await context
            .GetService<ISafeMigrationRunner>()
            .AnalyzeAsync(
                context,
                builder.Operations,
                new SafeMigrationRunOptions("sqlserver-non-dbo-default"),
                cancellationToken: CancellationToken.None);

        // Assert
        Assert.Equal(SafeMigrationReportStatus.Blocked, report.Status);
        Assert.NotEqual(
            SafeMigrationObservedState.Missing,
            Assert.Single(report.Assessments)
                .ObservedState);
    }

    /// <summary>
    /// Never treats a hidden catalog row as proof that an object is absent.
    /// </summary>
    [SqlServerLiveFact]
    public async Task RestrictedMetadataVisibility_DoesNotClassifyExistingTableAsMissing()
    {
        // Arrange
        var connectionString = await CreateDatabaseAsync(cancellationToken: CancellationToken.None);
        var login = $"sm_user_{Guid.NewGuid():N}";
        await ExecuteSqlAsync(
            connectionString,
            "CREATE TABLE dbo.hidden_orders (Id int NOT NULL);",
            cancellationToken: CancellationToken.None);

        await ExecuteSqlAsync(
            connectionString,
            $"CREATE LOGIN [{login}] WITH PASSWORD = '{RestrictedLoginPassword}', CHECK_POLICY = OFF;",
            cancellationToken: CancellationToken.None);

        await ExecuteSqlAsync(
            connectionString,
            $"CREATE USER [{login}] FOR LOGIN [{login}];",
            cancellationToken: CancellationToken.None);

        var userConnectionString = new SqlConnectionStringBuilder(connectionString)
        {
            UserID = login,
            Password = RestrictedLoginPassword,
        }.ConnectionString;

        await using var context = CreateContext(userConnectionString);
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.CreateTableIfNotExists(
            "hidden_orders",
            table => new { Id = table.Column<int>(type: "int", nullable: false) });

        // Act
        var report = await context
            .GetService<ISafeMigrationRunner>()
            .AnalyzeAsync(
                context,
                builder.Operations,
                new SafeMigrationRunOptions("sqlserver-hidden-metadata"),
                cancellationToken: CancellationToken.None);

        var existingTables = await ScalarIntAsync(
            connectionString,
            "SELECT COUNT(*) FROM sys.tables WHERE object_id=OBJECT_ID(N'dbo.hidden_orders');",
            cancellationToken: CancellationToken.None);

        // Assert
        Assert.Equal(SafeMigrationReportStatus.Blocked, report.Status);
        var assessment = Assert.Single(report.Assessments);

        Assert.Equal(SafeMigrationObservedState.Unsupported, assessment.ObservedState);
        Assert.Equal("catalog_metadata_not_visible", assessment.AnalysisCode);
        Assert.Empty(report.UnexpectedObjects);
        Assert.Equal(1, existingTables);
    }

    /// <summary>A direct inventory request cannot silently treat hidden metadata as an empty catalog.</summary>
    [SqlServerLiveFact]
    public async Task RestrictedMetadataVisibility_DirectInventoryFailsWithoutPriorAnalysis()
    {
        // Arrange
        var connectionString = await CreateDatabaseAsync(cancellationToken: CancellationToken.None);
        var login = $"sm_user_{Guid.NewGuid():N}";
        await ExecuteSqlAsync(
            connectionString,
            "CREATE TABLE dbo.hidden_orders (Id int NOT NULL);",
            cancellationToken: CancellationToken.None);

        await ExecuteSqlAsync(
            connectionString,
            $"CREATE LOGIN [{login}] WITH PASSWORD = '{RestrictedLoginPassword}', CHECK_POLICY = OFF;",
            cancellationToken: CancellationToken.None);

        await ExecuteSqlAsync(
            connectionString,
            $"CREATE USER [{login}] FOR LOGIN [{login}];",
            cancellationToken: CancellationToken.None);

        var userConnectionString = new SqlConnectionStringBuilder(connectionString)
        {
            UserID = login,
            Password = RestrictedLoginPassword,
        }.ConnectionString;

        await using var context = CreateContext(userConnectionString);
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.CreateTableIfNotExists(
            "hidden_orders",
            table => new { Id = table.Column<int>(type: "int", nullable: false) });

        // Act
        var failure = await Record.ExceptionAsync(() => context
            .GetService<ISafeMigrationProviderAnalyzer>()
            .FindUnexpectedObjectsAsync(context, builder.Operations, cancellationToken: CancellationToken.None));

        // Assert
        Assert.Contains(
            "requires database metadata visibility",
            Assert.IsType<InvalidOperationException>(failure)
                .Message,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// Keeps differently cased names distinct when the database uses a case-sensitive catalog collation.
    /// </summary>
    [SqlServerLiveFact]
    public async Task CaseSensitiveCatalog_DoesNotDropDifferentlyCasedTable()
    {
        // Arrange
        var connectionString = await CreateDatabaseAsync(cancellationToken: CancellationToken.None);
        await ExecuteSqlAsync(
            connectionString,
            "ALTER DATABASE CURRENT COLLATE Latin1_General_100_CS_AS;",
            cancellationToken: CancellationToken.None);

        await ExecuteSqlAsync(
            connectionString,
            "CREATE TABLE dbo.CaseOrders (Id int NOT NULL);",
            cancellationToken: CancellationToken.None);

        await using var context = CreateContext(connectionString);
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.DropTableIfExists("caseorders");

        // Act
        await ExecuteOperationsAsync(context, builder.Operations, cancellationToken: CancellationToken.None);

        var existingCount = await ScalarIntAsync(
            connectionString,
            "SELECT COUNT(*) FROM sys.tables WHERE object_id = OBJECT_ID(N'dbo.CaseOrders', N'U');",
            cancellationToken: CancellationToken.None);

        // Assert
        Assert.Equal(1, existingCount);
    }
}
