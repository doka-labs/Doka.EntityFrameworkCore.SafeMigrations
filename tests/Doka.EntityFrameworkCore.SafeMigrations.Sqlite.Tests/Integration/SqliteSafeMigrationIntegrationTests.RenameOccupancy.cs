namespace Doka.EntityFrameworkCore.SafeMigrations.Sqlite.Tests;

/// <summary>Exercises rename occupancy with independently owned SQLite state.</summary>
public sealed class SqliteSafeMigrationRenameOccupancyIntegrationTests : SqliteSafeMigrationCatalogIntegrationTests
{
    /// <summary>A projected new source cannot overwrite an independently occupied live destination.</summary>
    /// <param name="targetExists">Whether the destination already exists before the operation stream.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CreatedSourceRename_UsesIndependentLiveDestinationPresence(
        bool targetExists
    )
    {
        // Arrange
        await using var connection = await OpenConnectionAsync(cancellationToken: CancellationToken.None);
        if (targetExists)
        {
            await ExecuteSqlAsync(
                connection,
                "CREATE TABLE rename_destination (Id INTEGER NOT NULL);",
                cancellationToken: CancellationToken.None);
        }

        await using var context = CreateContext(connection);
        var builder = CreateRenameSource(context);
        builder.RenameTableIfExists("rename_source", "rename_destination");
        var runner = context.GetService<ISafeMigrationRunner>();

        // Act
        var report = await runner.AnalyzeAsync(
            context,
            builder.Operations,
            new SafeMigrationRunOptions("rename-created"),
            cancellationToken: CancellationToken.None);

        var sourceCount = await ScalarIntAsync(
            connection,
            "SELECT COUNT(*) FROM sqlite_schema WHERE type = 'table' AND name = 'rename_source';",
            cancellationToken: CancellationToken.None);

        // Assert
        var rename = report.Assessments[^1];
        Assert.Equal(
            targetExists
                ? SafeMigrationReportStatus.Blocked
                : SafeMigrationReportStatus.Ready,
            report.Status);

        Assert.Equal(
            targetExists
                ? SafeMigrationAction.RejectDifferent
                : SafeMigrationAction.Apply,
            rename.Action);

        Assert.Equal(0, sourceCount);
    }

    /// <summary>An accepted destination drop discharges its immutable occupancy before a new-source rename.</summary>
    [Fact]
    public async Task CreatedSourceRename_AcceptedDestinationDropDischargesLiveOccupancy()
    {
        // Arrange
        await using var connection = await OpenConnectionAsync(cancellationToken: CancellationToken.None);
        await ExecuteSqlAsync(
            connection,
            "CREATE TABLE rename_destination (Id INTEGER NOT NULL);",
            cancellationToken: CancellationToken.None);

        await using var context = CreateContext(connection);
        var builder = CreateRenameSource(context);
        builder.DropTableIfExists("rename_destination");
        builder.RenameTableIfExists("rename_source", "rename_destination");
        var runner = context.GetService<ISafeMigrationRunner>();

        // Act
        var report = await runner.AnalyzeAsync(
            context,
            builder.Operations,
            new SafeMigrationRunOptions("rename-dropped"),
            cancellationToken: CancellationToken.None);

        // Assert
        Assert.Equal(SafeMigrationReportStatus.Ready, report.Status);
        Assert.Equal(SafeMigrationAction.Apply, report.Assessments[^1].Action);
    }

    /// <summary>Destination presence remains replay evidence without an earlier source creation.</summary>
    [Fact]
    public async Task MissingSourceRename_WithExistingDestinationRemainsNoOp()
    {
        // Arrange
        await using var connection = await OpenConnectionAsync(cancellationToken: CancellationToken.None);
        await ExecuteSqlAsync(
            connection,
            "CREATE TABLE rename_destination (Id INTEGER NOT NULL);",
            cancellationToken: CancellationToken.None);

        await using var context = CreateContext(connection);
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.RenameTableIfExists("rename_source", "rename_destination");
        var runner = context.GetService<ISafeMigrationRunner>();

        // Act
        var report = await runner.AnalyzeAsync(
            context,
            builder.Operations,
            new SafeMigrationRunOptions("rename-replay"),
            cancellationToken: CancellationToken.None);

        // Assert
        var rename = Assert.Single(report.Assessments);
        Assert.Equal(SafeMigrationReportStatus.Ready, report.Status);
        Assert.Equal(SafeMigrationAction.NoOp, rename.Action);
    }

    /// <summary>Views and indexes share the table-name namespace and are not free rename destinations.</summary>
    /// <param name="createOccupant">The non-table object occupying the target name.</param>
    [Theory]
    [InlineData("CREATE VIEW rename_destination AS SELECT Id FROM occupied_owner;")]
    [InlineData("CREATE INDEX rename_destination ON occupied_owner (Id);")]
    public async Task CreatedSourceRename_RejectsNonTableDestinationOccupant(
        string createOccupant
    )
    {
        // Arrange
        await using var connection = await OpenConnectionAsync(cancellationToken: CancellationToken.None);
        await ExecuteSqlAsync(
            connection,
            "CREATE TABLE occupied_owner (Id INTEGER NOT NULL); " + createOccupant,
            cancellationToken: CancellationToken.None);

        await using var context = CreateContext(connection);
        var builder = CreateRenameSource(context);
        builder.RenameTableIfExists("rename_source", "RENAME_DESTINATION");
        var runner = context.GetService<ISafeMigrationRunner>();

        // Act
        var report = await runner.AnalyzeAsync(
            context,
            builder.Operations,
            new SafeMigrationRunOptions("rename-object"),
            cancellationToken: CancellationToken.None);

        // Assert
        Assert.Equal(SafeMigrationReportStatus.Blocked, report.Status);
        Assert.Equal(SafeMigrationAction.RejectDifferent, report.Assessments[^1].Action);
    }

    /// <summary>
    /// A live source must not be mistaken for an absent-source replay when another object occupies the destination.
    /// </summary>
    /// <param name="createOccupant">The non-table object occupying the target name.</param>
    [Theory]
    [InlineData("CREATE VIEW rename_destination AS SELECT Id FROM occupied_owner;")]
    [InlineData("CREATE INDEX rename_destination ON occupied_owner (Id);")]
    public async Task ExistingSourceRename_RejectsNonTableDestinationOccupant(
        string createOccupant
    )
    {
        // Arrange
        await using var connection = await OpenConnectionAsync(cancellationToken: CancellationToken.None);
        await ExecuteSqlAsync(
            connection,
            $"""
            CREATE TABLE rename_source (Id INTEGER NOT NULL);
            CREATE TABLE occupied_owner (Id INTEGER NOT NULL);
            {createOccupant}
            """,
            cancellationToken: CancellationToken.None);

        await using var context = CreateContext(connection);
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.RenameTableIfExists("rename_source", "RENAME_DESTINATION");
        var runner = context.GetService<ISafeMigrationRunner>();

        // Act
        var report = await runner.AnalyzeAsync(
            context,
            builder.Operations,
            new SafeMigrationRunOptions("rename-live-source-object"),
            cancellationToken: CancellationToken.None);

        var sourceCount = await ScalarIntAsync(
            connection,
            "SELECT COUNT(*) FROM sqlite_schema WHERE type = 'table' AND name = 'rename_source';",
            cancellationToken: CancellationToken.None);

        // Assert
        var rename = Assert.Single(report.Assessments);
        Assert.Equal(SafeMigrationReportStatus.Blocked, report.Status);
        Assert.Equal(SafeMigrationObservedState.Different, rename.ObservedState);
        Assert.Equal(SafeMigrationAction.RejectDifferent, rename.Action);
        Assert.Equal(1, sourceCount);
    }

    /// <summary>
    /// An actually absent source remains a no-op when the destination belongs to another object kind.
    /// </summary>
    /// <param name="createOccupant">The non-table object occupying the target name.</param>
    [Theory]
    [InlineData("CREATE VIEW rename_destination AS SELECT Id FROM occupied_owner;")]
    [InlineData("CREATE INDEX rename_destination ON occupied_owner (Id);")]
    public async Task MissingSourceRename_NonTableDestinationRemainsNoOp(
        string createOccupant
    )
    {
        // Arrange
        await using var connection = await OpenConnectionAsync(cancellationToken: CancellationToken.None);
        await ExecuteSqlAsync(
            connection,
            "CREATE TABLE occupied_owner (Id INTEGER NOT NULL); " + createOccupant,
            cancellationToken: CancellationToken.None);

        await using var context = CreateContext(connection);
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.RenameTableIfExists("rename_source", "RENAME_DESTINATION");
        var runner = context.GetService<ISafeMigrationRunner>();

        // Act
        var report = await runner.AnalyzeAsync(
            context,
            builder.Operations,
            new SafeMigrationRunOptions("rename-missing-source-object"),
            cancellationToken: CancellationToken.None);

        // Assert
        var rename = Assert.Single(report.Assessments);
        Assert.Equal(SafeMigrationReportStatus.Ready, report.Status);
        Assert.Equal(SafeMigrationObservedState.Missing, rename.ObservedState);
        Assert.Equal(SafeMigrationAction.NoOp, rename.Action);
    }

    /// <summary>An unrelated trigger name is not in the table namespace and must not block a rename.</summary>
    [Fact]
    public async Task CreatedSourceRename_AllowsIndependentTriggerName()
    {
        // Arrange
        await using var connection = await OpenConnectionAsync(cancellationToken: CancellationToken.None);
        await ExecuteSqlAsync(
            connection,
            """
            CREATE TABLE occupied_owner (Id INTEGER NOT NULL);
            CREATE TRIGGER rename_destination AFTER INSERT ON occupied_owner BEGIN SELECT 1; END;
            """,
            cancellationToken: CancellationToken.None);

        await using var context = CreateContext(connection);
        var builder = CreateRenameSource(context);
        builder.RenameTableIfExists("rename_source", "rename_destination");
        var runner = context.GetService<ISafeMigrationRunner>();

        // Act
        var report = await runner.AnalyzeAsync(
            context,
            builder.Operations,
            new SafeMigrationRunOptions("rename-trigger"),
            cancellationToken: CancellationToken.None);

        // Assert
        Assert.Equal(SafeMigrationReportStatus.Ready, report.Status);
        Assert.Equal(SafeMigrationAction.Apply, report.Assessments[^1].Action);
    }

    /// <summary>A projected source cannot bypass the active SQLite rename capability boundary.</summary>
    /// <param name="legacyAlterTable">Whether SQLite uses its unsupported legacy rename mode.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CreatedSourceRename_RetainsLegacyAlterTableBoundary(
        bool legacyAlterTable
    )
    {
        // Arrange
        await using var connection = await OpenConnectionAsync(cancellationToken: CancellationToken.None);
        await ExecuteSqlAsync(
            connection,
            legacyAlterTable
                ? "PRAGMA legacy_alter_table = ON;"
                : "PRAGMA legacy_alter_table = OFF;",
            cancellationToken: CancellationToken.None);

        await using var context = CreateContext(connection);
        var builder = CreateRenameSource(context);
        builder.RenameTableIfExists("rename_source", "rename_destination");
        var runner = context.GetService<ISafeMigrationRunner>();

        // Act
        var report = await runner.AnalyzeAsync(
            context,
            builder.Operations,
            new SafeMigrationRunOptions("rename-capability"),
            cancellationToken: CancellationToken.None);

        // Assert
        Assert.Equal(
            legacyAlterTable
                ? SafeMigrationReportStatus.Blocked
                : SafeMigrationReportStatus.Ready,
            report.Status);

        Assert.Equal(
            legacyAlterTable
                ? SafeMigrationAction.RejectUnsupported
                : SafeMigrationAction.Apply,
            report.Assessments[^1].Action);
    }

    /// <summary>Unsupported rename mode does not reject a genuine missing-source replay.</summary>
    [Fact]
    public async Task MissingSourceRename_LegacyAlterTableDoesNotBlockReplay()
    {
        // Arrange
        await using var connection = await OpenConnectionAsync(cancellationToken: CancellationToken.None);
        await ExecuteSqlAsync(
            connection,
            "CREATE TABLE rename_destination (Id INTEGER NOT NULL); "
            + "PRAGMA legacy_alter_table = ON;",
            cancellationToken: CancellationToken.None);

        await using var context = CreateContext(connection);
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.RenameTableIfExists("rename_source", "rename_destination");
        var runner = context.GetService<ISafeMigrationRunner>();

        // Act
        var report = await runner.AnalyzeAsync(
            context,
            builder.Operations,
            new SafeMigrationRunOptions("rename-capability-replay"),
            cancellationToken: CancellationToken.None);

        // Assert
        Assert.Equal(SafeMigrationReportStatus.Ready, report.Status);
        Assert.Equal(
            SafeMigrationAction.NoOp,
            Assert.Single(report.Assessments)
                .Action);
    }

    private static MigrationBuilder CreateRenameSource(
        DbContext context
    )
    {
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.CreateTableIfNotExists(
            "rename_source",
            table => new
            {
                Id = table.Column<int>(type: "INTEGER", nullable: false),
            });

        return builder;
    }

    /// <summary>Operations after a column rename keep a truthful preflight on an existing table.</summary>
    /// <remarks>Altering a column rebuilds the table, which SQLite cannot certify after an unapplied rename.</remarks>
    /// <param name="scenario">The operation after the rename.</param>
    /// <param name="ready">Whether the whole migration is ready and runs.</param>
    [Theory]
    [InlineData("add", true)]
    [InlineData("alter", false)]
    [InlineData("rename-again", true)]
    [InlineData("occupied", false)]
    [InlineData("require-null-data", false)]
    public async Task OperationsAfterColumnRenameMatchExecution(
        string scenario,
        bool ready
    )
    {
        // Arrange
        await using var connection = await OpenConnectionAsync(cancellationToken: CancellationToken.None);
        await ExecuteSqlAsync(
            connection,
            $"""
            CREATE TABLE renamed_rows (id INTEGER NOT NULL PRIMARY KEY, old_source INTEGER NULL,
            note INTEGER {(scenario == "require-null-data"
                ? "NULL"
                : "NOT NULL")});
            INSERT INTO renamed_rows (id, old_source, note) VALUES (1, 7, {(scenario == "require-null-data"
                ? "NULL"
                : "3")});
            """,
            cancellationToken: CancellationToken.None);

        await using var context = CreateContext(connection);
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.RenameColumnIfExists("old_source", "renamed_rows", "source");
        switch (scenario)
        {
            case "add":
                builder.EnsureColumn(
                    "renamed_rows",
                    new ExpectedColumnDefinition("extra", typeof(int), true, "INTEGER"),
                    policy: SafeMigrationPolicy.ThrowIfDifferent);

                break;
            case "alter":
                AlterNote(builder, oldNullable: false, nullable: true);
                break;
            case "require-null-data":
                AlterNote(builder, oldNullable: true, nullable: false);
                break;
            default:
                builder.RenameColumnIfExists(
                    "source",
                    "renamed_rows",
                    scenario == "occupied"
                        ? "note"
                        : "origin");

                break;
        }

        // Act
        var report = await context
            .GetService<ISafeMigrationRunner>()
            .AnalyzeAsync(
                context,
                builder.Operations,
                new SafeMigrationRunOptions("operations-after-rename"),
                CancellationToken.None);

        var failure = await Record.ExceptionAsync(() => ExecuteOperationsAsync(
            context,
            builder.Operations,
            CancellationToken.None));

        // Assert
        Assert.True(ready == (failure is null), failure?.ToString() ?? "The server accepted the migration.");
        Assert.True(
            ready == (report.Status == SafeMigrationReportStatus.Ready),
            string.Join(
                ", ",
                report.Assessments.Select(static value => $"{value.ObservedState}/{value.AnalysisCode}")));
    }

    private static void AlterNote(
        MigrationBuilder builder,
        bool oldNullable,
        bool nullable
    ) => builder.AlterColumnIfDifferentFromModel(model => model.AlterColumn<int>(
        "note",
        "renamed_rows",
        "INTEGER",
        nullable: nullable,
        oldClrType: typeof(int),
        oldType: "INTEGER",
        oldNullable: oldNullable));
}
