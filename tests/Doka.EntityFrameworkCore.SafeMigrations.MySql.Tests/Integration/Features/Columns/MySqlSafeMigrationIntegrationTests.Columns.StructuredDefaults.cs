namespace Doka.EntityFrameworkCore.SafeMigrations.MySql.Tests;

/// <summary>Exercises the ColumnsStructuredDefaults migration contracts in an independent class collection.</summary>
public sealed class MySqlColumnsStructuredDefaultsIntegrationTests : MySqlSafeMigrationIntegrationTests
{
    /// <summary>Uses the assembly-owned engine while retaining per-test database ownership.</summary>
    /// <param name="fixture">The initialized shared native engine.</param>
    public MySqlColumnsStructuredDefaultsIntegrationTests(
        MySqlEngineContainerFixture fixture
    ) : base(fixture) { }

    /// <summary>Preserves an EF-authored current-timestamp default through convergence and replay.</summary>
    [Fact]
    public async Task CurrentTimestampDefault_FromEfOperationConvergesAndIsIdempotent()
    {
        // Arrange
        var connectionString = await CreateDatabaseAsync(CancellationToken.None);
        await using var context = CreateContext(connectionString);
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.CreateTableIfNotExists(
            "timestamp_defaults",
            table => new
            {
                Id = table.Column<int>(type: "int", nullable: false),
                CreatedAt = table.Column<DateTime>(
                    name: "created_at",
                    type: "datetime(6)",
                    nullable: false,
                    defaultValueSql: "CURRENT_TIMESTAMP(6)"),
            },
            constraints: table => table.PrimaryKey("pk_timestamp_defaults", value => value.Id));

        var runner = context.GetService<ISafeMigrationRunner>();

        // Act
        var preflight = await runner.AnalyzeAsync(
            context,
            builder.Operations,
            new SafeMigrationRunOptions("timestamp-default-preflight"),
            CancellationToken.None);

        await ExecuteOperationsAsync(context, builder.Operations, CancellationToken.None);
        await ExecuteOperationsAsync(context, builder.Operations, CancellationToken.None);

        var postflight = await runner.VerifyAsync(
            context,
            builder.Operations,
            new SafeMigrationRunOptions("timestamp-default-postflight"),
            CancellationToken.None);

        // Assert
        Assert.Equal(SafeMigrationReportStatus.Ready, preflight.Status);

        Assert.Equal(SafeMigrationReportStatus.Ready, postflight.Status);
        Assert.True(
            Assert.Single(postflight.Assessments)
                .PostconditionSatisfied);

        Assert.Empty(postflight.UnexpectedObjects);
    }

    /// <summary>Rejects an unbounded SQL default before creating a target table.</summary>
    [Fact]
    public async Task UnboundedSqlDefault_RemainsUnsupportedWithoutCreatingTheTable()
    {
        // Arrange
        var connectionString = await CreateDatabaseAsync(CancellationToken.None);
        await using var context = CreateContext(connectionString);
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.CreateTableIfNotExists(
            "opaque_timestamp_defaults",
            table => new
            {
                Id = table.Column<int>(type: "int", nullable: false),
                ExpiresAt = table.Column<DateTime>(
                    name: "expires_at",
                    type: "datetime(6)",
                    nullable: false,
                    defaultValueSql: "CURRENT_TIMESTAMP(6) + INTERVAL 1 DAY"),
            });

        // Act
        var report = await context
            .GetService<ISafeMigrationRunner>()
            .AnalyzeAsync(
                context,
                builder.Operations,
                new SafeMigrationRunOptions("opaque-timestamp-default"),
                CancellationToken.None);

        // Assert
        var assessment = Assert.Single(report.Assessments);

        Assert.Equal(SafeMigrationReportStatus.Blocked, report.Status);
        Assert.Equal(SafeMigrationObservedState.Unsupported, assessment.ObservedState);
        Assert.Equal("opaque_sql_expression", assessment.Code);
        Assert.Equal(
            0,
            await ScalarIntAsync(
                connectionString,
                """
                SELECT COUNT(*) FROM INFORMATION_SCHEMA.TABLES
                WHERE TABLE_SCHEMA = DATABASE()
                AND TABLE_NAME = 'opaque_timestamp_defaults';
                """,
                cancellationToken: CancellationToken.None));
    }
}
