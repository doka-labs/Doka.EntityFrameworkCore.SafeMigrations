namespace Doka.EntityFrameworkCore.SafeMigrations.Sqlite.Tests;

/// <summary>Exercises operation matrix with independently owned SQLite state.</summary>
public sealed class SqliteSafeMigrationOperationMatrixIntegrationTests : SqliteSafeMigrationCatalogIntegrationTests
{
    /// <summary>
    /// Existing table drop rename and independent add apply in one structural batch.
    /// </summary>
    [Fact]
    public async Task ExistingTableDropRenameAndIndependentAdd_ApplyInOneStructuralBatch()
    {
        // Arrange
        await using var connection = await OpenConnectionAsync(cancellationToken: CancellationToken.None);
        await ExecuteSqlAsync(
            connection,
            """
            CREATE TABLE column_transition (Id INTEGER NOT NULL, old_code TEXT NULL,
            LegacyCode INTEGER NULL, CONSTRAINT PK_column_transition PRIMARY KEY (Id));
            INSERT INTO column_transition (Id,
            old_code, LegacyCode) VALUES (1, 'kept', 7);
            """,
            cancellationToken: CancellationToken.None);

        await using var context = new SqliteColumnTransitionTestContext(connection);
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.DropColumnIfExists("LegacyCode", "column_transition");
        builder.RenameColumnIfExists("old_code", "column_transition", "renamed_code");
        builder.AddColumnIfNotExists<string>(
            "AddedCode",
            "column_transition",
            type: "TEXT",
            nullable: true);

        // Act
        await ExecuteOperationsAsync(context, builder.Operations, cancellationToken: CancellationToken.None);
        await ExecuteOperationsAsync(context, builder.Operations, cancellationToken: CancellationToken.None);

        var observedScalar1 = await ScalarIntAsync(
            connection,
            "SELECT COUNT(*) FROM column_transition "
            + "WHERE Id = 1 AND renamed_code = 'kept' AND AddedCode IS NULL;",
            cancellationToken: CancellationToken.None);

        var observedScalar2 = await ScalarIntAsync(
            connection,
            "SELECT COUNT(*) FROM pragma_table_xinfo('column_transition') "
            + "WHERE name IN ('old_code', 'LegacyCode');",
            cancellationToken: CancellationToken.None);

        // Assert
        Assert.Equal(
            1,
            observedScalar1);

        Assert.Equal(
            0,
            observedScalar2);
    }

    /// <summary>
    /// Existing table rename does not trust stale definition of renamed target.
    /// </summary>
    [Fact]
    public async Task ExistingTableRename_DoesNotTrustStaleDefinitionOfRenamedTarget()
    {
        // Arrange
        await using var connection = await OpenConnectionAsync(cancellationToken: CancellationToken.None);
        await ExecuteSqlAsync(
            connection,
            "CREATE TABLE rename_target (Id INTEGER NOT NULL, old_code TEXT NULL, "
            + "CONSTRAINT PK_rename_target PRIMARY KEY (Id));",
            cancellationToken: CancellationToken.None);

        await using var context = new SqliteColumnTransitionTestContext(connection);
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.RenameColumnIfExists("old_code", "rename_target", "renamed_code");
        builder.AddColumnIfNotExists<int>(
            "renamed_code",
            "rename_target",
            type: "INTEGER",
            nullable: true);

        // Act
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            ExecuteOperationsAsync(context, builder.Operations, cancellationToken: CancellationToken.None));

        var observedScalar1 = await ScalarIntAsync(
            connection,
            "SELECT COUNT(*) FROM pragma_table_xinfo('rename_target') WHERE name = 'old_code';",
            cancellationToken: CancellationToken.None);

        // Assert
        Assert.Contains("projected_structure_state_unknown", exception.Message, StringComparison.Ordinal);
        Assert.Equal(
            1,
            observedScalar1);
    }

    /// <summary>
    /// Table lifecycle create rename drop and replay remain idempotent.
    /// </summary>
    [Fact]
    public async Task TableLifecycle_CreateRenameDropAndReplayRemainIdempotent()
    {
        // Arrange
        await using var connection = await OpenConnectionAsync(cancellationToken: CancellationToken.None);
        await using var context = CreateContext(connection);
        var runner = context.GetService<ISafeMigrationRunner>();
        var create = new MigrationBuilder(context.Database.ProviderName!);
        create.CreateTableIfNotExists(
            "lifecycle_source",
            table => new
            {
                Id = table.Column<int>(type: "INTEGER", nullable: false),
            },
            constraints: table => table.PrimaryKey("pk_lifecycle_source", value => value.Id));

        var rename = new MigrationBuilder(context.Database.ProviderName!);
        rename.RenameTableIfExists("lifecycle_source", "lifecycle_target");
        var drop = new MigrationBuilder(context.Database.ProviderName!);
        drop.DropTableIfExists("lifecycle_target");

        // Act
        await ExecuteOperationsAsync(context, create.Operations, cancellationToken: CancellationToken.None);
        await ExecuteOperationsAsync(context, create.Operations, cancellationToken: CancellationToken.None);
        await ExecuteOperationsAsync(context, rename.Operations, cancellationToken: CancellationToken.None);
        await ExecuteOperationsAsync(context, rename.Operations, cancellationToken: CancellationToken.None);
        await ExecuteOperationsAsync(context, drop.Operations, cancellationToken: CancellationToken.None);
        await ExecuteOperationsAsync(context, drop.Operations, cancellationToken: CancellationToken.None);

        var report = await runner.AnalyzeAsync(
            context,
            drop.Operations,
            new SafeMigrationRunOptions("sqlite-table-lifecycle-replay"),
            cancellationToken: CancellationToken.None);

        var observedScalar1 = await ScalarIntAsync(
            connection,
            "SELECT COUNT(*) FROM main.sqlite_schema "
            + "WHERE type = 'table' AND name IN ('lifecycle_source', 'lifecycle_target');",
            cancellationToken: CancellationToken.None);

        // Assert
        var assessment = Assert.Single(report.Assessments);
        Assert.Equal(SafeMigrationAction.NoOp, assessment.Action);
        Assert.True(assessment.PostconditionSatisfied);
        Assert.Equal(
            0,
            observedScalar1);
    }

    /// <summary>
    /// Column lifecycle default rename alter and drop preserve existing rows.
    /// </summary>
    [Fact]
    public async Task ColumnLifecycle_DefaultRenameAlterAndDropPreserveExistingRows()
    {
        // Arrange
        await using var connection = await OpenConnectionAsync(cancellationToken: CancellationToken.None);
        await ExecuteSqlAsync(
            connection,
            """
            CREATE TABLE rebuild_entities (Id INTEGER NOT NULL, Code TEXT NULL, Legacy
            TEXT NULL,
            CONSTRAINT pk_rebuild_entities PRIMARY KEY (Id), CONSTRAINT uq_rebuild_entities_code
            UNIQUE (Code),
            CONSTRAINT ck_rebuild_entities_code CHECK (length("Code") > 0)); INSERT
            INTO rebuild_entities (Id,
            Code, Legacy) VALUES (1, 'existing', 'remove');
            """,
            cancellationToken: CancellationToken.None);

        await using var context = CreateContext(connection);
        var add = new MigrationBuilder(context.Database.ProviderName!);
        add.AddColumnIfNotExists<string>(
            "Temporary",
            "rebuild_entities",
            type: "TEXT",
            nullable: false,
            defaultValue: "created");

        var rename = new MigrationBuilder(context.Database.ProviderName!);
        rename.RenameColumnIfExists("Temporary", "rebuild_entities", "Renamed");
        var rebuild = new MigrationBuilder(context.Database.ProviderName!);
        rebuild.DropColumnIfExists("Renamed", "rebuild_entities");
        rebuild.DropColumnIfExists("Legacy", "rebuild_entities");
        rebuild.AlterColumnIfDifferent(
            "rebuild_entities",
            new ExpectedColumnDefinition("Code", typeof(string), isNullable: false, storeType: "TEXT"),
            new ExpectedColumnDefinition("Code", typeof(string), isNullable: true, storeType: "TEXT"),
            SafeMigrationPolicy.RepairIfSafe);

        // Act
        await ExecuteOperationsAsync(context, add.Operations, cancellationToken: CancellationToken.None);
        await ExecuteOperationsAsync(context, rename.Operations, cancellationToken: CancellationToken.None);
        await ExecuteOperationsAsync(context, rebuild.Operations, cancellationToken: CancellationToken.None);
        await ExecuteOperationsAsync(context, rebuild.Operations, cancellationToken: CancellationToken.None);

        var report = await context
            .GetService<ISafeMigrationRunner>()
            .AnalyzeAsync(
                context,
                rebuild.Operations,
                new SafeMigrationRunOptions("sqlite-column-lifecycle-replay"),
                cancellationToken: CancellationToken.None);

        var observedScalar1 = await ScalarIntAsync(
            connection,
            "SELECT COUNT(*) FROM rebuild_entities WHERE Id = 1 AND Code = 'existing';",
            cancellationToken: CancellationToken.None);

        var observedScalar2 = await ScalarIntAsync(
            connection,
            "SELECT COUNT(*) FROM pragma_table_xinfo('rebuild_entities') "
            + "WHERE name IN ('Legacy', 'Temporary', 'Renamed');",
            cancellationToken: CancellationToken.None);

        var observedScalar3 = await ScalarIntAsync(
            connection,
            "SELECT COUNT(*) FROM pragma_table_xinfo('rebuild_entities') "
            + "WHERE name = 'Code' AND \"notnull\" = 1;",
            cancellationToken: CancellationToken.None);

        // Assert
        Assert.Equal(SafeMigrationReportStatus.Ready, report.Status);
        Assert.All(report.Assessments, assessment => Assert.Equal(SafeMigrationAction.NoOp, assessment.Action));
        Assert.Equal(
            1,
            observedScalar1);

        Assert.Equal(
            0,
            observedScalar2);

        Assert.Equal(
            1,
            observedScalar3);
    }

    /// <summary>A generated arithmetic column applies, replays and retains its physical SQLite facets.</summary>
    [Fact]
    public async Task GeneratedArithmeticColumn_IsComparedByPhysicalFacet()
    {
        // Arrange
        await using var connection = await OpenConnectionAsync(cancellationToken: CancellationToken.None);
        await ExecuteSqlAsync(
            connection,
            "CREATE TABLE generated_values (a INTEGER NOT NULL, b INTEGER NOT NULL);",
            cancellationToken: CancellationToken.None);

        await using var context = CreateContext(connection);
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.EnsureColumn(
            "generated_values",
            new ExpectedColumnDefinition(
                "sum_value",
                typeof(int),
                isNullable: false,
                storeType: "INTEGER",
                computedExpression: SafeMigrationSql.Binary(
                    SafeMigrationSql.Identifier("a"),
                    SafeMigrationSqlBinaryOperator.Add,
                    SafeMigrationSql.Identifier("b")),
                isStored: false),
            SafeMigrationPolicy.ThrowIfDifferent);

        // Act
        await ExecuteOperationsAsync(context, builder.Operations, cancellationToken: CancellationToken.None);
        await ExecuteOperationsAsync(context, builder.Operations, cancellationToken: CancellationToken.None);

        var report = await context
            .GetService<ISafeMigrationRunner>()
            .AnalyzeAsync(
                context,
                builder.Operations,
                new SafeMigrationRunOptions("sqlite-generated-columns-replay"),
                cancellationToken: CancellationToken.None);

        var observedScalar1 = await ScalarIntAsync(
            connection,
            "SELECT COUNT(*) FROM pragma_table_xinfo('generated_values') "
            + "WHERE name = 'sum_value' AND hidden = 2 AND \"notnull\" = 1;",
            cancellationToken: CancellationToken.None);

        // Assert
        Assert.Equal(SafeMigrationReportStatus.Ready, report.Status);
        Assert.Equal(
            SafeMigrationAction.NoOp,
            Assert.Single(report.Assessments)
                .Action);

        Assert.Equal(
            1,
            observedScalar1);
    }

    /// <summary>A string default and collation apply, replay and match their physical persisted facets.</summary>
    [Fact]
    public async Task StringDefaultAndCollation_AreComparedByPhysicalFacet()
    {
        // Arrange
        await using var connection = await OpenConnectionAsync(cancellationToken: CancellationToken.None);
        await ExecuteSqlAsync(
            connection,
            "CREATE TABLE generated_values (a INTEGER NOT NULL, b INTEGER NOT NULL);",
            cancellationToken: CancellationToken.None);

        await using var context = CreateContext(connection);
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.AddColumnIfNotExists<string>(
            "code",
            "generated_values",
            type: "TEXT",
            nullable: false,
            defaultValue: "default",
            collation: new SafeMigrationCollationIdentifier("NOCASE"));

        // Act
        await ExecuteOperationsAsync(context, builder.Operations, cancellationToken: CancellationToken.None);
        await ExecuteOperationsAsync(context, builder.Operations, cancellationToken: CancellationToken.None);
        var report = await context
            .GetService<ISafeMigrationRunner>()
            .AnalyzeAsync(
                context,
                builder.Operations,
                new SafeMigrationRunOptions("sqlite-string-default-collation-replay"),
                cancellationToken: CancellationToken.None);

        var snapshot = SqliteSafeMigrationCatalog.Read(connection, transaction: null);
        var column = snapshot
            .Tables["generated_values"]
            .Columns["code"];

        // Assert
        Assert.Equal(SafeMigrationReportStatus.Ready, report.Status);
        Assert.Equal(
            SafeMigrationAction.NoOp,
            Assert.Single(report.Assessments)
                .Action);

        Assert.Equal("TEXT", column.StoreType);
        Assert.False(column.IsNullable);
        Assert.Equal("'default'", column.DefaultSql);
        Assert.Equal("NOCASE", column.Collation);
    }

    /// <summary>
    /// Stored generated column add is rejected before DDL.
    /// </summary>
    [Fact]
    public async Task StoredGeneratedColumnAdd_IsRejectedBeforeDdl()
    {
        // Arrange
        await using var connection = await OpenConnectionAsync(cancellationToken: CancellationToken.None);
        await ExecuteSqlAsync(
            connection,
            "CREATE TABLE generated_values (a INTEGER NOT NULL, b INTEGER NOT NULL);",
            cancellationToken: CancellationToken.None);

        await using var context = CreateContext(connection);
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.EnsureColumn(
            "generated_values",
            new ExpectedColumnDefinition(
                "sum_value",
                typeof(int),
                isNullable: false,
                storeType: "INTEGER",
                computedExpression: SafeMigrationSql.Binary(
                    SafeMigrationSql.Identifier("a"),
                    SafeMigrationSqlBinaryOperator.Add,
                    SafeMigrationSql.Identifier("b")),
                isStored: true),
            SafeMigrationPolicy.ThrowIfDifferent);

        // Act
        var report = await context
            .GetService<ISafeMigrationRunner>()
            .AnalyzeAsync(
                context,
                builder.Operations,
                new SafeMigrationRunOptions("sqlite-stored-generated-column"),
                cancellationToken: CancellationToken.None);

        var observedScalar1 = await ScalarIntAsync(
            connection,
            "SELECT COUNT(*) FROM pragma_table_xinfo('generated_values') WHERE name = 'sum_value';",
            cancellationToken: CancellationToken.None);

        // Assert
        var assessment = Assert.Single(report.Assessments);
        Assert.Equal(SafeMigrationObservedState.Unsupported, assessment.ObservedState);
        Assert.Equal("stored_generated_column_add", assessment.AnalysisCode);
        Assert.Equal(SafeMigrationAction.RejectUnsupported, assessment.Action);
        Assert.Equal(
            0,
            observedScalar1);
    }

    /// <summary>
    /// Unsupported column facets fail closed before DDL.
    /// </summary>
    /// <param name="rowVersion">The row version defining this isolated fixture case.</param>
    /// <param name="comment">The comment defining this isolated fixture case.</param>
    /// <param name="expectedCode">The exact expected code.</param>
    [Theory]
    [InlineData(true, false, "row_version")]
    [InlineData(false, true, "column_comments")]
    public async Task UnsupportedColumnFacets_FailClosedBeforeDdl(
        bool rowVersion,
        bool comment,
        string expectedCode
    )
    {
        // Arrange
        await using var connection = await OpenConnectionAsync(cancellationToken: CancellationToken.None);
        await ExecuteSqlAsync(
            connection,
            "CREATE TABLE unsupported_columns (id INTEGER NOT NULL);",
            cancellationToken: CancellationToken.None);

        await using var context = CreateContext(connection);
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.AddColumnIfNotExists<byte[]>(
            "unsupported_value",
            "unsupported_columns",
            type: "BLOB",
            nullable: true,
            rowVersion: rowVersion,
            comment: comment
                ? "unsupported"
                : null);

        // Act
        var report = await context
            .GetService<ISafeMigrationRunner>()
            .AnalyzeAsync(
                context,
                builder.Operations,
                new SafeMigrationRunOptions("sqlite-unsupported-column"),
                cancellationToken: CancellationToken.None);

        var observedScalar1 = await ScalarIntAsync(
            connection,
            "SELECT COUNT(*) FROM pragma_table_xinfo('unsupported_columns') "
            + "WHERE name = 'unsupported_value';",
            cancellationToken: CancellationToken.None);

        // Assert
        var assessment = Assert.Single(report.Assessments);
        Assert.Equal(SafeMigrationObservedState.Unsupported, assessment.ObservedState);
        Assert.Equal(expectedCode, assessment.AnalysisCode);
        Assert.Equal(SafeMigrationAction.RejectUnsupported, assessment.Action);
        Assert.Equal(
            0,
            observedScalar1);
    }

    /// <summary>The SQLite main schema is already present and needs no migration command.</summary>
    [Fact]
    public async Task SchemaIntent_MainIsNoOp()
    {
        // Arrange
        await using var connection = await OpenConnectionAsync(cancellationToken: CancellationToken.None);
        await using var context = CreateContext(connection);
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.EnsureSchemaExists("main");

        // Act
        var report = await context
            .GetService<ISafeMigrationRunner>()
            .AnalyzeAsync(
                context,
                builder.Operations,
                new SafeMigrationRunOptions("sqlite-schema-boundary"),
                cancellationToken: CancellationToken.None);

        // Assert
        var assessment = Assert.Single(report.Assessments);
        Assert.Equal(SafeMigrationObservedState.Matching, assessment.ObservedState);
        Assert.Equal(SafeMigrationAction.NoOp, assessment.Action);
    }

    /// <summary>An attached schema cannot be mistaken for the owned main database.</summary>
    [Fact]
    public async Task SchemaIntent_ForeignSchemaIsRejected()
    {
        // Arrange
        await using var connection = await OpenConnectionAsync(cancellationToken: CancellationToken.None);
        await using var context = CreateContext(connection);
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.EnsureSchemaExists("attached");

        // Act
        var report = await context
            .GetService<ISafeMigrationRunner>()
            .AnalyzeAsync(
                context,
                builder.Operations,
                new SafeMigrationRunOptions("sqlite-foreign-schema-boundary"),
                cancellationToken: CancellationToken.None);

        // Assert
        var assessment = Assert.Single(report.Assessments);
        Assert.Equal("database_qualifier_mismatch", assessment.AnalysisCode);
        Assert.Equal(SafeMigrationAction.RejectUnsupported, assessment.Action);
    }

    /// <summary>The main database identity does not authorize unsupported schema deletion.</summary>
    [Fact]
    public async Task SchemaIntent_DropSchemaIsRejected()
    {
        // Arrange
        await using var connection = await OpenConnectionAsync(cancellationToken: CancellationToken.None);
        await using var context = CreateContext(connection);
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.DropSchemaIfExists("main");

        // Act
        var report = await context
            .GetService<ISafeMigrationRunner>()
            .AnalyzeAsync(
                context,
                builder.Operations,
                new SafeMigrationRunOptions("sqlite-drop-schema-boundary"),
                cancellationToken: CancellationToken.None);

        // Assert
        var assessment = Assert.Single(report.Assessments);
        Assert.Equal("schema_operations", assessment.AnalysisCode);
        Assert.Equal(SafeMigrationAction.RejectUnsupported, assessment.Action);
    }

    /// <summary>
    /// Virtual table mutation is rejected without catalog damage.
    /// </summary>
    [Fact]
    public async Task VirtualTableMutation_IsRejectedWithoutCatalogDamage()
    {
        // Arrange
        await using var connection = await OpenConnectionAsync(cancellationToken: CancellationToken.None);
        await ExecuteSqlAsync(
            connection,
            "CREATE VIRTUAL TABLE search_documents USING fts5(content);",
            cancellationToken: CancellationToken.None);

        await using var context = CreateContext(connection);
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.AddColumnIfNotExists<string>(
            "metadata",
            "search_documents",
            type: "TEXT",
            nullable: true);

        // Act
        var report = await context
            .GetService<ISafeMigrationRunner>()
            .AnalyzeAsync(
                context,
                builder.Operations,
                new SafeMigrationRunOptions("sqlite-virtual-table"),
                cancellationToken: CancellationToken.None);

        var observedScalar1 = await ScalarIntAsync(
            connection,
            "SELECT COUNT(*) FROM main.sqlite_schema "
            + "WHERE type = 'table' AND name = 'search_documents';",
            cancellationToken: CancellationToken.None);

        // Assert
        var assessment = Assert.Single(report.Assessments);
        Assert.Equal(SafeMigrationObservedState.Unsupported, assessment.ObservedState);
        Assert.Equal("virtual_table", assessment.AnalysisCode);
        Assert.Equal(
            1,
            observedScalar1);
    }
}
