namespace Doka.EntityFrameworkCore.SafeMigrations.PostgreSql.Tests;

/// <summary>Runs the Columns PostgreSQL feature cases independently.</summary>
public sealed class PostgreSqlColumnsIntegrationTests : PostgreSqlSafeMigrationIntegrationTests
{
    /// <summary>Uses the assembly-owned container for this feature.</summary>
    /// <param name="fixture">The shared PostgreSQL container fixture.</param>
    public PostgreSqlColumnsIntegrationTests(
        PostgreSqlContainerFixture fixture
    ) : base(fixture) { }

    /// <summary>Null Collation Means Provider Inferred Default And Never Wildcard.</summary>
    [Fact]
    public async Task NullCollation_MeansProviderInferredDefaultAndNeverWildcard()
    {
        // Arrange
        var connectionString = await CreateDatabaseAsync(CancellationToken.None);
        await ExecuteSqlAsync(
            connectionString,
            "CREATE TABLE collation_defaults (inherited text NULL, explicit text COLLATE \"C\" NULL);",
            cancellationToken: CancellationToken.None);

        await using var context = CreateContext(connectionString);
        var inherited = new MigrationBuilder(context.Database.ProviderName!);
        inherited.EnsureColumn(
            "collation_defaults",
            new ExpectedColumnDefinition("inherited", typeof(string), true, "text"),
            SafeMigrationPolicy.ThrowIfDifferent);

        var explicitDrift = new MigrationBuilder(context.Database.ProviderName!);
        explicitDrift.EnsureColumn(
            "collation_defaults",
            new ExpectedColumnDefinition("explicit", typeof(string), true, "text"),
            SafeMigrationPolicy.ThrowIfDifferent);

        // Act
        var inheritedReport = await context
            .GetService<ISafeMigrationRunner>()
            .AnalyzeAsync(
                context,
                inherited.Operations,
                new SafeMigrationRunOptions("inherited-collation"),
                CancellationToken.None);

        var driftReport = await context
            .GetService<ISafeMigrationRunner>()
            .AnalyzeAsync(
                context,
                explicitDrift.Operations,
                new SafeMigrationRunOptions("explicit-collation"),
                CancellationToken.None);

        // Assert
        Assert.Equal(
            SafeMigrationObservedState.Matching,
            Assert.Single(inheritedReport.Assessments)
                .ObservedState);

        Assert.Equal(
            SafeMigrationObservedState.Different,
            Assert.Single(driftReport.Assessments)
                .ObservedState);
    }

    /// <summary>Unsafe Not Null Add Fails Before Target Ddl.</summary>
    [Fact]
    public async Task UnsafeNotNullAdd_FailsBeforeTargetDdl()
    {
        // Arrange
        var connectionString = await CreateDatabaseAsync(CancellationToken.None);
        await ExecuteSqlAsync(
            connectionString,
            "CREATE TABLE orders (id integer NOT NULL); INSERT INTO orders VALUES (1);",
            cancellationToken: CancellationToken.None);

        await using var context = CreateContext(connectionString);
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.AddColumnIfNotExists<int>("sequence", "orders", type: "integer", nullable: false);

        // Act
        var failure = await Record.ExceptionAsync(() => ExecuteOperationsAsync(
            context,
            builder.Operations,
            CancellationToken.None));

        // Assert
        var exception = Assert.IsType<PostgresException>(failure);
        Assert.Equal("P1003", exception.SqlState);
        Assert.Equal(
            0,
            await ScalarIntAsync(
                connectionString,
                """
                SELECT COUNT(*) FROM information_schema.columns
                WHERE table_schema = current_schema()
                AND table_name = 'orders' AND column_name = 'sequence';
                """,
                cancellationToken: CancellationToken.None));
    }

    /// <summary>Only an exact declared old definition permits a column repair.</summary>
    /// <param name="oldDefinitionMatches">Whether the declared old width matches the native column.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RepairIfSafe_RequiresTheLiveColumnToMatchTheDeclaredOldDefinition(
        bool oldDefinitionMatches
    )
    {
        // Arrange
        var connectionString = await CreateDatabaseAsync(CancellationToken.None);
        var actualWidth = oldDefinitionMatches
            ? 40
            : 30;

        await ExecuteSqlAsync(
            connectionString,
            $"CREATE TABLE repair_guard (value character varying({actualWidth}) NULL);",
            cancellationToken: CancellationToken.None);

        await using var context = CreateContext(connectionString);
        var declaredOld = new ExpectedColumnDefinition(
            "value",
            typeof(string),
            isNullable: true,
            storeType: "character varying(40)",
            maxLength: 40);

        var target = new ExpectedColumnDefinition(
            "value",
            typeof(string),
            isNullable: true,
            storeType: "character varying(40)",
            maxLength: 40,
            comment: "approved repair");

        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.AlterColumnIfDifferent("repair_guard", target, declaredOld, SafeMigrationPolicy.RepairIfSafe);
        var runner = context.GetService<ISafeMigrationRunner>();

        // Act
        var report = await runner.AnalyzeAsync(
            context,
            builder.Operations,
            new SafeMigrationRunOptions("declared-old-repair"),
            CancellationToken.None);

        var failure = await Record.ExceptionAsync(async () =>
        {
            await ExecuteOperationsAsync(context, builder.Operations, CancellationToken.None);
            await ExecuteOperationsAsync(context, builder.Operations, CancellationToken.None);
        });

        // Assert
        var assessment = Assert.Single(report.Assessments);
        Assert.Equal(SafeMigrationObservedState.Different, assessment.ObservedState);
        Assert.Equal(
            actualWidth,
            await ScalarIntAsync(
                connectionString,
                """
                SELECT character_maximum_length FROM information_schema.columns
                WHERE table_schema = current_schema() AND table_name = 'repair_guard' AND column_name = 'value';
                """,
                cancellationToken: CancellationToken.None));

        if (oldDefinitionMatches)
        {
            Assert.Null(failure);
            Assert.Equal(SafeMigrationReportStatus.Ready, report.Status);
            Assert.Equal(SafeMigrationAction.Repair, assessment.Action);
            Assert.Equal(
                "approved repair",
                await ScalarStringAsync(
                    connectionString,
                    """
                    SELECT pg_catalog.col_description(c.oid, a.attnum)
                    FROM pg_catalog.pg_class c JOIN pg_catalog.pg_namespace n ON n.oid = c.relnamespace
                    JOIN pg_catalog.pg_attribute a ON a.attrelid = c.oid
                    WHERE n.nspname = current_schema() AND c.relname = 'repair_guard' AND a.attname = 'value';
                    """,
                    cancellationToken: CancellationToken.None));
        }
        else
        {
            Assert.Equal(SafeMigrationReportStatus.Blocked, report.Status);
            Assert.Equal(SafeMigrationAction.RejectDifferent, assessment.Action);
            Assert.Equal(
                "P1001",
                Assert.IsType<PostgresException>(failure)
                    .SqlState);
        }
    }

    /// <summary>Legacy Convergence Repair Repairs Mutable Column Drift And Is Idempotent.</summary>
    [Fact]
    public async Task LegacyConvergenceRepair_RepairsMutableColumnDriftAndIsIdempotent()
    {
        // Arrange
        var connectionString = await CreateDatabaseAsync(CancellationToken.None);
        await ExecuteSqlAsync(
            connectionString,
            """
            CREATE TABLE legacy_repair (value character varying(40) NULL DEFAULT 'legacy');
            COMMENT ON COLUMN legacy_repair.value IS 'legacy'; INSERT INTO legacy_repair
            (value) VALUES ('existing');
            """,
            cancellationToken: CancellationToken.None);

        await using var context = CreateContext(connectionString);
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.EnsureColumn(
            "legacy_repair",
            new ExpectedColumnDefinition(
                "value",
                typeof(string),
                isNullable: false,
                storeType: "character varying(40)",
                maxLength: 40,
                comment: "canonical",
                defaultValue: SafeMigrationDefaultValue.Literal("canonical")),
            SafeMigrationPolicy.RepairIfSafe);

        // Act
        var report = await context
            .GetService<ISafeMigrationRunner>()
            .AnalyzeAsync(
                context,
                builder.Operations,
                new SafeMigrationRunOptions("legacy-repair"),
                CancellationToken.None);

        var providerAnalysis = await context
            .GetService<ISafeMigrationProviderAnalyzer>()
            .AnalyzeAsync(
                context,
                builder
                    .Operations
                    .Cast<SafeMigrationOperation>()
                    .ToArray(),
                CancellationToken.None);

        await ExecuteOperationsAsync(context, builder.Operations, CancellationToken.None);

        var rerun = await context
            .GetService<ISafeMigrationRunner>()
            .AnalyzeAsync(
                context,
                builder.Operations,
                new SafeMigrationRunOptions("legacy-repair-rerun"),
                CancellationToken.None);

        await ExecuteOperationsAsync(context, builder.Operations, CancellationToken.None);
        await ExecuteSqlAsync(
            connectionString,
            "INSERT INTO legacy_repair DEFAULT VALUES;",
            cancellationToken: CancellationToken.None);

        // Assert
        var assessment = Assert.Single(report.Assessments);
        var providerAssessment = Assert.Single(providerAnalysis);

        Assert.Equal(SafeMigrationReportStatus.Ready, report.Status);
        Assert.Equal(SafeMigrationObservedState.Different, assessment.ObservedState);
        Assert.Equal(SafeMigrationAction.Repair, assessment.Action);
        Assert.Equal(SafeMigrationOperationalImpact.TableRewritePossible, assessment.OperationalImpact);
        Assert.True(providerAssessment.RequiresLiveDataProof);

        var rerunAssessment = Assert.Single(rerun.Assessments);

        Assert.Equal(SafeMigrationObservedState.Matching, rerunAssessment.ObservedState);
        Assert.Equal(SafeMigrationAction.NoOp, rerunAssessment.Action);

        Assert.Equal(
            1,
            await ScalarIntAsync(
                connectionString,
                """
                SELECT COUNT(*) FROM information_schema.columns
                WHERE table_schema = current_schema()
                AND table_name = 'legacy_repair'
                AND column_name = 'value' AND is_nullable = 'NO';
                """,
                cancellationToken: CancellationToken.None));

        Assert.Equal(
            "canonical",
            await ScalarStringAsync(
                connectionString,
                """
                SELECT pg_catalog.col_description(c.oid, a.attnum)
                FROM pg_catalog.pg_class c JOIN pg_catalog.pg_namespace n ON n.oid = c.relnamespace
                JOIN pg_catalog.pg_attribute a ON a.attrelid = c.oid
                WHERE n.nspname = current_schema()
                AND c.relname = 'legacy_repair'
                AND a.attname = 'value';
                """,
                cancellationToken: CancellationToken.None));

        Assert.Equal(
            1,
            await ScalarIntAsync(
                connectionString,
                "SELECT COUNT(*) FROM legacy_repair WHERE value = 'canonical';",
                cancellationToken: CancellationToken.None));
    }

    /// <summary>Legacy Convergence Repair Nullability Tightening With Null Rows Is Data Blocked.</summary>
    [Fact]
    public async Task LegacyConvergenceRepair_NullabilityTighteningWithNullRowsIsDataBlocked()
    {
        // Arrange
        var connectionString = await CreateDatabaseAsync(CancellationToken.None);
        await ExecuteSqlAsync(
            connectionString,
            """
            CREATE TABLE legacy_nulls (value character varying(40) NULL); COMMENT ON
            COLUMN legacy_nulls.value IS 'legacy'; INSERT INTO legacy_nulls (value)
            VALUES (NULL);
            """,
            cancellationToken: CancellationToken.None);

        await using var context = CreateContext(connectionString);
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.EnsureColumn(
            "legacy_nulls",
            new ExpectedColumnDefinition(
                "value",
                typeof(string),
                isNullable: false,
                storeType: "character varying(40)",
                maxLength: 40,
                comment: "must not land"),
            SafeMigrationPolicy.RepairIfSafe);

        // Act
        var report = await context
            .GetService<ISafeMigrationRunner>()
            .AnalyzeAsync(
                context,
                builder.Operations,
                new SafeMigrationRunOptions("legacy-null-block"),
                CancellationToken.None);

        var providerAnalysis = await context
            .GetService<ISafeMigrationProviderAnalyzer>()
            .AnalyzeAsync(
                context,
                builder
                    .Operations
                    .Cast<SafeMigrationOperation>()
                    .ToArray(),
                CancellationToken.None);

        var failure = await Record.ExceptionAsync(() => ExecuteOperationsAsync(
            context,
            builder.Operations,
            CancellationToken.None));

        // Assert
        var exception = Assert.IsType<PostgresException>(failure);
        var assessment = Assert.Single(report.Assessments);
        var providerAssessment = Assert.Single(providerAnalysis);

        Assert.Equal(SafeMigrationReportStatus.Blocked, report.Status);
        Assert.Equal(SafeMigrationObservedState.DataBlocked, assessment.ObservedState);
        Assert.Equal(SafeMigrationAction.RejectDataBlocked, assessment.Action);
        Assert.Equal(SafeMigrationOperationalImpact.TableRewritePossible, assessment.OperationalImpact);
        Assert.True(providerAssessment.RequiresLiveDataProof);
        Assert.Equal("P1003", exception.SqlState);
        Assert.Equal(
            1,
            await ScalarIntAsync(
                connectionString,
                """
                SELECT COUNT(*) FROM information_schema.columns
                WHERE table_schema = current_schema()
                AND table_name = 'legacy_nulls'
                AND column_name = 'value' AND is_nullable = 'YES';
                """,
                cancellationToken: CancellationToken.None));

        Assert.Equal(
            "legacy",
            await ScalarStringAsync(
                connectionString,
                """
                SELECT pg_catalog.col_description(c.oid, a.attnum)
                FROM pg_catalog.pg_class c JOIN pg_catalog.pg_namespace n ON n.oid = c.relnamespace
                JOIN pg_catalog.pg_attribute a ON a.attrelid = c.oid
                WHERE n.nspname = current_schema()
                AND c.relname = 'legacy_nulls'
                AND a.attname = 'value';
                """,
                cancellationToken: CancellationToken.None));
    }

    /// <summary>Legacy Convergence Repair Invariant Type Drift Rejects Without Mutation.</summary>
    [Fact]
    public async Task LegacyConvergenceRepair_InvariantTypeDriftRejectsWithoutMutation()
    {
        // Arrange
        var connectionString = await CreateDatabaseAsync(CancellationToken.None);
        await ExecuteSqlAsync(
            connectionString,
            "CREATE TABLE legacy_type_drift (value character(30) NULL); "
            + "COMMENT ON COLUMN legacy_type_drift.value IS 'legacy';",
            cancellationToken: CancellationToken.None);

        await using var context = CreateContext(connectionString);
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.EnsureColumn(
            "legacy_type_drift",
            new ExpectedColumnDefinition(
                "value",
                typeof(string),
                isNullable: true,
                storeType: "character varying(40)",
                maxLength: 40,
                comment: "must not land"),
            SafeMigrationPolicy.RepairIfSafe);

        // Act
        var report = await context
            .GetService<ISafeMigrationRunner>()
            .AnalyzeAsync(
                context,
                builder.Operations,
                new SafeMigrationRunOptions("legacy-type-drift"),
                CancellationToken.None);

        var failure = await Record.ExceptionAsync(() => ExecuteOperationsAsync(
            context,
            builder.Operations,
            CancellationToken.None));

        // Assert
        var exception = Assert.IsType<PostgresException>(failure);
        var assessment = Assert.Single(report.Assessments);
        Assert.Equal(SafeMigrationReportStatus.Blocked, report.Status);
        Assert.Equal(SafeMigrationObservedState.Different, assessment.ObservedState);
        Assert.Equal(SafeMigrationAction.RejectDifferent, assessment.Action);
        Assert.Equal("P1001", exception.SqlState);
        Assert.Equal(
            1,
            await ScalarIntAsync(
                connectionString,
                """
                SELECT COUNT(*) FROM information_schema.columns
                WHERE table_schema = current_schema()
                AND table_name = 'legacy_type_drift'
                AND column_name = 'value' AND data_type = 'character'
                AND character_maximum_length = 30;
                """,
                cancellationToken: CancellationToken.None));

        Assert.Equal(
            "legacy",
            await ScalarStringAsync(
                connectionString,
                """
                SELECT pg_catalog.col_description(c.oid, a.attnum)
                FROM pg_catalog.pg_class c JOIN pg_catalog.pg_namespace n ON n.oid = c.relnamespace
                JOIN pg_catalog.pg_attribute a ON a.attrelid = c.oid
                WHERE n.nspname = current_schema()
                AND c.relname = 'legacy_type_drift'
                AND a.attname = 'value';
                """,
                cancellationToken: CancellationToken.None));
    }

    /// <summary>Unmapped Clr Type Is Classified Unsupported Before Ddl.</summary>
    [Fact]
    public async Task UnmappedClrType_IsClassifiedUnsupportedBeforeDdl()
    {
        // Arrange
        var connectionString = await CreateDatabaseAsync(CancellationToken.None);
        await ExecuteSqlAsync(
            connectionString,
            "CREATE TABLE unsupported_values (id integer NOT NULL);",
            cancellationToken: CancellationToken.None);

        await using var context = CreateContext(connectionString);
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.EnsureColumn(
            "unsupported_values",
            new ExpectedColumnDefinition("unmapped_value", typeof(UnmappedValue), true),
            SafeMigrationPolicy.ThrowIfDifferent);

        // Act
        var report = await context
            .GetService<ISafeMigrationRunner>()
            .AnalyzeAsync(
                context,
                builder.Operations,
                new SafeMigrationRunOptions("test-instance"),
                CancellationToken.None);

        // Assert
        Assert.Equal(SafeMigrationReportStatus.Blocked, report.Status);
        Assert.Equal(
            SafeMigrationObservedState.Unsupported,
            Assert.Single(report.Assessments)
                .ObservedState);

        Assert.Equal(
            0,
            await ScalarIntAsync(
                connectionString,
                """
                SELECT COUNT(*) FROM information_schema.columns
                WHERE table_schema = current_schema()
                AND table_name = 'unsupported_values'
                AND column_name = 'unmapped_value';
                """,
                cancellationToken: CancellationToken.None));
    }

    /// <summary>Computed Collation And Comment Facets Converge And Detect Single Field Drift.</summary>
    [Fact]
    public async Task ComputedCollationAndCommentFacets_ConvergeAndDetectSingleFieldDrift()
    {
        // Arrange
        var connectionString = await CreateDatabaseAsync(CancellationToken.None);
        await ExecuteSqlAsync(
            connectionString,
            "CREATE TABLE advanced_columns (a integer NOT NULL, b integer NOT NULL);",
            cancellationToken: CancellationToken.None);

        await using var context = CreateContext(connectionString);
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.EnsureColumn(
            "advanced_columns",
            new ExpectedColumnDefinition(
                "display_name",
                typeof(string),
                true,
                "character varying(80)",
                maxLength: 80,
                collation: new SafeMigrationCollationIdentifier("C"),
                comment: "quote ' slash \\ umlaut \u00fc"),
            SafeMigrationPolicy.ThrowIfDifferent);

        builder.EnsureColumn(
            "advanced_columns",
            new ExpectedColumnDefinition(
                "stored_sum",
                typeof(int),
                true,
                "integer",
                isStored: true,
                computedExpression: SqlColumnAndColumn("a", SafeMigrationSqlBinaryOperator.Add, "b")),
            SafeMigrationPolicy.ThrowIfDifferent);

        var mismatch = new MigrationBuilder(context.Database.ProviderName!);
        mismatch.EnsureColumn(
            "advanced_columns",
            new ExpectedColumnDefinition(
                "display_name",
                typeof(string),
                true,
                "character varying(80)",
                maxLength: 80,
                collation: new SafeMigrationCollationIdentifier("C"),
                comment: "different"),
            SafeMigrationPolicy.ThrowIfDifferent);

        // Act
        await ExecuteOperationsAsync(context, builder.Operations, CancellationToken.None);
        await ExecuteOperationsAsync(context, builder.Operations, CancellationToken.None);

        var report = await context
            .GetService<ISafeMigrationRunner>()
            .AnalyzeAsync(
                context,
                mismatch.Operations,
                new SafeMigrationRunOptions("test-instance"),
                CancellationToken.None);

        // Assert
        Assert.Equal(SafeMigrationReportStatus.Blocked, report.Status);
        Assert.Equal(
            SafeMigrationObservedState.Different,
            Assert.Single(report.Assessments)
                .ObservedState);
    }

    /// <summary>Virtual Generated Column Is Classified Unsupported Before Ddl.</summary>
    [Fact]
    public async Task VirtualGeneratedColumn_IsClassifiedUnsupportedBeforeDdl()
    {
        // Arrange
        var connectionString = await CreateDatabaseAsync(CancellationToken.None);
        await ExecuteSqlAsync(
            connectionString,
            "CREATE TABLE virtual_values (a integer NOT NULL);",
            cancellationToken: CancellationToken.None);

        await using var context = CreateContext(connectionString);
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.EnsureColumn(
            "virtual_values",
            new ExpectedColumnDefinition(
                "computed_value",
                typeof(int),
                true,
                "integer",
                isStored: false,
                computedExpression: SqlColumnAndInt("a", SafeMigrationSqlBinaryOperator.Add, 1)),
            SafeMigrationPolicy.ThrowIfDifferent);

        // Act
        var report = await context
            .GetService<ISafeMigrationRunner>()
            .AnalyzeAsync(
                context,
                builder.Operations,
                new SafeMigrationRunOptions("test-instance"),
                CancellationToken.None);

        // Assert
        Assert.Equal(
            SafeMigrationObservedState.Unsupported,
            Assert.Single(report.Assessments)
                .ObservedState);

        Assert.Equal(
            0,
            await ScalarIntAsync(
                connectionString,
                """
                SELECT COUNT(*) FROM information_schema.columns
                WHERE table_schema = current_schema()
                AND table_name = 'virtual_values'
                AND column_name = 'computed_value';
                """,
                cancellationToken: CancellationToken.None));
    }

    /// <summary>Provides independently discoverable native literal-default cases.</summary>
    public static IEnumerable<object[]> LiteralDefaultCases() => CreateLiteralDefaultDefinitions()
        .Select(static (definition, index) => new object[] { index, definition.Name });

    /// <summary>Each literal default converges, preserves its catalog definition, and replays as a no-op.</summary>
    /// <param name="definitionIndex">The selected definition in the complete literal contract matrix.</param>
    /// <param name="columnName">The discoverable native column identity.</param>
    [Theory]
    [MemberData(nameof(LiteralDefaultCases))]
    public async Task LiteralDefaultMatrix_ConvergesAndIsIdempotent(
        int definitionIndex,
        string columnName
    )
    {
        // Arrange
        var connectionString = await CreateDatabaseAsync(CancellationToken.None);
        await ExecuteSqlAsync(
            connectionString,
            "CREATE TABLE default_values (id integer NOT NULL);",
            cancellationToken: CancellationToken.None);

        await using var context = CreateContext(connectionString);
        var definition = CreateLiteralDefaultDefinitions()[definitionIndex];
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.EnsureColumn("default_values", definition, SafeMigrationPolicy.ThrowIfDifferent);
        var runner = context.GetService<ISafeMigrationRunner>();

        // Act
        var preflight = await runner.AnalyzeAsync(
            context,
            builder.Operations,
            new SafeMigrationRunOptions("default-matrix"),
            CancellationToken.None);

        try
        {
            await ExecuteOperationsAsync(context, builder.Operations, CancellationToken.None);
            await ExecuteOperationsAsync(context, builder.Operations, CancellationToken.None);
        }
        catch (Exception exception)
        {
            var catalog = await DescribeColumnAsync(
                connectionString,
                definition.Name,
                cancellationToken: CancellationToken.None);

            throw new InvalidOperationException(
                $"Literal default failed for '{definition.Name}'. Catalog: {catalog}",
                exception);
        }

        var replay = await runner.AnalyzeAsync(
            context,
            builder.Operations,
            new SafeMigrationRunOptions("default-matrix-replay"),
            CancellationToken.None);

        // Assert
        Assert.Equal(columnName, definition.Name);
        Assert.Equal(
            SafeMigrationObservedState.Missing,
            Assert.Single(preflight.Assessments)
                .ObservedState);

        Assert.Equal(
            SafeMigrationAction.NoOp,
            Assert.Single(replay.Assessments)
                .Action);

        Assert.Equal(
            2,
            await ScalarIntAsync(
                connectionString,
                """
                SELECT COUNT(*) FROM information_schema.columns
                WHERE table_schema = current_schema()
                AND table_name = 'default_values';
                """,
                cancellationToken: CancellationToken.None));
    }

    /// <summary>The native fixture matrix covers every supported non-null literal CLR type.</summary>
    [Fact]
    public void LiteralDefaultMatrix_CoversTheCompleteLiteralContract()
    {
        // Arrange
        var definitions = CreateLiteralDefaultDefinitions();
        var expectedTypes = SafeMigrationLiteralContract.CreateSupportedNonNullTypes();

        // Act
        var coveredLiteralTypes = definitions
            .Where(static definition => definition.DefaultValue.Kind == SafeMigrationDefaultValueKind.Literal)
            .Select(static definition => definition.DefaultValue.LiteralValue)
            .Where(static value => value is not null)
            .Select(static value => value!.GetType())
            .Distinct()
            .OrderBy(static type => type.FullName, StringComparer.Ordinal)
            .ToArray();

        // Assert
        Assert.Equal(expectedTypes, coveredLiteralTypes);
    }

    /// <summary>Builds fresh literal fixtures without sharing mutable values between discovered test cases.</summary>
    private static ExpectedColumnDefinition[] CreateLiteralDefaultDefinitions()
    {
        return
        [
            new ExpectedColumnDefinition(
                "boolean_value",
                typeof(bool),
                false,
                "boolean",
                defaultValue: SafeMigrationDefaultValue.Literal(true)),
            new ExpectedColumnDefinition(
                "byte_value",
                typeof(byte),
                false,
                "smallint",
                defaultValue: SafeMigrationDefaultValue.Literal((byte)7)),
            new ExpectedColumnDefinition(
                "sbyte_value",
                typeof(sbyte),
                false,
                "smallint",
                defaultValue: SafeMigrationDefaultValue.Literal((sbyte)-7)),
            new ExpectedColumnDefinition(
                "short_value",
                typeof(short),
                false,
                "smallint",
                defaultValue: SafeMigrationDefaultValue.Literal((short)-12)),
            new ExpectedColumnDefinition(
                "ushort_value",
                typeof(ushort),
                false,
                "integer",
                defaultValue: SafeMigrationDefaultValue.Literal((ushort)12)),
            new ExpectedColumnDefinition(
                "integer_value",
                typeof(int),
                false,
                "integer",
                defaultValue: SafeMigrationDefaultValue.Literal(42)),
            new ExpectedColumnDefinition(
                "uint_value",
                typeof(uint),
                false,
                "bigint",
                defaultValue: SafeMigrationDefaultValue.Literal(42U)),
            new ExpectedColumnDefinition(
                "long_value",
                typeof(long),
                false,
                "bigint",
                defaultValue: SafeMigrationDefaultValue.Literal(4200L)),
            new ExpectedColumnDefinition(
                "ulong_value",
                typeof(ulong),
                false,
                "numeric(20,0)",
                precision: 20,
                scale: 0,
                defaultValue: SafeMigrationDefaultValue.Literal(4200UL)),
            new ExpectedColumnDefinition(
                "decimal_value",
                typeof(decimal),
                false,
                "numeric(10,2)",
                precision: 10,
                scale: 2,
                defaultValue: SafeMigrationDefaultValue.Literal(12.34m)),
            new ExpectedColumnDefinition(
                "float_value",
                typeof(float),
                false,
                "real",
                defaultValue: SafeMigrationDefaultValue.Literal(1.5f)),
            new ExpectedColumnDefinition(
                "double_value",
                typeof(double),
                false,
                "double precision",
                defaultValue: SafeMigrationDefaultValue.Literal(1.75d)),
            new ExpectedColumnDefinition(
                "string_value",
                typeof(string),
                false,
                "character varying(80)",
                maxLength: 80,
                defaultValue: SafeMigrationDefaultValue.Literal("O'Reilly")),
            new ExpectedColumnDefinition(
                "char_value",
                typeof(char),
                false,
                "character(1)",
                maxLength: 1,
                isFixedLength: true,
                defaultValue: SafeMigrationDefaultValue.Literal('x')),
            new ExpectedColumnDefinition(
                "binary_value",
                typeof(byte[]),
                false,
                "bytea",
                defaultValue: SafeMigrationDefaultValue.Literal(new byte[] { 1, 2, 3 })),
            new ExpectedColumnDefinition(
                "guid_value",
                typeof(Guid),
                false,
                "uuid",
                defaultValue: SafeMigrationDefaultValue.Literal(Guid.Parse("0198bfe2-5573-7000-8000-000000000001"))),
            new ExpectedColumnDefinition(
                "date_value",
                typeof(DateOnly),
                false,
                "date",
                defaultValue: SafeMigrationDefaultValue.Literal(new DateOnly(2026, 8, 17))),
            new ExpectedColumnDefinition(
                "time_value",
                typeof(TimeOnly),
                false,
                "time without time zone",
                precision: 6,
                defaultValue: SafeMigrationDefaultValue.Literal(new TimeOnly(12, 34, 56))),
            new ExpectedColumnDefinition(
                "datetime_value",
                typeof(DateTime),
                false,
                "timestamp without time zone",
                precision: 6,
                defaultValue: SafeMigrationDefaultValue.Literal(
                    new DateTime(
                        2026,
                        8,
                        17,
                        12,
                        34,
                        56,
                        DateTimeKind.Unspecified))),
            new ExpectedColumnDefinition(
                "datetime_offset_value",
                typeof(DateTimeOffset),
                false,
                "timestamp with time zone",
                precision: 6,
                defaultValue: SafeMigrationDefaultValue.Literal(
                    new DateTimeOffset(
                        2026,
                        8,
                        17,
                        12,
                        34,
                        56,
                        TimeSpan.Zero))),
            new ExpectedColumnDefinition(
                "duration_value",
                typeof(TimeSpan),
                false,
                "interval",
                defaultValue: SafeMigrationDefaultValue.Literal(TimeSpan.FromMinutes(90))),
            new ExpectedColumnDefinition(
                "enum_value",
                typeof(DayOfWeek),
                false,
                "integer",
                defaultValue: SafeMigrationDefaultValue.Literal(DayOfWeek.Wednesday)),
            new ExpectedColumnDefinition(
                "literal_null_value",
                typeof(string),
                true,
                "character varying(20)",
                maxLength: 20,
                defaultValue: SafeMigrationDefaultValue.Literal(null)),
            new ExpectedColumnDefinition(
                "no_default_value",
                typeof(string),
                true,
                "character varying(20)",
                maxLength: 20),
            new ExpectedColumnDefinition(
                "sql_default_value",
                typeof(DateTimeOffset),
                false,
                "timestamp with time zone",
                precision: 6,
                defaultValue: SafeMigrationDefaultValue.Sql(
                    SafeMigrationSql.Current(SafeMigrationSqlCurrentValue.Timestamp))),
        ];
    }

    /// <summary>Reads the complete physical column description from the fixture catalog.</summary>
    /// <param name="connectionString">The isolated fixture database connection string.</param>
    /// <param name="column">The fixture column whose physical contract is inspected.</param>
    /// <param name="cancellationToken">Cancels the owned operation before and during asynchronous work.</param>
    /// <returns>The asynchronous fixture operation or observation.</returns>
    private static async Task<string> DescribeColumnAsync(
        string connectionString,
        string column,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();

        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
        SELECT pg_catalog.format_type(a.atttypid, a.atttypmod), pg_catalog.pg_get_expr(d.adbin,
        d.adrelid), a.attnotnull, a.attgenerated
        FROM pg_catalog.pg_attribute a
        JOIN pg_catalog.pg_class c ON c.oid = a.attrelid
        JOIN pg_catalog.pg_namespace n ON n.oid = c.relnamespace
        LEFT JOIN pg_catalog.pg_attrdef d ON d.adrelid = c.oid
        AND d.adnum = a.attnum WHERE n.nspname = current_schema()
        AND c.relname = 'default_values'
        AND a.attname = @column;
        """;

        command.Parameters.AddWithValue("column", column);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return "missing";
        }

        return string.Join(
            " | ",
            Enumerable
                .Range(0, reader.FieldCount)

                // WHY: string.Join consumes this projection before the method returns and disposes the reader.
                // ReSharper disable once AccessToDisposedClosure
                .Select(index => reader.IsDBNull(index)
                    ? "<null>"

                    // WHY: string.Join consumes this projection before the method returns and disposes the reader.
                    // ReSharper disable once AccessToDisposedClosure
                    : reader
                        .GetValue(index)
                        .ToString()));
    }
}
