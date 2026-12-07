namespace Doka.EntityFrameworkCore.SafeMigrations.Sqlite.Tests;

/// <summary>Checks that a safe column drop never strands a retained generated expression.</summary>
public sealed class SqliteGeneratedColumnDropTests : SqliteIntegrationTestBase,
    IClassFixture<SqliteConstraintShapeServiceFixture>
{
    private const string AdjacentQuotedSourceExpression = "CASE WHEN source > 0 THEN\"so\"\"urce\" ELSE 0 END << 1";
    private const string UnicodeWhitespaceSourceExpression = "source + \u00A0operand << 1";
    private const string BomSourceExpression = "id + \uFEFFsource << 1";
    private readonly IServiceProvider _internalServices;

    /// <summary>Reuses provider services while every test owns its database and catalog.</summary>
    /// <param name="services">The class-owned SQLite services.</param>
    public SqliteGeneratedColumnDropTests(
        SqliteConstraintShapeServiceFixture services
    )
    {
        ArgumentNullException.ThrowIfNull(services);

        _internalServices = services.Provider;
    }

    /// <summary>Rejects a retained native dependency before a rebuild can execute.</summary>
    /// <param name="expression">The actual native generated expression.</param>
    /// <param name="expectedCode">The bounded dependency diagnosis.</param>
    [Theory]
    [InlineData("source + 1", "generated_column_drop_dependency")]
    [InlineData("\"SoUrCe\" + 1", "generated_column_drop_dependency")]
    [InlineData("[source] + 1", "generated_column_drop_dependency")]
    [InlineData("`source` + 1", "generated_column_drop_dependency")]
    [InlineData("ABS(source)", "generated_column_drop_dependency")]
    [InlineData("CAST(source AS INTEGER)", "generated_column_drop_dependency")]
    [InlineData("CASE WHEN extra > 0 THEN source ELSE 0 END", "generated_column_drop_dependency")]
    [InlineData("source << 1", "generated_column_drop_unproven")]
    [InlineData("\"SoUrCe\" << 1", "generated_column_drop_unproven")]
    [InlineData("[source] << 1", "generated_column_drop_unproven")]
    [InlineData("`source` << 1", "generated_column_drop_unproven")]
    public async Task NativeGeneratedDependencyBlocksPreflightWithoutCatalogMutation(
        string expression,
        string expectedCode
    )
    {
        // Arrange
        await using var connection = await OpenConnectionAsync(cancellationToken: CancellationToken.None);
        await CreateNativeTableAsync(connection, expression, cancellationToken: CancellationToken.None);
        await using var context = new DropContext(connection, _internalServices);
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.DropColumnIfExists("source", "drop_nodes");
        var schemaBefore = await ReadSchemaAsync(connection, cancellationToken: CancellationToken.None);

        // Act
        var report = await context
            .GetService<ISafeMigrationRunner>()
            .AnalyzeAsync(
                context,
                builder.Operations,
                new SafeMigrationRunOptions("sqlite-generated-drop"),
                cancellationToken: CancellationToken.None);

        var schemaAfter = await ReadSchemaAsync(connection, cancellationToken: CancellationToken.None);
        var retainedRows = await ScalarIntAsync(
            connection,
            "SELECT COUNT(*) FROM drop_nodes WHERE id = 1 AND source = 3 AND extra = 7;",
            cancellationToken: CancellationToken.None);

        // Assert
        var assessment = Assert.Single(report.Assessments);
        Assert.Equal(SafeMigrationReportStatus.Blocked, report.Status);
        Assert.Equal(SafeMigrationObservedState.Unsupported, assessment.ObservedState);
        Assert.Equal(expectedCode, assessment.AnalysisCode);
        Assert.Equal(schemaBefore, schemaAfter);
        Assert.Equal(1, retainedRows);
    }

    /// <summary>The runtime guard is mandatory even when callers omit optional preflight.</summary>
    /// <param name="synchronous">Whether execution uses the synchronous migration-command API.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NativeGeneratedDependencyBlocksRuntimeAndPreservesSchemaAndRows(
        bool synchronous
    )
    {
        // Arrange
        await using var connection = await OpenConnectionAsync(cancellationToken: CancellationToken.None);
        await CreateNativeTableAsync(connection, "source + 1", cancellationToken: CancellationToken.None);
        await using var context = new DropContext(connection, _internalServices);
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.DropColumnIfExists("source", "drop_nodes");
        var schemaBefore = await ReadSchemaAsync(connection, cancellationToken: CancellationToken.None);

        // Act
        var exception = synchronous

            // WHY: Record.Exception executes this callback synchronously before the owning using scope ends.
            // ReSharper disable once AccessToDisposedClosure
            ? Record.Exception(() => ExecuteOperations(context, builder.Operations))
            : await Record.ExceptionAsync(() => ExecuteOperationsAsync(
                context,
                builder.Operations,
                cancellationToken: CancellationToken.None));

        var schemaAfter = await ReadSchemaAsync(connection, cancellationToken: CancellationToken.None);
        var retainedRows = await ScalarIntAsync(
            connection,
            "SELECT COUNT(*) FROM drop_nodes WHERE id = 1 AND source = 3 AND derived = 4;",
            cancellationToken: CancellationToken.None);

        // Assert
        Assert.IsType<InvalidOperationException>(exception);
        Assert.Contains("generated_column_drop_dependency", exception.Message, StringComparison.Ordinal);
        Assert.Equal(schemaBefore, schemaAfter);
        Assert.Equal(1, retainedRows);
    }

    /// <summary>Allows explicit dependency removal and unrelated or already-absent member drops.</summary>
    /// <param name="scenario">The exact accepted drop ordering.</param>
    [Theory]
    [InlineData("unrelated")]
    [InlineData("generated")]
    [InlineData("dependent_first")]
    [InlineData("missing")]
    public async Task IndependentAndExplicitDependentFirstDropsExecuteAndReplay(
        string scenario
    )
    {
        // Arrange
        await using var connection = await OpenConnectionAsync(cancellationToken: CancellationToken.None);
        await CreateNativeTableAsync(connection, "source + 1", cancellationToken: CancellationToken.None);
        await using var context = scenario switch
        {
            "unrelated" => new ExtraDropContext(connection, _internalServices),
            "generated" => new DerivedDropContext(connection, _internalServices),
            "dependent_first" => new DependentFirstDropContext(connection, _internalServices),
            _ => new DropContext(connection, _internalServices),
        };

        var builder = new MigrationBuilder(context.Database.ProviderName!);
        if (scenario == "dependent_first")
        {
            builder.DropColumnIfExists("derived", "drop_nodes");
        }

        var column = scenario switch
        {
            "unrelated" => "extra", "generated" => "derived", "dependent_first" => "source", _ => "missing",
        };

        builder.DropColumnIfExists(column, "drop_nodes");

        // Act
        var report = await context
            .GetService<ISafeMigrationRunner>()
            .AnalyzeAsync(
                context,
                builder.Operations,
                new SafeMigrationRunOptions("sqlite-generated-drop-order"),
                cancellationToken: CancellationToken.None);

        var exception = await Record.ExceptionAsync(() => ExecuteOperationsAsync(
            context,
            builder.Operations,
            cancellationToken: CancellationToken.None));

        var replayException = await Record.ExceptionAsync(() => ExecuteOperationsAsync(
            context,
            builder.Operations,
            cancellationToken: CancellationToken.None));

        var retainedRows = await ScalarIntAsync(
            connection,
            "SELECT COUNT(*) FROM drop_nodes WHERE id = 1;",
            cancellationToken: CancellationToken.None);

        var remainingColumns = await ScalarIntAsync(
            connection,
            $"SELECT COUNT(*) FROM pragma_table_xinfo('drop_nodes') WHERE name = '{column}';",
            cancellationToken: CancellationToken.None);

        var diagnostic = Encoding.UTF8.GetString(SafeMigrationReportJson.SerializeToUtf8Bytes(report));

        // Assert
        Assert.True(report.Status == SafeMigrationReportStatus.Ready, diagnostic);
        Assert.Null(exception);
        Assert.Null(replayException);
        Assert.Equal(1, retainedRows);
        Assert.Equal(0, remainingColumns);
    }

    /// <summary>An explicitly removed generated member need not be interpreted to remove its former source.</summary>
    [Fact]
    public async Task OpaqueGeneratedMemberCanBeExplicitlyRemovedBeforeItsSource()
    {
        // Arrange
        await using var connection = await OpenConnectionAsync(cancellationToken: CancellationToken.None);
        await CreateNativeTableAsync(connection, "source << 1", cancellationToken: CancellationToken.None);
        await using var context = new DependentFirstDropContext(connection, _internalServices);
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.DropColumnIfExists("derived", "drop_nodes");
        builder.DropColumnIfExists("source", "drop_nodes");

        // Act
        var report = await context
            .GetService<ISafeMigrationRunner>()
            .AnalyzeAsync(
                context,
                builder.Operations,
                new SafeMigrationRunOptions("sqlite-opaque-dependent-first-drop"),
                cancellationToken: CancellationToken.None);

        await ExecuteOperationsAsync(context, builder.Operations, cancellationToken: CancellationToken.None);
        var retainedRows = await ScalarIntAsync(
            connection,
            "SELECT COUNT(*) FROM drop_nodes WHERE id = 1 AND extra = 7;",
            cancellationToken: CancellationToken.None);

        var removedColumns = await ScalarIntAsync(
            connection,
            "SELECT COUNT(*) FROM pragma_table_xinfo('drop_nodes') WHERE name IN ('source', 'derived');",
            cancellationToken: CancellationToken.None);

        var diagnostic = Encoding.UTF8.GetString(SafeMigrationReportJson.SerializeToUtf8Bytes(report));

        // Assert
        Assert.True(report.Status == SafeMigrationReportStatus.Ready, diagnostic);
        Assert.All(report.Assessments, value => Assert.Equal(SafeMigrationAction.Apply, value.Action));
        Assert.Equal(1, retainedRows);
        Assert.Equal(0, removedColumns);
    }

    /// <summary>A generated member accepted earlier in the stream remains a dependency of the source drop.</summary>
    [Fact]
    public async Task NewlyAddedGeneratedDependencyBlocksSourceDropAfterAcceptedAddition()
    {
        // Arrange
        await using var connection = await OpenConnectionAsync(cancellationToken: CancellationToken.None);
        await ExecuteSqlAsync(
            connection,
            """
            CREATE TABLE drop_nodes (id INTEGER NOT NULL CONSTRAINT pk_drop_nodes PRIMARY
            KEY,
            source INTEGER NOT NULL, extra INTEGER NOT NULL); INSERT INTO drop_nodes
            (id,
            source, extra) VALUES (1, 3, 7);
            """,
            cancellationToken: CancellationToken.None);

        await using var context = new DropContext(connection, _internalServices);
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.AddColumnIfNotExistsFromModel(operation => operation.AddColumn<int>(
            "derived",
            "drop_nodes",
            type: "INTEGER",
            nullable: true,
            computedColumnSql: "source + 1",
            stored: false));

        builder.DropColumnIfExists("source", "drop_nodes");
        var schemaBefore = await ReadSchemaAsync(connection, cancellationToken: CancellationToken.None);

        // Act
        var report = await context
            .GetService<ISafeMigrationRunner>()
            .AnalyzeAsync(
                context,
                builder.Operations,
                new SafeMigrationRunOptions("sqlite-added-generated-source-drop"),
                cancellationToken: CancellationToken.None);

        var exception = await Record.ExceptionAsync(() => ExecuteOperationsAsync(
            context,
            builder.Operations,
            cancellationToken: CancellationToken.None));

        var schemaAfter = await ReadSchemaAsync(connection, cancellationToken: CancellationToken.None);
        var retainedRows = await ScalarIntAsync(
            connection,
            "SELECT COUNT(*) FROM drop_nodes WHERE id = 1 AND source = 3 AND extra = 7 AND derived = 4;",
            cancellationToken: CancellationToken.None);

        // Assert
        Assert.Equal(SafeMigrationAction.Apply, report.Assessments[0].Action);
        Assert.Equal("generated_column_drop_dependency", report.Assessments[1].AnalysisCode);
        Assert.Equal(SafeMigrationReportStatus.Blocked, report.Status);
        Assert.IsType<InvalidOperationException>(exception);
        Assert.Contains("generated_column_drop_dependency", exception.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("derived", schemaBefore, StringComparison.Ordinal);
        Assert.Contains("derived", schemaAfter, StringComparison.Ordinal);
        Assert.Equal(1, retainedRows);
    }

    /// <summary>Accepted source presence does not erase a dependency whose native proof lifetime expired.</summary>
    [Fact]
    public async Task AcceptedSourceCannotOverrideExpiredNativeDependencyEvidence()
    {
        // Arrange
        await using var connection = await OpenConnectionAsync(cancellationToken: CancellationToken.None);
        await CreateNativeTableAsync(connection, "source + 1", cancellationToken: CancellationToken.None);
        await using var context = new DropContext(connection, _internalServices);
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.EnsureColumn(
            "drop_nodes",
            new ExpectedColumnDefinition("source", typeof(int), false, storeType: "INTEGER"),
            SafeMigrationPolicy.ThrowIfDifferent);

        builder.AddColumnIfNotExists<int>("temporary", "drop_nodes", type: "INTEGER", nullable: true);
        builder.DropColumnIfExists("source", "drop_nodes");
        var schemaBefore = await ReadSchemaAsync(connection, cancellationToken: CancellationToken.None);

        // Act
        var report = await context
            .GetService<ISafeMigrationRunner>()
            .AnalyzeAsync(
                context,
                builder.Operations,
                new SafeMigrationRunOptions("sqlite-expired-generated-drop"),
                cancellationToken: CancellationToken.None);

        var exception = await Record.ExceptionAsync(() => ExecuteOperationsAsync(
            context,
            builder.Operations,
            cancellationToken: CancellationToken.None));

        var schemaAfter = await ReadSchemaAsync(connection, cancellationToken: CancellationToken.None);
        var retainedRows = await ScalarIntAsync(
            connection,
            "SELECT COUNT(*) FROM drop_nodes WHERE id = 1 AND source = 3 AND derived = 4;",
            cancellationToken: CancellationToken.None);

        // Assert
        Assert.Equal(SafeMigrationAction.NoOp, report.Assessments[0].Action);
        Assert.Equal(SafeMigrationAction.Apply, report.Assessments[1].Action);
        Assert.Equal("generated_column_drop_unproven", report.Assessments[2].AnalysisCode);
        Assert.Equal(SafeMigrationReportStatus.Blocked, report.Status);
        Assert.IsType<InvalidOperationException>(exception);
        Assert.Contains("generated_column_drop_unproven", exception.Message, StringComparison.Ordinal);
        Assert.Equal(schemaBefore, schemaAfter);
        Assert.Equal(1, retainedRows);
    }

    /// <summary>Read-only preflight cannot lend hypothetical removals to a later runtime invocation.</summary>
    [Fact]
    public async Task UnexecutedPreflightDropsCannotDischargeTheRuntimeDependency()
    {
        // Arrange
        await using var connection = await OpenConnectionAsync(cancellationToken: CancellationToken.None);
        await CreateNativeTableAsync(connection, "source + 1", cancellationToken: CancellationToken.None);
        await using var context = new DependentFirstDropContext(connection, _internalServices);
        var proposal = new MigrationBuilder(context.Database.ProviderName!);
        proposal.DropColumnIfExists("derived", "drop_nodes");
        proposal.DropColumnIfExists("source", "drop_nodes");
        var actual = new MigrationBuilder(context.Database.ProviderName!);
        actual.DropColumnIfExists("source", "drop_nodes");
        var schemaBefore = await ReadSchemaAsync(connection, cancellationToken: CancellationToken.None);

        // Act
        var proposalReport = await context
            .GetService<ISafeMigrationRunner>()
            .AnalyzeAsync(
                context,
                proposal.Operations,
                new SafeMigrationRunOptions("sqlite-unexecuted-drop-proposal"),
                cancellationToken: CancellationToken.None);

        var exception = await Record.ExceptionAsync(() => ExecuteOperationsAsync(
            context,
            actual.Operations,
            cancellationToken: CancellationToken.None));

        var schemaAfter = await ReadSchemaAsync(connection, cancellationToken: CancellationToken.None);
        var retainedRows = await ScalarIntAsync(
            connection,
            "SELECT COUNT(*) FROM drop_nodes WHERE id = 1 AND source = 3 AND derived = 4;",
            cancellationToken: CancellationToken.None);

        // Assert
        Assert.Equal(SafeMigrationReportStatus.Ready, proposalReport.Status);
        Assert.IsType<InvalidOperationException>(exception);
        Assert.Contains("generated_column_drop_dependency", exception.Message, StringComparison.Ordinal);
        Assert.Equal(schemaBefore, schemaAfter);
        Assert.Equal(1, retainedRows);
    }

    /// <summary>Recreated owners cannot inherit dependencies from the explicitly removed physical table.</summary>
    [Fact]
    public async Task RecreatedOwnerUsesOnlyItsOwnAcceptedGeneratedSet()
    {
        // Arrange
        await using var connection = await OpenConnectionAsync(cancellationToken: CancellationToken.None);
        await CreateNativeTableAsync(connection, "source + 1", cancellationToken: CancellationToken.None);
        await using var context = new DependentFirstDropContext(connection, _internalServices);
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.DropTableIfExists("drop_nodes");
        builder.CreateTableIfNotExists(
            "drop_nodes",
            table => new
            {
                id = table.Column<int>(type: "INTEGER", nullable: false),
                source = table.Column<int>(type: "INTEGER", nullable: false),
                extra = table.Column<int>(type: "INTEGER", nullable: false),
            },
            constraints: table => table.PrimaryKey("pk_drop_nodes", value => value.id),
            mode: SafeMigrationTableMode.ConvergenceContainer);

        builder.DropColumnIfExists("source", "drop_nodes");

        // Act
        var report = await context
            .GetService<ISafeMigrationRunner>()
            .AnalyzeAsync(
                context,
                builder.Operations,
                new SafeMigrationRunOptions("sqlite-recreated-generated-owner"),
                cancellationToken: CancellationToken.None);

        await ExecuteOperationsAsync(context, builder.Operations, cancellationToken: CancellationToken.None);
        var remainingColumns = await ScalarIntAsync(
            connection,
            "SELECT COUNT(*) FROM pragma_table_xinfo('drop_nodes') WHERE name IN ('id', 'extra');",
            cancellationToken: CancellationToken.None);

        var removedColumns = await ScalarIntAsync(
            connection,
            "SELECT COUNT(*) FROM pragma_table_xinfo('drop_nodes') WHERE name IN ('source', 'derived');",
            cancellationToken: CancellationToken.None);

        var diagnostic = Encoding.UTF8.GetString(SafeMigrationReportJson.SerializeToUtf8Bytes(report));

        // Assert
        Assert.True(report.Status == SafeMigrationReportStatus.Ready, diagnostic);
        Assert.Equal(2, remainingColumns);
        Assert.Equal(0, removedColumns);
    }

    /// <summary>Absence is a no-op even when other retained generated SQL lies outside the bounded grammar.</summary>
    [Fact]
    public async Task MissingSourceDoesNotRequireProofOfOtherOpaqueExpressions()
    {
        // Arrange
        await using var connection = await OpenConnectionAsync(cancellationToken: CancellationToken.None);
        await CreateNativeTableAsync(connection, "source << 1", cancellationToken: CancellationToken.None);
        await using var context = new DropContext(connection, _internalServices);
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.DropColumnIfExists("missing", "drop_nodes");
        var schemaBefore = await ReadSchemaAsync(connection, cancellationToken: CancellationToken.None);

        // Act
        var report = await context
            .GetService<ISafeMigrationRunner>()
            .AnalyzeAsync(
                context,
                builder.Operations,
                new SafeMigrationRunOptions("sqlite-generated-missing-drop"),
                cancellationToken: CancellationToken.None);

        await ExecuteOperationsAsync(context, builder.Operations, cancellationToken: CancellationToken.None);
        var schemaAfter = await ReadSchemaAsync(connection, cancellationToken: CancellationToken.None);
        var retainedRows = await ScalarIntAsync(
            connection,
            "SELECT COUNT(*) FROM drop_nodes WHERE id = 1 AND source = 3 AND derived = 6;",
            cancellationToken: CancellationToken.None);

        // Assert
        Assert.Equal(
            SafeMigrationAction.NoOp,
            Assert.Single(report.Assessments)
                .Action);

        Assert.Equal(schemaBefore, schemaAfter);
        Assert.Equal(1, retainedRows);
    }

    /// <summary>Native-safe opaque survivors do not require interpreting their complete expression grammar.</summary>
    [Fact]
    public async Task ExactOpaqueSurvivorAllowsUnrelatedDropWithNativeControlAndReplay()
    {
        // Arrange
        await using var connection = await OpenConnectionAsync(cancellationToken: CancellationToken.None);
        await CreateNativeTableAsync(connection, "source << 1", cancellationToken: CancellationToken.None);
        await ExecuteSqlAsync(
            connection,
            """
            CREATE TABLE native_control (source INTEGER, extra INTEGER, derived INTEGER
            GENERATED ALWAYS AS (source << 1) VIRTUAL); INSERT INTO native_control (source,
            extra) VALUES (3, 7);
            """,
            cancellationToken: CancellationToken.None);

        await using var context = new OpaqueExtraDropContext(connection, _internalServices);
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.DropColumnIfExists("extra", "drop_nodes");

        // Act
        await ExecuteSqlAsync(
            connection,
            "ALTER TABLE native_control DROP COLUMN extra;",
            cancellationToken: CancellationToken.None);

        var report = await context
            .GetService<ISafeMigrationRunner>()
            .AnalyzeAsync(
                context,
                builder.Operations,
                new SafeMigrationRunOptions("sqlite-exact-opaque-unrelated-drop"),
                cancellationToken: CancellationToken.None);

        var exception = await Record.ExceptionAsync(() => ExecuteOperationsAsync(
            context,
            builder.Operations,
            cancellationToken: CancellationToken.None));

        var replay = await context
            .GetService<ISafeMigrationRunner>()
            .AnalyzeAsync(
                context,
                builder.Operations,
                new SafeMigrationRunOptions("sqlite-exact-opaque-unrelated-replay"),
                cancellationToken: CancellationToken.None);

        var replayException = await Record.ExceptionAsync(() => ExecuteOperationsAsync(
            context,
            builder.Operations,
            cancellationToken: CancellationToken.None));

        var removedColumns = await ScalarIntAsync(
            connection,
            "SELECT COUNT(*) FROM pragma_table_xinfo('drop_nodes') WHERE name = 'extra';",
            cancellationToken: CancellationToken.None);

        var retainedRows = await ScalarIntAsync(
            connection,
            "SELECT COUNT(*) FROM drop_nodes WHERE id = 1 AND source = 3 AND derived = 6;",
            cancellationToken: CancellationToken.None);

        var nativeRows = await ScalarIntAsync(
            connection,
            "SELECT COUNT(*) FROM native_control WHERE source = 3 AND derived = 6;",
            cancellationToken: CancellationToken.None);

        var diagnostic = Encoding.UTF8.GetString(SafeMigrationReportJson.SerializeToUtf8Bytes(report));

        // Assert
        Assert.True(report.Status == SafeMigrationReportStatus.Ready, diagnostic);
        Assert.Equal(
            SafeMigrationAction.Apply,
            Assert.Single(report.Assessments)
                .Action);

        Assert.Null(exception);
        Assert.Equal(
            SafeMigrationAction.NoOp,
            Assert.Single(replay.Assessments)
                .Action);

        Assert.Null(replayException);
        Assert.Equal(0, removedColumns);
        Assert.Equal(1, retainedRows);
        Assert.Equal(1, nativeRows);
    }

    /// <summary>The mandatory guard accepts exact opaque survivors without an optional analysis cache.</summary>
    /// <param name="synchronous">Whether execution uses the synchronous migration-command API.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExactOpaqueSurvivorRuntimeDoesNotRequirePreflight(
        bool synchronous
    )
    {
        // Arrange
        await using var connection = await OpenConnectionAsync(cancellationToken: CancellationToken.None);
        await CreateNativeTableAsync(connection, "source << 1", cancellationToken: CancellationToken.None);
        await using var context = new OpaqueExtraDropContext(connection, _internalServices);
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.DropColumnIfExists("extra", "drop_nodes");

        // Act
        var exception = synchronous

            // WHY: Record.Exception executes this callback synchronously before the owning using scope ends.
            // ReSharper disable once AccessToDisposedClosure
            ? Record.Exception(() => ExecuteOperations(context, builder.Operations))
            : await Record.ExceptionAsync(() => ExecuteOperationsAsync(
                context,
                builder.Operations,
                cancellationToken: CancellationToken.None));

        var removedColumns = await ScalarIntAsync(
            connection,
            "SELECT COUNT(*) FROM pragma_table_xinfo('drop_nodes') WHERE name = 'extra';",
            cancellationToken: CancellationToken.None);

        var retainedRows = await ScalarIntAsync(
            connection,
            "SELECT COUNT(*) FROM drop_nodes WHERE id = 1 AND source = 3 AND derived = 6;",
            cancellationToken: CancellationToken.None);

        // Assert
        Assert.Null(exception);
        Assert.Equal(0, removedColumns);
        Assert.Equal(1, retainedRows);
    }

    /// <summary>A name in a string literal is not a source reference of an otherwise opaque expression.</summary>
    [Fact]
    public async Task ExactOpaqueSurvivorIgnoresStringLiteralTargetSpelling()
    {
        // Arrange
        await using var connection = await OpenConnectionAsync(cancellationToken: CancellationToken.None);
        await CreateNativeTableAsync(
            connection,
            "source << length('extra')",
            cancellationToken: CancellationToken.None);

        await using var context = new OpaqueLiteralDropContext(connection, _internalServices);
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.DropColumnIfExists("extra", "drop_nodes");

        // Act
        var report = await context
            .GetService<ISafeMigrationRunner>()
            .AnalyzeAsync(
                context,
                builder.Operations,
                new SafeMigrationRunOptions("sqlite-opaque-nonidentifier-drop"),
                cancellationToken: CancellationToken.None);

        var exception = await Record.ExceptionAsync(() => ExecuteOperationsAsync(
            context,
            builder.Operations,
            cancellationToken: CancellationToken.None));

        var removedColumns = await ScalarIntAsync(
            connection,
            "SELECT COUNT(*) FROM pragma_table_xinfo('drop_nodes') WHERE name = 'extra';",
            cancellationToken: CancellationToken.None);

        var retainedRows = await ScalarIntAsync(
            connection,
            "SELECT COUNT(*) FROM drop_nodes WHERE id = 1 AND source = 3 AND derived = 96;",
            cancellationToken: CancellationToken.None);

        var diagnostic = Encoding.UTF8.GetString(SafeMigrationReportJson.SerializeToUtf8Bytes(report));

        // Assert
        Assert.True(report.Status == SafeMigrationReportStatus.Ready, diagnostic);
        Assert.Null(exception);
        Assert.Equal(0, removedColumns);
        Assert.Equal(1, retainedRows);
    }

    /// <summary>A later native dependent cannot borrow the earlier independent preflight certificate.</summary>
    [Fact]
    public async Task OpaqueDropRuntimeRechecksDependenciesAddedAfterPreflight()
    {
        // Arrange
        await using var connection = await OpenConnectionAsync(cancellationToken: CancellationToken.None);
        await CreateNativeTableAsync(connection, "source << 1", cancellationToken: CancellationToken.None);
        await using var context = new OpaqueExtraDropContext(connection, _internalServices);
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.DropColumnIfExists("extra", "drop_nodes");

        // Act
        var report = await context
            .GetService<ISafeMigrationRunner>()
            .AnalyzeAsync(
                context,
                builder.Operations,
                new SafeMigrationRunOptions("sqlite-opaque-drop-before-dependent"),
                cancellationToken: CancellationToken.None);

        await ExecuteSqlAsync(
            connection,
            "ALTER TABLE drop_nodes ADD later_derived INTEGER GENERATED ALWAYS AS (extra << 1) VIRTUAL;",
            cancellationToken: CancellationToken.None);

        var schemaBefore = await ReadSchemaAsync(connection, cancellationToken: CancellationToken.None);
        var exception = await Record.ExceptionAsync(() => ExecuteOperationsAsync(
            context,
            builder.Operations,
            cancellationToken: CancellationToken.None));

        var schemaAfter = await ReadSchemaAsync(connection, cancellationToken: CancellationToken.None);
        var retainedRows = await ScalarIntAsync(
            connection,
            "SELECT COUNT(*) FROM drop_nodes WHERE id = 1 AND extra = 7 AND derived = 6 AND later_derived = 14;",
            cancellationToken: CancellationToken.None);

        // Assert
        Assert.Equal(SafeMigrationReportStatus.Ready, report.Status);
        Assert.IsType<InvalidOperationException>(exception);
        Assert.Contains("generated_column_drop_unproven", exception.Message, StringComparison.Ordinal);
        Assert.Equal(schemaBefore, schemaAfter);
        Assert.Equal(1, retainedRows);
    }

    /// <summary>Actual decoded target identities remain independent across native quoting encodings.</summary>
    /// <param name="name">The renamed unrelated physical column.</param>
    [Theory]
    [InlineData("ex\"tra")]
    [InlineData("ex`tra")]
    [InlineData("ex]tra")]
    [InlineData("source_suffix")]
    [InlineData("\u20AC_extra")]
    public async Task OpaqueSurvivorAllowsEscapedUnrelatedPhysicalIdentity(
        string name
    )
    {
        // Arrange
        await using var connection = await OpenConnectionAsync(cancellationToken: CancellationToken.None);
        await CreateNativeTableAsync(connection, "source << 1", cancellationToken: CancellationToken.None);
        var quotedName = '"' + name.Replace("\"", "\"\"", StringComparison.Ordinal) + '"';
        await ExecuteSqlAsync(
            connection,
            $"ALTER TABLE drop_nodes RENAME COLUMN extra TO {quotedName};",
            cancellationToken: CancellationToken.None);

        await using var context = new OpaqueExtraDropContext(connection, _internalServices);
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.DropColumnIfExists(name, "drop_nodes");

        // Act
        var report = await context
            .GetService<ISafeMigrationRunner>()
            .AnalyzeAsync(
                context,
                builder.Operations,
                new SafeMigrationRunOptions("sqlite-opaque-escaped-unrelated-drop"),
                cancellationToken: CancellationToken.None);

        var exception = await Record.ExceptionAsync(() => ExecuteOperationsAsync(
            context,
            builder.Operations,
            cancellationToken: CancellationToken.None));

        var columns = await ScalarIntAsync(
            connection,
            "SELECT COUNT(*) FROM pragma_table_xinfo('drop_nodes');",
            cancellationToken: CancellationToken.None);

        var retainedRows = await ScalarIntAsync(
            connection,
            "SELECT COUNT(*) FROM drop_nodes WHERE id = 1 AND source = 3 AND derived = 6;",
            cancellationToken: CancellationToken.None);

        var diagnostic = Encoding.UTF8.GetString(SafeMigrationReportJson.SerializeToUtf8Bytes(report));

        // Assert
        Assert.True(report.Status == SafeMigrationReportStatus.Ready, diagnostic);
        Assert.Null(exception);
        Assert.Equal(3, columns);
        Assert.Equal(1, retainedRows);
    }

    /// <summary>Escaped physical sources cannot be mistaken for absent unquoted spellings.</summary>
    /// <param name="name">The renamed dependency's physical name.</param>
    [Theory]
    [InlineData("so\"urce")]
    [InlineData("so`urce")]
    [InlineData("so]urce")]
    [InlineData("\u20AC_source")]
    public async Task OpaqueSurvivorRejectsEscapedPhysicalSourceIdentity(
        string name
    )
    {
        // Arrange
        await using var connection = await OpenConnectionAsync(cancellationToken: CancellationToken.None);
        await CreateNativeTableAsync(connection, "source << 1", cancellationToken: CancellationToken.None);
        var quotedName = '"' + name.Replace("\"", "\"\"", StringComparison.Ordinal) + '"';
        await ExecuteSqlAsync(
            connection,
            $"ALTER TABLE drop_nodes RENAME COLUMN source TO {quotedName};",
            cancellationToken: CancellationToken.None);

        await using var context = new DropContext(connection, _internalServices);
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.DropColumnIfExists(name, "drop_nodes");
        var schemaBefore = await ReadSchemaAsync(connection, cancellationToken: CancellationToken.None);

        // Act
        var report = await context
            .GetService<ISafeMigrationRunner>()
            .AnalyzeAsync(
                context,
                builder.Operations,
                new SafeMigrationRunOptions("sqlite-opaque-escaped-source-drop"),
                cancellationToken: CancellationToken.None);

        var exception = await Record.ExceptionAsync(() => ExecuteOperationsAsync(
            context,
            builder.Operations,
            cancellationToken: CancellationToken.None));

        var schemaAfter = await ReadSchemaAsync(connection, cancellationToken: CancellationToken.None);
        var retainedRows = await ScalarIntAsync(
            connection,
            $"SELECT COUNT(*) FROM drop_nodes WHERE id = 1 AND {quotedName} = 3 AND derived = 6;",
            cancellationToken: CancellationToken.None);

        // Assert
        Assert.Equal(
            "generated_column_drop_unproven",
            Assert.Single(report.Assessments)
                .AnalysisCode);

        Assert.IsType<InvalidOperationException>(exception);
        Assert.Contains("generated_column_drop_unproven", exception.Message, StringComparison.Ordinal);
        Assert.Equal(schemaBefore, schemaAfter);
        Assert.Equal(1, retainedRows);
    }

    /// <summary>A keyword adjacent to an escaped native identifier cannot hide the real retained dependency.</summary>
    [Fact]
    public async Task OpaqueSurvivorRejectsKeywordAdjacentEscapedSource()
    {
        // Arrange
        await using var connection = await OpenConnectionAsync(cancellationToken: CancellationToken.None);
        await ExecuteSqlAsync(
            connection,
            $"""
            CREATE TABLE drop_nodes (id INTEGER NOT NULL CONSTRAINT pk_drop_nodes PRIMARY
            KEY,
            source INTEGER NOT NULL, "so""urce" INTEGER NOT NULL, derived INTEGER GENERATED
            ALWAYS AS ({AdjacentQuotedSourceExpression}) VIRTUAL); INSERT INTO drop_nodes
            (id,
            source, "so""urce") VALUES (1, 3, 7);
            """,
            cancellationToken: CancellationToken.None);

        await using var context = new AdjacentQuotedSourceDropContext(connection, _internalServices);
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.DropColumnIfExists("so\"urce", "drop_nodes");
        var schemaBefore = await ReadSchemaAsync(connection, cancellationToken: CancellationToken.None);

        // Act
        var nativeException = await Record.ExceptionAsync(() =>
            ExecuteSqlAsync(
                connection,
                "ALTER TABLE drop_nodes DROP COLUMN \"so\"\"urce\";",
                cancellationToken: CancellationToken.None));

        var report = await context
            .GetService<ISafeMigrationRunner>()
            .AnalyzeAsync(
                context,
                builder.Operations,
                new SafeMigrationRunOptions("sqlite-opaque-adjacent-quoted-source-drop"),
                cancellationToken: CancellationToken.None);

        var exception = await Record.ExceptionAsync(() => ExecuteOperationsAsync(
            context,
            builder.Operations,
            cancellationToken: CancellationToken.None));

        var schemaAfter = await ReadSchemaAsync(connection, cancellationToken: CancellationToken.None);
        var retainedRows = await ScalarIntAsync(
            connection,
            "SELECT COUNT(*) FROM drop_nodes WHERE id = 1 AND \"so\"\"urce\" = 7 AND derived = 14;",
            cancellationToken: CancellationToken.None);

        // Assert
        Assert.IsType<SqliteException>(nativeException);
        Assert.Equal(
            "generated_column_drop_unproven",
            Assert.Single(report.Assessments)
                .AnalysisCode);

        Assert.IsType<InvalidOperationException>(exception);
        Assert.Contains("generated_column_drop_unproven", exception.Message, StringComparison.Ordinal);
        Assert.Equal(schemaBefore, schemaAfter);
        Assert.Equal(1, retainedRows);
    }

    /// <summary>The same keyword-adjacent expression does not block removal of a genuinely unrelated member.</summary>
    [Fact]
    public async Task KeywordAdjacentEscapedSourceStillAllowsUnrelatedDrop()
    {
        // Arrange
        await using var connection = await OpenConnectionAsync(cancellationToken: CancellationToken.None);
        await ExecuteSqlAsync(
            connection,
            $"""
            CREATE TABLE drop_nodes (id INTEGER NOT NULL CONSTRAINT pk_drop_nodes PRIMARY
            KEY,
            source INTEGER NOT NULL, "so""urce" INTEGER NOT NULL, extra INTEGER NOT NULL,
            derived INTEGER GENERATED ALWAYS AS ({AdjacentQuotedSourceExpression}) VIRTUAL);
            INSERT INTO drop_nodes (id,
            source, "so""urce", extra) VALUES (1, 3, 7, 11);
            """,
            cancellationToken: CancellationToken.None);

        await using var context = new AdjacentQuotedUnrelatedDropContext(connection, _internalServices);
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.DropColumnIfExists("extra", "drop_nodes");

        // Act
        var report = await context
            .GetService<ISafeMigrationRunner>()
            .AnalyzeAsync(
                context,
                builder.Operations,
                new SafeMigrationRunOptions("sqlite-adjacent-quoted-unrelated-drop"),
                cancellationToken: CancellationToken.None);

        var exception = await Record.ExceptionAsync(() => ExecuteOperationsAsync(
            context,
            builder.Operations,
            cancellationToken: CancellationToken.None));

        var removedColumns = await ScalarIntAsync(
            connection,
            "SELECT COUNT(*) FROM pragma_table_xinfo('drop_nodes') WHERE name = 'extra';",
            cancellationToken: CancellationToken.None);

        var retainedRows = await ScalarIntAsync(
            connection,
            "SELECT COUNT(*) FROM drop_nodes WHERE id = 1 AND \"so\"\"urce\" = 7 AND derived = 14;",
            cancellationToken: CancellationToken.None);

        var diagnostic = Encoding.UTF8.GetString(SafeMigrationReportJson.SerializeToUtf8Bytes(report));

        // Assert
        Assert.True(report.Status == SafeMigrationReportStatus.Ready, diagnostic);
        Assert.Null(exception);
        Assert.Equal(0, removedColumns);
        Assert.Equal(1, retainedRows);
    }

    /// <summary>Unicode whitespace is a native identifier character, not trivia that may erase a dependency.</summary>
    /// <param name="atStart">Whether the high-byte identifier starts the native expression.</param>
    /// <param name="opaque">Whether the operator lies outside the bounded parser grammar.</param>
    [Theory]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(true, false)]
    public async Task OpaqueSurvivorRetainsUnicodeWhitespacePrefixedSourceIdentity(
        bool atStart,
        bool opaque
    )
    {
        // Arrange
        var expression = (atStart
                ? string.Empty
                : "source + ")
            + "\u00A0operand"
            + (opaque
                ? " << 1"
                : " + 1");

        await using var connection = await OpenConnectionAsync(cancellationToken: CancellationToken.None);
        await ExecuteSqlAsync(
            connection,
            $"""
            CREATE TABLE drop_nodes (id INTEGER NOT NULL CONSTRAINT pk_drop_nodes PRIMARY
            KEY,
            source INTEGER NOT NULL, "{"\u00A0"}operand" INTEGER NOT
            NULL, derived INTEGER GENERATED ALWAYS AS ({expression}) VIRTUAL);
            INSERT INTO drop_nodes (id,
            source, "{"\u00A0"}operand") VALUES (1, 3, 7);
            """,
            cancellationToken: CancellationToken.None);

        await using var context = (atStart, opaque) switch
        {
            (false, true) => (DropContext)new UnicodeWhitespaceSourceDropContext(connection, _internalServices),
            (true, true) => new LeadingUnicodeWhitespaceSourceDropContext(connection, _internalServices),
            (false, false) => new ParsedUnicodeWhitespaceSourceDropContext(connection, _internalServices),
            _ => new LeadingParsedUnicodeWhitespaceSourceDropContext(connection, _internalServices),
        };

        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.DropColumnIfExists("\u00A0operand", "drop_nodes");
        var schemaBefore = await ReadSchemaAsync(connection, cancellationToken: CancellationToken.None);

        // Act
        var nativeException = await Record.ExceptionAsync(() =>
            ExecuteSqlAsync(
                connection,
                "ALTER TABLE drop_nodes DROP COLUMN \"\u00A0operand\";",
                cancellationToken: CancellationToken.None));

        var report = await context
            .GetService<ISafeMigrationRunner>()
            .AnalyzeAsync(
                context,
                builder.Operations,
                new SafeMigrationRunOptions("sqlite-opaque-unicode-whitespace-source"),
                cancellationToken: CancellationToken.None);

        var exception = await Record.ExceptionAsync(() => ExecuteOperationsAsync(
            context,
            builder.Operations,
            cancellationToken: CancellationToken.None));

        var schemaAfter = await ReadSchemaAsync(connection, cancellationToken: CancellationToken.None);
        var expectedValue = opaque
            ? atStart
                ? 14
                : 20
            : atStart
                ? 8
                : 11;

        var retainedRows = await ScalarIntAsync(
            connection,
            $"SELECT COUNT(*) FROM drop_nodes WHERE id = 1 AND \"\u00A0operand\" = 7 AND derived = {expectedValue};",
            cancellationToken: CancellationToken.None);

        // Assert
        Assert.IsType<SqliteException>(nativeException);
        Assert.Equal(
            "generated_column_drop_unproven",
            Assert.Single(report.Assessments)
                .AnalysisCode);

        Assert.IsType<InvalidOperationException>(exception);
        Assert.Contains("generated_column_drop_unproven", exception.Message, StringComparison.Ordinal);
        Assert.Equal(schemaBefore, schemaAfter);
        Assert.Equal(1, retainedRows);
    }

    /// <summary>
    /// Native high-byte operands do not prevent unrelated removals when exact rebuilt source is preserved.
    /// </summary>
    /// <param name="opaque">Whether the retained operator lies outside the bounded grammar.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UnicodeWhitespaceOperandStillAllowsUnrelatedDrop(
        bool opaque
    )
    {
        // Arrange
        var expression = opaque
            ? UnicodeWhitespaceSourceExpression
            : "source + \u00A0operand + 1";

        await using var connection = await OpenConnectionAsync(cancellationToken: CancellationToken.None);
        await ExecuteSqlAsync(
            connection,
            $"""
            CREATE TABLE drop_nodes (id INTEGER NOT NULL CONSTRAINT pk_drop_nodes PRIMARY
            KEY,
            source INTEGER NOT NULL, "{"\u00A0"}operand" INTEGER NOT
            NULL, extra INTEGER NOT NULL,
            derived INTEGER GENERATED ALWAYS AS ({expression}) VIRTUAL);
            INSERT INTO drop_nodes (id,
            source, "{"\u00A0"}operand", extra) VALUES (1, 3, 7, 11);
            """,
            cancellationToken: CancellationToken.None);

        await using DropContext context = opaque
            ? new UnicodeWhitespaceUnrelatedDropContext(connection, _internalServices)
            : new ParsedUnicodeWhitespaceUnrelatedDropContext(connection, _internalServices);

        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.DropColumnIfExists("extra", "drop_nodes");

        // Act
        var report = await context
            .GetService<ISafeMigrationRunner>()
            .AnalyzeAsync(
                context,
                builder.Operations,
                new SafeMigrationRunOptions("sqlite-unicode-whitespace-unrelated-drop"),
                cancellationToken: CancellationToken.None);

        var exception = await Record.ExceptionAsync(() => ExecuteOperationsAsync(
            context,
            builder.Operations,
            cancellationToken: CancellationToken.None));

        var removedColumns = await ScalarIntAsync(
            connection,
            "SELECT COUNT(*) FROM pragma_table_xinfo('drop_nodes') WHERE name = 'extra';",
            cancellationToken: CancellationToken.None);

        var expectedValue = opaque
            ? 20
            : 11;

        var retainedRows = await ScalarIntAsync(
            connection,
            $"SELECT COUNT(*) FROM drop_nodes WHERE id = 1 AND \"\u00A0operand\" = 7 AND derived = {expectedValue};",
            cancellationToken: CancellationToken.None);

        var diagnostic = Encoding.UTF8.GetString(SafeMigrationReportJson.SerializeToUtf8Bytes(report));

        // Assert
        Assert.True(report.Status == SafeMigrationReportStatus.Ready, diagnostic);
        Assert.Null(exception);
        Assert.Equal(0, removedColumns);
        Assert.Equal(1, retainedRows);
    }

    /// <summary>
    /// Different physical identifiers cannot become model-equivalent through generic whitespace parsing.
    /// </summary>
    [Fact]
    public async Task NativeUnicodeWhitespaceCannotEraseSurvivingExpressionDrift()
    {
        // Arrange
        await using var connection = await OpenConnectionAsync(cancellationToken: CancellationToken.None);
        await ExecuteSqlAsync(
            connection,
            $"""
            CREATE TABLE drop_nodes (id INTEGER NOT NULL CONSTRAINT pk_drop_nodes PRIMARY
            KEY,
            source INTEGER NOT NULL, "{"\u00A0"}operand" INTEGER NOT
            NULL, extra INTEGER NOT NULL,
            derived INTEGER GENERATED ALWAYS AS (source + {"\u00A0"}operand
            + 1) VIRTUAL); INSERT INTO drop_nodes (id,
            source, "{"\u00A0"}operand", extra) VALUES (1, 3, 7, 11);
            """,
            cancellationToken: CancellationToken.None);

        await using var context = new UnicodeWhitespaceDriftDropContext(connection, _internalServices);
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.DropColumnIfExists("extra", "drop_nodes");
        var schemaBefore = await ReadSchemaAsync(connection, cancellationToken: CancellationToken.None);

        // Act
        var report = await context
            .GetService<ISafeMigrationRunner>()
            .AnalyzeAsync(
                context,
                builder.Operations,
                new SafeMigrationRunOptions("sqlite-unicode-whitespace-expression-drift"),
                cancellationToken: CancellationToken.None);

        var exception = await Record.ExceptionAsync(() => ExecuteOperationsAsync(
            context,
            builder.Operations,
            cancellationToken: CancellationToken.None));

        var schemaAfter = await ReadSchemaAsync(connection, cancellationToken: CancellationToken.None);
        var retainedRows = await ScalarIntAsync(
            connection,
            "SELECT COUNT(*) FROM drop_nodes WHERE id = 1 AND extra = 11 AND derived = 11;",
            cancellationToken: CancellationToken.None);

        // Assert
        Assert.Equal(
            "table_rebuild_column_drift",
            Assert.Single(report.Assessments)
                .AnalysisCode);

        Assert.IsType<InvalidOperationException>(exception);
        Assert.Contains("table_rebuild_column_drift", exception.Message, StringComparison.Ordinal);
        Assert.Equal(schemaBefore, schemaAfter);
        Assert.Equal(1, retainedRows);
    }

    /// <summary>Native BOM token trivia does not hide operands or blanket-block independent removals.</summary>
    /// <param name="dependent">Whether the actual source or an unrelated column is removed.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NativeBomTokenPreservesDropDependencyIdentity(
        bool dependent
    )
    {
        // Arrange
        await using var connection = await OpenConnectionAsync(cancellationToken: CancellationToken.None);
        await CreateNativeTableAsync(connection, BomSourceExpression, cancellationToken: CancellationToken.None);
        await using DropContext context = dependent
            ? new BomSourceDropContext(connection, _internalServices)
            : new BomUnrelatedDropContext(connection, _internalServices);

        var name = dependent
            ? "source"
            : "extra";

        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.DropColumnIfExists(name, "drop_nodes");
        var schemaBefore = await ReadSchemaAsync(connection, cancellationToken: CancellationToken.None);

        // Act
        var nativeException = await Record.ExceptionAsync(() =>
            ExecuteSqlAsync(
                connection,
                "ALTER TABLE drop_nodes DROP COLUMN source;",
                cancellationToken: CancellationToken.None));

        var report = await context
            .GetService<ISafeMigrationRunner>()
            .AnalyzeAsync(
                context,
                builder.Operations,
                new SafeMigrationRunOptions("sqlite-native-bom-drop"),
                cancellationToken: CancellationToken.None);

        var exception = await Record.ExceptionAsync(() => ExecuteOperationsAsync(
            context,
            builder.Operations,
            cancellationToken: CancellationToken.None));

        var schemaAfter = await ReadSchemaAsync(connection, cancellationToken: CancellationToken.None);
        var columns = await ScalarIntAsync(
            connection,
            $"SELECT COUNT(*) FROM pragma_table_xinfo('drop_nodes') WHERE name = '{name}';",
            cancellationToken: CancellationToken.None);

        var retainedRows = await ScalarIntAsync(
            connection,
            "SELECT COUNT(*) FROM drop_nodes WHERE id = 1 AND source = 3 AND derived = 8;",
            cancellationToken: CancellationToken.None);

        // Assert
        Assert.IsType<SqliteException>(nativeException);
        Assert.Equal(1, retainedRows);
        if (dependent)
        {
            Assert.Equal(
                "generated_column_drop_unproven",
                Assert.Single(report.Assessments)
                    .AnalysisCode);

            Assert.IsType<InvalidOperationException>(exception);
            Assert.Contains("generated_column_drop_unproven", exception.Message, StringComparison.Ordinal);
            Assert.Equal(schemaBefore, schemaAfter);
            Assert.Equal(1, columns);
        }
        else
        {
            Assert.Equal(SafeMigrationReportStatus.Ready, report.Status);
            Assert.Null(exception);
            Assert.NotEqual(schemaBefore, schemaAfter);
            Assert.Equal(0, columns);
        }
    }

    /// <summary>A carriage return inside a native line comment cannot expose a quote and erase the real tail.</summary>
    [Fact]
    public async Task NativeCatalogLineCommentPreservesSourceAfterCarriageReturn()
    {
        // Arrange
        await using var connection = await OpenConnectionAsync(cancellationToken: CancellationToken.None);
        await CreateNativeTableAsync(connection, "id--\r'\n << source", cancellationToken: CancellationToken.None);
        SqliteCatalogSnapshot? snapshot = null;

        // Act
        // WHY: Record.Exception executes this callback synchronously before the owning using scope ends.
        // ReSharper disable once AccessToDisposedClosure
        var exception = Record.Exception(() => snapshot = SqliteSafeMigrationCatalog.Read(connection, null));
        var retainedRows = await ScalarIntAsync(
            connection,
            "SELECT COUNT(*) FROM drop_nodes WHERE id = 1 AND source = 3 AND derived = 8;",
            cancellationToken: CancellationToken.None);

        // Assert
        Assert.Null(exception);
        var captured = Assert.IsType<SqliteCatalogSnapshot>(snapshot);
        var expression = Assert.IsType<string>(
            captured
                .Tables["drop_nodes"]
                .Columns["derived"].GeneratedSql);

        Assert.True(SqliteSqlIdentifierScanner.ReferencesIdentifier(expression, "source"));
        Assert.Equal(1, retainedRows);
    }

    /// <summary>Native dependency independence cannot authorize changing an unrelated surviving expression.</summary>
    /// <param name="opaqueTarget">Whether the differing target also lies outside the bounded grammar.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OpaqueRetainedExpressionCannotAuthorizeAnUnrelatedDrop(
        bool opaqueTarget
    )
    {
        // Arrange
        await using var connection = await OpenConnectionAsync(cancellationToken: CancellationToken.None);
        await CreateNativeTableAsync(connection, "source << 1", cancellationToken: CancellationToken.None);
        await using DropContext context = opaqueTarget
            ? new OpaqueDifferentExtraDropContext(connection, _internalServices)
            : new ExtraDropContext(connection, _internalServices);

        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.DropColumnIfExists("extra", "drop_nodes");
        var schemaBefore = await ReadSchemaAsync(connection, cancellationToken: CancellationToken.None);

        // Act
        var report = await context
            .GetService<ISafeMigrationRunner>()
            .AnalyzeAsync(
                context,
                builder.Operations,
                new SafeMigrationRunOptions("sqlite-opaque-unrelated-drop"),
                cancellationToken: CancellationToken.None);

        var exception = await Record.ExceptionAsync(() => ExecuteOperationsAsync(
            context,
            builder.Operations,
            cancellationToken: CancellationToken.None));

        var schemaAfter = await ReadSchemaAsync(connection, cancellationToken: CancellationToken.None);
        var retainedRows = await ScalarIntAsync(
            connection,
            "SELECT COUNT(*) FROM drop_nodes WHERE id = 1 AND extra = 7 AND derived = 6;",
            cancellationToken: CancellationToken.None);

        // Assert
        Assert.Equal(
            "table_rebuild_column_drift",
            Assert.Single(report.Assessments)
                .AnalysisCode);

        Assert.IsType<InvalidOperationException>(exception);
        Assert.Contains("table_rebuild_column_drift", exception.Message, StringComparison.Ordinal);
        Assert.Equal(schemaBefore, schemaAfter);
        Assert.Equal(1, retainedRows);
    }

    /// <summary>Exact generated source equality cannot discharge independent physical rebuild facet drift.</summary>
    /// <param name="facets">The native generated storage, nullability or collation facet mismatch.</param>
    [Theory]
    [InlineData("STORED")]
    [InlineData("VIRTUAL NOT NULL")]
    [InlineData("VIRTUAL COLLATE NOCASE")]
    public async Task ExactOpaqueSurvivorStillRejectsNativeFacetDrift(
        string facets
    )
    {
        // Arrange
        await using var connection = await OpenConnectionAsync(cancellationToken: CancellationToken.None);
        await ExecuteSqlAsync(
            connection,
            $"""
            CREATE TABLE drop_nodes (id INTEGER NOT NULL CONSTRAINT pk_drop_nodes PRIMARY
            KEY,
            source INTEGER NOT NULL, extra INTEGER NOT NULL, derived INTEGER GENERATED
            ALWAYS AS (source << 1) {facets}); INSERT INTO drop_nodes
            (id,
            source, extra) VALUES (1, 3, 7);
            """,
            cancellationToken: CancellationToken.None);

        await using var context = new OpaqueExtraDropContext(connection, _internalServices);
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.DropColumnIfExists("extra", "drop_nodes");
        var schemaBefore = await ReadSchemaAsync(connection, cancellationToken: CancellationToken.None);

        // Act
        var report = await context
            .GetService<ISafeMigrationRunner>()
            .AnalyzeAsync(
                context,
                builder.Operations,
                new SafeMigrationRunOptions("sqlite-opaque-facet-drift-drop"),
                cancellationToken: CancellationToken.None);

        var exception = await Record.ExceptionAsync(() => ExecuteOperationsAsync(
            context,
            builder.Operations,
            cancellationToken: CancellationToken.None));

        var schemaAfter = await ReadSchemaAsync(connection, cancellationToken: CancellationToken.None);
        var retainedRows = await ScalarIntAsync(
            connection,
            "SELECT COUNT(*) FROM drop_nodes WHERE id = 1 AND extra = 7 AND derived = 6;",
            cancellationToken: CancellationToken.None);

        // Assert
        Assert.Equal(
            "table_rebuild_column_drift",
            Assert.Single(report.Assessments)
                .AnalysisCode);

        Assert.IsType<InvalidOperationException>(exception);
        Assert.Contains("table_rebuild_column_drift", exception.Message, StringComparison.Ordinal);
        Assert.Equal(schemaBefore, schemaAfter);
        Assert.Equal(1, retainedRows);
    }

    /// <summary>Every physical generated member participates, not just the model's chosen candidates.</summary>
    [Fact]
    public async Task UnmappedNativeGeneratedDependencyIsStillRejected()
    {
        // Arrange
        await using var connection = await OpenConnectionAsync(cancellationToken: CancellationToken.None);
        await CreateNativeTableAsync(connection, "source + 1", cancellationToken: CancellationToken.None);
        await ExecuteSqlAsync(
            connection,
            "ALTER TABLE drop_nodes ADD extra_derived INTEGER GENERATED ALWAYS AS (extra + 1) VIRTUAL;",
            cancellationToken: CancellationToken.None);

        await using var context = new ExtraDropContext(connection, _internalServices);
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.DropColumnIfExists("extra", "drop_nodes");
        var schemaBefore = await ReadSchemaAsync(connection, cancellationToken: CancellationToken.None);

        // Act
        var report = await context
            .GetService<ISafeMigrationRunner>()
            .AnalyzeAsync(
                context,
                builder.Operations,
                new SafeMigrationRunOptions("sqlite-unmapped-generated-drop"),
                cancellationToken: CancellationToken.None);

        var exception = await Record.ExceptionAsync(() => ExecuteOperationsAsync(
            context,
            builder.Operations,
            cancellationToken: CancellationToken.None));

        var schemaAfter = await ReadSchemaAsync(connection, cancellationToken: CancellationToken.None);
        var retainedRows = await ScalarIntAsync(
            connection,
            "SELECT COUNT(*) FROM drop_nodes WHERE id = 1 AND extra = 7 AND extra_derived = 8;",
            cancellationToken: CancellationToken.None);

        // Assert
        Assert.Equal(
            "generated_column_drop_dependency",
            Assert.Single(report.Assessments)
                .AnalysisCode);

        Assert.IsType<InvalidOperationException>(exception);
        Assert.Contains("generated_column_drop_dependency", exception.Message, StringComparison.Ordinal);
        Assert.Equal(schemaBefore, schemaAfter);
        Assert.Equal(1, retainedRows);
    }

    /// <summary>A proposed dependent removal is not accepted when an independent rebuild guard rejects it.</summary>
    [Fact]
    public async Task RejectedDependentDropCannotDischargeTheRetainedDependency()
    {
        // Arrange
        await using var connection = await OpenConnectionAsync(cancellationToken: CancellationToken.None);
        await CreateNativeTableAsync(connection, "source + 1", cancellationToken: CancellationToken.None);
        await ExecuteSqlAsync(
            connection,
            "CREATE TRIGGER retained_trigger AFTER UPDATE ON drop_nodes BEGIN SELECT 1; END;",
            cancellationToken: CancellationToken.None);

        await using var context = new DependentFirstDropContext(connection, _internalServices);
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.DropColumnIfExists("derived", "drop_nodes");
        builder.DropColumnIfExists("source", "drop_nodes");
        var schemaBefore = await ReadSchemaAsync(connection, cancellationToken: CancellationToken.None);

        // Act
        var report = await context
            .GetService<ISafeMigrationRunner>()
            .AnalyzeAsync(
                context,
                builder.Operations,
                new SafeMigrationRunOptions("sqlite-rejected-dependent-drop"),
                cancellationToken: CancellationToken.None);

        var exception = await Record.ExceptionAsync(() => ExecuteOperationsAsync(
            context,
            builder.Operations,
            cancellationToken: CancellationToken.None));

        var schemaAfter = await ReadSchemaAsync(connection, cancellationToken: CancellationToken.None);
        var retainedRows = await ScalarIntAsync(
            connection,
            "SELECT COUNT(*) FROM drop_nodes WHERE id = 1 AND source = 3 AND derived = 4;",
            cancellationToken: CancellationToken.None);

        var triggers = await ScalarIntAsync(
            connection,
            "SELECT COUNT(*) FROM main.sqlite_schema WHERE type = 'trigger' AND name = 'retained_trigger';",
            cancellationToken: CancellationToken.None);

        // Assert
        Assert.Equal("table_rebuild_trigger", report.Assessments[0].AnalysisCode);
        Assert.Equal("generated_column_drop_dependency", report.Assessments[1].AnalysisCode);
        Assert.All(report.Assessments, value => Assert.Equal(SafeMigrationAction.RejectUnsupported, value.Action));
        Assert.IsType<InvalidOperationException>(exception);
        Assert.Contains("table_rebuild_trigger", exception.Message, StringComparison.Ordinal);
        Assert.Equal(schemaBefore, schemaAfter);
        Assert.Equal(1, retainedRows);
        Assert.Equal(1, triggers);
    }

    /// <summary>A same-name column from another owner is not a generated dependency of this table.</summary>
    [Fact]
    public async Task OtherOwnerGeneratedDependencyCannotBlockAnUnrelatedDrop()
    {
        // Arrange
        await using var connection = await OpenConnectionAsync(cancellationToken: CancellationToken.None);
        await CreateNativeTableAsync(connection, "source + 1", cancellationToken: CancellationToken.None);
        await ExecuteSqlAsync(
            connection,
            """
            CREATE TABLE other_nodes (
                extra INTEGER,
                derived INTEGER GENERATED ALWAYS AS (extra + 1)
            );
            INSERT INTO other_nodes (extra) VALUES (11);
            """,
            cancellationToken: CancellationToken.None);

        await using var context = new ExtraDropContext(connection, _internalServices);
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.DropColumnIfExists("extra", "drop_nodes");

        // Act
        var report = await context
            .GetService<ISafeMigrationRunner>()
            .AnalyzeAsync(
                context,
                builder.Operations,
                new SafeMigrationRunOptions("sqlite-generated-other-owner"),
                cancellationToken: CancellationToken.None);

        await ExecuteOperationsAsync(context, builder.Operations, cancellationToken: CancellationToken.None);
        var retainedRows = await ScalarIntAsync(
            connection,
            "SELECT COUNT(*) FROM drop_nodes WHERE id = 1 AND source = 3 AND derived = 4;",
            cancellationToken: CancellationToken.None);

        var otherRows = await ScalarIntAsync(
            connection,
            "SELECT COUNT(*) FROM other_nodes WHERE extra = 11 AND derived = 12;",
            cancellationToken: CancellationToken.None);

        // Assert
        Assert.Equal(SafeMigrationReportStatus.Ready, report.Status);
        Assert.Equal(1, retainedRows);
        Assert.Equal(1, otherRows);
    }

    /// <summary>Literal contents and CAST type names are not mistaken for source-column identifier roles.</summary>
    /// <param name="cast">Whether the spelling appears in a CAST type instead of a literal.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NonColumnTokenRolesDoNotInventGeneratedDependencies(
        bool cast
    )
    {
        // Arrange
        var expression = cast
            ? "CAST(source AS extra)"
            : "length('extra') + source";

        await using var connection = await OpenConnectionAsync(cancellationToken: CancellationToken.None);
        await CreateNativeTableAsync(connection, expression, cancellationToken: CancellationToken.None);
        await using DropContext context = cast
            ? new CastRoleDropContext(connection, _internalServices)
            : new LiteralRoleDropContext(connection, _internalServices);

        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.DropColumnIfExists("extra", "drop_nodes");

        // Act
        var report = await context
            .GetService<ISafeMigrationRunner>()
            .AnalyzeAsync(
                context,
                builder.Operations,
                new SafeMigrationRunOptions("sqlite-generated-drop-token-role"),
                cancellationToken: CancellationToken.None);

        await ExecuteOperationsAsync(context, builder.Operations, cancellationToken: CancellationToken.None);
        var retainedRows = await ScalarIntAsync(
            connection,
            $"SELECT COUNT(*) FROM drop_nodes WHERE id = 1 AND source = 3 AND derived = {(cast ? 3 : 8)};",
            cancellationToken: CancellationToken.None);

        var removedColumns = await ScalarIntAsync(
            connection,
            "SELECT COUNT(*) FROM pragma_table_xinfo('drop_nodes') WHERE name = 'extra';",
            cancellationToken: CancellationToken.None);

        var diagnostic = Encoding.UTF8.GetString(SafeMigrationReportJson.SerializeToUtf8Bytes(report));

        // Assert
        Assert.True(report.Status == SafeMigrationReportStatus.Ready, diagnostic);
        Assert.Equal(1, retainedRows);
        Assert.Equal(0, removedColumns);
    }

    /// <summary>
    /// One structural window reuses native index facts without overwriting accepted index identities.
    /// </summary>
    /// <param name="synchronous">Whether execution uses the synchronous migration-command API.</param>
    /// <param name="different">Whether a later same-name index requests different keys.</param>
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task DirectDropAndIndexShareRuntimeProofWithoutAComputedCommandBoundary(
        bool synchronous,
        bool different
    )
    {
        // Arrange
        await using var connection = await OpenConnectionAsync(cancellationToken: CancellationToken.None);
        await CreateNativeTableAsync(connection, "source + 1", cancellationToken: CancellationToken.None);
        await using var context = new ExtraDropIndexContext(connection, _internalServices);
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.DropColumnIfExists("extra", "drop_nodes");
        builder.CreateIndexIfNotExists("ix_drop_source", "drop_nodes", ["source"]);
        if (different)
        {
            builder.CreateIndexIfNotExists("ix_drop_source", "drop_nodes", ["id"]);
        }

        var schemaBefore = await ReadSchemaAsync(connection, cancellationToken: CancellationToken.None);

        // Act
        var report = await context
            .GetService<ISafeMigrationRunner>()
            .AnalyzeAsync(
                context,
                builder.Operations,
                new SafeMigrationRunOptions("sqlite-direct-drop-index"),
                cancellationToken: CancellationToken.None);

        var exception = synchronous

            // WHY: Record.Exception executes this callback synchronously before the owning using scope ends.
            // ReSharper disable once AccessToDisposedClosure
            ? Record.Exception(() => ExecuteOperations(context, builder.Operations))
            : await Record.ExceptionAsync(() => ExecuteOperationsAsync(
                context,
                builder.Operations,
                cancellationToken: CancellationToken.None));

        var replayException = synchronous

            // WHY: Record.Exception executes this callback synchronously before the owning using scope ends.
            // ReSharper disable once AccessToDisposedClosure
            ? Record.Exception(() => ExecuteOperations(context, builder.Operations))
            : await Record.ExceptionAsync(() => ExecuteOperationsAsync(
                context,
                builder.Operations,
                cancellationToken: CancellationToken.None));

        var schemaAfter = await ReadSchemaAsync(connection, cancellationToken: CancellationToken.None);
        var retainedRows = await ScalarIntAsync(
            connection,
            "SELECT COUNT(*) FROM drop_nodes WHERE id = 1 AND source = 3 AND derived = 4;",
            cancellationToken: CancellationToken.None);

        var indexes = await ScalarIntAsync(
            connection,
            "SELECT COUNT(*) FROM pragma_index_list('drop_nodes') WHERE name = 'ix_drop_source';",
            cancellationToken: CancellationToken.None);

        var diagnostic = Encoding.UTF8.GetString(SafeMigrationReportJson.SerializeToUtf8Bytes(report));

        // Assert
        Assert.True(report.Assessments[0].Action == SafeMigrationAction.Apply, diagnostic);
        Assert.True(report.Assessments[1].Action == SafeMigrationAction.Apply, diagnostic);
        Assert.Equal(1, retainedRows);
        if (different)
        {
            Assert.Equal(SafeMigrationReportStatus.Blocked, report.Status);
            Assert.Equal(SafeMigrationAction.RejectDifferent, report.Assessments[2].Action);
            Assert.IsType<InvalidOperationException>(exception);
            Assert.IsType<InvalidOperationException>(replayException);
            Assert.Contains("decision=different_reject", exception.Message, StringComparison.Ordinal);
            Assert.Equal(schemaBefore, schemaAfter);
            Assert.Equal(0, indexes);
        }
        else
        {
            Assert.Equal(SafeMigrationReportStatus.Ready, report.Status);
            Assert.Null(exception);
            Assert.Null(replayException);
            Assert.NotEqual(schemaBefore, schemaAfter);
            Assert.Equal(1, indexes);
        }
    }

    /// <summary>Creates one physical catalog independently of migration generation or model wishes.</summary>
    /// <param name="connection">The caller-owned connection receiving the native drop-column fixture.</param>
    /// <param name="expression">The trusted generated-column expression defining the physical dependency.</param>
    /// <param name="cancellationToken">The caller's cancellation for this helper operation.</param>
    private static Task CreateNativeTableAsync(
        SqliteConnection connection,
        string expression,
        CancellationToken cancellationToken
    ) => ExecuteSqlAsync(
        connection,
        $"""
        CREATE TABLE drop_nodes (id INTEGER NOT NULL CONSTRAINT pk_drop_nodes PRIMARY
        KEY,
        source INTEGER NOT NULL, extra INTEGER NOT NULL, derived INTEGER GENERATED
        ALWAYS AS ({expression}) VIRTUAL); INSERT INTO drop_nodes
        (id,
        source, extra) VALUES (1, 3, 7);
        """,
        cancellationToken: cancellationToken);

    /// <summary>Captures the complete native table SQL so refusal cannot silently rebuild the owner.</summary>
    /// <param name="connection">The caller-owned connection whose drop_nodes table definition is read.</param>
    /// <param name="cancellationToken">The caller's cancellation for this helper operation.</param>
    private static async Task<string> ReadSchemaAsync(
        SqliteConnection connection,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();

        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT sql FROM main.sqlite_schema WHERE type = 'table' AND name = 'drop_nodes';";

        return (string)(await command.ExecuteScalarAsync(cancellationToken: cancellationToken))!;
    }

    /// <summary>Exercises the synchronous execution boundary without synchronously blocking an async method.</summary>
    private static void ExecuteOperations(
        DbContext context,
        IReadOnlyList<MigrationOperation> operations
    )
    {
        var commands = context
            .GetService<IMigrationsSqlGenerator>()
            .Generate(operations, context.Model);

        var connection = context.GetService<IRelationalConnection>();
        foreach (var command in commands)
        {
            _ = command.ExecuteNonQuery(connection);
        }
    }

    /// <summary>Supplies exact rebuild ownership without treating the model as dependency evidence.</summary>
    private class DropContext : DbContext
    {
        private readonly DbConnection _connection;
        private readonly IServiceProvider _internalServices;

        /// <summary>Initializes the test helper with its supplied dependencies and values.</summary>
        /// <param name="connection">The supplied connection for this fixture.</param>
        /// <param name="internalServices">The supplied internal services for this fixture.</param>
        public DropContext(
            DbConnection connection,
            IServiceProvider internalServices
        )
        {
            _connection = connection;
            _internalServices = internalServices;
        }

        /// <summary>Gets the target-model members deliberately removed by this fixture's migration.</summary>
        protected virtual int RemovedColumns => 0;

        /// <summary>Gets the exact retained generated source captured by the target model.</summary>
        protected virtual string GeneratedSql => "source + 1";

        /// <summary>Gets the physical identity of the ordinary fixture member retained by this target.</summary>
        protected virtual string ExtraColumnName => "extra";

        /// <summary>Gets whether this target contains the explicitly added standalone source index.</summary>
        protected virtual bool IncludeSourceIndex => false;

        /// <inheritdoc />
        protected override void OnConfiguring(
            DbContextOptionsBuilder optionsBuilder
        )
        {
            optionsBuilder.UseSqlite(_connection);
            optionsBuilder.UseSqliteSafeMigrations();
            optionsBuilder.UseInternalServiceProvider(_internalServices);
        }

        /// <inheritdoc />
        protected override void OnModelCreating(
            ModelBuilder modelBuilder
        )
        {
            modelBuilder.Entity<Node>(entity =>
            {
                entity.ToTable("drop_nodes");
                entity
                    .HasKey(value => value.Id)
                    .HasName("pk_drop_nodes");

                entity
                    .Property(value => value.Id)
                    .HasColumnName("id")
                    .ValueGeneratedNever();

                if ((RemovedColumns & 1) != 0)
                {
                    entity.Ignore(value => value.Extra);
                }
                else
                {
                    entity
                        .Property(value => value.Extra)
                        .HasColumnName(ExtraColumnName);
                }

                if ((RemovedColumns & 2) != 0)
                {
                    entity.Ignore(value => value.Derived);
                }
                else
                {
                    entity
                        .Property(value => value.Derived)
                        .HasColumnName("derived")
                        .HasComputedColumnSql(GeneratedSql, stored: false);
                }

                if ((RemovedColumns & 4) != 0)
                {
                    entity.Ignore(value => value.Source);
                }
                else
                {
                    entity
                        .Property(value => value.Source)
                        .HasColumnName("source");
                }

                if (IncludeSourceIndex)
                {
                    entity
                        .HasIndex(value => value.Source)
                        .HasDatabaseName("ix_drop_source");
                }
            });
        }

        // WHY: EF binds this fixture entity through writable property metadata.
        [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
        private sealed class Node
        {
            public int Id { get; set; }

            public int Source { get; set; }

            public int Extra { get; set; }

            public int? Derived { get; set; }
        }
    }

    /// <summary>Models the real target after an unrelated member is removed.</summary>
    private sealed class ExtraDropContext
        : DropContext
    {
        /// <summary>Initializes the test helper with its supplied dependencies and values.</summary>
        /// <param name="connection">The supplied connection for this fixture.</param>
        /// <param name="internalServices">The supplied internal services for this fixture.</param>
        public ExtraDropContext(
            DbConnection connection,
            IServiceProvider internalServices
        ) : base(connection, internalServices) { }

        /// <inheritdoc />
        protected override int RemovedColumns => 1;
    }

    /// <summary>Preserves the exact native opaque generated expression while removing an unrelated member.</summary>
    private sealed class OpaqueExtraDropContext
        : DropContext
    {
        /// <summary>Initializes the test helper with its supplied dependencies and values.</summary>
        /// <param name="connection">The supplied connection for this fixture.</param>
        /// <param name="internalServices">The supplied internal services for this fixture.</param>
        public OpaqueExtraDropContext(
            DbConnection connection,
            IServiceProvider internalServices
        ) : base(connection, internalServices) { }

        /// <inheritdoc />
        protected override int RemovedColumns => 1;

        /// <inheritdoc />
        protected override string GeneratedSql => "source << 1";
    }

    /// <summary>Retains opaque native SQL whose string literal contains the dropped member's spelling.</summary>
    private sealed class OpaqueLiteralDropContext
        : DropContext
    {
        /// <summary>Initializes the test helper with its supplied dependencies and values.</summary>
        /// <param name="connection">The supplied connection for this fixture.</param>
        /// <param name="internalServices">The supplied internal services for this fixture.</param>
        public OpaqueLiteralDropContext(
            DbConnection connection,
            IServiceProvider internalServices
        ) : base(connection, internalServices) { }

        /// <inheritdoc />
        protected override int RemovedColumns => 1;

        /// <inheritdoc />
        protected override string GeneratedSql => "source << length('extra')";
    }

    /// <summary>Declares a different opaque expression that no independent DROP may silently substitute.</summary>
    private sealed class OpaqueDifferentExtraDropContext
        : DropContext
    {
        /// <summary>Initializes the test helper with its supplied dependencies and values.</summary>
        /// <param name="connection">The supplied connection for this fixture.</param>
        /// <param name="internalServices">The supplied internal services for this fixture.</param>
        public OpaqueDifferentExtraDropContext(
            DbConnection connection,
            IServiceProvider internalServices
        ) : base(connection, internalServices) { }

        /// <inheritdoc />
        protected override int RemovedColumns => 1;

        /// <inheritdoc />
        protected override string GeneratedSql => "source >> 1";
    }

    /// <summary>Preserves the exact opaque source while removing its escaped, keyword-adjacent operand.</summary>
    private sealed class AdjacentQuotedSourceDropContext
        : DropContext
    {
        /// <summary>Initializes the test helper with its supplied dependencies and values.</summary>
        /// <param name="connection">The supplied connection for this fixture.</param>
        /// <param name="internalServices">The supplied internal services for this fixture.</param>
        public AdjacentQuotedSourceDropContext(
            DbConnection connection,
            IServiceProvider internalServices
        ) : base(connection, internalServices) { }

        /// <inheritdoc />
        protected override int RemovedColumns => 1;

        /// <inheritdoc />
        protected override string GeneratedSql => AdjacentQuotedSourceExpression;
    }

    /// <summary>Retains both true operands while removing a different native member.</summary>
    private sealed class AdjacentQuotedUnrelatedDropContext
        : DropContext
    {
        /// <summary>Initializes the test helper with its supplied dependencies and values.</summary>
        /// <param name="connection">The supplied connection for this fixture.</param>
        /// <param name="internalServices">The supplied internal services for this fixture.</param>
        public AdjacentQuotedUnrelatedDropContext(
            DbConnection connection,
            IServiceProvider internalServices
        ) : base(connection, internalServices) { }

        /// <inheritdoc />
        protected override string ExtraColumnName => "so\"urce";

        /// <inheritdoc />
        protected override string GeneratedSql => AdjacentQuotedSourceExpression;
    }

    /// <summary>Preserves exact native source with an unquoted high-byte operand that resembles whitespace.</summary>
    private class UnicodeWhitespaceSourceDropContext
        : DropContext
    {
        /// <summary>Initializes the test helper with its supplied dependencies and values.</summary>
        /// <param name="connection">The supplied connection for this fixture.</param>
        /// <param name="internalServices">The supplied internal services for this fixture.</param>
        public UnicodeWhitespaceSourceDropContext(
            DbConnection connection,
            IServiceProvider internalServices
        ) : base(connection, internalServices) { }

        /// <inheritdoc />
        protected override int RemovedColumns => 1;

        /// <inheritdoc />
        protected override string GeneratedSql => UnicodeWhitespaceSourceExpression;
    }

    /// <summary>Starts an opaque native expression with a high-byte source identifier.</summary>
    private sealed class LeadingUnicodeWhitespaceSourceDropContext : UnicodeWhitespaceSourceDropContext
    {
        /// <summary>Initializes the test helper with its supplied dependencies and values.</summary>
        /// <param name="connection">The supplied connection for this fixture.</param>
        /// <param name="internalServices">The supplied internal services for this fixture.</param>
        public LeadingUnicodeWhitespaceSourceDropContext(
            DbConnection connection,
            IServiceProvider internalServices
        ) : base(connection, internalServices) { }

        /// <inheritdoc />
        protected override string GeneratedSql => "\u00A0operand << 1";
    }

    /// <summary>Retains a middle high-byte operand in otherwise bounded native arithmetic.</summary>
    private sealed class ParsedUnicodeWhitespaceSourceDropContext : UnicodeWhitespaceSourceDropContext
    {
        /// <summary>Initializes the test helper with its supplied dependencies and values.</summary>
        /// <param name="connection">The supplied connection for this fixture.</param>
        /// <param name="internalServices">The supplied internal services for this fixture.</param>
        public ParsedUnicodeWhitespaceSourceDropContext(
            DbConnection connection,
            IServiceProvider internalServices
        ) : base(connection, internalServices) { }

        /// <inheritdoc />
        protected override string GeneratedSql => "source + \u00A0operand + 1";
    }

    /// <summary>Starts bounded native arithmetic with a high-byte source identifier.</summary>
    private sealed class LeadingParsedUnicodeWhitespaceSourceDropContext : UnicodeWhitespaceSourceDropContext
    {
        /// <summary>Initializes the test helper with its supplied dependencies and values.</summary>
        /// <param name="connection">The supplied connection for this fixture.</param>
        /// <param name="internalServices">The supplied internal services for this fixture.</param>
        public LeadingParsedUnicodeWhitespaceSourceDropContext(
            DbConnection connection,
            IServiceProvider internalServices
        ) : base(connection, internalServices) { }

        /// <inheritdoc />
        protected override string GeneratedSql => "\u00A0operand + 1";
    }

    /// <summary>Retains the high-byte source while removing a distinct native ordinary member.</summary>
    private class UnicodeWhitespaceUnrelatedDropContext
        : DropContext
    {
        /// <summary>Initializes the test helper with its supplied dependencies and values.</summary>
        /// <param name="connection">The supplied connection for this fixture.</param>
        /// <param name="internalServices">The supplied internal services for this fixture.</param>
        public UnicodeWhitespaceUnrelatedDropContext(
            DbConnection connection,
            IServiceProvider internalServices
        ) : base(connection, internalServices) { }

        /// <inheritdoc />
        protected override string ExtraColumnName => "\u00A0operand";

        /// <inheritdoc />
        protected override string GeneratedSql => UnicodeWhitespaceSourceExpression;
    }

    /// <summary>
    /// Retains native high-byte arithmetic in the bounded operator family without rebinding its operand.
    /// </summary>
    private sealed class ParsedUnicodeWhitespaceUnrelatedDropContext : UnicodeWhitespaceUnrelatedDropContext
    {
        /// <summary>Initializes the test helper with its supplied dependencies and values.</summary>
        /// <param name="connection">The supplied connection for this fixture.</param>
        /// <param name="internalServices">The supplied internal services for this fixture.</param>
        public ParsedUnicodeWhitespaceUnrelatedDropContext(
            DbConnection connection,
            IServiceProvider internalServices
        ) : base(connection, internalServices) { }

        /// <inheritdoc />
        protected override string GeneratedSql => "source + \u00A0operand + 1";
    }

    /// <summary>Models an incorrectly rebound operand with the high-byte physical identity removed.</summary>
    private sealed class UnicodeWhitespaceDriftDropContext : UnicodeWhitespaceUnrelatedDropContext
    {
        /// <summary>Initializes the test helper with its supplied dependencies and values.</summary>
        /// <param name="connection">The supplied connection for this fixture.</param>
        /// <param name="internalServices">The supplied internal services for this fixture.</param>
        public UnicodeWhitespaceDriftDropContext(
            DbConnection connection,
            IServiceProvider internalServices
        ) : base(connection, internalServices) { }

        /// <inheritdoc />
        protected override string GeneratedSql => "source + operand + 1";
    }

    /// <summary>Preserves a native BOM token before the operand the proposed target removes.</summary>
    private sealed class BomSourceDropContext
        : DropContext
    {
        /// <summary>Initializes the test helper with its supplied dependencies and values.</summary>
        /// <param name="connection">The supplied connection for this fixture.</param>
        /// <param name="internalServices">The supplied internal services for this fixture.</param>
        public BomSourceDropContext(
            DbConnection connection,
            IServiceProvider internalServices
        ) : base(connection, internalServices) { }

        /// <inheritdoc />
        protected override int RemovedColumns => 4;

        /// <inheritdoc />
        protected override string GeneratedSql => BomSourceExpression;
    }

    /// <summary>Preserves the native BOM token and its real operand while removing an independent member.</summary>
    private sealed class BomUnrelatedDropContext
        : DropContext
    {
        /// <summary>Initializes the test helper with its supplied dependencies and values.</summary>
        /// <param name="connection">The supplied connection for this fixture.</param>
        /// <param name="internalServices">The supplied internal services for this fixture.</param>
        public BomUnrelatedDropContext(
            DbConnection connection,
            IServiceProvider internalServices
        ) : base(connection, internalServices) { }

        /// <inheritdoc />
        protected override int RemovedColumns => 1;

        /// <inheritdoc />
        protected override string GeneratedSql => BomSourceExpression;
    }

    /// <summary>Models the real target after the generated member itself is removed.</summary>
    private sealed class DerivedDropContext
        : DropContext
    {
        /// <summary>Initializes the test helper with its supplied dependencies and values.</summary>
        /// <param name="connection">The supplied connection for this fixture.</param>
        /// <param name="internalServices">The supplied internal services for this fixture.</param>
        public DerivedDropContext(
            DbConnection connection,
            IServiceProvider internalServices
        ) : base(connection, internalServices) { }

        /// <inheritdoc />
        protected override int RemovedColumns => 2;
    }

    /// <summary>Models the real target after explicit dependent-first source removal.</summary>
    private sealed class DependentFirstDropContext
        : DropContext
    {
        /// <summary>Initializes the test helper with its supplied dependencies and values.</summary>
        /// <param name="connection">The supplied connection for this fixture.</param>
        /// <param name="internalServices">The supplied internal services for this fixture.</param>
        public DependentFirstDropContext(
            DbConnection connection,
            IServiceProvider internalServices
        ) : base(connection, internalServices) { }

        /// <inheritdoc />
        protected override int RemovedColumns => 6;
    }

    /// <summary>Retains a literal containing the dropped member's spelling.</summary>
    private sealed class LiteralRoleDropContext
        : DropContext
    {
        /// <summary>Initializes the test helper with its supplied dependencies and values.</summary>
        /// <param name="connection">The supplied connection for this fixture.</param>
        /// <param name="internalServices">The supplied internal services for this fixture.</param>
        public LiteralRoleDropContext(
            DbConnection connection,
            IServiceProvider internalServices
        ) : base(connection, internalServices) { }

        /// <inheritdoc />
        protected override int RemovedColumns => 1;

        /// <inheritdoc />
        protected override string GeneratedSql => "length('extra') + source";
    }

    /// <summary>Retains a CAST whose type spelling is also the dropped member's name.</summary>
    private sealed class CastRoleDropContext
        : DropContext
    {
        /// <summary>Initializes the test helper with its supplied dependencies and values.</summary>
        /// <param name="connection">The supplied connection for this fixture.</param>
        /// <param name="internalServices">The supplied internal services for this fixture.</param>
        public CastRoleDropContext(
            DbConnection connection,
            IServiceProvider internalServices
        ) : base(connection, internalServices) { }

        /// <inheritdoc />
        protected override int RemovedColumns => 1;

        /// <inheritdoc />
        protected override string GeneratedSql => "CAST(source AS extra)";
    }

    /// <summary>Models both operations in the direct DROP/index structural window.</summary>
    private sealed class ExtraDropIndexContext
        : DropContext
    {
        /// <summary>Initializes the test helper with its supplied dependencies and values.</summary>
        /// <param name="connection">The supplied connection for this fixture.</param>
        /// <param name="internalServices">The supplied internal services for this fixture.</param>
        public ExtraDropIndexContext(
            DbConnection connection,
            IServiceProvider internalServices
        ) : base(connection, internalServices) { }

        /// <inheritdoc />
        protected override int RemovedColumns => 1;

        /// <inheritdoc />
        protected override bool IncludeSourceIndex => true;
    }
}
