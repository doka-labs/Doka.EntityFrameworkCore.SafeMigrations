namespace Doka.EntityFrameworkCore.SafeMigrations.SqlServer.Tests;

/// <summary>Verifies model managed data SQL Server contracts against isolated databases.</summary>
public sealed class SqlServerSafeMigrationModelManagedDataIntegrationTests : SqlServerSafeMigrationIntegrationTests
{
    /// <summary>Creates the feature suite with the assembly-owned SQL Server fixture.</summary>
    /// <param name="fixture">The shared fixture providing a database per test.</param>
    public SqlServerSafeMigrationModelManagedDataIntegrationTests(
        SqlServerContainerFixture fixture
    ) : base(fixture) { }

    /// <summary>
    /// Inserts a source-controlled row once and treats an exact replay as a no-op.
    /// </summary>
    [SqlServerLiveFact]
    public async Task ModelManagedInsert_AppliesAndReplaysExactRow()
    {
        // Arrange
        var connectionString = await CreateDatabaseAsync(cancellationToken: CancellationToken.None);
        await ExecuteSqlAsync(
            connectionString,
            """
            CREATE TABLE dbo.managed_settings (Id int NOT NULL CONSTRAINT PK_managed_settings
            PRIMARY KEY,
            Caption nvarchar(80) NOT NULL);
            """,
            cancellationToken: CancellationToken.None);

        await using var context = CreateContext(connectionString);
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.EnsureModelManagedDataFromModel(
            table: "managed_settings",
            keyColumns: ["Id"],
            keyColumnTypes: ["int"],
            columns: ["Id", "Caption"],
            columnTypes: ["int", "nvarchar(80)"],
            values: new object?[,] { { 1, "source" } });

        // Act
        await ExecuteOperationsAsync(context, builder.Operations, cancellationToken: CancellationToken.None);
        await ExecuteOperationsAsync(context, builder.Operations, cancellationToken: CancellationToken.None);
        var rowCount = await ScalarIntAsync(
            connectionString,
            "SELECT COUNT(*) FROM dbo.managed_settings WHERE Id = 1 AND Caption = N'source';",
            cancellationToken: CancellationToken.None);

        var totalCount = await ScalarIntAsync(
            connectionString,
            "SELECT COUNT(*) FROM dbo.managed_settings;",
            cancellationToken: CancellationToken.None);

        // Assert
        Assert.Equal(1, rowCount);
        Assert.Equal(1, totalCount);
    }

    /// <summary>
    /// Preserves user-modified model-managed data instead of silently overwriting it.
    /// </summary>
    [SqlServerLiveFact]
    public async Task ModelManagedInsert_RejectsDifferentExistingRowWithoutMutation()
    {
        // Arrange
        var connectionString = await CreateDatabaseAsync(cancellationToken: CancellationToken.None);
        await ExecuteSqlAsync(
            connectionString,
            """
            CREATE TABLE dbo.managed_drift (Id int NOT NULL CONSTRAINT PK_managed_drift
            PRIMARY KEY,
            Caption nvarchar(80) NOT NULL); INSERT INTO dbo.managed_drift (Id, Caption)
            VALUES (1,
            N'user-edited');
            """,
            cancellationToken: CancellationToken.None);

        await using var context = CreateContext(connectionString);
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.EnsureModelManagedDataFromModel(
            table: "managed_drift",
            keyColumns: ["Id"],
            keyColumnTypes: ["int"],
            columns: ["Id", "Caption"],
            columnTypes: ["int", "nvarchar(80)"],
            values: new object?[,] { { 1, "source" } });

        // Act
        var report = await context
            .GetService<ISafeMigrationRunner>()
            .AnalyzeAsync(
                context,
                builder.Operations,
                new SafeMigrationRunOptions("sqlserver-managed-drift"),
                cancellationToken: CancellationToken.None);

        var rowCount = await ScalarIntAsync(
            connectionString,
            "SELECT COUNT(*) FROM dbo.managed_drift WHERE Id = 1 AND Caption = N'user-edited';",
            cancellationToken: CancellationToken.None);

        // Assert
        Assert.Equal(SafeMigrationReportStatus.Blocked, report.Status);
        Assert.Equal(
            SafeMigrationObservedState.Different,
            Assert.Single(report.Assessments)
                .ObservedState);

        Assert.Equal(1, rowCount);
    }
}
