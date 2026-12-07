namespace Doka.EntityFrameworkCore.SafeMigrations.Sqlite.Tests;

/// <summary>Exercises indexes and catalog with independently owned SQLite state.</summary>
public sealed class SqliteSafeMigrationIndexesAndCatalogIntegrationTests : SqliteSafeMigrationCatalogIntegrationTests
{
    /// <summary>Comment-free and trivia-bearing definitions retain trimmed expressions and ordered keys.</summary>
    [Theory]
    [InlineData("")]
    [InlineData("/* comment */")]
    [InlineData("-- comment\r\n")]
    public async Task Catalog_PreservesExpressionWhitespaceAndQuotedCommentMarkers(
        string trivia
    )
    {
        // Arrange
        await using var connection = await OpenConnectionAsync(cancellationToken: CancellationToken.None);
        await ExecuteSqlAsync(
            connection,
            $"""
            CREATE TABLE parsed_items (Id INTEGER NOT NULL, {trivia}
            Code TEXT DEFAULT '--literal/*literal*/',
            Generated TEXT GENERATED ALWAYS AS (  Code || '/*literal*/'  ) VIRTUAL,
            CONSTRAINT pk_parsed_items PRIMARY KEY (  Id  ), CONSTRAINT uq_parsed_items
            UNIQUE (  Code,
            Id  )); CREATE INDEX ix_parsed_items ON parsed_items (  Code, Id DESC  )
            WHERE   Code IS NOT NULL  ;
            """,
            cancellationToken: CancellationToken.None);

        // Act
        var snapshot = SqliteSafeMigrationCatalog.Read(connection, transaction: null);

        // Assert
        var table = snapshot.Tables["parsed_items"];
        var index = Assert.Single(table.Indexes, value => value.Origin == "c");

        Assert.Equal("pk_parsed_items", table.PrimaryKeyName);
        Assert.Equal("'--literal/*literal*/'", table.Columns["Code"].DefaultSql);
        Assert.Equal("Code || '/*literal*/'", table.Columns["Generated"].GeneratedSql);
        Assert.Collection(
            Assert.Single(table.UniqueConstraints)
                .Columns,
            column => Assert.Equal("Code", column),
            column => Assert.Equal("Id", column));

        Assert.Equal("Code IS NOT NULL", index.Filter);
        Assert.Collection(
            index.Keys.Where(key => key.IsKey),
            key => Assert.Equal("Code", key.Column),
            key => Assert.Equal("Id", key.Column));

        Assert.True(index.Keys[1].Descending);
    }

    /// <summary>
    /// Catalog recovers named constraints generated columns and index facets.
    /// </summary>
    [Fact]
    public async Task Catalog_RecoversNamedConstraintsGeneratedColumnsAndIndexFacets()
    {
        // Arrange
        await using var connection = await OpenConnectionAsync(cancellationToken: CancellationToken.None);
        await ExecuteSqlAsync(
            connection,
            """
            CREATE TABLE catalog_shapes (Id INTEGER NOT NULL, Code TEXT NOT NULL,
            Generated INTEGER GENERATED ALWAYS AS (Id + 1) VIRTUAL, CONSTRAINT pk_catalog_shapes
            PRIMARY KEY (Id),
            CONSTRAINT uq_catalog_shapes_code UNIQUE (Code), CONSTRAINT ck_catalog_shapes_code
            CHECK (length(Code) > 0)); CREATE INDEX ix_catalog_shapes_search ON catalog_shapes
            (Code COLLATE NOCASE ASC,
            Id DESC) WHERE Code IS NOT NULL;
            """,
            cancellationToken: CancellationToken.None);

        // Act
        var snapshot = SqliteSafeMigrationCatalog.Read(connection, transaction: null);

        var table = snapshot.Tables["catalog_shapes"];

        // Assert
        var unique = Assert.Single(table.UniqueConstraints);
        var check = Assert.Single(table.Checks);
        var index = Assert.Single(table.Indexes, value => value.Origin == "c");
        Assert.Equal("uq_catalog_shapes_code", unique.Name);
        Assert.Equal("ck_catalog_shapes_code", check.Name);
        Assert.Equal("Id + 1", table.Columns["Generated"].GeneratedSql);
        Assert.False(table.Columns["Generated"].IsStored);
        Assert.Equal("Code IS NOT NULL", index.Filter);
        Assert.Equal("NOCASE", index.Keys[0].Collation);
        Assert.True(index.Keys[1].Descending);
    }

    /// <summary>
    /// Catalog ignores structural keywords inside literals and comments.
    /// </summary>
    [Fact]
    public async Task Catalog_IgnoresStructuralKeywordsInsideLiteralsAndComments()
    {
        // Arrange
        await using var connection = await OpenConnectionAsync(cancellationToken: CancellationToken.None);
        await ExecuteSqlAsync(
            connection,
            """
            CREATE TABLE catalog_parser_shapes (Id INTEGER NOT NULL, Value TEXT DEFAULT
            'CONSTRAINT phantom PRIMARY KEY AS (phantom)',
            Generated INTEGER GENERATED ALWAYS AS /* expression */ (Id + 1) VIRTUAL,
            CONSTRAINT pk_catalog_parser_shapes PRIMARY KEY (Id)); CREATE INDEX ix_catalog_parser_expression
            ON catalog_parser_shapes (replace(Value,
            'where', 'replacement'));
            """,
            cancellationToken: CancellationToken.None);

        // Act
        var snapshot = SqliteSafeMigrationCatalog.Read(connection, transaction: null);

        var table = snapshot.Tables["catalog_parser_shapes"];

        // Assert
        var index = Assert.Single(table.Indexes, value => value.Origin == "c");
        Assert.Equal("pk_catalog_parser_shapes", table.PrimaryKeyName);
        Assert.Null(table.Columns["Value"].GeneratedSql);
        Assert.Equal("Id + 1", table.Columns["Generated"].GeneratedSql);
        Assert.Null(index.Filter);
    }

    /// <summary>
    /// Catalog uses the latest column constraint name for following checks.
    /// </summary>
    [Fact]
    public async Task Catalog_UsesTheLatestColumnConstraintNameForFollowingChecks()
    {
        // Arrange
        await using var connection = await OpenConnectionAsync(cancellationToken: CancellationToken.None);
        await ExecuteSqlAsync(
            connection,
            """
            CREATE TABLE catalog_column_checks (
                Id INTEGER NOT NULL PRIMARY KEY,
                Status TEXT CONSTRAINT nn_status NOT NULL
                    CONSTRAINT ck_status CHECK (Status <> '') CHECK (length(Status) <= 50)
            );
            """,
            cancellationToken: CancellationToken.None);

        // Act
        var snapshot = SqliteSafeMigrationCatalog.Read(connection, transaction: null);

        var checks = snapshot.Tables["catalog_column_checks"].Checks;

        // Assert
        Assert.Collection(
            checks,
            value => Assert.Equal("ck_status", value.Name),
            value => Assert.Equal("ck_status", value.Name));
    }

    /// <summary>Supported semantic aliases retain genuine drift while sharing the inventory capture.</summary>
    [Fact]
    public async Task UnexpectedObjectInventory_RemovesSemanticAliasesAndRetainsOnlyPhysicalDrift()
    {
        // Arrange
        await using var connection = await OpenConnectionAsync(cancellationToken: CancellationToken.None);
        await ExecuteSqlAsync(
            connection,
            """
            CREATE TABLE inventory_parents (Id INTEGER NOT NULL, CONSTRAINT physical_parent_pk
            PRIMARY KEY (Id)); CREATE TABLE inventory_items (Id INTEGER NOT NULL,
            ParentId INTEGER NULL, Code TEXT NOT NULL, Legacy TEXT NULL, CONSTRAINT
            physical_item_pk PRIMARY KEY (Id),
            CONSTRAINT physical_item_uq UNIQUE (Code), CONSTRAINT physical_item_ck CHECK
            (length(Code) > 0),
            CONSTRAINT physical_item_fk FOREIGN KEY (ParentId) REFERENCES inventory_parents
            (Id)); CREATE INDEX physical_item_parent_idx ON inventory_items (ParentId);
            CREATE INDEX legacy_item_idx ON inventory_items (Legacy);
            """,
            cancellationToken: CancellationToken.None);

        await using var context = CreateContext(connection);
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.CreateTableIfNotExists(
            "inventory_parents",
            table => new
            {
                Id = table.Column<int>(type: "INTEGER", nullable: false),
            },
            constraints: table => table.PrimaryKey("expected_parent_pk", value => value.Id),
            mode: SafeMigrationTableMode.ConvergenceContainer);

        builder.CreateTableIfNotExists(
            "inventory_items",
            table => new
            {
                Id = table.Column<int>(type: "INTEGER", nullable: false),
                ParentId = table.Column<int>(type: "INTEGER", nullable: true),
                Code = table.Column<string>(type: "TEXT", nullable: false),
            },
            constraints: table => table.PrimaryKey("expected_item_pk", value => value.Id),
            mode: SafeMigrationTableMode.ConvergenceContainer);

        builder.AddUniqueConstraintIfNotExists("expected_item_uq", "inventory_items", ["Code"]);
        builder.AddCheckConstraintIfNotExists("expected_item_ck", "inventory_items", "length(Code) > 0");
        builder.AddForeignKeyIfNotExists(
            "expected_item_fk",
            "inventory_items",
            ["ParentId"],
            "inventory_parents",
            ["Id"]);

        builder.CreateIndexIfNotExists(
            "expected_item_parent_idx",
            "inventory_items",
            ["ParentId"]);

        var analyzer = context.GetService<ISafeMigrationProviderAnalyzer>();
        var counter = new CatalogReadCounter(connection);

        // Act
        var inventory = await analyzer.FindUnexpectedObjectsAsync(
            context,
            builder.Operations,
            CancellationToken.None);

        // Assert
        Assert.Equal(1, counter.Count);
        Assert.Collection(
            inventory
                .OrderBy(value => value.ObjectKind)
                .ThenBy(value => value.Name, StringComparer.Ordinal),
            value =>
            {
                Assert.Equal(SafeMigrationDatabaseObjectKind.Column, value.ObjectKind);
                Assert.Equal("Legacy", value.Name);
            },
            value =>
            {
                Assert.Equal(SafeMigrationDatabaseObjectKind.Index, value.ObjectKind);
                Assert.Equal("legacy_item_idx", value.Name);
            });
    }

    /// <summary>
    /// Composite partial index preserves order collation filter and drop replay.
    /// </summary>
    [Fact]
    public async Task CompositePartialIndex_PreservesOrderCollationFilterAndDropReplay()
    {
        // Arrange
        await using var connection = await OpenConnectionAsync(cancellationToken: CancellationToken.None);
        await ExecuteSqlAsync(
            connection,
            "CREATE TABLE indexed_items (id INTEGER NOT NULL, code TEXT NULL, sequence INTEGER NOT NULL);",
            cancellationToken: CancellationToken.None);

        await using var context = CreateContext(connection);
        var create = new MigrationBuilder(context.Database.ProviderName!);
        create.EnsureIndex(
            new ExpectedIndexDefinition(
                "ix_indexed_items_search",
                "indexed_items",
                [
                    new ExpectedIndexKeyDefinition(
                        column: "code",
                        sortOrder: SafeMigrationIndexSortOrder.Ascending,
                        collation: new SafeMigrationCollationIdentifier("NOCASE")),
                    new ExpectedIndexKeyDefinition(
                        column: "sequence",
                        sortOrder: SafeMigrationIndexSortOrder.Descending),
                ],
                structuredFilter: SafeMigrationSql.IsNotNull(SafeMigrationSql.Identifier("code"))),
            SafeMigrationPolicy.ThrowIfDifferent);

        // Act
        await ExecuteOperationsAsync(context, create.Operations, cancellationToken: CancellationToken.None);
        await ExecuteOperationsAsync(context, create.Operations, cancellationToken: CancellationToken.None);

        var matching = await context
            .GetService<ISafeMigrationRunner>()
            .AnalyzeAsync(
                context,
                create.Operations,
                new SafeMigrationRunOptions("sqlite-index-definition"),
                cancellationToken: CancellationToken.None);

        var drop = new MigrationBuilder(context.Database.ProviderName!);
        drop.DropIndexIfExists("ix_indexed_items_search", "indexed_items");
        await ExecuteOperationsAsync(context, drop.Operations, cancellationToken: CancellationToken.None);
        await ExecuteOperationsAsync(context, drop.Operations, cancellationToken: CancellationToken.None);

        var observedScalar1 = await ScalarIntAsync(
            connection,
            "SELECT COUNT(*) FROM main.sqlite_schema "
            + "WHERE type = 'index' AND name = 'ix_indexed_items_search';",
            cancellationToken: CancellationToken.None);

        // Assert
        Assert.Equal(
            SafeMigrationAction.NoOp,
            Assert.Single(matching.Assessments)
                .Action);

        Assert.Equal(
            0,
            observedScalar1);
    }

    /// <summary>
    /// Unique index with duplicate rows is data blocked before DDL.
    /// </summary>
    [Fact]
    public async Task UniqueIndexWithDuplicateRows_IsDataBlockedBeforeDdl()
    {
        // Arrange
        await using var connection = await OpenConnectionAsync(cancellationToken: CancellationToken.None);
        await ExecuteSqlAsync(
            connection,
            """
            CREATE TABLE duplicate_index_values (id INTEGER NOT NULL, code TEXT NULL);
            INSERT INTO duplicate_index_values (id,
            code) VALUES (1, 'duplicate'), (2, 'duplicate');
            """,
            cancellationToken: CancellationToken.None);

        await using var context = CreateContext(connection);
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.CreateIndexIfNotExists(
            "ux_duplicate_index_values_code",
            "duplicate_index_values",
            ["code"],
            unique: true);

        // Act
        var report = await context
            .GetService<ISafeMigrationRunner>()
            .AnalyzeAsync(
                context,
                builder.Operations,
                new SafeMigrationRunOptions("sqlite-unique-index-duplicate"),
                cancellationToken: CancellationToken.None);

        var observedScalar1 = await ScalarIntAsync(
            connection,
            "SELECT COUNT(*) FROM main.sqlite_schema "
            + "WHERE type = 'index' AND name = 'ux_duplicate_index_values_code';",
            cancellationToken: CancellationToken.None);

        // Assert
        var assessment = Assert.Single(report.Assessments);
        Assert.Equal(SafeMigrationObservedState.DataBlocked, assessment.ObservedState);
        Assert.Equal("unique_index_duplicate_values", assessment.AnalysisCode);
        Assert.Equal(
            0,
            observedScalar1);
    }

    /// <summary>
    /// Unique index duplicate probe uses requested key collation.
    /// </summary>
    [Fact]
    public async Task UniqueIndexDuplicateProbe_UsesRequestedKeyCollation()
    {
        // Arrange
        await using var connection = await OpenConnectionAsync(cancellationToken: CancellationToken.None);
        await ExecuteSqlAsync(
            connection,
            """
            CREATE TABLE duplicate_collation_values (id INTEGER NOT NULL, code TEXT
            NULL); INSERT INTO duplicate_collation_values (id,
            code) VALUES (1, 'Active'), (2, 'ACTIVE');
            """,
            cancellationToken: CancellationToken.None);

        await using var context = CreateContext(connection);
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.EnsureIndex(
            new ExpectedIndexDefinition(
                "ux_duplicate_collation_values_code",
                "duplicate_collation_values",
                [
                    new ExpectedIndexKeyDefinition(
                        column: "code",
                        collation: new SafeMigrationCollationIdentifier("NOCASE")),
                ],
                unique: true),
            SafeMigrationPolicy.ThrowIfDifferent);

        // Act
        var report = await context
            .GetService<ISafeMigrationRunner>()
            .AnalyzeAsync(
                context,
                builder.Operations,
                new SafeMigrationRunOptions("sqlite-unique-index-collation"),
                cancellationToken: CancellationToken.None);

        var observedScalar1 = await ScalarIntAsync(
            connection,
            "SELECT COUNT(*) FROM main.sqlite_schema "
            + "WHERE type = 'index' AND name = 'ux_duplicate_collation_values_code';",
            cancellationToken: CancellationToken.None);

        // Assert
        var assessment = Assert.Single(report.Assessments);
        Assert.Equal(SafeMigrationObservedState.DataBlocked, assessment.ObservedState);
        Assert.Equal("unique_index_duplicate_values", assessment.AnalysisCode);
        Assert.Equal(
            0,
            observedScalar1);
    }

    /// <summary>
    /// Unique expression index with semantic duplicates is data blocked before DDL.
    /// </summary>
    [Fact]
    public async Task UniqueExpressionIndexWithSemanticDuplicates_IsDataBlockedBeforeDdl()
    {
        // Arrange
        await using var connection = await OpenConnectionAsync(cancellationToken: CancellationToken.None);
        await ExecuteSqlAsync(
            connection,
            """
            CREATE TABLE duplicate_expression_values (id INTEGER NOT NULL, code TEXT
            NULL); INSERT INTO duplicate_expression_values (id,
            code) VALUES (1, 'Active'), (2, 'ACTIVE');
            """,
            cancellationToken: CancellationToken.None);

        await using var context = CreateContext(connection);
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.EnsureIndex(
            new ExpectedIndexDefinition(
                "ux_duplicate_expression_values_code",
                "duplicate_expression_values",
                [
                    new ExpectedIndexKeyDefinition(
                        structuredExpression: SafeMigrationSql.Function(
                            "lower",
                            SafeMigrationSql.Identifier("code"))),
                ],
                unique: true),
            SafeMigrationPolicy.ThrowIfDifferent);

        // Act
        var report = await context
            .GetService<ISafeMigrationRunner>()
            .AnalyzeAsync(
                context,
                builder.Operations,
                new SafeMigrationRunOptions("sqlite-unique-expression-index-duplicate"),
                cancellationToken: CancellationToken.None);

        var observedScalar1 = await ScalarIntAsync(
            connection,
            "SELECT COUNT(*) FROM main.sqlite_schema "
            + "WHERE type = 'index' AND name = 'ux_duplicate_expression_values_code';",
            cancellationToken: CancellationToken.None);

        // Assert
        var assessment = Assert.Single(report.Assessments);
        Assert.Equal(SafeMigrationObservedState.DataBlocked, assessment.ObservedState);
        Assert.Equal("unique_index_duplicate_values", assessment.AnalysisCode);
        Assert.Equal(
            0,
            observedScalar1);
    }

    /// <summary>
    /// Unique expression index with distinct values applies and replays.
    /// </summary>
    [Fact]
    public async Task UniqueExpressionIndexWithDistinctValues_AppliesAndReplays()
    {
        // Arrange
        await using var connection = await OpenConnectionAsync(cancellationToken: CancellationToken.None);
        await ExecuteSqlAsync(
            connection,
            """
            CREATE TABLE distinct_expression_values (id INTEGER NOT NULL, code TEXT
            NULL); INSERT INTO distinct_expression_values (id,
            code) VALUES (1, 'Active'), (2, 'Inactive');
            """,
            cancellationToken: CancellationToken.None);

        await using var context = CreateContext(connection);
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.EnsureIndex(
            new ExpectedIndexDefinition(
                "ux_distinct_expression_values_code",
                "distinct_expression_values",
                [
                    new ExpectedIndexKeyDefinition(
                        structuredExpression: SafeMigrationSql.Function(
                            "lower",
                            SafeMigrationSql.Identifier("code"))),
                ],
                unique: true),
            SafeMigrationPolicy.ThrowIfDifferent);

        // Act
        await ExecuteOperationsAsync(context, builder.Operations, cancellationToken: CancellationToken.None);
        await ExecuteOperationsAsync(context, builder.Operations, cancellationToken: CancellationToken.None);

        var observedScalar1 = await ScalarIntAsync(
            connection,
            "SELECT COUNT(*) FROM main.sqlite_schema "
            + "WHERE type = 'index' AND name = 'ux_distinct_expression_values_code';",
            cancellationToken: CancellationToken.None);

        // Assert
        Assert.Equal(
            1,
            observedScalar1);
    }

    /// <summary>
    /// Unsupported index provider options are rejected before DDL.
    /// </summary>
    [Fact]
    public async Task UnsupportedIndexProviderOptions_AreRejectedBeforeDdl()
    {
        // Arrange
        await using var connection = await OpenConnectionAsync(cancellationToken: CancellationToken.None);
        await ExecuteSqlAsync(
            connection,
            "CREATE TABLE unsupported_indexes (id INTEGER NOT NULL, code TEXT NULL);",
            cancellationToken: CancellationToken.None);

        await using var context = CreateContext(connection);
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.EnsureIndex(
            new ExpectedIndexDefinition(
                "ix_unsupported_indexes_code",
                "unsupported_indexes",
                [new ExpectedIndexKeyDefinition(column: "code", prefixLength: 12)]),
            SafeMigrationPolicy.ThrowIfDifferent);

        // Act
        var report = await context
            .GetService<ISafeMigrationRunner>()
            .AnalyzeAsync(
                context,
                builder.Operations,
                new SafeMigrationRunOptions("sqlite-index-provider-option"),
                cancellationToken: CancellationToken.None);

        // Assert
        var assessment = Assert.Single(report.Assessments);
        Assert.Equal(SafeMigrationObservedState.Unsupported, assessment.ObservedState);
        Assert.Equal("index_key_provider_option", assessment.AnalysisCode);
        Assert.Equal(SafeMigrationAction.RejectUnsupported, assessment.Action);
    }

    /// <summary>
    /// Expression index lifecycle applies matches and renames without definition loss.
    /// </summary>
    [Fact]
    public async Task ExpressionIndexLifecycle_AppliesMatchesAndRenamesWithoutDefinitionLoss()
    {
        // Arrange
        await using var connection = await OpenConnectionAsync(cancellationToken: CancellationToken.None);
        await ExecuteSqlAsync(
            connection,
            "CREATE TABLE expression_items (id INTEGER NOT NULL, value TEXT NULL);",
            cancellationToken: CancellationToken.None);

        await using var context = CreateContext(connection);
        var create = new MigrationBuilder(context.Database.ProviderName!);
        create.EnsureIndex(
            new ExpectedIndexDefinition(
                "ix_expression_items_normalized",
                "expression_items",
                [
                    new ExpectedIndexKeyDefinition(
                        structuredExpression: SafeMigrationSql.Function(
                            "lower",
                            SafeMigrationSql.Identifier("value"))),
                ],
                structuredFilter: SafeMigrationSql.IsNotNull(SafeMigrationSql.Identifier("value"))),
            SafeMigrationPolicy.ThrowIfDifferent);

        // Act
        await ExecuteOperationsAsync(context, create.Operations, cancellationToken: CancellationToken.None);
        await ExecuteOperationsAsync(context, create.Operations, cancellationToken: CancellationToken.None);

        var rename = new MigrationBuilder(context.Database.ProviderName!);
        rename.RenameIndexIfExists(
            "ix_expression_items_normalized",
            "expression_items",
            "ix_expression_items_normalized_v2");

        await ExecuteOperationsAsync(context, rename.Operations, cancellationToken: CancellationToken.None);
        await ExecuteOperationsAsync(context, rename.Operations, cancellationToken: CancellationToken.None);

        var observedScalar1 = await ScalarIntAsync(
            connection,
            """
            SELECT COUNT(*) FROM main.sqlite_schema
            WHERE type = 'index' AND name = 'ix_expression_items_normalized_v2'
            AND lower(sql) LIKE '%lower(%value%)%'
            AND lower(sql) LIKE '%where%value%is not null%';
            """,
            cancellationToken: CancellationToken.None);

        var observedScalar2 = await ScalarIntAsync(
            connection,
            "SELECT COUNT(*) FROM main.sqlite_schema "
            + "WHERE type = 'index' AND name = 'ix_expression_items_normalized';",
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
    /// Constraint names are matched by definition instead of pragma order.
    /// </summary>
    [Fact]
    public async Task ConstraintNames_AreMatchedByDefinitionInsteadOfPragmaOrder()
    {
        // Arrange
        await using var connection = await OpenConnectionAsync(cancellationToken: CancellationToken.None);
        await ExecuteSqlAsync(
            connection,
            """
            CREATE TABLE constraint_parents (id INTEGER NOT NULL PRIMARY KEY); CREATE
            TABLE constraint_children (id INTEGER NOT NULL,
            code_a TEXT NULL, code_b TEXT NULL, parent_a INTEGER NULL, parent_b INTEGER
            NULL,
            CONSTRAINT uq_constraint_code_a UNIQUE (code_a), CONSTRAINT uq_constraint_code_b
            UNIQUE (code_b),
            CONSTRAINT fk_constraint_parent_a FOREIGN KEY (parent_a) REFERENCES constraint_parents
            (id),
            CONSTRAINT fk_constraint_parent_b FOREIGN KEY (parent_b) REFERENCES constraint_parents
            (id));
            """,
            cancellationToken: CancellationToken.None);

        await using var context = CreateContext(connection);
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.AddUniqueConstraintIfNotExists(
            "uq_constraint_code_a",
            "constraint_children",
            ["code_a"]);

        builder.AddUniqueConstraintIfNotExists(
            "uq_constraint_code_b",
            "constraint_children",
            ["code_b"]);

        builder.AddForeignKeyIfNotExists(
            "fk_constraint_parent_a",
            "constraint_children",
            ["parent_a"],
            "constraint_parents",
            ["id"]);

        builder.AddForeignKeyIfNotExists(
            "fk_constraint_parent_b",
            "constraint_children",
            ["parent_b"],
            "constraint_parents",
            ["id"]);

        // Act
        var report = await context
            .GetService<ISafeMigrationRunner>()
            .AnalyzeAsync(
                context,
                builder.Operations,
                new SafeMigrationRunOptions("sqlite-constraint-names"),
                cancellationToken: CancellationToken.None);

        // Assert
        Assert.Equal(SafeMigrationReportStatus.Ready, report.Status);
        Assert.All(
            report.Assessments,
            assessment =>
            {
                Assert.Equal(SafeMigrationObservedState.Matching, assessment.ObservedState);
                Assert.Equal(SafeMigrationAction.NoOp, assessment.Action);
            });
    }

    /// <summary>
    /// Rebuild with unmanaged artifacts is rejected fail closed.
    /// </summary>
    [Fact]
    public async Task RebuildWithUnmanagedArtifacts_IsRejectedFailClosed()
    {
        // Arrange
        await using var connection = await OpenConnectionAsync(cancellationToken: CancellationToken.None);
        await ExecuteSqlAsync(
            connection,
            """
            CREATE TABLE guarded_items (id INTEGER NOT NULL, value TEXT NULL);
            CREATE TRIGGER tr_guarded_items AFTER INSERT ON guarded_items
            BEGIN
                SELECT 1;
            END;
            """,
            cancellationToken: CancellationToken.None);

        await using var context = CreateContext(connection);
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.AlterColumnIfDifferent(
            "guarded_items",
            new ExpectedColumnDefinition("value", typeof(string), isNullable: false, storeType: "TEXT"),
            new ExpectedColumnDefinition("value", typeof(string), isNullable: true, storeType: "TEXT"),
            SafeMigrationPolicy.RepairIfSafe);

        // Act
        var report = await context
            .GetService<ISafeMigrationRunner>()
            .AnalyzeAsync(
                context,
                builder.Operations,
                new SafeMigrationRunOptions("sqlite-rebuild-artifacts"),
                cancellationToken: CancellationToken.None);

        // Assert
        var assessment = Assert.Single(report.Assessments);
        Assert.Equal(SafeMigrationObservedState.Unsupported, assessment.ObservedState);
        Assert.Equal("table_rebuild_trigger", assessment.AnalysisCode);
        Assert.Equal(SafeMigrationAction.RejectUnsupported, assessment.Action);
    }

    /// <summary>
    /// Constraint rebuild batch preflights every change and preserves rows.
    /// </summary>
    [Fact]
    public async Task ConstraintRebuildBatch_PreflightsEveryChangeAndPreservesRows()
    {
        // Arrange
        await using var connection = await OpenConnectionAsync(cancellationToken: CancellationToken.None);
        await ExecuteSqlAsync(
            connection,
            """
            CREATE TABLE rebuild_entities (Id INTEGER NOT NULL, Code TEXT NOT NULL,
            CONSTRAINT pk_rebuild_entities PRIMARY KEY (Id)); INSERT INTO rebuild_entities
            (Id,
            Code) VALUES (1, 'existing');
            """,
            cancellationToken: CancellationToken.None);

        await using var context = CreateContext(connection);
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.AddUniqueConstraintIfNotExists(
            "uq_rebuild_entities_code",
            "rebuild_entities",
            ["Code"]);

        builder.AddCheckConstraintIfNotExists(
            "ck_rebuild_entities_code",
            "rebuild_entities",
            "length(\"Code\") > 0");

        var runner = context.GetService<ISafeMigrationRunner>();

        // Act
        var preflight = await runner.AnalyzeAsync(
            context,
            builder.Operations,
            new SafeMigrationRunOptions("sqlite-rebuild-batch"),
            cancellationToken: CancellationToken.None);

        await ExecuteOperationsAsync(context, builder.Operations, cancellationToken: CancellationToken.None);
        await ExecuteOperationsAsync(context, builder.Operations, cancellationToken: CancellationToken.None);

        var replay = await runner.AnalyzeAsync(
            context,
            builder.Operations,
            new SafeMigrationRunOptions("sqlite-rebuild-batch-replay"),
            cancellationToken: CancellationToken.None);

        var observedScalar1 = await ScalarIntAsync(
            connection,
            "SELECT COUNT(*) FROM rebuild_entities WHERE Id = 1 AND Code = 'existing';",
            cancellationToken: CancellationToken.None);

        var observedScalar2 = await ScalarIntAsync(
            connection,
            "SELECT COUNT(*) FROM pragma_index_list('rebuild_entities') WHERE origin = 'u';",
            cancellationToken: CancellationToken.None);

        var observedScalar3 = await ScalarIntAsync(
            connection,
            "SELECT COUNT(*) FROM sqlite_schema WHERE name = 'rebuild_entities' "
            + "AND lower(sql) LIKE '%check%length(%code%) > 0%';",
            cancellationToken: CancellationToken.None);

        // Assert
        Assert.Equal(SafeMigrationReportStatus.Ready, preflight.Status);
        Assert.All(preflight.Assessments, assessment => Assert.Equal(SafeMigrationAction.Apply, assessment.Action));
        Assert.Equal(SafeMigrationReportStatus.Ready, replay.Status);
        Assert.All(replay.Assessments, assessment => Assert.Equal(SafeMigrationAction.NoOp, assessment.Action));
        Assert.Equal(
            1,
            observedScalar1);

        Assert.Equal(
            1,
            observedScalar2);

        Assert.Equal(
            1,
            observedScalar3);
    }

    /// <summary>
    /// Rebuild with unmanaged column is rejected before any constraint mutation.
    /// </summary>
    [Fact]
    public async Task RebuildWithUnmanagedColumn_IsRejectedBeforeAnyConstraintMutation()
    {
        // Arrange
        await using var connection = await OpenConnectionAsync(cancellationToken: CancellationToken.None);
        await ExecuteSqlAsync(
            connection,
            """
            CREATE TABLE rebuild_entities (Id INTEGER NOT NULL, Code TEXT NOT NULL,
            Legacy TEXT NULL, CONSTRAINT pk_rebuild_entities PRIMARY KEY (Id));
            """,
            cancellationToken: CancellationToken.None);

        await using var context = CreateContext(connection);
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.AddCheckConstraintIfNotExists(
            "ck_rebuild_entities_code",
            "rebuild_entities",
            "length(\"Code\") > 0");

        // Act
        var report = await context
            .GetService<ISafeMigrationRunner>()
            .AnalyzeAsync(
                context,
                builder.Operations,
                new SafeMigrationRunOptions("sqlite-rebuild-unmanaged-column"),
                cancellationToken: CancellationToken.None);

        var observedScalar1 = await ScalarIntAsync(
            connection,
            "SELECT COUNT(*) FROM pragma_table_xinfo('rebuild_entities') WHERE name = 'Legacy';",
            cancellationToken: CancellationToken.None);

        // Assert
        var assessment = Assert.Single(report.Assessments);
        Assert.Equal(SafeMigrationReportStatus.Blocked, report.Status);
        Assert.Equal(SafeMigrationObservedState.Unsupported, assessment.ObservedState);
        Assert.Equal("table_rebuild_unmanaged_column", assessment.AnalysisCode);
        Assert.Equal(
            1,
            observedScalar1);
    }

    /// <summary>
    /// Rebuild batch with later data block does not apply earlier constraint.
    /// </summary>
    [Fact]
    public async Task RebuildBatch_WithLaterDataBlockDoesNotApplyEarlierConstraint()
    {
        // Arrange
        await using var connection = await OpenConnectionAsync(cancellationToken: CancellationToken.None);
        await ExecuteSqlAsync(
            connection,
            """
            CREATE TABLE rebuild_entities (Id INTEGER NOT NULL, Code TEXT NOT NULL,
            CONSTRAINT pk_rebuild_entities PRIMARY KEY (Id)); INSERT INTO rebuild_entities
            (Id,
            Code) VALUES (1, '');
            """,
            cancellationToken: CancellationToken.None);

        await using var context = CreateContext(connection);
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.AddUniqueConstraintIfNotExists(
            "uq_rebuild_entities_code",
            "rebuild_entities",
            ["Code"]);

        builder.AddCheckConstraintIfNotExists(
            "ck_rebuild_entities_code",
            "rebuild_entities",
            "length(\"Code\") > 0");

        var runner = context.GetService<ISafeMigrationRunner>();

        // Act
        var report = await runner.AnalyzeAsync(
            context,
            builder.Operations,
            new SafeMigrationRunOptions("sqlite-rebuild-batch-blocked"),
            cancellationToken: CancellationToken.None);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            ExecuteOperationsAsync(context, builder.Operations, cancellationToken: CancellationToken.None));

        var observedScalar1 = await ScalarIntAsync(
            connection,
            "SELECT COUNT(*) FROM pragma_index_list('rebuild_entities') WHERE origin = 'u';",
            cancellationToken: CancellationToken.None);

        var observedScalar2 = await ScalarIntAsync(
            connection,
            "SELECT COUNT(*) FROM rebuild_entities WHERE Id = 1 AND Code = '';",
            cancellationToken: CancellationToken.None);

        // Assert
        Assert.Equal(SafeMigrationReportStatus.Blocked, report.Status);
        Assert.Equal(SafeMigrationObservedState.DataBlocked, report.Assessments[1].ObservedState);
        Assert.Contains("check_constraint_violated", exception.Message, StringComparison.Ordinal);
        Assert.Equal(
            0,
            observedScalar1);

        Assert.Equal(
            1,
            observedScalar2);
    }

    /// <summary>
    /// Strict table rebuild is rejected.
    /// </summary>
    [Fact]
    public async Task StrictTableRebuild_IsRejected()
    {
        // Arrange
        await using var connection = await OpenConnectionAsync(cancellationToken: CancellationToken.None);
        await ExecuteSqlAsync(
            connection,
            "CREATE TABLE strict_items (id INTEGER NOT NULL PRIMARY KEY, value TEXT NULL) STRICT;",
            cancellationToken: CancellationToken.None);

        await using var context = CreateContext(connection);
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.DropColumnIfExists("value", "strict_items");

        // Act
        var report = await context
            .GetService<ISafeMigrationRunner>()
            .AnalyzeAsync(
                context,
                builder.Operations,
                new SafeMigrationRunOptions("sqlite-table-options"),
                cancellationToken: CancellationToken.None);

        // Assert
        var assessment = Assert.Single(report.Assessments);
        Assert.Equal(SafeMigrationObservedState.Unsupported, assessment.ObservedState);
        Assert.Equal("strict_table_rebuild", assessment.AnalysisCode);
    }

    /// <summary>
    /// Without row id table rebuild is rejected.
    /// </summary>
    [Fact]
    public async Task WithoutRowIdTableRebuild_IsRejected()
    {
        // Arrange
        await using var connection = await OpenConnectionAsync(cancellationToken: CancellationToken.None);
        await ExecuteSqlAsync(
            connection,
            "CREATE TABLE without_rowid_items (id INTEGER NOT NULL PRIMARY KEY, value TEXT NULL) WITHOUT ROWID;",
            cancellationToken: CancellationToken.None);

        await using var context = CreateContext(connection);
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.DropColumnIfExists("value", "without_rowid_items");

        // Act
        var report = await context
            .GetService<ISafeMigrationRunner>()
            .AnalyzeAsync(
                context,
                builder.Operations,
                new SafeMigrationRunOptions("sqlite-without-rowid"),
                cancellationToken: CancellationToken.None);

        // Assert
        var assessment = Assert.Single(report.Assessments);
        Assert.Equal(SafeMigrationObservedState.Unsupported, assessment.ObservedState);
        Assert.Equal("without_rowid_table_rebuild", assessment.AnalysisCode);
    }

    /// <summary>
    /// Rebuild with dependent view is rejected.
    /// </summary>
    [Fact]
    public async Task RebuildWithDependentView_IsRejected()
    {
        // Arrange
        await using var connection = await OpenConnectionAsync(cancellationToken: CancellationToken.None);
        await ExecuteSqlAsync(
            connection,
            """
            CREATE TABLE rebuild_entities (Id INTEGER NOT NULL, Code TEXT NOT NULL,
            CONSTRAINT pk_rebuild_entities PRIMARY KEY (Id), CONSTRAINT uq_rebuild_entities_code
            UNIQUE (Code)); CREATE VIEW rebuild_entities_view AS SELECT Id,
            Code FROM rebuild_entities;
            """,
            cancellationToken: CancellationToken.None);

        await using var context = CreateContext(connection);
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.AddCheckConstraintIfNotExists(
            "ck_rebuild_entities_code",
            "rebuild_entities",
            "length(\"Code\") > 0");

        // Act
        var report = await context
            .GetService<ISafeMigrationRunner>()
            .AnalyzeAsync(
                context,
                builder.Operations,
                new SafeMigrationRunOptions("sqlite-view-rebuild"),
                cancellationToken: CancellationToken.None);

        var observedScalar1 = await ScalarIntAsync(
            connection,
            "SELECT COUNT(*) FROM sqlite_schema WHERE type = 'view' AND name = 'rebuild_entities_view';",
            cancellationToken: CancellationToken.None);

        // Assert
        var assessment = Assert.Single(report.Assessments);
        Assert.Equal(SafeMigrationObservedState.Unsupported, assessment.ObservedState);
        Assert.Equal("table_rebuild_view", assessment.AnalysisCode);
        Assert.Equal(
            1,
            observedScalar1);
    }

    /// <summary>
    /// Rebuild without target model table is rejected.
    /// </summary>
    [Fact]
    public async Task RebuildWithoutTargetModelTable_IsRejected()
    {
        // Arrange
        await using var connection = await OpenConnectionAsync(cancellationToken: CancellationToken.None);
        await ExecuteSqlAsync(
            connection,
            "CREATE TABLE unmodeled_items (id INTEGER NOT NULL, value TEXT NULL);",
            cancellationToken: CancellationToken.None);

        await using var context = CreateContext(connection);
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.DropColumnIfExists("value", "unmodeled_items");

        // Act
        var report = await context
            .GetService<ISafeMigrationRunner>()
            .AnalyzeAsync(
                context,
                builder.Operations,
                new SafeMigrationRunOptions("sqlite-model-missing"),
                cancellationToken: CancellationToken.None);

        // Assert
        var assessment = Assert.Single(report.Assessments);
        Assert.Equal(SafeMigrationObservedState.Unsupported, assessment.ObservedState);
        Assert.Equal("table_rebuild_model_missing", assessment.AnalysisCode);
    }
}
