namespace Doka.EntityFrameworkCore.SafeMigrations.MySql.Tests;

/// <summary>Runs column renames whose old name a default or generated expression of the table still reads.</summary>
public sealed partial class MySqlColumnRenameDependencyIntegrationTests : MySqlSafeMigrationIntegrationTests
{
    private const string Table = "renamed_column_owner";

    /// <summary>Uses the shared native engine and independently leased test databases.</summary>
    /// <param name="fixture">The assembly-owned MySQL or MariaDB engine.</param>
    public MySqlColumnRenameDependencyIntegrationTests(
        MySqlEngineContainerFixture fixture
    ) : base(fixture) { }

    /// <summary>The sequence EF Core scaffolds passes preflight and then really migrates the table.</summary>
    /// <param name="scenario">The dependent shape.</param>
    /// <param name="columns">The native dependent columns before the migration.</param>
    /// <param name="expected">The dependent values of a row inserted afterward with source 20 and other 3.</param>
    [Theory]
    [InlineData("default", "result int NULL DEFAULT (`old_source` + 1)", "21")]
    [InlineData("changed-default", "result int NULL DEFAULT (`old_source` + 1)", "25")]
    [InlineData("commented-default", "result int NULL DEFAULT (`old_source` + 1) COMMENT 'it''s a \\\\ note'", "21")]
    [InlineData("virtual", "result int GENERATED ALWAYS AS (`old_source` + 1) VIRTUAL", "21")]
    [InlineData("stored", "result int GENERATED ALWAYS AS (`old_source` + 1) STORED, KEY ix_result (result)", "21")]
    [InlineData(
        "both",
        "result int NULL DEFAULT (`old_source` + 1), twice int GENERATED ALWAYS AS (`old_source` * 2) STORED",
        "21|40")]
    [InlineData("two-sources", "result int NULL DEFAULT (`old_source` + `other`)", "23")]
    [InlineData("renamed-dependent", "result int NULL DEFAULT (`old_source` + 1)", "21")]
    [InlineData("three-step", "result int NULL DEFAULT (`old_source` + 1)", "21")]
    [InlineData("unrelated-default", "result int NULL DEFAULT (`other` + 1)", "5")]
    [InlineData("renamed-table", "result int NULL DEFAULT (`old_source` + 1)", "21")]
    [InlineData(
        "literal-only",
        "result varchar(80) NULL DEFAULT (concat('it''s `old_source`', 'x'))",
        "it's `old_source`x")]
    [InlineData("added-generated", null, "21")]
    [InlineData("added-default", null, "21")]
    public async Task ScaffoldedRenameMigratesDependentColumns(
        string scenario,
        string? columns,
        string expected
    )
    {
        // Arrange
        var connectionString = await CreateDatabaseAsync(CancellationToken.None);
        await using var context = CreateContext(connectionString);
        await CreateTableAsync(connectionString, columns, CancellationToken.None);
        if (scenario == "renamed-table")
        {
            await ExecuteSqlAsync(
                connectionString,
                $"RENAME TABLE `{Table}` TO `legacy_owner`;",
                cancellationToken: CancellationToken.None);
        }

        var operations = BuildScenario(context, scenario);

        // Act
        var report = await AnalyzeAsync(context, operations, CancellationToken.None);
        var failure = await Record.ExceptionAsync(() => ExecuteOperationsAsync(
            context,
            operations,
            CancellationToken.None));

        var values = failure is null
            ? await InsertAndReadAsync(connectionString, scenario, CancellationToken.None)
            : null;

        var kept = failure is null
            ? await ScalarIntAsync(
                connectionString,
                $"SELECT COUNT(*) FROM `{Table}` WHERE id = 1 AND source = 7;",
                cancellationToken: CancellationToken.None)
            : 0;

        // Assert
        // WHY: The preflight cannot observe columns under a table name that does not exist yet and stays closed.
        Assert.True(
            (report.Status == SafeMigrationReportStatus.Ready) == (scenario != "renamed-table"),
            string.Join(", ", report.Assessments.Select(static value => $"{value.ObservedState}/{value.AnalysisCode}")));

        Assert.True(failure is null, failure?.ToString());
        Assert.Equal(expected, values);
        Assert.Equal(1, kept);
    }

    /// <summary>A rename MySQL cannot execute is refused before the table changes.</summary>
    /// <param name="scenario">The reason the dependent is not covered.</param>
    /// <param name="columns">The native dependent columns.</param>
    /// <param name="code">The stable refusal code on MySQL.</param>
    [Theory]
    [InlineData(
        "rename-only",
        "result int NULL DEFAULT (`OLD_SOURCE` + 1)",
        "default_expression_column_dependency")]
    [InlineData(
        "default",
        "result int NULL DEFAULT (`old_source` + 9)",
        "column_rename_dependent_mismatch")]
    [InlineData(
        "default",
        "result int NULL DEFAULT (`old_source` + 1), more int NULL DEFAULT (`old_source` + 2)",
        "default_expression_column_dependency")]
    [InlineData(
        "default",
        "result int NULL DEFAULT (`old_source` + 1), more int GENERATED ALWAYS AS (`old_source` + 2) VIRTUAL",
        "generated_column_rename_unproven")]
    public async Task UncoveredDependentRefusesRenameBeforeAnyChange(
        string scenario,
        string columns,
        string code
    )
    {
        // Arrange
        var connectionString = await CreateDatabaseAsync(CancellationToken.None);
        await using var context = CreateContext(connectionString);
        await CreateTableAsync(connectionString, columns, CancellationToken.None);
        var operations = BuildScenario(context, scenario);

        // Act
        var report = await AnalyzeAsync(context, operations, CancellationToken.None);
        var failure = await Record.ExceptionAsync(() => ExecuteOperationsAsync(
            context,
            operations,
            CancellationToken.None));

        var unchanged = await ScalarIntAsync(
            connectionString,
            $"""
            SELECT COUNT(*) FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_SCHEMA = DATABASE()
            AND TABLE_NAME = '{Table}' AND COLUMN_NAME = 'old_source';
            """,
            cancellationToken: CancellationToken.None);

        // Assert
        if (Fixture.ServerVersion.IsMariaDb)
        {
            // WHY: MariaDB rewrites dependent expressions itself, so its plain rename stays available.
            Assert.Equal(SafeMigrationAction.Apply, report.Assessments[0].Action);
            Assert.Equal(0, unchanged);

            // WHY: Only the drifted dependent fails its own later change, which needs the authored old definition.
            var accepted = code != "column_rename_dependent_mismatch";
            Assert.Equal(accepted, report.Status == SafeMigrationReportStatus.Ready);
            Assert.Equal(accepted, failure is null);

            return;
        }

        Assert.Equal(SafeMigrationReportStatus.Blocked, report.Status);
        Assert.Equal(SafeMigrationAction.RejectUnsupported, report.Assessments[0].Action);
        Assert.Equal(code, report.Assessments[0].AnalysisCode);
        Assert.NotNull(failure);
        Assert.Equal(1, unchanged);
    }

    /// <summary>Several pending renames pass one preflight and then migrate, also from an empty database.</summary>
    /// <param name="createFirst">Whether the table already exists with a row before the preflight.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PendingRenamesPassPreflightAndMigrate(
        bool createFirst
    )
    {
        // Arrange
        var connectionString = await CreateDatabaseAsync(CancellationToken.None);
        await using var context = new ColumnRenameDbContext(connectionString, Fixture.ServerVersion);
        var migrator = context.GetService<IMigrator>();
        if (createFirst)
        {
            await migrator.MigrateAsync(ColumnRenameDbContext.CreateMigrationId, CancellationToken.None);
            await ExecuteSqlAsync(
                connectionString,
                $"INSERT INTO `{ColumnRenameDbContext.TableName}` (id, old_source) VALUES (1, 7);",
                cancellationToken: CancellationToken.None);
        }

        // Act
        var report = await context
            .GetService<ISafeMigrationRunner>()
            .AnalyzePendingMigrationsAsync(
                context,
                new SafeMigrationRunOptions("pending-column-renames"),
                CancellationToken.None);

        var failure = await Record.ExceptionAsync(() => migrator.MigrateAsync(
            cancellationToken: CancellationToken.None));

        // Assert
        Assert.True(
            report.Status == SafeMigrationReportStatus.Ready,
            string.Join(", ", report.Assessments.Select(static value => $"{value.ObservedState}/{value.AnalysisCode}")));

        Assert.True(failure is null, failure?.ToString());
        await AssertRenamedTableAsync(connectionString, CancellationToken.None);
    }

    /// <summary>The idempotent script contains the combined rename and can run twice.</summary>
    [Fact]
    public async Task IdempotentScriptRenamesDependentColumns()
    {
        // Arrange
        var connectionString = await CreateDatabaseAsync(CancellationToken.None);
        await using var context = new ColumnRenameDbContext(connectionString, Fixture.ServerVersion);
        var script = context
            .GetService<IMigrator>()
            .GenerateScript(options: MigrationsSqlGenerationOptions.Idempotent);

        // Act
        await ExecuteMigrationScriptAsync(connectionString, script, CancellationToken.None);
        await ExecuteMigrationScriptAsync(connectionString, script, CancellationToken.None);

        // Assert
        await AssertRenamedTableAsync(connectionString, CancellationToken.None);
    }

    /// <summary>The preflight agrees with the server about which dependencies block an operation.</summary>
    /// <param name="scenario">The migration.</param>
    /// <param name="columns">The additional table members.</param>
    /// <param name="mySql">Whether MySQL accepts the migration.</param>
    /// <param name="mariaDb">Whether MariaDB accepts the migration.</param>
    [Theory]
    [InlineData("rename-only", "result int NULL, CONSTRAINT ck_source CHECK (old_source > 0)", false, true)]
    [InlineData("drop-source", "result int NULL DEFAULT (`old_source` + 1)", false, false)]
    [InlineData("drop-source", "result int NULL, CONSTRAINT ck_source CHECK (old_source > 0)", true, true)]
    [InlineData("drop-source", "result int NULL, CONSTRAINT ck_source CHECK (old_source <> other)", false, false)]
    [InlineData("drop-source", "result varchar(80) NULL DEFAULT (concat('it''s `old_source`', 'x'))", true, true)]
    [InlineData("rename-without-check", "result int NULL, CONSTRAINT ck_source CHECK (old_source > 0)", true, true)]
    [InlineData("nullable-key", "result int NULL", false, false)]
    public async Task PreflightAgreesWithServerAboutDependencies(
        string scenario,
        string columns,
        bool mySql,
        bool mariaDb
    )
    {
        // Arrange
        var connectionString = await CreateDatabaseAsync(CancellationToken.None);
        await using var context = CreateContext(connectionString);
        await CreateTableAsync(connectionString, columns, CancellationToken.None);
        var operations = BuildScenario(context, scenario);

        // Act
        var report = await AnalyzeAsync(context, operations, CancellationToken.None);
        var failure = await Record.ExceptionAsync(() => ExecuteOperationsAsync(
            context,
            operations,
            CancellationToken.None));

        // Assert
        var accepted = Fixture.ServerVersion.IsMariaDb
            ? mariaDb
            : mySql;

        Assert.True(accepted == (failure is null), failure?.ToString() ?? "The server accepted the migration.");
        Assert.True(
            accepted == (report.Status == SafeMigrationReportStatus.Ready),
            string.Join(", ", report.Assessments.Select(static value => $"{value.ObservedState}/{value.AnalysisCode}")));
    }

    /// <summary>Functional indexes block both operations until an earlier operation drops the index.</summary>
    /// <param name="scenario">The migration.</param>
    /// <param name="ready">Whether the server accepts it.</param>
    [Theory]
    [InlineData("rename-only", false)]
    [InlineData("drop-source", false)]
    [InlineData("rename-without-index", true)]
    public async Task FunctionalIndexBlocksRenameAndDrop(
        string scenario,
        bool ready
    )
    {
        if (Fixture.ServerVersion.IsMariaDb)
        {
            Assert.Skip("MariaDB has no functional indexes.");
        }

        // Arrange
        var connectionString = await CreateDatabaseAsync(CancellationToken.None);
        await using var context = CreateContext(connectionString);
        await CreateTableAsync(
            connectionString,
            "result int NULL, KEY ix_source ((old_source + 1))",
            CancellationToken.None);

        var operations = BuildScenario(context, scenario);

        // Act
        var report = await AnalyzeAsync(context, operations, CancellationToken.None);
        var failure = await Record.ExceptionAsync(() => ExecuteOperationsAsync(
            context,
            operations,
            CancellationToken.None));

        // Assert
        Assert.Equal(ready, report.Status == SafeMigrationReportStatus.Ready);
        Assert.Equal(ready, failure is null);
        if (!ready)
        {
            Assert.Equal("functional_index_column_dependency", report.Assessments[0].AnalysisCode);
        }
    }

    private static async Task AssertRenamedTableAsync(
        string connectionString,
        CancellationToken cancellationToken
    )
    {
        await ExecuteSqlAsync(
            connectionString,
            $"INSERT INTO `{ColumnRenameDbContext.TableName}` (id, origin) VALUES (2, 20);",
            cancellationToken: cancellationToken);

        Assert.Equal(
            1,
            await ScalarIntAsync(
                connectionString,
                $"SELECT COUNT(*) FROM `{ColumnRenameDbContext.TableName}` WHERE id = 2 AND result = 21 AND twice = 40;",
                cancellationToken: cancellationToken));
    }

    private static async Task CreateTableAsync(
        string connectionString,
        string? columns,
        CancellationToken cancellationToken
    ) => await ExecuteSqlAsync(
        connectionString,
        $"""
        CREATE TABLE `{Table}` (id int NOT NULL PRIMARY KEY, old_source int NULL, other int NULL{(columns is null
            ? string.Empty
            : ", " + columns)});
        INSERT INTO `{Table}` (id, old_source, other) VALUES (1, 7, 11);
        """,
        cancellationToken: cancellationToken);

    private static Task<SafeMigrationRunReport> AnalyzeAsync(
        DbContext context,
        IReadOnlyList<MigrationOperation> operations,
        CancellationToken cancellationToken
    ) => context
        .GetService<ISafeMigrationRunner>()
        .AnalyzeAsync(
            context,
            operations,
            new SafeMigrationRunOptions("column-rename-dependency"),
            cancellationToken);

    private static async Task<string?> InsertAndReadAsync(
        string connectionString,
        string scenario,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();

        var other = scenario == "two-sources"
            ? "another"
            : "other";

        var result = scenario switch
        {
            "both" => "CONCAT(result, '|', twice)",
            "renamed-dependent" => "outcome",
            _ => "result",
        };

        await using var connection = new MySqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = $"""
            INSERT INTO `{Table}` (id, source, `{other}`) VALUES (2, 20, 3);
            SELECT CAST({result} AS CHAR) FROM `{Table}` WHERE id = 2;
            """;

        return Convert.ToString(
            await command.ExecuteScalarAsync(cancellationToken),
            CultureInfo.InvariantCulture);
    }

    private static List<MigrationOperation> BuildScenario(
        DbContext context,
        string scenario
    )
    {
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        if (scenario == "three-step")
        {
            AlterDefault(builder, "result", null, "(`old_source` + 1)");
        }

        if (scenario == "drop-source")
        {
            builder.DropColumnIfExists("old_source", Table);

            return builder.Operations;
        }

        if (scenario == "rename-without-check")
        {
            builder.DropCheckConstraintIfExists("ck_source", Table);
        }
        else if (scenario == "rename-without-index")
        {
            builder.DropIndexIfExists("ix_source", Table);
        }
        else if (scenario == "renamed-table")
        {
            builder.RenameTableIfExists("legacy_owner", newName: Table);
        }

        builder.RenameColumnIfExists("old_source", Table, "source");
        switch (scenario)
        {
            case "default":
            case "renamed-table":
                AlterDefault(builder, "result", "(`source` + 1)", "(`old_source` + 1)");
                break;
            case "nullable-key":
                builder.AlterColumnIfDifferentFromModel(model => model.AlterColumn<int>(
                    "id",
                    Table,
                    "int",
                    nullable: true,
                    oldClrType: typeof(int),
                    oldType: "int"));

                break;
            case "changed-default":
                AlterDefault(builder, "result", "(`source` + 5)", "(`old_source` + 1)");
                break;
            case "commented-default":
                AlterDefault(builder, "result", "(`source` + 1)", "(`old_source` + 1)", "it's a \\ note");
                break;
            case "virtual":
            case "stored":
                AlterGenerated(builder, "result", "`source` + 1", "`old_source` + 1", scenario == "stored");
                break;
            case "both":
                AlterDefault(builder, "result", "(`source` + 1)", "(`old_source` + 1)");
                AlterGenerated(builder, "twice", "`source` * 2", "`old_source` * 2", stored: true);
                break;
            case "two-sources":
                builder.RenameColumnIfExists("other", Table, "another");
                AlterDefault(builder, "result", "(`source` + `another`)", "(`old_source` + `other`)");
                break;
            case "renamed-dependent":
                builder.RenameColumnIfExists("result", Table, "outcome");
                AlterDefault(builder, "outcome", "(`source` + 1)", "(`old_source` + 1)");
                break;
            case "three-step":
                AlterDefault(builder, "result", "(`source` + 1)", null);
                break;
            case "unrelated-default":
                AlterDefault(builder, "result", "(`other` + 2)", "(`other` + 1)");
                break;
            case "added-generated":
                builder.AddColumnIfNotExistsFromModel(model => model.AddColumn<int>(
                    "result",
                    Table,
                    "int",
                    nullable: true,
                    computedColumnSql: "`source` + 1",
                    stored: false));

                break;
            case "added-default":
                builder.AddColumnIfNotExistsFromModel(model => model.AddColumn<int>(
                    "result",
                    Table,
                    "int",
                    nullable: true,
                    defaultValueSql: "(`source` + 1)"));

                break;
        }

        return builder.Operations;
    }

    private static void AlterDefault(
        MigrationBuilder builder,
        string column,
        string? target,
        string? source,
        string? comment = null
    ) => builder.AlterColumnIfDifferentFromModel(model => model.AlterColumn<int>(
        column,
        Table,
        "int",
        nullable: true,
        defaultValueSql: target,
        comment: comment,
        oldClrType: typeof(int),
        oldType: "int",
        oldNullable: true,
        oldDefaultValueSql: source,
        oldComment: comment));

    private static void AlterGenerated(
        MigrationBuilder builder,
        string column,
        string target,
        string source,
        bool stored
    ) => builder.AlterColumnIfDifferentFromModel(model => model.AlterColumn<int>(
        column,
        Table,
        "int",
        nullable: true,
        computedColumnSql: target,
        stored: stored,
        oldClrType: typeof(int),
        oldType: "int",
        oldNullable: true,
        oldComputedColumnSql: source,
        oldStored: stored));
}
