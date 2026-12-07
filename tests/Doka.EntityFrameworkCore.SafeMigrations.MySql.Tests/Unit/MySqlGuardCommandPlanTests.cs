namespace Doka.EntityFrameworkCore.SafeMigrations.MySql.Tests;

/// <summary>
/// Protects guarded SQL ordering, owner identity, scoped cleanup, and physical prerequisite preservation.
/// </summary>
public sealed class MySqlGuardCommandPlanTests
{
    /// <summary>Reserved PRIMARY endpoints cannot reach native rename after a successful source lookup.</summary>
    /// <param name="source">The authored source index name.</param>
    /// <param name="target">The authored destination index name.</param>
    /// <param name="reserved">Whether either endpoint identifies the reserved primary index.</param>
    [Theory]
    [InlineData("PRIMARY", "target_index", true)]
    [InlineData("primary", "target_index", true)]
    [InlineData("source_index", "PRIMARY", true)]
    [InlineData("source_index", "Primary", true)]
    [InlineData("source_index", "target_index", false)]
    public void IndexRenamePreservesMissingReplayAndRejectsReservedEndpoints(
        string source,
        string target,
        bool reserved
    )
    {
        // Arrange
        using var context = CreateContext();
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.RenameIndexIfExists(source, "items", target);
        var generator = context.GetService<IMigrationsSqlGenerator>();

        // Act
        var sql = Assert.Single(generator.Generate(builder.Operations, context.Model))
            .CommandText;

        // Assert
        Assert.Equal(reserved, sql.Contains("THEN 'missing' WHEN TRUE THEN 'different'", StringComparison.Ordinal));
    }

    /// <summary>Checks catalog scan count stays bounded as composite indexes gain key parts.</summary>
    [Fact]
    public void WideIndexDoesNotAddCatalogScansPerKeyPart()
    {
        // Arrange
        using var context = CreateContext();
        var oneKey = new MigrationBuilder(context.Database.ProviderName!);
        oneKey.CreateIndexIfNotExists("ix_items_keys", "items", ["a"]);
        var sixKeys = new MigrationBuilder(context.Database.ProviderName!);
        sixKeys.CreateIndexIfNotExists("ix_items_keys", "items", ["a", "b", "c", "d", "e", "f"]);
        var generator = context.GetService<IMigrationsSqlGenerator>();

        // Act
        var oneKeySql = Assert.Single(generator.Generate(oneKey.Operations, context.Model))
            .CommandText;

        var sixKeySql = Assert.Single(generator.Generate(sixKeys.Operations, context.Model))
            .CommandText;

        var oneKeyScans = Count(oneKeySql, "INFORMATION_SCHEMA.STATISTICS");
        var sixKeyScans = Count(sixKeySql, "INFORMATION_SCHEMA.STATISTICS");

        // Assert
        Assert.True(oneKeyScans > 0);
        Assert.Equal(oneKeyScans, sixKeyScans);
    }

    /// <summary>Checks catalog scan count stays bounded as a table definition gains columns.</summary>
    /// <remarks>
    /// WHY: Counting one view is not enough. An earlier version of this guard counted only
    /// INFORMATION_SCHEMA.COLUMNS and stayed green while the collation contract issued one
    /// INFORMATION_SCHEMA.TABLES subquery per column, which is the same fan-out in another view.
    /// </remarks>
    [Fact]
    public void WideTableDoesNotAddCatalogScansPerColumn()
    {
        // Arrange
        using var context = CreateContext();
        var oneColumn = new MigrationBuilder(context.Database.ProviderName!);
        oneColumn.EnsureTable(
            new ExpectedTableDefinition("items", [Column("a0")]),
            SafeMigrationTableMode.StrictDefinition,
            SafeMigrationPolicy.ThrowIfDifferent);

        var eightColumns = new MigrationBuilder(context.Database.ProviderName!);
        eightColumns.EnsureTable(
            new ExpectedTableDefinition(
                "items",
                [
                    Column("a0"), Column("a1"), Column("a2"), Column("a3"),
                    Column("a4"), Column("a5"), Column("a6"), Column("a7"),
                ]),
            SafeMigrationTableMode.StrictDefinition,
            SafeMigrationPolicy.ThrowIfDifferent);

        var generator = context.GetService<IMigrationsSqlGenerator>();

        // Act
        var oneColumnSql = Assert.Single(generator.Generate(oneColumn.Operations, context.Model))
            .CommandText;

        var eightColumnSql = Assert.Single(generator.Generate(eightColumns.Operations, context.Model))
            .CommandText;

        var oneColumnScans = Count(oneColumnSql, "FROM INFORMATION_SCHEMA.");
        var eightColumnScans = Count(eightColumnSql, "FROM INFORMATION_SCHEMA.");

        // Assert
        Assert.True(oneColumnScans > 0);
        Assert.Equal(oneColumnScans, eightColumnScans);
    }

    /// <summary>Checks column verification keeps the table name a catalog lookup value.</summary>
    /// <remarks>
    /// WHY: MariaDB fills INFORMATION_SCHEMA by opening table definitions and only restricts that
    /// work to one table when the name is a constant in the WHERE clause. Moving the name into a
    /// join condition against a derived expected set makes it open every table in the schema per
    /// join: in a paired run on MariaDB 11.8, analyzing 100 expected tables took 2,218 ms in that
    /// form against 167 ms in the counting form, and 3,611 ms against 132 ms with 1,000 further
    /// tables in the schema. MySQL 8.4 stayed within one percent either way, so the regression is
    /// invisible there.
    /// </remarks>
    [Fact]
    public void ColumnVerificationKeepsTheTableNameAsCatalogLookupValue()
    {
        // Arrange
        using var context = CreateContext();
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.EnsureTable(
            new ExpectedTableDefinition("items", [Column("a0"), Column("a1"), Column("a2")]),
            SafeMigrationTableMode.StrictDefinition,
            SafeMigrationPolicy.ThrowIfDifferent);

        var generator = context.GetService<IMigrationsSqlGenerator>();

        // Act
        var sql = Assert.Single(generator.Generate(builder.Operations, context.Model))
            .CommandText;

        // Assert
        Assert.DoesNotContain("LEFT JOIN INFORMATION_SCHEMA.COLUMNS", sql, StringComparison.Ordinal);
        Assert.DoesNotContain("JOIN INFORMATION_SCHEMA.COLUMNS c ON", sql, StringComparison.Ordinal);
        Assert.Contains(
            """
            (SELECT COUNT(*) FROM INFORMATION_SCHEMA.COLUMNS c
            WHERE c.TABLE_SCHEMA = DATABASE()
            AND c.TABLE_NAME = 'items'
            AND c.ORDINAL_POSITION <= 3 AND (c.COLLATION_NAME IS NULL OR c.COLLATION_NAME <=>
            (SELECT t.TABLE_COLLATION FROM INFORMATION_SCHEMA.TABLES t
            WHERE t.TABLE_SCHEMA = DATABASE() AND t.TABLE_NAME = 'items')) AND
            (CASE c.ORDINAL_POSITION WHEN 1 THEN
            """,
            sql,
            StringComparison.Ordinal);

        Assert.Contains(") = 3", sql, StringComparison.Ordinal);
    }

    /// <summary>Checks analysis and verification preserve the parameterized constant catalog lookup.</summary>
    /// <param name="postflight">Whether the postcondition or classification expression is rendered.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ParameterizedColumnVerificationKeepsTheTableNameAsCatalogLookupValue(
        bool postflight
    )
    {
        // Arrange
        using var context = CreateContext();
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.EnsureTable(
            new ExpectedTableDefinition("items", [Column("a0"), Column("a1"), Column("a2")]),
            SafeMigrationTableMode.StrictDefinition,
            SafeMigrationPolicy.ThrowIfDifferent);

        var generator = context.GetService<IMigrationsSqlGenerator>();
        var capture = context.GetService<MySqlSafeMigrationPlanCapture>();
        using var lease = capture.Begin(
            builder
                .Operations
                .Cast<SafeMigrationOperation>()

                // WHY: Retain this explicit materialization/copy path and its collection lowering.
                // ReSharper disable once UseCollectionExpression
                .ToArray());

        using var command = new MySqlCommand();
        var parameterizer = new MySqlCatalogQueryParameterizer(
            command,
            context.GetService<IRelationalTypeMappingSource>());

        // Act
        _ = generator.Generate(builder.Operations, context.Model);
        var plan = lease
            .Complete()
            .Single();

        var sql = postflight
            ? plan.RenderPostcondition(parameterizer.Add)
            : plan.RenderStateExpression(parameterizer.Add);

        var tableParameter = command
            .Parameters
            .Cast<DbParameter>()
            .Single(parameter => Equals(parameter.Value, "items"));

        // Assert
        Assert.Contains(
            $"""
            (SELECT COUNT(*) FROM INFORMATION_SCHEMA.COLUMNS c
            WHERE c.TABLE_SCHEMA = DATABASE()
            AND c.TABLE_NAME = {tableParameter.ParameterName}
            AND c.ORDINAL_POSITION <= 3 AND (c.COLLATION_NAME IS NULL OR c.COLLATION_NAME <=>
            (SELECT t.TABLE_COLLATION FROM INFORMATION_SCHEMA.TABLES t
            WHERE t.TABLE_SCHEMA = DATABASE() AND t.TABLE_NAME = {tableParameter.ParameterName})) AND
            (CASE c.ORDINAL_POSITION WHEN 1 THEN
            """,
            sql,
            StringComparison.Ordinal);

        Assert.Equal(1, Count(sql, "TABLE_COLLATION FROM INFORMATION_SCHEMA.TABLES"));
        Assert.DoesNotContain("LEFT JOIN INFORMATION_SCHEMA.COLUMNS", sql, StringComparison.Ordinal);
        Assert.DoesNotContain("JOIN INFORMATION_SCHEMA.COLUMNS c ON", sql, StringComparison.Ordinal);
        Assert.DoesNotContain("'items'", sql, StringComparison.Ordinal);
    }

    /// <summary>Rejects dropping a column that still has a known live index before generating native DDL.</summary>
    [Fact]
    public void RuntimeSqlGenerator_RejectsKnownIndexBeforeColumnDropWithoutEnsureTable()
    {
        // Arrange
        using var context = CreateContext();
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.CreateIndexIfNotExists("ix_items_legacy", "items", ["legacy"]);
        builder.DropColumnIfExists("legacy", "items");

        // Act
        // WHY: Record.Exception executes this callback synchronously before the owning using scope ends.
        // ReSharper disable once AccessToDisposedClosure
        var exception = Record.Exception(() => context
            .GetService<IMigrationsSqlGenerator>()

            // WHY: Record.Exception executes this callback synchronously before the owning using scope ends.
            // ReSharper disable once AccessToDisposedClosure
            .Generate(builder.Operations, context.Model));

        // Assert
        var invalidOperation = Assert.IsType<InvalidOperationException>(exception);
        Assert.Contains("Drop the index explicitly", invalidOperation.Message, StringComparison.Ordinal);
    }

    /// <summary>Accepts an explicit ordered index removal before the guarded source-column drop.</summary>
    [Fact]
    public void RuntimeSqlGenerator_AcceptsExplicitIndexDropBeforeColumnDropWithoutEnsureTable()
    {
        // Arrange
        using var context = CreateContext();
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.CreateIndexIfNotExists("ix_items_legacy", "items", ["legacy"]);
        builder.DropIndexIfExists("ix_items_legacy", "items");
        builder.DropColumnIfExists("legacy", "items");

        // Act
        var commands = context
            .GetService<IMigrationsSqlGenerator>()
            .Generate(builder.Operations, context.Model);

        // Assert
        Assert.Equal(3, commands.Count);
    }

    /// <summary>
    /// Checks the database qualifier before catalog access while retaining the authored qualified target DDL.
    /// </summary>
    [Fact]
    public void DatabaseQualifiedOperationGuardsIdentityBeforeCatalogAccessAndPreservesQualifiedDdl()
    {
        // Arrange
        var options = new DbContextOptionsBuilder<DbContext>();
        options.UseMySql(
            "Server=127.0.0.1;Port=1;User ID=test;Password=test;Database=application;Allow User Variables=true",
            MySqlServerVersion.MySql(new Version(8, 4, 11)));

        ((DbContextOptionsBuilder)options).UseMySqlSafeMigrations();

        using var context = new DbContext(options.Options);
        var operation = new SafeMigrationOperation(
            new EnsureColumnIntent(
                "items",
                new ExpectedColumnDefinition("value", typeof(int), isNullable: true, storeType: "int"),
                "application"),
            SafeMigrationPolicy.ThrowIfDifferent);

        // Act
        var commands =
            context
                .GetService<IMigrationsSqlGenerator>()
                .Generate([operation], context.Model);

        // Assert
        var command = Assert.Single(commands);

        var payloads = DecodeHexPayloads(command.CommandText);
        var identityGuard = command.CommandText.IndexOf("CAST(DATABASE() AS BINARY) = CAST(", StringComparison.Ordinal);
        var prerequisite = command.CommandText.IndexOf("@doka_sm_prerequisite_ok", StringComparison.Ordinal);

        Assert.True(identityGuard >= 0);
        Assert.True(prerequisite > identityGuard);
        Assert.Contains(
            payloads,
            payload => payload.StartsWith(
                "ALTER TABLE `application`.`items` ADD ",
                StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Avoids adding an unnecessary explicit-database identity guard to an unqualified operation.</summary>
    [Fact]
    public void UnqualifiedOperationDoesNotAddDatabaseIdentityGuard()
    {
        // Arrange
        var options = new DbContextOptionsBuilder<DbContext>();
        options.UseMySql(
            "Server=127.0.0.1;Port=1;User ID=test;Password=test;Database=application;Allow User Variables=true",
            MySqlServerVersion.MySql(new Version(8, 4, 11)));

        ((DbContextOptionsBuilder)options).UseMySqlSafeMigrations();

        using var context = new DbContext(options.Options);
        var operation = new SafeMigrationOperation(
            new EnsureColumnIntent(
                "items",
                new ExpectedColumnDefinition("value", typeof(int), isNullable: true, storeType: "int")),
            SafeMigrationPolicy.ThrowIfDifferent);

        // Act
        var commands =
            context
                .GetService<IMigrationsSqlGenerator>()
                .Generate([operation], context.Model);

        // Assert
        var command = Assert.Single(commands);

        Assert.DoesNotContain("CAST(DATABASE() AS BINARY) = CAST(", command.CommandText, StringComparison.Ordinal);
    }

    /// <summary>
    /// Applies a stream qualifier guard to earlier unqualified operations, not only the later qualified member.
    /// </summary>
    [Fact]
    public void StreamQualifierGuardsEveryEarlierUnqualifiedOperation()
    {
        // Arrange
        using var context = CreateContext();
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.EnsureTable(
            new ExpectedTableDefinition(
                "users",
                [new ExpectedColumnDefinition("id", typeof(int), isNullable: false, storeType: "int")]),
            SafeMigrationTableMode.StrictDefinition,
            SafeMigrationPolicy.ThrowIfDifferent);

        builder.AddUniqueConstraintIfNotExists(
            "uq_users_id",
            "users",
            ["id"],
            schema: "foreign");

        // Act
        var commands = context
            .GetService<IMigrationsSqlGenerator>()
            .Generate(builder.Operations, context.Model);

        // Assert
        Assert.Equal(2, commands.Count);
        Assert.All(
            commands,
            command =>
            {
                Assert.Contains("CAST(DATABASE() AS BINARY) = CAST(", command.CommandText, StringComparison.Ordinal);
                Assert.Contains("CAST('foreign' AS BINARY)", command.CommandText, StringComparison.Ordinal);
            });
    }

    /// <summary>
    /// Uses an unsatisfiable conjunction when the operation stream names distinct explicit database identities.
    /// </summary>
    [Fact]
    public void DistinctStreamQualifiersGuardEveryOperationWithAnImpossibleConjunction()
    {
        // Arrange
        using var context = CreateContext();
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.EnsureTable(
            new ExpectedTableDefinition(
                "users",
                [new ExpectedColumnDefinition("id", typeof(int), isNullable: false, storeType: "int")]),
            SafeMigrationTableMode.StrictDefinition,
            SafeMigrationPolicy.ThrowIfDifferent);

        builder.AddUniqueConstraintIfNotExists(
            "uq_users_id",
            "users",
            ["id"],
            schema: "first");

        builder.CreateIndexIfNotExists(
            "ix_users_id",
            "users",
            ["id"],
            schema: "second");

        // Act
        var commands = context
            .GetService<IMigrationsSqlGenerator>()
            .Generate(builder.Operations, context.Model);

        // Assert
        Assert.Equal(3, commands.Count);
        Assert.All(
            commands,
            command =>
            {
                Assert.Contains("CAST('first' AS BINARY)", command.CommandText, StringComparison.Ordinal);
                Assert.Contains("CAST('second' AS BINARY)", command.CommandText, StringComparison.Ordinal);
            });
    }

    /// <summary>Ordinary generated-column ADD retains the generic single-body guarded transport contract.</summary>
    [Fact]
    public void DataReadingSingleBaselineOperation_HasExactBoundedScopedCommandShape()
    {
        // Arrange
        var options = new DbContextOptionsBuilder<DbContext>();
        options.UseMySql(
            "Server=127.0.0.1;Port=1;User ID=test;Password=test;Database=test;Allow User Variables=true",
            MySqlServerVersion.MySql(new Version(8, 4, 11)));

        ((DbContextOptionsBuilder)options).UseMySqlSafeMigrations();

        using var context = new DbContext(options.Options);
        var operation = new SafeMigrationOperation(
            new EnsureColumnIntent(
                "items",
                ServerGeneratedRequiredColumn()),
            SafeMigrationPolicy.ThrowIfDifferent);

        // Act
        var commands = context
            .GetService<IMigrationsSqlGenerator>()
            .Generate([operation], context.Model);

        var command = Assert.Single(commands);

        // Assert
        Assert.False(
            MySqlSafeMigrationCatalogSqlBuilder.CanUseRequiredColumnAddProtocol(
                Assert.IsType<EnsureColumnIntent>(operation.Intent)
                    .Definition));

        AssertNativeScopedCommandIsPreserved(command);
        Assert.Equal(3, Count(command.CommandText, "PREPARE doka_sm_statement FROM"));
        Assert.Equal(2, Count(command.CommandText, "EXECUTE doka_sm_statement"));
        Assert.Equal(2, Count(command.CommandText, "DEALLOCATE PREPARE doka_sm_statement"));
        Assert.Contains("@doka_sm_prerequisite_ok", command.CommandText, StringComparison.Ordinal);
        Assert.Contains(
            "DROP TEMPORARY TABLE IF EXISTS `__doka_sm_assert`",
            command.CommandText,
            StringComparison.Ordinal);
    }

    /// <summary>Avoids deferred state commands for a single catalog-only provider baseline.</summary>
    [Fact]
    public void CatalogOnlySingleBaselineOperation_AvoidsLazyStateCommands()
    {
        // Arrange
        var options = new DbContextOptionsBuilder<DbContext>();
        options.UseMySql(
            "Server=127.0.0.1;Port=1;User ID=test;Password=test;Database=test;Allow User Variables=true",
            MySqlServerVersion.MySql(new Version(8, 4, 11)));

        ((DbContextOptionsBuilder)options).UseMySqlSafeMigrations();

        using var context = new DbContext(options.Options);
        var operation = new SafeMigrationOperation(
            new EnsureColumnIntent(
                "items",
                new ExpectedColumnDefinition("value", typeof(int), isNullable: true, storeType: "int")),
            SafeMigrationPolicy.ThrowIfDifferent);

        // Act
        var commands = context
            .GetService<IMigrationsSqlGenerator>()
            .Generate([operation], context.Model);

        // Assert
        var command = Assert.Single(commands);

        AssertNativeScopedCommandIsPreserved(command);
        Assert.Equal(2, Count(command.CommandText, "PREPARE doka_sm_statement FROM"));
        Assert.Equal(1, Count(command.CommandText, "EXECUTE doka_sm_statement"));
        Assert.Equal(1, Count(command.CommandText, "DEALLOCATE PREPARE doka_sm_statement"));
        Assert.DoesNotContain("SET @doka_sm_prerequisite_ok = COALESCE", command.CommandText, StringComparison.Ordinal);
    }

    /// <summary>Real native comment setup acquires its cleanup snapshot only after the guarded decision.</summary>
    [Fact]
    public void CommentedBaselineOperation_UsesProviderValidatedSqlModeFragments()
    {
        // Arrange
        var options = new DbContextOptionsBuilder<DbContext>();
        options.UseMySql(
            "Server=127.0.0.1;Port=1;User ID=test;Password=test;Database=test;Allow User Variables=true",
            MySqlServerVersion.MySql(new Version(8, 4, 11)));

        ((DbContextOptionsBuilder)options).UseMySqlSafeMigrations();

        using var context = new DbContext(options.Options);
        var operation = new SafeMigrationOperation(
            new EnsureColumnIntent(
                "items",
                new ExpectedColumnDefinition(
                    "value",
                    typeof(string),
                    isNullable: true,
                    storeType: "varchar(40)",
                    comment: "mode\\safe")),
            SafeMigrationPolicy.ThrowIfDifferent);

        // Act
        var command = Assert.Single(
            context
                .GetService<IMigrationsSqlGenerator>()
                .Generate([operation], context.Model));

        // Assert
        var scopedSql = ReadRuntimeCommandBody(command.CommandText);
        var captureIndex = scopedSql.IndexOf("@__doka_previous_sql_mode", StringComparison.Ordinal);
        var resetIndex = scopedSql.IndexOf(
            "SET @doka_sm_provider_setup_entered = 0;",
            StringComparison.Ordinal);

        var decisionIndex = scopedSql.IndexOf(
            "WHERE @doka_sm_action = 'reject_different'",
            StringComparison.Ordinal);

        var bodyIndex = scopedSql.IndexOf(
            "PREPARE doka_sm_statement FROM @doka_sm_sql",
            StringComparison.Ordinal);

        var cleanupIndex = scopedSql.LastIndexOf("SET SESSION sql_mode", StringComparison.OrdinalIgnoreCase);
        var guardCleanupIndex = scopedSql.LastIndexOf(
            "DROP TEMPORARY TABLE IF EXISTS `__doka_sm_assert`",
            StringComparison.Ordinal);

        AssertNativeScopedCommandIsPreserved(command);
        Assert.True(captureIndex >= 0);
        Assert.Equal(0, resetIndex);
        Assert.True(decisionIndex > resetIndex);
        Assert.True(captureIndex > decisionIndex);
        Assert.Contains(
            "@__doka_previous_sql_mode = @@SESSION.sql_mode, @doka_sm_provider_setup_entered = 1",
            command.CommandText,
            StringComparison.Ordinal);

        Assert.Contains(
            "SET SESSION sql_mode = IF(COALESCE(@doka_sm_provider_setup_entered = 1, FALSE), "
            + "@__doka_previous_sql_mode, @@SESSION.sql_mode)",
            command.CommandText,
            StringComparison.Ordinal);

        Assert.Contains("SET @doka_sm_provider_setup_entered = NULL;", command.CommandText, StringComparison.Ordinal);
        Assert.True(bodyIndex > captureIndex);
        Assert.True(cleanupIndex > bodyIndex);
        Assert.True(guardCleanupIndex > cleanupIndex);
    }

    /// <summary>Keeps apply and safe-repair DDL distinct in the guarded column command.</summary>
    [Fact]
    public void RepairableEnsureColumn_EmbedsDistinctProviderApplyAndRepairDdl()
    {
        // Arrange
        var options = new DbContextOptionsBuilder<DbContext>();
        options.UseMySql(
            "Server=127.0.0.1;Port=1;User ID=test;Password=test;Database=test;Allow User Variables=true",
            MySqlServerVersion.MySql(new Version(8, 4, 11)));

        ((DbContextOptionsBuilder)options).UseMySqlSafeMigrations();

        using var context = new DbContext(options.Options);
        var operation = new SafeMigrationOperation(
            new EnsureColumnIntent(
                "items",
                new ExpectedColumnDefinition(
                    "value",
                    typeof(string),
                    isNullable: false,
                    storeType: "varchar(40)",
                    maxLength: 40,
                    comment: "canonical",
                    defaultValue: SafeMigrationDefaultValue.Literal("canonical"))),
            SafeMigrationPolicy.RepairIfSafe);

        // Act
        var commands =
            context
                .GetService<IMigrationsSqlGenerator>()
                .Generate([operation], context.Model);

        // Assert
        var command = Assert.Single(commands);

        var payloads = DecodeHexPayloads(command.CommandText);

        Assert.Equal(6, Count(command.CommandText, "PREPARE doka_sm_statement FROM"));
        Assert.Equal(5, Count(command.CommandText, "EXECUTE doka_sm_statement"));
        Assert.Equal(5, Count(command.CommandText, "DEALLOCATE PREPARE doka_sm_statement"));
        Assert.Contains("WHEN @doka_sm_action = 'apply'", command.CommandText, StringComparison.Ordinal);
        Assert.Contains("WHEN @doka_sm_action = 'repair'", command.CommandText, StringComparison.Ordinal);
        Assert.Contains("CASE WHEN @doka_sm_state IS NULL", command.CommandText, StringComparison.Ordinal);
        Assert.Contains(
            payloads,
            payload => payload.Contains(
                "THEN ('missing')\nELSE NULL END INTO @doka_sm_state",
                StringComparison.Ordinal));

        Assert.Contains(
            payloads,
            payload => payload.StartsWith("ALTER TABLE `items` ADD ", StringComparison.OrdinalIgnoreCase));

        Assert.Contains(payloads, payload => payload.Contains("MODIFY COLUMN", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Generic required-column proof materialization stays behind the prepared prerequisite gate.</summary>
    [Fact]
    public void RepairableRequiredColumn_MaterializesDataProbeOnlyBehindPreparedPrerequisiteGate()
    {
        // Arrange
        var options = new DbContextOptionsBuilder<DbContext>();
        options.UseMySql(
            "Server=127.0.0.1;Port=1;User ID=test;Password=test;Database=test;Allow User Variables=true",
            MySqlServerVersion.MySql(new Version(8, 4, 11)));

        ((DbContextOptionsBuilder)options).UseMySqlSafeMigrations();

        using var context = new DbContext(options.Options);
        var operation = new SafeMigrationOperation(
            new EnsureColumnIntent(
                "items",
                ServerGeneratedRequiredColumn()),
            SafeMigrationPolicy.RepairIfSafe);

        // Act
        var command = Assert.Single(
            context
                .GetService<IMigrationsSqlGenerator>()
                .Generate([operation], context.Model));

        var payloads = DecodeHexPayloads(command.CommandText);
        const string dataProbe = "EXISTS (SELECT 1 FROM `items` LIMIT 1)";

        // Assert
        Assert.False(
            MySqlSafeMigrationCatalogSqlBuilder.CanUseRequiredColumnAddProtocol(
                Assert.IsType<EnsureColumnIntent>(operation.Intent)
                    .Definition));

        Assert.DoesNotContain(dataProbe, command.CommandText, StringComparison.Ordinal);
        Assert.Contains(
            payloads,
            payload => payload.Contains(dataProbe, StringComparison.Ordinal)
                && payload.EndsWith("INTO @doka_sm_state", StringComparison.Ordinal));

        Assert.Equal(5, Count(command.CommandText, "PREPARE doka_sm_statement FROM"));
        Assert.Equal(4, Count(command.CommandText, "EXECUTE doka_sm_statement"));
        Assert.Equal(4, Count(command.CommandText, "DEALLOCATE PREPARE doka_sm_statement"));
    }

    /// <summary>
    /// Requires strict SQL mode for narrowing and never emits an IGNORE operation that could discard data.
    /// </summary>
    [Fact]
    public void VarcharNarrowing_RequiresStrictSessionModeAndNeverRendersIgnore()
    {
        // Arrange
        var options = new DbContextOptionsBuilder<DbContext>();
        options.UseMySql(
            "Server=127.0.0.1;Port=1;User ID=test;Password=test;Database=test;Allow User Variables=true",
            MySqlServerVersion.MySql(new Version(8, 4, 11)));

        ((DbContextOptionsBuilder)options).UseMySqlSafeMigrations();

        using var context = new DbContext(options.Options);
        var operation = new SafeMigrationOperation(
            new EnsureColumnIntent(
                "items",
                new ExpectedColumnDefinition(
                    "value",
                    typeof(string),
                    isNullable: true,
                    storeType: "varchar(5)",
                    maxLength: 5)),
            SafeMigrationPolicy.RepairIfSafe);

        // Act
        var commands =
            context
                .GetService<IMigrationsSqlGenerator>()
                .Generate([operation], context.Model);

        // Assert
        var command = Assert.Single(commands);

        var payloads = DecodeHexPayloads(command.CommandText);

        Assert.Contains("STRICT_TRANS_TABLES", command.CommandText, StringComparison.Ordinal);
        Assert.Contains("STRICT_ALL_TABLES", command.CommandText, StringComparison.Ordinal);
        Assert.Contains(
            "SET @doka_sm_repair_ok = CASE WHEN @doka_sm_state = 'different' THEN COALESCE((",
            command.CommandText,
            StringComparison.Ordinal);

        Assert.DoesNotContain("ALTER IGNORE TABLE", command.CommandText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(
            payloads,
            payload => payload.Contains("ALTER IGNORE TABLE", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Uses CLR-aware typed compare-and-set predicates behind the managed-update guard.</summary>
    [Fact]
    public void ModelManagedUpdateUsesTypedCompareAndSetBehindTheGuard()
    {
        // Arrange
        var options = new DbContextOptionsBuilder<DbContext>();
        options.UseMySql(
            "Server=127.0.0.1;Port=1;User ID=test;Password=test;Database=test;Allow User Variables=true",
            MySqlServerVersion.MySql(new Version(8, 4, 11)));

        ((DbContextOptionsBuilder)options).UseMySqlSafeMigrations();

        using var context = new DbContext(options.Options);
        var operation = new SafeMigrationOperation(
            new UpdateModelManagedDataIntent(
                "roles",
                ["id"],
                ["int"],
                new object?[,] { { 1 } },
                ["name"],
                ["varchar(64)"],
                new object?[,] { { "administrator" } },
                new object?[,] { { "owner" } },
                schema: null,
                uniqueKeys: null),
            SafeMigrationPolicy.ThrowIfDifferent);

        // Act
        var commands =
            context
                .GetService<IMigrationsSqlGenerator>()
                .Generate([operation], context.Model);

        // Assert
        var command = Assert.Single(commands);

        var payloads = DecodeHexPayloads(command.CommandText);

        Assert.Contains("WHEN 'transition_ready' THEN 'apply'", command.CommandText, StringComparison.Ordinal);
        Assert.Contains(
            payloads,
            payload => payload.StartsWith("UPDATE `roles` AS doka_actual\nJOIN", StringComparison.Ordinal)
                && payload.Contains("SET doka_actual.`name` = doka_expected.`n0`", StringComparison.Ordinal)
                && payload.Contains("doka_actual.`name` <=> doka_expected.`o0`", StringComparison.Ordinal)
                && payload.Contains("NOT (doka_actual.`name` <=> doka_expected.`n0`)", StringComparison.Ordinal));
    }

    private static int Count(
        string value,
        string search
    )
    {
        var count = 0;
        var offset = 0;

        while ((offset = value.IndexOf(search, offset, StringComparison.Ordinal)) >= 0)
        {
            count++;
            offset += search.Length;
        }

        return count;
    }

    /// <summary>Checks the relation binding redirects classification to a catalog snapshot.</summary>
    /// <param name="redirect">Whether a snapshot binding is supplied.</param>
    /// <remarks>
    /// WHY: The binding is what makes a snapshot possible without restating a single facet. This
    /// pins both directions: no binding leaves the live views in place, and a binding moves every
    /// relation while the facet predicates around them stay byte-identical.
    /// </remarks>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CatalogRelationBindingRedirectsEveryRelation(
        bool redirect
    )
    {
        // Arrange
        using var context = CreateContext();
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.EnsureTable(
            new ExpectedTableDefinition("items", [Column("a0"), Column("a1")]),
            SafeMigrationTableMode.StrictDefinition,
            SafeMigrationPolicy.ThrowIfDifferent);

        var generator = context.GetService<IMigrationsSqlGenerator>();
        var capture = context.GetService<MySqlSafeMigrationPlanCapture>();
        using var lease = capture.Begin(
            builder
                .Operations
                .Cast<SafeMigrationOperation>()

                // WHY: Retain this explicit materialization/copy path and its collection lowering.
                // ReSharper disable once UseCollectionExpression
                .ToArray());

        using var command = new MySqlCommand();
        var parameterizer = new MySqlCatalogQueryParameterizer(
            command,
            context.GetService<IRelationalTypeMappingSource>());

        // Act
        _ = generator.Generate(builder.Operations, context.Model);
        var plan = lease
            .Complete()
            .Single();

        var bound = redirect
            ? plan with { CatalogRelations = static view => $"`snap_{view.Length}`" }
            : plan;

        var sql = bound.RenderStateExpression(parameterizer.Add);

        // Assert
        if (redirect)
        {
            Assert.DoesNotContain("INFORMATION_SCHEMA.", sql, StringComparison.Ordinal);
            Assert.Contains("`snap_26`", sql, StringComparison.Ordinal);
            Assert.Contains("`snap_25`", sql, StringComparison.Ordinal);
        }
        else
        {
            Assert.Contains("INFORMATION_SCHEMA.COLUMNS", sql, StringComparison.Ordinal);
            Assert.Contains("INFORMATION_SCHEMA.TABLES", sql, StringComparison.Ordinal);
            Assert.DoesNotContain("`snap_", sql, StringComparison.Ordinal);
        }
    }

    /// <summary>Checks the runtime generation path keeps reading the live catalog.</summary>
    /// <remarks>
    /// WHY: Only batched analysis can amortise a snapshot; a scoped command classifies one
    /// operation. The redirection must therefore never reach generated migration SQL, which also
    /// keeps that path free of the scan the binding performs.
    /// </remarks>
    [Fact]
    public void GeneratedCommandsReadTheLiveCatalog()
    {
        // Arrange
        using var context = CreateContext();
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.EnsureTable(
            new ExpectedTableDefinition("items", [Column("a0"), Column("a1")]),
            SafeMigrationTableMode.StrictDefinition,
            SafeMigrationPolicy.ThrowIfDifferent);

        builder.CreateIndexIfNotExists("ix_items_a0", "items", ["a0"]);

        // Act
        var commands = context
            .GetService<IMigrationsSqlGenerator>()
            .Generate(builder.Operations, context.Model);

        // Assert
        Assert.NotEmpty(commands);
        Assert.All(
            commands,
            command =>
            {
                Assert.Contains("INFORMATION_SCHEMA.", command.CommandText, StringComparison.Ordinal);
                Assert.DoesNotContain("__doka_sm_cat_", command.CommandText, StringComparison.Ordinal);
            });
    }

    /// <summary>Captures a native identity target outside atomic required-column ADD generation.</summary>
    private static ExpectedColumnDefinition ServerGeneratedRequiredColumn()
    {
        // WHY: Generic command-count tests retain their original single-body
        // and row-guard contract. Atomic staging has separate two-body oracles.
        var operation = new AddColumnOperation
        {
            Name = "value",
            Table = "items",
            ClrType = typeof(int),
            ColumnType = "int",
            IsNullable = false,
            ["Doka:MySql:ValueGenerationStrategy"] = MySqlValueGenerationStrategy.AutoIncrement,
        };

        return SafeMigrationExpectedDefinitionFactory.From(operation);
    }

    private static ExpectedColumnDefinition Column(
        string name
    ) => new(name, typeof(int), isNullable: false, storeType: "int");

    /// <summary>Requires the exact diagnostic decorator while keeping Doka's scoped ownership authoritative.</summary>
    /// <param name="command">
    /// The generated command whose native resource and transaction boundaries are checked.
    /// </param>
    private static void AssertNativeScopedCommandIsPreserved(
        MigrationCommand command
    )
    {
        var diagnostic = Assert.IsType<MySqlSafeMigrationDiagnosticCommand>(command);
        var original = diagnostic.OriginalCommand;
        Assert.Equal(
            "Doka.EntityFrameworkCore.MySql.MySqlScopedMigrationCommand",
            original.GetType()
                .FullName);

        Assert.Same(original.CommandText, diagnostic.CommandText);
        Assert.Same(original.CommandLogger, diagnostic.CommandLogger);
        Assert.Equal(original.TransactionSuppressed, diagnostic.TransactionSuppressed);
    }

    /// <summary>Removes only validated leading correlation metadata from the native command ordering oracle.</summary>
    /// <param name="sql">The generated native scope with its exact ownership marker.</param>
    private static ReadOnlySpan<char> ReadRuntimeCommandBody(
        string sql
    )
    {
        Assert.True(MySqlSafeMigrationRuntimeDiagnostic.TryReadMarker(sql, out _, out _));
        var text = sql
            .AsSpan()
            .TrimStart();

        var markerEnd = text.IndexOf("*/", StringComparison.Ordinal) + 2;

        return text[markerEnd..]
            .TrimStart();
    }

    private static DbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<DbContext>();
        options.UseMySql(
            "Server=127.0.0.1;Port=1;User ID=test;Password=test;Database=test;Allow User Variables=true",
            MySqlServerVersion.MySql(new Version(8, 4, 11)));

        ((DbContextOptionsBuilder)options).UseMySqlSafeMigrations();

        return new DbContext(options.Options);
    }

    private static List<string> DecodeHexPayloads(
        string sql
    )
    {
        const string prefix = "CONVERT(0x";
        const string suffix = " USING utf8mb4)";

        List<string> result = [];
        var offset = 0;
        while ((offset = sql.IndexOf(prefix, offset, StringComparison.Ordinal)) >= 0)
        {
            var valueStart = offset + prefix.Length;
            var valueEnd = sql.IndexOf(suffix, valueStart, StringComparison.Ordinal);
            if (valueEnd < 0)
            {
                throw new InvalidOperationException("A generated hexadecimal SQL payload is unterminated.");
            }

            result.Add(Encoding.UTF8.GetString(Convert.FromHexString(sql[valueStart..valueEnd])));
            offset = valueEnd + suffix.Length;
        }

        return result;
    }
}
