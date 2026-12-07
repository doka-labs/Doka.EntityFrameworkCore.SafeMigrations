namespace Doka.EntityFrameworkCore.SafeMigrations.MySql.Tests;

/// <summary>Exercises the TablesJson migration contracts in an independent class collection.</summary>
public sealed class MySqlTablesJsonIntegrationTests : MySqlSafeMigrationIntegrationTests
{
    /// <summary>Uses the assembly-owned engine while retaining per-test database ownership.</summary>
    /// <param name="fixture">The initialized shared native engine.</param>
    public MySqlTablesJsonIntegrationTests(
        MySqlEngineContainerFixture fixture
    ) : base(fixture) { }

    /// <summary>Owns only the provider's JSON-validation check and verifies native JSON rejection.</summary>
    [Fact]
    public async Task JsonTable_ConvergesAndTreatsOnlyTheProviderValidationCheckAsOwned()
    {
        // Arrange
        var connectionString = await CreateDatabaseAsync(CancellationToken.None);
        await using var context = CreateContext(connectionString);
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.CreateTableIfNotExists(
            "json_documents",
            table => new
            {
                Id = table.Column<int>(type: "int", nullable: false),
                Payload = table.Column<string>(type: "json", nullable: false),
            },
            constraints: table => table.PrimaryKey("pk_json_documents", value => value.Id));

        var runner = context.GetService<ISafeMigrationRunner>();

        // Act
        var preflight = await runner.AnalyzeAsync(
            context,
            builder.Operations,
            new SafeMigrationRunOptions("json-table-preflight"),
            CancellationToken.None);

        await ExecuteOperationsAsync(context, builder.Operations, CancellationToken.None);
        await ExecuteOperationsAsync(context, builder.Operations, CancellationToken.None);

        var postflight = await runner.VerifyAsync(
            context,
            builder.Operations,
            new SafeMigrationRunOptions("json-table-postflight"),
            CancellationToken.None);

        await ExecuteSqlAsync(
            connectionString,
            "INSERT INTO `json_documents` (`id`, `Payload`) VALUES (1, '{\"valid\":true}');",
            cancellationToken: CancellationToken.None);

        var capturedException = await Record.ExceptionAsync(() => ExecuteSqlAsync(
            connectionString,
            "INSERT INTO `json_documents` (`id`, `Payload`) VALUES (2, 'not-json');",
            cancellationToken: CancellationToken.None));

        // Assert
        var invalidJson = Assert.IsType<MySqlException>(capturedException);
        Assert.Equal(SafeMigrationReportStatus.Ready, preflight.Status);

        Assert.Equal(SafeMigrationReportStatus.Ready, postflight.Status);
        Assert.True(
            Assert.Single(postflight.Assessments)
                .PostconditionSatisfied);

        Assert.Empty(postflight.UnexpectedObjects);
        Assert.NotEmpty(invalidJson.Message);
    }

    /// <summary>Retains an independent user check in strict JSON-table drift detection.</summary>
    [Fact]
    public async Task JsonTable_DoesNotHideAnIndependentUserCheckConstraint()
    {
        // Arrange
        var connectionString = await CreateDatabaseAsync(CancellationToken.None);
        await using var context = CreateContext(connectionString);
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.CreateTableIfNotExists(
            "json_check_drift",
            table => new
            {
                Id = table.Column<int>(type: "int", nullable: false),
                Payload = table.Column<string>(type: "json", nullable: false),
            },
            constraints: table => table.PrimaryKey("pk_json_check_drift", value => value.Id));

        await ExecuteOperationsAsync(context, builder.Operations, CancellationToken.None);
        await ExecuteSqlAsync(
            connectionString,
            "ALTER TABLE `json_check_drift` ADD CONSTRAINT `ck_json_check_drift_id` CHECK (`Id` > 0);",
            cancellationToken: CancellationToken.None);

        // Act
        var report = await context
            .GetService<ISafeMigrationRunner>()
            .AnalyzeAsync(
                context,
                builder.Operations,
                new SafeMigrationRunOptions("json-user-check-drift"),
                CancellationToken.None);

        // Assert
        var assessment = Assert.Single(report.Assessments);

        Assert.Equal(SafeMigrationReportStatus.Blocked, report.Status);
        Assert.Equal(SafeMigrationObservedState.Different, assessment.ObservedState);
        Assert.Contains(
            report.UnexpectedObjects,
            value => value is
            {
                ObjectKind: SafeMigrationDatabaseObjectKind.CheckConstraint, Name: "ck_json_check_drift_id",
            });
    }
}
