namespace Doka.EntityFrameworkCore.SafeMigrations.MySql.Tests;

/// <summary>Exercises the ColumnsLosslessRepair migration contracts in an independent class collection.</summary>
public sealed partial class MySqlColumnsLosslessRepairIntegrationTests : MySqlSafeMigrationIntegrationTests
{
    /// <summary>Uses the assembly-owned engine while retaining per-test database ownership.</summary>
    /// <param name="fixture">The initialized shared native engine.</param>
    public MySqlColumnsLosslessRepairIntegrationTests(
        MySqlEngineContainerFixture fixture
    ) : base(fixture) { }

    /// <summary>Widens a varchar domain without changing stored values and recognizes replay as matching.</summary>
    [Fact]
    public async Task VarcharWidening_RepairsWithoutDataLossAndReplaysAsNoOp()
    {
        // Arrange
        var connectionString = await CreateDatabaseAsync(CancellationToken.None);
        await ExecuteSqlAsync(
            connectionString,
            """
            CREATE TABLE `varchar_widening` (`id` int NOT NULL, `value` varchar(10)
            NULL DEFAULT 'legacy' COMMENT 'legacy',
            PRIMARY KEY (`id`), INDEX `ix_varchar_widening_value` (`value`), INDEX `ix_varchar_widening_value_id`
            (`value`,
            `id`)) ENGINE=InnoDB DEFAULT CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci;
            INSERT INTO `varchar_widening` (`id`,
            `value`) VALUES (1, 'preserved');
            """,
            cancellationToken: CancellationToken.None);

        await using var context = CreateContext(connectionString);
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.EnsureColumn(
            "varchar_widening",
            new ExpectedColumnDefinition(
                "value",
                typeof(string),
                isNullable: true,
                storeType: "varchar(200)",
                maxLength: 200,
                comment: "canonical",
                defaultValue: SafeMigrationDefaultValue.Literal("legacy")),
            SafeMigrationPolicy.RepairIfSafe);

        var runner = context.GetService<ISafeMigrationRunner>();

        // Act
        var preflight = await runner.AnalyzeAsync(
            context,
            builder.Operations,
            new SafeMigrationRunOptions("varchar-widening"),
            CancellationToken.None);

        var providerAnalysis = await context
            .GetService<ISafeMigrationProviderAnalyzer>()
            .AnalyzeAsync(
                context,
                builder
                    .Operations
                    .Cast<SafeMigrationOperation>()

                    // WHY: Retain this explicit materialization/copy path and its collection lowering.
                    // ReSharper disable once UseCollectionExpression
                    .ToArray(),
                CancellationToken.None);

        await ExecuteOperationsAsync(context, builder.Operations, CancellationToken.None);

        var postflight = await runner.VerifyAsync(
            context,
            builder.Operations,
            new SafeMigrationRunOptions("varchar-widening"),
            CancellationToken.None);

        var replay = await runner.AnalyzeAsync(
            context,
            builder.Operations,
            new SafeMigrationRunOptions("varchar-widening-replay"),
            CancellationToken.None);

        var preservedRowCount = await ScalarIntAsync(
            connectionString,
            "SELECT COUNT(*) FROM `varchar_widening` "
            + "WHERE `id` = 1 AND `value` = 'preserved';",
            cancellationToken: CancellationToken.None);

        var preservedIndexCount = await ScalarIntAsync(
            connectionString,
            """
            SELECT COUNT(*) FROM INFORMATION_SCHEMA.STATISTICS
            WHERE TABLE_SCHEMA = DATABASE()
            AND TABLE_NAME = 'varchar_widening'
            AND INDEX_NAME IN ('ix_varchar_widening_value', 'ix_varchar_widening_value_id')
            AND SEQ_IN_INDEX = 1 AND COLUMN_NAME = 'value';
            """,
            cancellationToken: CancellationToken.None);

        // Assert
        var assessment = Assert.Single(preflight.Assessments);
        var providerAssessment = Assert.Single(providerAnalysis);

        Assert.Equal(SafeMigrationReportStatus.Ready, preflight.Status);
        Assert.Equal(SafeMigrationObservedState.Different, assessment.ObservedState);
        Assert.Equal(SafeMigrationAction.Repair, assessment.Action);
        Assert.Equal(SafeMigrationOperationalImpact.TableRewritePossible, assessment.OperationalImpact);
        Assert.Contains(assessment.Differences, difference => difference.Facet == "column_max_length");
        Assert.Contains(assessment.Differences, difference => difference.Facet == "column_comment_digest");
        Assert.False(providerAssessment.RequiresLiveDataProof);

        Assert.Equal(SafeMigrationReportStatus.Ready, postflight.Status);
        Assert.True(
            Assert.Single(postflight.Assessments)
                .PostconditionSatisfied);

        Assert.Equal(
            SafeMigrationObservedState.Matching,
            Assert.Single(replay.Assessments)
                .ObservedState);

        Assert.Equal(1, preservedRowCount);

        Assert.Equal(2, preservedIndexCount);
    }

    /// <summary>Widens the supported text family without changing stored values or replay semantics.</summary>
    /// <param name="liveStoreType">The independently observed source store type.</param>
    /// <param name="targetStoreType">The authored physical store type after the accepted transition.</param>
    /// <param name="isNullable">The authored target column nullability.</param>
    /// <param name="collation">The authored native collation identity.</param>
    /// <param name="containsData">Whether incompatible preexisting rows must be considered.</param>
    [Theory]
    [InlineData("varchar(10)", "tinytext", true, "utf8mb4_unicode_ci", true)]
    [InlineData("varchar(10)", "tinytext", false, "utf8mb4_bin", false)]
    [InlineData("varchar(255)", "text", false, "utf8mb4_bin", true)]
    [InlineData("tinytext", "text", true, "utf8mb4_unicode_ci", false)]
    [InlineData("varchar(255)", "mediumtext", true, "utf8mb4_unicode_ci", true)]
    [InlineData("text", "mediumtext", false, "utf8mb4_bin", false)]
    [InlineData("varchar(255)", "longtext", false, "utf8mb4_unicode_ci", false)]
    [InlineData("mediumtext", "longtext", true, "utf8mb4_bin", true)]
    public async Task TextFamilyWidening_RepairsWithoutDataLossAndReplaysAsNoOp(
        string liveStoreType,
        string targetStoreType,
        bool isNullable,
        string collation,
        bool containsData
    )
    {
        // Arrange
        var connectionString = await CreateDatabaseAsync(CancellationToken.None);
        var nullability = isNullable
            ? "NULL"
            : "NOT NULL";

        var seedSql = containsData
            ? "INSERT INTO `text_family_widening` (`id`, `value`) "
            + "VALUES (1, CONCAT('ok-', CONVERT(0xF09F9880 USING utf8mb4)));"
            : string.Empty;

        await ExecuteSqlAsync(
            connectionString,
            $"""
            CREATE TABLE `text_family_widening` (`id` int NOT NULL, `value` {liveStoreType}
            {nullability},
            PRIMARY KEY (`id`)) ENGINE=InnoDB DEFAULT CHARACTER SET utf8mb4 COLLATE
            {collation}; {seedSql}
            """,
            cancellationToken: CancellationToken.None);

        await using var context = CreateContext(connectionString);
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.EnsureColumn(
            "text_family_widening",
            new ExpectedColumnDefinition(
                "value",
                typeof(string),
                isNullable,
                storeType: targetStoreType,
                collation: new SafeMigrationCollationIdentifier(collation)),
            SafeMigrationPolicy.RepairIfSafe);

        var runner = context.GetService<ISafeMigrationRunner>();

        // Act
        var preflight = await runner.AnalyzeAsync(
            context,
            builder.Operations,
            new SafeMigrationRunOptions("text-family-widening"),
            CancellationToken.None);

        await ExecuteOperationsAsync(context, builder.Operations, CancellationToken.None);

        var postflight = await runner.VerifyAsync(
            context,
            builder.Operations,
            new SafeMigrationRunOptions("text-family-widening-postflight"),
            CancellationToken.None);

        var replay = await runner.AnalyzeAsync(
            context,
            builder.Operations,
            new SafeMigrationRunOptions("text-family-widening-replay"),
            CancellationToken.None);

        var storedType = await ScalarStringAsync(
            connectionString,
            """
            SELECT LOWER(DATA_TYPE) FROM INFORMATION_SCHEMA.COLUMNS
            WHERE TABLE_SCHEMA = DATABASE()
            AND TABLE_NAME = 'text_family_widening'
            AND COLUMN_NAME = 'value';
            """,
            cancellationToken: CancellationToken.None);

        var storedRowCount = await ScalarIntAsync(
            connectionString,
            "SELECT COUNT(*) FROM `text_family_widening`;",
            cancellationToken: CancellationToken.None);

        var storedHex = containsData
            ? await ScalarStringAsync(
                connectionString,
                "SELECT HEX(`value`) FROM `text_family_widening` WHERE `id` = 1;",
                cancellationToken: CancellationToken.None)
            : null;

        // Assert
        var assessment = Assert.Single(preflight.Assessments);

        Assert.Equal(SafeMigrationReportStatus.Ready, preflight.Status);
        Assert.Equal(SafeMigrationObservedState.Different, assessment.ObservedState);
        Assert.Equal(SafeMigrationAction.Repair, assessment.Action);
        Assert.Equal(SafeMigrationOperationalImpact.TableRewritePossible, assessment.OperationalImpact);

        Assert.Equal(SafeMigrationReportStatus.Ready, postflight.Status);
        Assert.True(
            Assert.Single(postflight.Assessments)
                .PostconditionSatisfied);

        Assert.Equal(
            SafeMigrationAction.NoOp,
            Assert.Single(replay.Assessments)
                .Action);

        Assert.Equal(targetStoreType, storedType);

        Assert.Equal(
            containsData
                ? 1
                : 0,
            storedRowCount);

        if (containsData)
        {
            Assert.Equal("6F6B2DF09F9880", storedHex);
        }
    }

    /// <summary>Requires fresh live character evidence before narrowing a text family to bounded varchar.</summary>
    [Fact]
    public async Task TextToVarchar_RepairsOnlyAfterTheLiveCharacterProof()
    {
        // Arrange
        var connectionString = await CreateDatabaseAsync(CancellationToken.None);
        await ExecuteSqlAsync(
            connectionString,
            $"""
            CREATE TABLE `text_to_varchar` (`id` int NOT NULL, `value` text NULL,
            PRIMARY KEY (`id`)) ENGINE=InnoDB DEFAULT CHARACTER SET utf8mb4 COLLATE
            utf8mb4_unicode_ci; INSERT INTO `text_to_varchar` (`id`,
            `value`) VALUES (1, REPEAT(CONVERT(0xF09F9880 USING utf8mb4), 5)), (2,
            CONCAT('a', REPEAT(' ', 3)));{"\u0020"}
            """,
            cancellationToken: CancellationToken.None);

        await using var context = CreateContext(connectionString);
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.EnsureColumn(
            "text_to_varchar",
            new ExpectedColumnDefinition(
                "value",
                typeof(string),
                isNullable: true,
                storeType: "varchar(5)",
                maxLength: 5),
            SafeMigrationPolicy.RepairIfSafe);

        // Act
        var providerAnalysis = await context
            .GetService<ISafeMigrationProviderAnalyzer>()
            .AnalyzeAsync(
                context,
                builder
                    .Operations
                    .Cast<SafeMigrationOperation>()

                    // WHY: Retain this explicit materialization/copy path and its collection lowering.
                    // ReSharper disable once UseCollectionExpression
                    .ToArray(),
                CancellationToken.None);

        var runner = context.GetService<ISafeMigrationRunner>();
        var preflight = await runner.AnalyzeAsync(
            context,
            builder.Operations,
            new SafeMigrationRunOptions("text-to-varchar"),
            CancellationToken.None);

        await ExecuteOperationsAsync(context, builder.Operations, CancellationToken.None);

        var repairedMaximumLength = await ScalarIntAsync(
            connectionString,
            """
            SELECT CHARACTER_MAXIMUM_LENGTH
            FROM INFORMATION_SCHEMA.COLUMNS
            WHERE TABLE_SCHEMA = DATABASE()
            AND TABLE_NAME = 'text_to_varchar'
            AND COLUMN_NAME = 'value';
            """,
            cancellationToken: CancellationToken.None);

        var preservedValueLength = await ScalarIntAsync(
            connectionString,
            "SELECT CHAR_LENGTH(`value`) FROM `text_to_varchar` WHERE `id` = 2;",
            cancellationToken: CancellationToken.None);

        // Assert
        Assert.True(
            Assert.Single(providerAnalysis)
                .RequiresLiveDataProof);

        Assert.Equal(SafeMigrationReportStatus.Ready, preflight.Status);
        Assert.Equal(
            SafeMigrationAction.Repair,
            Assert.Single(preflight.Assessments)
                .Action);

        Assert.Equal(5, repairedMaximumLength);

        Assert.Equal(4, preservedValueLength);
    }

    /// <summary>Rejects a text-to-varchar target when a live value exceeds the target character domain.</summary>
    [Fact]
    public async Task TextToVarchar_RejectsOverlengthLiveValues()
    {
        // Arrange
        var connectionString = await CreateDatabaseAsync(CancellationToken.None);
        await ExecuteSqlAsync(
            connectionString,
            """
            CREATE TABLE `text_to_varchar_blocked` (`id` int NOT NULL, `value` text
            NULL,
            PRIMARY KEY (`id`)) ENGINE=InnoDB DEFAULT CHARACTER SET utf8mb4 COLLATE
            utf8mb4_unicode_ci; INSERT INTO `text_to_varchar_blocked` (`id`,
            `value`) VALUES (1, 'too-long');
            """,
            cancellationToken: CancellationToken.None);

        await using var context = CreateContext(connectionString);
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.EnsureColumn(
            "text_to_varchar_blocked",
            new ExpectedColumnDefinition(
                "value",
                typeof(string),
                isNullable: true,
                storeType: "varchar(5)",
                maxLength: 5),
            SafeMigrationPolicy.RepairIfSafe);

        // Act
        var report = await context
            .GetService<ISafeMigrationRunner>()
            .AnalyzeAsync(
                context,
                builder.Operations,
                new SafeMigrationRunOptions("text-to-varchar-blocked"),
                CancellationToken.None);

        // Assert
        var assessment = Assert.Single(report.Assessments);

        Assert.Equal(SafeMigrationReportStatus.Blocked, report.Status);
        Assert.Equal(SafeMigrationObservedState.DataBlocked, assessment.ObservedState);
        Assert.Equal(SafeMigrationAction.RejectDataBlocked, assessment.Action);
        Assert.Equal("varchar_narrowing_value_too_long", assessment.AnalysisCode);
        Assert.Equal(
            "text",
            await ScalarStringAsync(
                connectionString,
                """
                SELECT LOWER(DATA_TYPE) FROM INFORMATION_SCHEMA.COLUMNS
                WHERE TABLE_SCHEMA = DATABASE()
                AND TABLE_NAME = 'text_to_varchar_blocked'
                AND COLUMN_NAME = 'value';
                """,
                cancellationToken: CancellationToken.None));
    }

    /// <summary>Includes trailing spaces in the live text-to-varchar length proof.</summary>
    [Fact]
    public async Task TextToVarchar_RejectsOverlengthTrailingSpaces()
    {
        // Arrange
        var connectionString = await CreateDatabaseAsync(CancellationToken.None);
        await ExecuteSqlAsync(
            connectionString,
            $"""
            CREATE TABLE `text_to_varchar_spaces` (`id` int NOT NULL, `value` text NULL,
            PRIMARY KEY (`id`)) ENGINE=InnoDB DEFAULT CHARACTER SET utf8mb4 COLLATE
            utf8mb4_unicode_ci; INSERT INTO `text_to_varchar_spaces` (`id`,
            `value`) VALUES (1, CONCAT('abc', REPEAT(' ', 3)));{"\u0020"}
            """,
            cancellationToken: CancellationToken.None);

        await using var context = CreateContext(connectionString);
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.EnsureColumn(
            "text_to_varchar_spaces",
            new ExpectedColumnDefinition(
                "value",
                typeof(string),
                isNullable: true,
                storeType: "varchar(4)",
                maxLength: 4),
            SafeMigrationPolicy.RepairIfSafe);

        // Act
        var report = await context
            .GetService<ISafeMigrationRunner>()
            .AnalyzeAsync(
                context,
                builder.Operations,
                new SafeMigrationRunOptions("text-to-varchar-trailing-spaces"),
                CancellationToken.None);

        // Assert
        var assessment = Assert.Single(report.Assessments);

        Assert.Equal(SafeMigrationReportStatus.Blocked, report.Status);
        Assert.Equal(SafeMigrationObservedState.DataBlocked, assessment.ObservedState);
        Assert.Equal(SafeMigrationAction.RejectDataBlocked, assessment.Action);
        Assert.Equal("varchar_narrowing_value_too_long", assessment.AnalysisCode);
        Assert.Equal(
            6,
            await ScalarIntAsync(
                connectionString,
                "SELECT CHAR_LENGTH(`value`) FROM `text_to_varchar_spaces` WHERE `id` = 1;",
                cancellationToken: CancellationToken.None));

        Assert.Equal(
            "text",
            await ScalarStringAsync(
                connectionString,
                """
                SELECT LOWER(DATA_TYPE) FROM INFORMATION_SCHEMA.COLUMNS
                WHERE TABLE_SCHEMA = DATABASE()
                AND TABLE_NAME = 'text_to_varchar_spaces'
                AND COLUMN_NAME = 'value';
                """,
                cancellationToken: CancellationToken.None));
    }

    /// <summary>Requires the entire declared varchar domain to fit the target tinytext byte budget.</summary>
    /// <param name="sourceLength">The declared source character or byte domain.</param>
    /// <param name="expectedStatus">The expected aggregate preflight status for this physical boundary.</param>
    /// <param name="expectedAction">The exact planner action required by the case.</param>
    [Theory]
    [InlineData(10, SafeMigrationReportStatus.Ready, SafeMigrationAction.Repair)]
    [InlineData(100, SafeMigrationReportStatus.Blocked, SafeMigrationAction.RejectDifferent)]
    public async Task VarcharToTinyText_RequiresTheCompleteDeclaredDomainToFit(
        int sourceLength,
        SafeMigrationReportStatus expectedStatus,
        SafeMigrationAction expectedAction
    )
    {
        // Arrange
        var connectionString = await CreateDatabaseAsync(CancellationToken.None);
        await ExecuteSqlAsync(
            connectionString,
            $"""
            CREATE TABLE `varchar_to_tinytext` (`id` int NOT NULL, `value` varchar({sourceLength})
            NULL,
            PRIMARY KEY (`id`)) ENGINE=InnoDB DEFAULT CHARACTER SET utf8mb4 COLLATE
            utf8mb4_unicode_ci; INSERT INTO `varchar_to_tinytext` (`id`,
            `value`) VALUES (1, 'fits');
            """,
            cancellationToken: CancellationToken.None);

        await using var context = CreateContext(connectionString);
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.EnsureColumn(
            "varchar_to_tinytext",
            new ExpectedColumnDefinition(
                "value",
                typeof(string),
                isNullable: true,
                storeType: "tinytext"),
            SafeMigrationPolicy.RepairIfSafe);

        // Act
        var report = await context
            .GetService<ISafeMigrationRunner>()
            .AnalyzeAsync(
                context,
                builder.Operations,
                new SafeMigrationRunOptions("varchar-to-tinytext"),
                CancellationToken.None);

        if (expectedStatus == SafeMigrationReportStatus.Ready)
        {
            await ExecuteOperationsAsync(context, builder.Operations, CancellationToken.None);
        }

        var storedType = await ScalarStringAsync(
            connectionString,
            """
            SELECT LOWER(DATA_TYPE) FROM INFORMATION_SCHEMA.COLUMNS
            WHERE TABLE_SCHEMA = DATABASE()
            AND TABLE_NAME = 'varchar_to_tinytext'
            AND COLUMN_NAME = 'value';
            """,
            cancellationToken: CancellationToken.None);

        // Assert
        var assessment = Assert.Single(report.Assessments);

        Assert.Equal(expectedStatus, report.Status);
        Assert.Equal(expectedAction, assessment.Action);

        Assert.Equal(
            expectedStatus == SafeMigrationReportStatus.Ready
                ? "tinytext"
                : "varchar",
            storedType);
    }

    /// <summary>Requires dependent indexes to remain physically representable when changing varchar to text.</summary>
    /// <param name="indexDefinition">The independently authored expected ordered index contract.</param>
    /// <param name="repairExpected">Whether the authored transition is eligible for safe repair.</param>
    /// <param name="expectedPrefixLength">The exact projected native key-part prefix length.</param>
    [Theory]
    [InlineData("INDEX `ix_text_transition_value` (`value`)", false, 0)]
    [InlineData("INDEX `ix_text_transition_value` (`value`(20))", true, 20)]
    [InlineData("FULLTEXT INDEX `ix_text_transition_value` (`value`)", true, 0)]
    public async Task VarcharToText_RequiresRepresentableDependentIndexes(
        string indexDefinition,
        bool repairExpected,
        int expectedPrefixLength
    )
    {
        // Arrange
        var connectionString = await CreateDatabaseAsync(CancellationToken.None);
        await ExecuteSqlAsync(
            connectionString,
            $"""
            CREATE TABLE `text_transition_index` (`id` int NOT NULL, `value` varchar(100)
            NULL,
            PRIMARY KEY (`id`), {indexDefinition}) ENGINE=InnoDB DEFAULT CHARACTER
            SET utf8mb4 COLLATE utf8mb4_unicode_ci; INSERT INTO `text_transition_index`
            (`id`,
            `value`) VALUES (1, 'preserved');
            """,
            cancellationToken: CancellationToken.None);

        await using var context = CreateContext(connectionString);
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.EnsureColumn(
            "text_transition_index",
            new ExpectedColumnDefinition(
                "value",
                typeof(string),
                isNullable: true,
                storeType: "text"),
            SafeMigrationPolicy.RepairIfSafe);

        // Act
        var report = await context
            .GetService<ISafeMigrationRunner>()
            .AnalyzeAsync(
                context,
                builder.Operations,
                new SafeMigrationRunOptions("varchar-to-text-index"),
                CancellationToken.None);

        if (repairExpected)
        {
            await ExecuteOperationsAsync(context, builder.Operations, CancellationToken.None);
        }

        var storedType = await ScalarStringAsync(
            connectionString,
            """
            SELECT LOWER(DATA_TYPE) FROM INFORMATION_SCHEMA.COLUMNS
            WHERE TABLE_SCHEMA = DATABASE()
            AND TABLE_NAME = 'text_transition_index'
            AND COLUMN_NAME = 'value';
            """,
            cancellationToken: CancellationToken.None);

        var storedPrefixLength = await ScalarIntAsync(
            connectionString,
            """
            SELECT COALESCE(MAX(SUB_PART), 0)
            FROM INFORMATION_SCHEMA.STATISTICS
            WHERE TABLE_SCHEMA = DATABASE()
            AND TABLE_NAME = 'text_transition_index'
            AND INDEX_NAME = 'ix_text_transition_value';
            """,
            cancellationToken: CancellationToken.None);

        // Assert
        var assessment = Assert.Single(report.Assessments);

        Assert.Equal(
            repairExpected
                ? SafeMigrationReportStatus.Ready
                : SafeMigrationReportStatus.Blocked,
            report.Status);

        Assert.Equal(
            repairExpected
                ? SafeMigrationAction.Repair
                : SafeMigrationAction.RejectDifferent,
            assessment.Action);

        Assert.Equal(
            repairExpected
                ? "text"
                : "varchar",
            storedType);

        Assert.Equal(expectedPrefixLength, storedPrefixLength);
    }

    /// <summary>Rejects varchar repair while an unsupported foreign-key dependency remains live.</summary>
    /// <param name="targetLength">The bounded target character or byte domain.</param>
    [Theory]
    [InlineData(5)]
    [InlineData(20)]
    public async Task VarcharRepair_RejectsForeignKeyDependentColumns(
        int targetLength
    )
    {
        // Arrange
        var connectionString = await CreateDatabaseAsync(CancellationToken.None);
        await ExecuteSqlAsync(
            connectionString,
            """
            CREATE TABLE `varchar_fk_parent` (`code` varchar(10) NOT NULL, PRIMARY KEY
            (`code`)) ENGINE=InnoDB; CREATE TABLE `varchar_fk_child` (`id` int NOT NULL,
            `parent_code` varchar(10) NOT NULL, PRIMARY KEY (`id`), INDEX `ix_varchar_fk_child_parent`
            (`parent_code`),
            CONSTRAINT `fk_varchar_fk_child_parent` FOREIGN KEY (`parent_code`) REFERENCES
            `varchar_fk_parent` (`code`)) ENGINE=InnoDB; INSERT INTO `varchar_fk_parent`
            (`code`) VALUES ('core'); INSERT INTO `varchar_fk_child` (`id`,
            `parent_code`) VALUES (1, 'core');
            """,
            cancellationToken: CancellationToken.None);

        await using var context = CreateContext(connectionString);
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.EnsureColumn(
            "varchar_fk_parent",
            new ExpectedColumnDefinition(
                "code",
                typeof(string),
                isNullable: false,
                storeType: $"varchar({targetLength})",
                maxLength: targetLength),
            SafeMigrationPolicy.RepairIfSafe);

        builder.EnsureColumn(
            "varchar_fk_child",
            new ExpectedColumnDefinition(
                "parent_code",
                typeof(string),
                isNullable: false,
                storeType: $"varchar({targetLength})",
                maxLength: targetLength),
            SafeMigrationPolicy.RepairIfSafe);

        // Act
        var report = await context
            .GetService<ISafeMigrationRunner>()
            .AnalyzeAsync(
                context,
                builder.Operations,
                new SafeMigrationRunOptions("varchar-foreign-key-blocked"),
                CancellationToken.None);

        // Assert
        Assert.Equal(SafeMigrationReportStatus.Blocked, report.Status);
        Assert.All(
            report.Assessments,
            static assessment =>
            {
                Assert.Equal(SafeMigrationObservedState.Different, assessment.ObservedState);
                Assert.Equal(SafeMigrationAction.RejectDifferent, assessment.Action);
                Assert.Equal(SafeMigrationOperationalImpact.NotApplicable, assessment.OperationalImpact);
            });

        Assert.Equal(
            2,
            await ScalarIntAsync(
                connectionString,
                """
                SELECT COUNT(*) FROM INFORMATION_SCHEMA.COLUMNS
                WHERE TABLE_SCHEMA = DATABASE()
                AND TABLE_NAME IN ('varchar_fk_parent', 'varchar_fk_child')
                AND COLUMN_NAME IN ('code', 'parent_code')
                AND CHARACTER_MAXIMUM_LENGTH = 10;
                """,
                cancellationToken: CancellationToken.None));

        Assert.Equal(
            1,
            await ScalarIntAsync(
                connectionString,
                """
                SELECT COUNT(*) FROM INFORMATION_SCHEMA.REFERENTIAL_CONSTRAINTS
                WHERE CONSTRAINT_SCHEMA = DATABASE()
                AND CONSTRAINT_NAME = 'fk_varchar_fk_child_parent';
                """,
                cancellationToken: CancellationToken.None));
    }

    /// <summary>Groups character proofs without losing UTF-8 values or trailing spaces during narrowing.</summary>
    [Fact]
    public async Task VarcharNarrowing_GroupsCharacterProofsAndPreservesUtf8AndTrailingSpaces()
    {
        // Arrange
        var connectionString = await CreateDatabaseAsync(CancellationToken.None);
        await ExecuteSqlAsync(
            connectionString,
            """
            CREATE TABLE `varchar_narrowing` (`id` int NOT NULL, `unicode_value` varchar(40)
            NULL,
            `trailing_value` varchar(40) NULL, `empty_value` varchar(40) NULL, `required_value`
            varchar(40) NOT NULL,
            PRIMARY KEY (`id`)) ENGINE=InnoDB DEFAULT CHARACTER SET utf8mb4 COLLATE
            utf8mb4_unicode_ci; CREATE TABLE `varchar_narrowing_single` (`id` int NOT
            NULL,
            `value` varchar(40) NULL, PRIMARY KEY (`id`)) ENGINE=InnoDB DEFAULT CHARACTER
            SET utf8mb4 COLLATE utf8mb4_unicode_ci; INSERT INTO `varchar_narrowing`
            (`id`,
            `unicode_value`, `trailing_value`, `empty_value`, `required_value`) VALUES
            (1,
            REPEAT(CONVERT(0xF09F9880 USING utf8mb4), 5), CONCAT('a', REPEAT(' ',
            3)), NULL, 'exact'); INSERT INTO `varchar_narrowing_single` (`id`, `value`)
            VALUES (1,
            'fits');
            """,
            cancellationToken: CancellationToken.None);

        await using var context = CreateContext(connectionString);
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        (string Name, bool IsNullable)[] columns =
        [
            ("unicode_value", true),
            ("trailing_value", true),
            ("empty_value", true),
            ("required_value", false),
        ];

        foreach (var column in columns)
        {
            builder.EnsureColumn(
                "varchar_narrowing",
                new ExpectedColumnDefinition(
                    column.Name,
                    typeof(string),
                    column.IsNullable,
                    storeType: "varchar(5)",
                    maxLength: 5),
                SafeMigrationPolicy.RepairIfSafe);
        }

        var singleBuilder = new MigrationBuilder(context.Database.ProviderName!);
        singleBuilder.EnsureColumn(
            "varchar_narrowing_single",
            new ExpectedColumnDefinition(
                "value",
                typeof(string),
                isNullable: true,
                storeType: "varchar(5)",
                maxLength: 5),
            SafeMigrationPolicy.RepairIfSafe);

        var nullableOperations = builder
            .Operations
            .Where(static operation => operation is SafeMigrationOperation
            {
                Intent: EnsureColumnIntent { Definition.IsNullable: true },
            })

            // WHY: Retain this explicit materialization/copy path and its collection lowering.
            // ReSharper disable once UseCollectionExpression
            .ToArray();

        var requiredOperations = builder
            .Operations
            .Where(static operation => operation is SafeMigrationOperation
            {
                Intent: EnsureColumnIntent { Definition.IsNullable: false },
            })

            // WHY: Retain this explicit materialization/copy path and its collection lowering.
            // ReSharper disable once UseCollectionExpression
            .ToArray();

        var runner = context.GetService<ISafeMigrationRunner>();

        // Act
        var nullableSingle = await CountProviderAnalysisQueriesAsync(
            connectionString,
            singleBuilder.Operations,
            cancellationToken: CancellationToken.None);

        var nullableGroup = await CountProviderAnalysisQueriesAsync(
            connectionString,
            nullableOperations,
            cancellationToken: CancellationToken.None);

        var requiredSingle = await CountProviderAnalysisQueriesAsync(
            connectionString,
            requiredOperations,
            cancellationToken: CancellationToken.None);

        var mixedGroup = await CountProviderAnalysisQueriesAsync(
            connectionString,
            builder.Operations,
            cancellationToken: CancellationToken.None);

        Console.WriteLine(
            $"narrowing_analysis_counts nullable_single=[q:{nullableSingle.Questions},"
            + $"row:{nullableSingle.RowProbeStatements},dependency:{nullableSingle.ColumnDependencyStatements},"
            + $"session:{nullableSingle.RequiredAddSessionStatements},"
            + $"owner_engine:{nullableSingle.RequiredAddOwnerEngineStatements},"
            + $"status:{nullableSingle.RequiredAddStatusStatements}]; "
            + $"nullable_group=[q:{nullableGroup.Questions},row:{nullableGroup.RowProbeStatements},"
            + $"dependency:{nullableGroup.ColumnDependencyStatements},"
            + $"session:{nullableGroup.RequiredAddSessionStatements},"
            + $"owner_engine:{nullableGroup.RequiredAddOwnerEngineStatements},"
            + $"status:{nullableGroup.RequiredAddStatusStatements}]; "
            + $"required_single=[q:{requiredSingle.Questions},row:{requiredSingle.RowProbeStatements},"
            + $"dependency:{requiredSingle.ColumnDependencyStatements},"
            + $"session:{requiredSingle.RequiredAddSessionStatements},"
            + $"owner_engine:{requiredSingle.RequiredAddOwnerEngineStatements},"
            + $"status:{requiredSingle.RequiredAddStatusStatements}]; "
            + $"mixed_group=[q:{mixedGroup.Questions},row:{mixedGroup.RowProbeStatements},"
            + $"dependency:{mixedGroup.ColumnDependencyStatements},session:{mixedGroup.RequiredAddSessionStatements},"
            + $"owner_engine:{mixedGroup.RequiredAddOwnerEngineStatements},"
            + $"status:{mixedGroup.RequiredAddStatusStatements}]");

        var preflight = await runner.AnalyzeAsync(
            context,
            builder.Operations,
            new SafeMigrationRunOptions("varchar-narrowing"),
            CancellationToken.None);

        var providerAnalysis = await context
            .GetService<ISafeMigrationProviderAnalyzer>()
            .AnalyzeAsync(
                context,
                builder
                    .Operations
                    .Cast<SafeMigrationOperation>()

                    // WHY: Retain this explicit materialization/copy path and its collection lowering.
                    // ReSharper disable once UseCollectionExpression
                    .ToArray(),
                CancellationToken.None);

        await ExecuteOperationsAsync(context, builder.Operations, CancellationToken.None);

        var postflight = await runner.VerifyAsync(
            context,
            builder.Operations,
            new SafeMigrationRunOptions("varchar-narrowing"),
            CancellationToken.None);

        var replay = await runner.AnalyzeAsync(
            context,
            builder.Operations,
            new SafeMigrationRunOptions("varchar-narrowing-replay"),
            CancellationToken.None);

        var unicodeLength = await ScalarIntAsync(
            connectionString,
            "SELECT CHAR_LENGTH(`unicode_value`) FROM `varchar_narrowing` WHERE `id` = 1;",
            cancellationToken: CancellationToken.None);

        var trailingLength = await ScalarIntAsync(
            connectionString,
            "SELECT CHAR_LENGTH(`trailing_value`) FROM `varchar_narrowing` WHERE `id` = 1;",
            cancellationToken: CancellationToken.None);

        var requiredLength = await ScalarIntAsync(
            connectionString,
            "SELECT CHAR_LENGTH(`required_value`) FROM `varchar_narrowing` WHERE `id` = 1;",
            cancellationToken: CancellationToken.None);

        var retainedNull = await ScalarIntAsync(
            connectionString,
            "SELECT `empty_value` IS NULL FROM `varchar_narrowing` WHERE `id` = 1;",
            cancellationToken: CancellationToken.None);

        // Assert
        Assert.Equal(SafeMigrationReportStatus.Ready, preflight.Status);
        Assert.All(
            preflight.Assessments,
            static assessment =>
            {
                Assert.Equal(SafeMigrationObservedState.Different, assessment.ObservedState);
                Assert.Equal(SafeMigrationAction.Repair, assessment.Action);
                Assert.Equal(SafeMigrationOperationalImpact.TableRewritePossible, assessment.OperationalImpact);
            });

        Assert.All(providerAnalysis, static analysis => Assert.True(analysis.RequiresLiveDataProof));

        // WHY: Required no-default targets add atomic storage/session facts.
        // Like-for-like families prove row-scan grouping without hiding that
        // fixed safety work behind a nullable-only comparison.
        Assert.Equal(nullableSingle.Questions, nullableGroup.Questions);
        Assert.Equal(requiredSingle.Questions, mixedGroup.Questions);
        foreach (var counts in new[] { nullableSingle, nullableGroup, requiredSingle, mixedGroup })
        {
            Assert.Equal(1, counts.RowProbeStatements);
            Assert.Equal(1, counts.ColumnDependencyStatements);
        }

        foreach (var counts in new[] { nullableSingle, nullableGroup })
        {
            Assert.Equal(0, counts.RequiredAddSessionStatements);
            Assert.Equal(0, counts.RequiredAddOwnerEngineStatements);
            Assert.Equal(0, counts.RequiredAddStatusStatements);
        }

        foreach (var counts in new[] { requiredSingle, mixedGroup })
        {
            Assert.Equal(1, counts.RequiredAddSessionStatements);
            Assert.Equal(1, counts.RequiredAddOwnerEngineStatements);
            Assert.Equal(1, counts.RequiredAddStatusStatements);
        }

        Assert.Equal(SafeMigrationReportStatus.Ready, postflight.Status);
        Assert.All(postflight.Assessments, static assessment => Assert.True(assessment.PostconditionSatisfied));
        Assert.All(replay.Assessments, static assessment => Assert.Equal(SafeMigrationAction.NoOp, assessment.Action));
        Assert.Equal(5, unicodeLength);
        Assert.Equal(4, trailingLength);
        Assert.Equal(5, requiredLength);
        Assert.Equal(1, retainedNull);
    }

    /// <summary>Reports overlength narrowing as data-blocked without disclosing the offending value.</summary>
    [Fact]
    public async Task VarcharNarrowing_RejectsOverlengthDataWithoutDisclosingTheValue()
    {
        // Arrange
        const string privateValue = "private-overlength-value";

        var connectionString = await CreateDatabaseAsync(CancellationToken.None);
        await ExecuteSqlAsync(
            connectionString,
            $"""
            CREATE TABLE `varchar_narrowing_blocked` (`id` int NOT NULL, `value` varchar(40)
            NULL,
            PRIMARY KEY (`id`)) ENGINE=InnoDB DEFAULT CHARACTER SET utf8mb4 COLLATE
            utf8mb4_unicode_ci; INSERT INTO `varchar_narrowing_blocked` (`id`,
            `value`) VALUES (1, 'fits'), (2, 'exact'), (3, '{privateValue}');
            """,
            cancellationToken: CancellationToken.None);

        await using var context = CreateContext(connectionString);
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.EnsureColumn(
            "varchar_narrowing_blocked",
            new ExpectedColumnDefinition(
                "value",
                typeof(string),
                isNullable: true,
                storeType: "varchar(5)",
                maxLength: 5),
            SafeMigrationPolicy.RepairIfSafe);

        // Act
        var report = await context
            .GetService<ISafeMigrationRunner>()
            .AnalyzeAsync(
                context,
                builder.Operations,
                new SafeMigrationRunOptions("varchar-narrowing-blocked"),
                CancellationToken.None);

        var failure = Record.Exception(report.ThrowIfBlocked);

        // Assert
        var assessment = Assert.Single(report.Assessments);
        var exception = Assert.IsType<SafeMigrationPreflightException>(failure);

        Assert.Equal(SafeMigrationObservedState.DataBlocked, assessment.ObservedState);
        Assert.Equal(SafeMigrationAction.RejectDataBlocked, assessment.Action);
        Assert.Equal("varchar_narrowing_value_too_long", assessment.AnalysisCode);
        Assert.Equal("data_blocked", assessment.DecisionCode);
        Assert.Same(report, exception.Report);
        Assert.DoesNotContain(privateValue, exception.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(
            assessment.Differences,
            difference => difference.Expected.Contains(privateValue, StringComparison.Ordinal)
                || difference.Actual.Contains(privateValue, StringComparison.Ordinal));

        Assert.Equal(
            40,
            await ScalarIntAsync(
                connectionString,
                """
                SELECT CHARACTER_MAXIMUM_LENGTH
                FROM INFORMATION_SCHEMA.COLUMNS
                WHERE TABLE_SCHEMA = DATABASE()
                AND TABLE_NAME = 'varchar_narrowing_blocked'
                AND COLUMN_NAME = 'value';
                """,
                cancellationToken: CancellationToken.None));
    }

    /// <summary>Rechecks narrowing data after preflight and before target mutation.</summary>
    [Fact]
    public async Task VarcharNarrowing_RechecksDataImmediatelyBeforeMutation()
    {
        // Arrange
        const string concurrentValue = "arrived-after-preflight";

        var connectionString = await CreateDatabaseAsync(CancellationToken.None);
        await ExecuteSqlAsync(
            connectionString,
            """
            CREATE TABLE `varchar_narrowing_race` (`id` int NOT NULL, `value` varchar(40)
            NULL,
            PRIMARY KEY (`id`)) ENGINE=InnoDB DEFAULT CHARACTER SET utf8mb4 COLLATE
            utf8mb4_unicode_ci; INSERT INTO `varchar_narrowing_race` (`id`,
            `value`) VALUES (1, 'fits');
            """,
            cancellationToken: CancellationToken.None);

        await using var context = CreateContext(connectionString);
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.EnsureColumn(
            "varchar_narrowing_race",
            new ExpectedColumnDefinition(
                "value",
                typeof(string),
                isNullable: true,
                storeType: "varchar(5)",
                maxLength: 5),
            SafeMigrationPolicy.RepairIfSafe);

        // Act
        var preflight = await context
            .GetService<ISafeMigrationRunner>()
            .AnalyzeAsync(
                context,
                builder.Operations,
                new SafeMigrationRunOptions("varchar-narrowing-race"),
                CancellationToken.None);

        await ExecuteSqlAsync(
            connectionString,
            $"INSERT INTO `varchar_narrowing_race` (`id`, `value`) VALUES (2, '{concurrentValue}');",
            cancellationToken: CancellationToken.None);

        var exception = await AssertOwnedGuardFailureAsync(
            operationToken =>
                ExecuteOperationsAsync(context, builder.Operations, operationToken),
            cancellationToken: CancellationToken.None);

        var preservedMaximumLength = await ScalarIntAsync(
            connectionString,
            """
            SELECT CHARACTER_MAXIMUM_LENGTH
            FROM INFORMATION_SCHEMA.COLUMNS
            WHERE TABLE_SCHEMA = DATABASE()
            AND TABLE_NAME = 'varchar_narrowing_race'
            AND COLUMN_NAME = 'value';
            """,
            cancellationToken: CancellationToken.None);

        var preservedConcurrentRows = await ScalarIntAsync(
            connectionString,
            $"SELECT COUNT(*) FROM `varchar_narrowing_race` WHERE `value` = '{concurrentValue}';",
            cancellationToken: CancellationToken.None);

        // Assert
        Assert.Equal(SafeMigrationReportStatus.Ready, preflight.Status);

        Assert.Contains("doka_sm_data_blocked", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(40, preservedMaximumLength);

        Assert.Equal(1, preservedConcurrentRows);
    }

    /// <summary>
    /// Preserves the native command-timeout identity and the original column width after an interrupted proof.
    /// </summary>
    [Fact]
    public async Task VarcharNarrowing_PropagatesProbeCommandTimeoutWithoutMutation()
    {
        // Arrange
        var connectionString = await CreateDatabaseAsync(CancellationToken.None);
        await ExecuteSqlAsync(
            connectionString,
            """
            CREATE TABLE `varchar_narrowing_timeout` (`id` int NOT NULL, `value` varchar(40)
            NULL,
            PRIMARY KEY (`id`)) ENGINE=InnoDB DEFAULT CHARACTER SET utf8mb4 COLLATE
            utf8mb4_unicode_ci; INSERT INTO `varchar_narrowing_timeout` (`id`,
            `value`) VALUES (1, 'fits');
            """,
            cancellationToken: CancellationToken.None);

        await using var blocker = new MySqlConnection(connectionString);
        await blocker.OpenAsync(CancellationToken.None);
        await using (var lockCommand = blocker.CreateCommand())
        {
            lockCommand.CommandText = "LOCK TABLES `varchar_narrowing_timeout` WRITE;";

            _ = await lockCommand.ExecuteNonQueryAsync(CancellationToken.None);
        }

        await using var context = CreateContext(connectionString);
        context.Database.SetCommandTimeout(1);
        var builder = BuildVarcharNarrowingOperation(
            context.Database.ProviderName!,
            "varchar_narrowing_timeout");

        // Act
        var exception = await Record.ExceptionAsync(() => context
            .GetService<ISafeMigrationRunner>()
            .AnalyzeAsync(
                context,
                builder.Operations,
                new SafeMigrationRunOptions("varchar-narrowing-timeout"),
                CancellationToken.None));

        // Assert
        MySqlCommandTimeoutAssertions.AssertCommandTimeout(exception);
        Assert.Equal(
            40,
            await ScalarIntAsync(
                connectionString,
                """
                SELECT CHARACTER_MAXIMUM_LENGTH
                FROM INFORMATION_SCHEMA.COLUMNS
                WHERE TABLE_SCHEMA = DATABASE()
                AND TABLE_NAME = 'varchar_narrowing_timeout'
                AND COLUMN_NAME = 'value';
                """,
                cancellationToken: CancellationToken.None));
    }

    /// <summary>Cancels a natively dispatched narrowing proof and leaves the original column width unchanged.</summary>
    [Fact]
    public async Task VarcharNarrowing_PropagatesProbeCancellationWithoutMutation()
    {
        // Arrange
        var connectionString = await CreateDatabaseAsync(CancellationToken.None);
        await ExecuteSqlAsync(
            connectionString,
            """
            CREATE TABLE `varchar_narrowing_cancellation` (`id` int NOT NULL, `value`
            varchar(40) NULL,
            PRIMARY KEY (`id`)) ENGINE=InnoDB DEFAULT CHARACTER SET utf8mb4 COLLATE
            utf8mb4_unicode_ci; INSERT INTO `varchar_narrowing_cancellation` (`id`,
            `value`) VALUES (1, 'fits');
            """,
            cancellationToken: CancellationToken.None);

        await using var blocker = new MySqlConnection(connectionString);
        await blocker.OpenAsync(CancellationToken.None);
        await using (var lockCommand = blocker.CreateCommand())
        {
            lockCommand.CommandText = "LOCK TABLES `varchar_narrowing_cancellation` WRITE;";

            _ = await lockCommand.ExecuteNonQueryAsync(CancellationToken.None);
        }

        await using var context = CreateContext(connectionString);
        await context.Database.OpenConnectionAsync(CancellationToken.None);
        var builder = BuildVarcharNarrowingOperation(
            context.Database.ProviderName!,
            "varchar_narrowing_cancellation");

        using var cancellation = new CancellationTokenSource();

        // Act
        var analysis = Record

            // WHY: CancelWhenDispatchedAsync drains this operation before its context and token source are disposed.
            // ReSharper disable once AccessToDisposedClosure
            .ExceptionAsync(() => context
                .GetService<ISafeMigrationRunner>()
                .AnalyzeAsync(

                    // WHY: CancelWhenDispatchedAsync drains this operation before context and token source disposal.
                    // ReSharper disable once AccessToDisposedClosure
                    context,
                    builder.Operations,
                    new SafeMigrationRunOptions("varchar-narrowing-cancellation"),

                    // WHY: CancelWhenDispatchedAsync drains this operation before context and token source disposal.
                    // ReSharper disable once AccessToDisposedClosure
                    cancellation.Token))
            .AsTask();

        var exception = await MySqlNativeCancellationCheckpoint.CancelWhenDispatchedAsync(
            connectionString,
            ((MySqlConnection)context.Database.GetDbConnection()).ServerThread,
            "FROM `varchar_narrowing_cancellation`",
            cancellation,
            analysis,
            CancellationToken.None);

        // Assert
        Assert.IsType<OperationCanceledException>(exception, exactMatch: false);
        Assert.Equal(
            40,
            await ScalarIntAsync(
                connectionString,
                """
                SELECT CHARACTER_MAXIMUM_LENGTH
                FROM INFORMATION_SCHEMA.COLUMNS
                WHERE TABLE_SCHEMA = DATABASE()
                AND TABLE_NAME = 'varchar_narrowing_cancellation'
                AND COLUMN_NAME = 'value';
                """,
                cancellationToken: CancellationToken.None));
    }

    /// <summary>Rejects narrowing when the live session does not establish strict SQL-mode safety.</summary>
    [Fact]
    public async Task VarcharNarrowing_RejectsRepairWhenStrictSessionModeIsDisabled()
    {
        // Arrange
        var connectionString = await CreateDatabaseAsync(CancellationToken.None);
        await ExecuteSqlAsync(
            connectionString,
            """
            CREATE TABLE `varchar_narrowing_non_strict` (`id` int NOT NULL, `value`
            varchar(40) NULL,
            PRIMARY KEY (`id`)) ENGINE=InnoDB DEFAULT CHARACTER SET utf8mb4 COLLATE
            utf8mb4_unicode_ci; INSERT INTO `varchar_narrowing_non_strict` (`id`,
            `value`) VALUES (1, 'fits');
            """,
            cancellationToken: CancellationToken.None);

        await using var context = CreateContext(connectionString);
        await context.Database.OpenConnectionAsync(CancellationToken.None);
        await using (var command = context
            .Database
            .GetDbConnection()
            .CreateCommand())
        {
            command.CommandText = "SET SESSION sql_mode = '';";

            _ = await command.ExecuteNonQueryAsync(CancellationToken.None);
        }

        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.EnsureColumn(
            "varchar_narrowing_non_strict",
            new ExpectedColumnDefinition(
                "value",
                typeof(string),
                isNullable: true,
                storeType: "varchar(5)",
                maxLength: 5),
            SafeMigrationPolicy.RepairIfSafe);

        // Act
        var report = await context
            .GetService<ISafeMigrationRunner>()
            .AnalyzeAsync(
                context,
                builder.Operations,
                new SafeMigrationRunOptions("varchar-narrowing-non-strict"),
                CancellationToken.None);

        // Assert
        var assessment = Assert.Single(report.Assessments);

        Assert.Equal(SafeMigrationReportStatus.Blocked, report.Status);
        Assert.Equal(SafeMigrationObservedState.Different, assessment.ObservedState);
        Assert.Equal(SafeMigrationAction.RejectDifferent, assessment.Action);
        Assert.Equal(SafeMigrationOperationalImpact.NotApplicable, assessment.OperationalImpact);
        Assert.Equal(
            40,
            await ScalarIntAsync(
                connectionString,
                """
                SELECT CHARACTER_MAXIMUM_LENGTH
                FROM INFORMATION_SCHEMA.COLUMNS
                WHERE TABLE_SCHEMA = DATABASE()
                AND TABLE_NAME = 'varchar_narrowing_non_strict'
                AND COLUMN_NAME = 'value';
                """,
                cancellationToken: CancellationToken.None));
    }

    /// <summary>Preserves the complete supported Boolean domain through bit-to-tinyint repair and replay.</summary>
    [Fact]
    public async Task BooleanBitToTinyInt_PreservesTheCompleteValueDomainAndReplaysAsNoOp()
    {
        // Arrange
        var connectionString = await CreateDatabaseAsync(CancellationToken.None);
        await ExecuteSqlAsync(
            connectionString,
            """
            CREATE TABLE `boolean_repairs` (`id` int NOT NULL, `required_value` bit(1)
            NOT NULL DEFAULT b'0',
            `true_value` bit(1) NOT NULL DEFAULT b'1', `nullable_value` bit(1) NULL
            DEFAULT NULL,
            PRIMARY KEY (`id`), INDEX `ix_boolean_repairs_required` (`required_value`))
            ENGINE=InnoDB; INSERT INTO `boolean_repairs` (`id`,
            `required_value`, `true_value`, `nullable_value`) VALUES (1, b'0', b'1',
            NULL), (2, b'1', b'1', b'0'), (3, b'1', b'1', b'1');
            """,
            cancellationToken: CancellationToken.None);

        await using var context = CreateContext(connectionString);
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.EnsureColumn(
            "boolean_repairs",
            new ExpectedColumnDefinition(
                "required_value",
                typeof(bool),
                isNullable: false,
                storeType: "tinyint(1)",
                defaultValue: SafeMigrationDefaultValue.Literal(false)),
            SafeMigrationPolicy.RepairIfSafe);

        builder.EnsureColumn(
            "boolean_repairs",
            new ExpectedColumnDefinition(
                "true_value",
                typeof(bool),
                isNullable: false,
                storeType: "tinyint(1)",
                defaultValue: SafeMigrationDefaultValue.Literal(true)),
            SafeMigrationPolicy.RepairIfSafe);

        builder.EnsureColumn(
            "boolean_repairs",
            new ExpectedColumnDefinition(
                "nullable_value",
                typeof(bool),
                isNullable: true,
                storeType: "tinyint(1)"),
            SafeMigrationPolicy.RepairIfSafe);

        var runner = context.GetService<ISafeMigrationRunner>();

        // Act
        var preflight = await runner.AnalyzeAsync(
            context,
            builder.Operations,
            new SafeMigrationRunOptions("boolean-repair"),
            CancellationToken.None);

        await ExecuteOperationsAsync(context, builder.Operations, CancellationToken.None);

        var postflight = await runner.VerifyAsync(
            context,
            builder.Operations,
            new SafeMigrationRunOptions("boolean-repair"),
            CancellationToken.None);

        var replay = await runner.AnalyzeAsync(
            context,
            builder.Operations,
            new SafeMigrationRunOptions("boolean-repair-replay"),
            CancellationToken.None);

        var preservedDomainRows = await ScalarIntAsync(
            connectionString,
            """
            SELECT COUNT(*) FROM `boolean_repairs`
            WHERE (`id` = 1 AND `required_value` = 0
            AND `true_value` = 1 AND `nullable_value` IS NULL)
            OR (`id` = 2 AND `required_value` = 1
            AND `true_value` = 1 AND `nullable_value` = 0)
            OR (`id` = 3 AND `required_value` = 1
            AND `true_value` = 1 AND `nullable_value` = 1);
            """,
            cancellationToken: CancellationToken.None);

        var preservedIndexCount = await ScalarIntAsync(
            connectionString,
            """
            SELECT COUNT(*) FROM INFORMATION_SCHEMA.STATISTICS
            WHERE TABLE_SCHEMA = DATABASE()
            AND TABLE_NAME = 'boolean_repairs'
            AND INDEX_NAME = 'ix_boolean_repairs_required';
            """,
            cancellationToken: CancellationToken.None);

        // Assert
        Assert.Equal(SafeMigrationReportStatus.Ready, preflight.Status);
        Assert.All(
            preflight.Assessments,
            static assessment => Assert.Equal(SafeMigrationAction.Repair, assessment.Action));

        Assert.All(
            preflight.Assessments,
            static assessment =>
                Assert.Equal(SafeMigrationOperationalImpact.TableRewritePossible, assessment.OperationalImpact));

        Assert.Equal(SafeMigrationReportStatus.Ready, postflight.Status);
        Assert.All(replay.Assessments, static assessment => Assert.Equal(SafeMigrationAction.NoOp, assessment.Action));
        Assert.Equal(3, preservedDomainRows);

        Assert.Equal(1, preservedIndexCount);
    }

    /// <summary>Rejects Boolean repair with unsupported expression defaults or foreign-key dependencies.</summary>
    [Fact]
    public async Task BooleanRepair_RejectsExpressionDefaultsAndForeignKeyDependencies()
    {
        // Arrange
        var connectionString = await CreateDatabaseAsync(CancellationToken.None);
        await ExecuteSqlAsync(
            connectionString,
            """
            CREATE TABLE `boolean_default_blocked` (`value` bit(1) NULL DEFAULT (0 +
            0)) ENGINE=InnoDB; CREATE TABLE `boolean_parent` (`value` bit(1) NOT NULL,
            PRIMARY KEY (`value`)) ENGINE=InnoDB; CREATE TABLE `boolean_child` (`id`
            int NOT NULL,
            `parent_value` bit(1) NOT NULL, PRIMARY KEY (`id`), INDEX `ix_boolean_child_parent`
            (`parent_value`),
            CONSTRAINT `fk_boolean_child_parent` FOREIGN KEY (`parent_value`) REFERENCES
            `boolean_parent` (`value`)) ENGINE=InnoDB;
            """,
            cancellationToken: CancellationToken.None);

        await using var context = CreateContext(connectionString);
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.EnsureColumn(
            "boolean_default_blocked",
            new ExpectedColumnDefinition(
                "value",
                typeof(bool),
                isNullable: true,
                storeType: "tinyint(1)"),
            SafeMigrationPolicy.RepairIfSafe);

        builder.EnsureColumn(
            "boolean_parent",
            new ExpectedColumnDefinition(
                "value",
                typeof(bool),
                isNullable: false,
                storeType: "tinyint(1)"),
            SafeMigrationPolicy.RepairIfSafe);

        // Act
        var report = await context
            .GetService<ISafeMigrationRunner>()
            .AnalyzeAsync(
                context,
                builder.Operations,
                new SafeMigrationRunOptions("boolean-contract-blocked"),
                CancellationToken.None);

        // Assert
        Assert.Equal(SafeMigrationReportStatus.Blocked, report.Status);
        Assert.All(
            report.Assessments,
            static assessment =>
            {
                Assert.Equal(SafeMigrationObservedState.Different, assessment.ObservedState);
                Assert.Equal(SafeMigrationAction.RejectDifferent, assessment.Action);
                Assert.Equal(SafeMigrationOperationalImpact.NotApplicable, assessment.OperationalImpact);
            });

        Assert.Equal(
            "bit(1)",
            await ScalarStringAsync(
                connectionString,
                """
                SELECT LOWER(COLUMN_TYPE) FROM INFORMATION_SCHEMA.COLUMNS
                WHERE TABLE_SCHEMA = DATABASE()
                AND TABLE_NAME = 'boolean_default_blocked'
                AND COLUMN_NAME = 'value';
                """,
                cancellationToken: CancellationToken.None));

        Assert.Equal(
            "bit(1)",
            await ScalarStringAsync(
                connectionString,
                """
                SELECT LOWER(COLUMN_TYPE) FROM INFORMATION_SCHEMA.COLUMNS
                WHERE TABLE_SCHEMA = DATABASE()
                AND TABLE_NAME = 'boolean_parent'
                AND COLUMN_NAME = 'value';
                """,
                cancellationToken: CancellationToken.None));
    }

    /// <summary>Keeps neighboring Boolean conversions outside the accepted lossless transition set.</summary>
    /// <param name="liveStoreType">The independently observed source store type.</param>
    /// <param name="targetClrType">The CLR domain required by the target physical column.</param>
    /// <param name="targetStoreType">The authored physical store type after the accepted transition.</param>
    [Theory]
    [InlineData("bit(2)", typeof(bool), "tinyint(1)")]
    [InlineData("bit(8)", typeof(bool), "tinyint(1)")]
    [InlineData("bit(64)", typeof(bool), "tinyint(1)")]
    [InlineData("bit(1)", typeof(int), "tinyint(1)")]
    [InlineData("tinyint(1)", typeof(bool), "bit(1)")]
    public async Task NeighboringBooleanTransitions_RemainBlocked(
        string liveStoreType,
        Type targetClrType,
        string targetStoreType
    )
    {
        // Arrange
        var connectionString = await CreateDatabaseAsync(CancellationToken.None);
        await ExecuteSqlAsync(
            connectionString,
            $"CREATE TABLE `boolean_repair_blocked` (`value` {liveStoreType} NULL) ENGINE=InnoDB;",
            cancellationToken: CancellationToken.None);

        var originalStoreType = await ScalarStringAsync(
            connectionString,
            """
            SELECT LOWER(COLUMN_TYPE) FROM INFORMATION_SCHEMA.COLUMNS
            WHERE TABLE_SCHEMA = DATABASE()
            AND TABLE_NAME = 'boolean_repair_blocked'
            AND COLUMN_NAME = 'value';
            """,
            cancellationToken: CancellationToken.None);

        await using var context = CreateContext(connectionString);
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.EnsureColumn(
            "boolean_repair_blocked",
            new ExpectedColumnDefinition(
                "value",
                targetClrType,
                isNullable: true,
                storeType: targetStoreType),
            SafeMigrationPolicy.RepairIfSafe);

        // Act
        var report = await context
            .GetService<ISafeMigrationRunner>()
            .AnalyzeAsync(
                context,
                builder.Operations,
                new SafeMigrationRunOptions("boolean-repair-blocked"),
                CancellationToken.None);

        // Assert
        var assessment = Assert.Single(report.Assessments);

        Assert.Equal(SafeMigrationReportStatus.Blocked, report.Status);
        Assert.Equal(SafeMigrationObservedState.Different, assessment.ObservedState);
        Assert.Equal(SafeMigrationAction.RejectDifferent, assessment.Action);
        Assert.Equal(SafeMigrationOperationalImpact.NotApplicable, assessment.OperationalImpact);
        Assert.Equal(
            originalStoreType,
            await ScalarStringAsync(
                connectionString,
                """
                SELECT LOWER(COLUMN_TYPE) FROM INFORMATION_SCHEMA.COLUMNS
                WHERE TABLE_SCHEMA = DATABASE()
                AND TABLE_NAME = 'boolean_repair_blocked'
                AND COLUMN_NAME = 'value';
                """,
                cancellationToken: CancellationToken.None));
    }

    /// <summary>Keeps neighboring string-family conversions outside the accepted lossless transition set.</summary>
    /// <param name="liveStoreType">The independently observed source store type.</param>
    /// <param name="targetStoreType">The authored physical store type after the accepted transition.</param>
    [Theory]
    [InlineData("char(10)", "varchar(20)")]
    [InlineData("varbinary(10)", "varchar(20)")]
    [InlineData("enum('a','b')", "varchar(20)")]
    [InlineData("set('a','b')", "varchar(20)")]
    [InlineData("varchar(10)", "char(20)")]
    [InlineData("char(10)", "text")]
    [InlineData("binary(10)", "text")]
    [InlineData("varbinary(10)", "text")]
    [InlineData("blob", "text")]
    [InlineData("enum('a','b')", "text")]
    [InlineData("set('a','b')", "text")]
    public async Task NeighboringStringFamilyTransitions_RemainBlocked(
        string liveStoreType,
        string targetStoreType
    )
    {
        // Arrange
        var connectionString = await CreateDatabaseAsync(CancellationToken.None);
        await ExecuteSqlAsync(
            connectionString,
            $"CREATE TABLE `string_family_blocked` (`value` {liveStoreType} NULL) ENGINE=InnoDB;",
            cancellationToken: CancellationToken.None);

        var originalStoreType = await ScalarStringAsync(
            connectionString,
            """
            SELECT LOWER(COLUMN_TYPE) FROM INFORMATION_SCHEMA.COLUMNS
            WHERE TABLE_SCHEMA = DATABASE()
            AND TABLE_NAME = 'string_family_blocked'
            AND COLUMN_NAME = 'value';
            """,
            cancellationToken: CancellationToken.None);

        await using var context = CreateContext(connectionString);
        var targetLength = targetStoreType.Contains('(', StringComparison.Ordinal)
            ? 20
            : (int?)null;

        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.EnsureColumn(
            "string_family_blocked",
            new ExpectedColumnDefinition(
                "value",
                typeof(string),
                isNullable: true,
                storeType: targetStoreType,
                maxLength: targetLength,
                isFixedLength: targetStoreType.StartsWith("char", StringComparison.Ordinal)),
            SafeMigrationPolicy.RepairIfSafe);

        // Act
        var report = await context
            .GetService<ISafeMigrationRunner>()
            .AnalyzeAsync(
                context,
                builder.Operations,
                new SafeMigrationRunOptions("string-family-blocked"),
                CancellationToken.None);

        // Assert
        var assessment = Assert.Single(report.Assessments);

        Assert.Equal(SafeMigrationReportStatus.Blocked, report.Status);
        Assert.Equal(SafeMigrationObservedState.Different, assessment.ObservedState);
        Assert.Equal(SafeMigrationAction.RejectDifferent, assessment.Action);
        Assert.Equal(SafeMigrationOperationalImpact.NotApplicable, assessment.OperationalImpact);
        Assert.Equal(
            originalStoreType,
            await ScalarStringAsync(
                connectionString,
                """
                SELECT LOWER(COLUMN_TYPE) FROM INFORMATION_SCHEMA.COLUMNS
                WHERE TABLE_SCHEMA = DATABASE()
                AND TABLE_NAME = 'string_family_blocked'
                AND COLUMN_NAME = 'value';
                """,
                cancellationToken: CancellationToken.None));
    }

    /// <summary>Rejects varchar repair when storage-engine or collation evidence is unsupported or different.</summary>
    [Fact]
    public async Task VarcharRepair_RejectsUnknownStorageEngineAndCollationDrift()
    {
        // Arrange
        var connectionString = await CreateDatabaseAsync(CancellationToken.None);
        await ExecuteSqlAsync(
            connectionString,
            """
            CREATE TABLE `varchar_engine_blocked` (`value` varchar(10) NULL) ENGINE=MyISAM
            DEFAULT CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci; CREATE TABLE `varchar_collation_blocked`
            (`value` varchar(10) NULL) ENGINE=InnoDB DEFAULT CHARACTER SET utf8mb4 COLLATE
            utf8mb4_general_ci;
            """,
            cancellationToken: CancellationToken.None);

        await using var context = CreateContext(connectionString);
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.EnsureColumn(
            "varchar_engine_blocked",
            new ExpectedColumnDefinition(
                "value",
                typeof(string),
                isNullable: true,
                storeType: "varchar(20)",
                maxLength: 20),
            SafeMigrationPolicy.RepairIfSafe);

        builder.EnsureColumn(
            "varchar_collation_blocked",
            new ExpectedColumnDefinition(
                "value",
                typeof(string),
                isNullable: true,
                storeType: "varchar(20)",
                maxLength: 20,
                collation: new SafeMigrationCollationIdentifier("utf8mb4_unicode_ci")),
            SafeMigrationPolicy.RepairIfSafe);

        // Act
        var report = await context
            .GetService<ISafeMigrationRunner>()
            .AnalyzeAsync(
                context,
                builder.Operations,
                new SafeMigrationRunOptions("varchar-physical-contract"),
                CancellationToken.None);

        // Assert
        Assert.Equal(SafeMigrationReportStatus.Blocked, report.Status);
        Assert.All(
            report.Assessments,
            static assessment =>
            {
                Assert.Equal(SafeMigrationObservedState.Different, assessment.ObservedState);
                Assert.Equal(SafeMigrationAction.RejectDifferent, assessment.Action);
                Assert.Equal(SafeMigrationOperationalImpact.NotApplicable, assessment.OperationalImpact);
            });
    }

    /// <summary>Rejects widening whose declared target row exceeds the server row-size limit.</summary>
    [Fact]
    public async Task VarcharWidening_RejectsTargetDeclaredRowAboveServerLimit()
    {
        // Arrange
        const int fillerColumnCount = 12;

        var connectionString = await CreateDatabaseAsync(CancellationToken.None);
        var fillerColumns = string.Join(
            ", ",
            Enumerable
                .Range(0, fillerColumnCount)
                .Select(index => $"`f{index}` varchar(5000) NULL"));

        await ExecuteSqlAsync(
            connectionString,
            $"""
            CREATE TABLE `varchar_row_size_blocked` ({fillerColumns}, `value`
            varchar(10) NULL) ENGINE=InnoDB ROW_FORMAT=DYNAMIC DEFAULT CHARACTER SET
            latin1;
            """,
            cancellationToken: CancellationToken.None);

        await using var context = CreateContext(connectionString);
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.EnsureColumn(
            "varchar_row_size_blocked",
            new ExpectedColumnDefinition(
                "value",
                typeof(string),
                isNullable: true,
                storeType: "varchar(13000)",
                maxLength: 13000),
            SafeMigrationPolicy.RepairIfSafe);

        // Act
        var report = await context
            .GetService<ISafeMigrationRunner>()
            .AnalyzeAsync(
                context,
                builder.Operations,
                new SafeMigrationRunOptions("varchar-row-size-blocked"),
                CancellationToken.None);

        // Assert
        var assessment = Assert.Single(report.Assessments);

        Assert.Equal(SafeMigrationReportStatus.Blocked, report.Status);
        Assert.Equal(SafeMigrationObservedState.Different, assessment.ObservedState);
        Assert.Equal(SafeMigrationAction.RejectDifferent, assessment.Action);
        Assert.Equal(SafeMigrationOperationalImpact.NotApplicable, assessment.OperationalImpact);
        Assert.Equal(
            10,
            await ScalarIntAsync(
                connectionString,
                """
                SELECT CHARACTER_MAXIMUM_LENGTH
                FROM INFORMATION_SCHEMA.COLUMNS
                WHERE TABLE_SCHEMA = DATABASE()
                AND TABLE_NAME = 'varchar_row_size_blocked'
                AND COLUMN_NAME = 'value';
                """,
                cancellationToken: CancellationToken.None));
    }

    /// <summary>Rechecks Boolean catalog shape and nullability immediately before mutation.</summary>
    [Fact]
    public async Task BooleanRepair_RechecksCatalogShapeAndNullabilityBeforeMutation()
    {
        // Arrange
        var connectionString = await CreateDatabaseAsync(CancellationToken.None);
        await ExecuteSqlAsync(
            connectionString,
            """
            CREATE TABLE `boolean_repair_race` (`id` int NOT NULL PRIMARY KEY, `value`
            bit(1) NULL); INSERT INTO `boolean_repair_race` (`id`,
            `value`) VALUES (1, NULL);
            """,
            cancellationToken: CancellationToken.None);

        await using var context = CreateContext(connectionString);
        var tightening = new MigrationBuilder(context.Database.ProviderName!);
        tightening.EnsureColumn(
            "boolean_repair_race",
            new ExpectedColumnDefinition(
                "value",
                typeof(bool),
                isNullable: false,
                storeType: "tinyint(1)",
                defaultValue: SafeMigrationDefaultValue.Literal(false)),
            SafeMigrationPolicy.RepairIfSafe);

        var runner = context.GetService<ISafeMigrationRunner>();

        // Act
        var blocked = await runner.AnalyzeAsync(
            context,
            tightening.Operations,
            new SafeMigrationRunOptions("boolean-null-blocked"),
            CancellationToken.None);

        await ExecuteSqlAsync(
            connectionString,
            "UPDATE `boolean_repair_race` SET `value` = b'0';",
            cancellationToken: CancellationToken.None);

        var preflight = await runner.AnalyzeAsync(
            context,
            tightening.Operations,
            new SafeMigrationRunOptions("boolean-catalog-race"),
            CancellationToken.None);

        await ExecuteSqlAsync(
            connectionString,
            "ALTER TABLE `boolean_repair_race` MODIFY COLUMN `value` bit(2) NULL;",
            cancellationToken: CancellationToken.None);

        var exception = await AssertOwnedGuardFailureAsync(
            operationToken =>
                ExecuteOperationsAsync(context, tightening.Operations, operationToken),
            cancellationToken: CancellationToken.None);

        var preservedColumnType = await ScalarStringAsync(
            connectionString,
            """
            SELECT LOWER(COLUMN_TYPE) FROM INFORMATION_SCHEMA.COLUMNS
            WHERE TABLE_SCHEMA = DATABASE()
            AND TABLE_NAME = 'boolean_repair_race'
            AND COLUMN_NAME = 'value';
            """,
            cancellationToken: CancellationToken.None);

        // Assert
        Assert.Equal(
            SafeMigrationObservedState.DataBlocked,
            Assert.Single(blocked.Assessments)
                .ObservedState);

        Assert.Equal(SafeMigrationReportStatus.Ready, preflight.Status);

        Assert.Contains("doka_sm_different", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("bit(2)", preservedColumnType);
    }

    /// <summary>Measures native server Questions and statement purposes on an isolated analysis connection.</summary>
    /// <param name="connectionString">The unchanged fixture database containing the physical source rows.</param>
    /// <param name="operations">The immutable workload analyzed without executing target DDL.</param>
    /// <returns>The measured native Questions and independently counted safety and row-probe purposes.</returns>
    /// <param name="cancellationToken">The caller's operation cancellation.</param>
    private async Task<ProviderAnalysisQueries> CountProviderAnalysisQueriesAsync(
        string connectionString,
        IReadOnlyList<MigrationOperation> operations,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();

        await using var context = CreateContext(connectionString);
        await using var connection = new CatalogClassificationCountingConnection(
            new MySqlConnection(connectionString),
            nativeBatch: true);

        context.Database.SetDbConnection(connection);
        var safeOperations = operations
            .Cast<SafeMigrationOperation>()

            // WHY: Retain this explicit materialization/copy path and its collection lowering.
            // ReSharper disable once UseCollectionExpression
            .ToArray();

        var questionsBefore = await ReadSessionQuestionsAsync(context, cancellationToken: cancellationToken);

        _ = await context
            .GetService<ISafeMigrationProviderAnalyzer>()
            .AnalyzeAsync(context, safeOperations, cancellationToken);

        var questionsAfter = await ReadSessionQuestionsAsync(context, cancellationToken: cancellationToken);

        return new ProviderAnalysisQueries(
            questionsAfter - questionsBefore,
            connection.NarrowingDataStatementCount + connection.NativeNarrowingStatementCount,
            connection.RequiredAddSessionStatementCount,
            connection.RequiredAddOwnerEngineStatementCount,
            connection.RequiredAddStatusStatementCount,
            connection.ColumnDependencyStatementCount);
    }
}

public abstract partial class MySqlSafeMigrationIntegrationTests
{
    /// <summary>Retains measured counts only, without storing submitted SQL or provider row values.</summary>
    private protected readonly record struct ProviderAnalysisQueries(
        int Questions,
        int RowProbeStatements,
        int RequiredAddSessionStatements,
        int RequiredAddOwnerEngineStatements,
        int RequiredAddStatusStatements,
        int ColumnDependencyStatements
    );
}

public sealed partial class MySqlColumnsLosslessRepairIntegrationTests
{
    /// <summary>Performs the read session questions test operation with explicit cancellation.</summary>
    /// <param name="context">The context for this operation.</param>
    /// <param name="cancellationToken">The caller's operation cancellation.</param>
    private static async Task<int> ReadSessionQuestionsAsync(
        DbContext context,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();

        var connection = context.Database.GetDbConnection();
        if (connection.State != ConnectionState.Open)
        {
            await connection.OpenAsync(cancellationToken);
        }

        await using var command = connection.CreateCommand();
        command.CommandText = "SHOW SESSION STATUS LIKE 'Questions';";

        // WHY: SHOW SESSION STATUS is supported by both MySQL and MariaDB,
        // whereas MySQL 8.4 does not expose INFORMATION_SCHEMA.SESSION_STATUS.
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            throw new InvalidOperationException(
                "The server did not return the session Questions status variable.");
        }

        return Convert.ToInt32(reader.GetValue(1), CultureInfo.InvariantCulture);
    }

    private static MigrationBuilder BuildVarcharNarrowingOperation(
        string providerName,
        string table
    )
    {
        var builder = new MigrationBuilder(providerName);
        builder.EnsureColumn(
            table,
            new ExpectedColumnDefinition(
                "value",
                typeof(string),
                isNullable: true,
                storeType: "varchar(5)",
                maxLength: 5),
            SafeMigrationPolicy.RepairIfSafe);

        return builder;
    }
}
