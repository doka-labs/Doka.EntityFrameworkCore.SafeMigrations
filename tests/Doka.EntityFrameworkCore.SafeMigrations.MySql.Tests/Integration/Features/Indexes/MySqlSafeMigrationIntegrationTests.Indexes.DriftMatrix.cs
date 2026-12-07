namespace Doka.EntityFrameworkCore.SafeMigrations.MySql.Tests;

/// <summary>Exercises the IndexesDriftMatrix migration contracts in an independent class collection.</summary>
public sealed class MySqlIndexesDriftMatrixIntegrationTests : MySqlSafeMigrationIntegrationTests
{
    /// <summary>Uses the assembly-owned engine while retaining per-test database ownership.</summary>
    /// <param name="fixture">The initialized shared native engine.</param>
    public MySqlIndexesDriftMatrixIntegrationTests(
        MySqlEngineContainerFixture fixture
    ) : base(fixture) { }

    /// <summary>
    /// Accepts an independently equivalent index alias as matching rather than creating a duplicate index.
    /// </summary>
    [Fact]
    public async Task EquivalentIndexWithDifferentName_IsAnIdempotentNoOp()
    {
        // Arrange
        var connectionString = await CreateDatabaseAsync(CancellationToken.None);
        await ExecuteSqlAsync(
            connectionString,
            """
            CREATE TABLE `index_identity` (`code` int NOT NULL, `tenant_id` int NOT
            NULL,
            INDEX `ix_index_identity_legacy_a` (`code`, `tenant_id`), INDEX `ix_index_identity_legacy_b`
            (`code`,
            `tenant_id`));
            """,
            cancellationToken: CancellationToken.None);

        await using var context = CreateContext(connectionString);
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        _ = builder.EnsureTable(
            new ExpectedTableDefinition(
                "index_identity",
                [
                    new ExpectedColumnDefinition("code", typeof(int), isNullable: false, storeType: "int"),
                    new ExpectedColumnDefinition("tenant_id", typeof(int), isNullable: false, storeType: "int"),
                ]),
            SafeMigrationTableMode.ConvergenceContainer,
            SafeMigrationPolicy.ThrowIfDifferent);

        builder.CreateIndexIfNotExists(
            "ix_index_identity_expected",
            "index_identity",
            ["code", "tenant_id"]);

        // Act
        var report = await context
            .GetService<ISafeMigrationRunner>()
            .AnalyzeAsync(
                context,
                builder.Operations,
                new SafeMigrationRunOptions("index-identity"),
                CancellationToken.None);

        await ExecuteOperationsAsync(context, builder.Operations, CancellationToken.None);
        await ExecuteOperationsAsync(context, builder.Operations, CancellationToken.None);

        // Assert
        Assert.Equal(SafeMigrationReportStatus.Ready, report.Status);
        Assert.All(
            report.Assessments,
            assessment =>
            {
                Assert.Equal(SafeMigrationObservedState.Matching, assessment.ObservedState);
                Assert.Equal(SafeMigrationAction.NoOp, assessment.Action);
            });

        Assert.Empty(report.UnexpectedObjects);
        Assert.Equal(
            2,
            await ScalarIntAsync(
                connectionString,
                """
                SELECT COUNT(DISTINCT INDEX_NAME)
                FROM INFORMATION_SCHEMA.STATISTICS
                WHERE TABLE_SCHEMA = DATABASE()
                AND TABLE_NAME = 'index_identity'
                AND INDEX_NAME IN ('ix_index_identity_legacy_a', 'ix_index_identity_legacy_b',
                'ix_index_identity_expected');
                """,
                cancellationToken: CancellationToken.None));
    }

    /// <summary>Does not confuse a differently shaped alias with an existing target index.</summary>
    [Fact]
    public async Task DifferentlyNamedIndexWithDifferentShape_RemainsApplicable()
    {
        // Arrange
        var connectionString = await CreateDatabaseAsync(CancellationToken.None);
        await ExecuteSqlAsync(
            connectionString,
            """
            CREATE TABLE `index_nonidentity` (`code` int NOT NULL, `alternate_code`
            int NOT NULL,
            INDEX `ix_index_nonidentity_legacy` (`code`));
            """,
            cancellationToken: CancellationToken.None);

        await using var context = CreateContext(connectionString);
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.CreateIndexIfNotExists(
            "ix_index_nonidentity_expected",
            "index_nonidentity",
            ["alternate_code"]);

        // Act
        var preflight = await context
            .GetService<ISafeMigrationRunner>()
            .AnalyzeAsync(
                context,
                builder.Operations,
                new SafeMigrationRunOptions("index-nonidentity"),
                CancellationToken.None);

        await ExecuteOperationsAsync(context, builder.Operations, CancellationToken.None);
        await ExecuteOperationsAsync(context, builder.Operations, CancellationToken.None);

        var postflight = await context
            .GetService<ISafeMigrationRunner>()
            .AnalyzeAsync(
                context,
                builder.Operations,
                new SafeMigrationRunOptions("index-nonidentity-post"),
                CancellationToken.None);

        // Assert
        var assessment = Assert.Single(preflight.Assessments);

        Assert.Equal(SafeMigrationReportStatus.Ready, preflight.Status);
        Assert.Equal(SafeMigrationObservedState.Missing, assessment.ObservedState);
        Assert.Equal(SafeMigrationAction.Apply, assessment.Action);
        Assert.Equal(SafeMigrationReportStatus.Ready, postflight.Status);
        Assert.Equal(
            SafeMigrationAction.NoOp,
            Assert.Single(postflight.Assessments)
                .Action);
    }

    /// <summary>Rejects visibility drift on the exact expected index before native DDL.</summary>
    [Fact]
    public async Task InvisibleOrIgnoredIndexWithExpectedName_IsRejectedBeforeDdl()
    {
        // Arrange
        var connectionString = await CreateDatabaseAsync(CancellationToken.None);
        var visibility = Fixture.IsMariaDb
            ? "IGNORED"
            : "INVISIBLE";

        await ExecuteSqlAsync(
            connectionString,
            $"""
            CREATE TABLE `index_visibility_drift` (`code` int NOT NULL);CREATE INDEX
            `ix_index_visibility_drift` ON `index_visibility_drift` (`code`) {visibility};
            """,
            cancellationToken: CancellationToken.None);

        await using var context = CreateContext(connectionString);
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.CreateIndexIfNotExists(
            "ix_index_visibility_drift",
            "index_visibility_drift",
            ["code"]);

        // Act
        var report = await context
            .GetService<ISafeMigrationRunner>()
            .AnalyzeAsync(
                context,
                builder.Operations,
                new SafeMigrationRunOptions("index-visibility-drift"),
                CancellationToken.None);

        var exception = await AssertOwnedGuardFailureAsync(
            operationToken =>
                ExecuteOperationsAsync(context, builder.Operations, operationToken),
            cancellationToken: CancellationToken.None);

        // Assert
        var assessment = Assert.Single(report.Assessments);

        Assert.Equal(SafeMigrationReportStatus.Blocked, report.Status);
        Assert.Equal(SafeMigrationObservedState.Different, assessment.ObservedState);
        Assert.Equal(SafeMigrationAction.RejectDifferent, assessment.Action);
        Assert.Contains("doka_sm_different", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Does not allow an invisible or ignored alias to satisfy a required visible index.</summary>
    [Fact]
    public async Task DifferentlyNamedInvisibleOrIgnoredIndex_DoesNotBlockVisibleIndex()
    {
        // Arrange
        var connectionString = await CreateDatabaseAsync(CancellationToken.None);
        var visibility = Fixture.IsMariaDb
            ? "IGNORED"
            : "INVISIBLE";

        await ExecuteSqlAsync(
            connectionString,
            $"""
            CREATE TABLE `index_visibility_identity` (`code` int NOT NULL);CREATE INDEX
            `ix_index_visibility_legacy` ON `index_visibility_identity` (`code`) {visibility};
            """,
            cancellationToken: CancellationToken.None);

        await using var context = CreateContext(connectionString);
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.CreateIndexIfNotExists(
            "ix_index_visibility_expected",
            "index_visibility_identity",
            ["code"]);

        // Act
        var preflight = await context
            .GetService<ISafeMigrationRunner>()
            .AnalyzeAsync(
                context,
                builder.Operations,
                new SafeMigrationRunOptions("index-visibility-identity"),
                CancellationToken.None);

        await ExecuteOperationsAsync(context, builder.Operations, CancellationToken.None);
        await ExecuteOperationsAsync(context, builder.Operations, CancellationToken.None);

        var postflight = await context
            .GetService<ISafeMigrationRunner>()
            .AnalyzeAsync(
                context,
                builder.Operations,
                new SafeMigrationRunOptions("index-visibility-post"),
                CancellationToken.None);

        // Assert
        var preflightAssessment = Assert.Single(preflight.Assessments);
        var postflightAssessment = Assert.Single(postflight.Assessments);

        Assert.Equal(SafeMigrationReportStatus.Ready, preflight.Status);
        Assert.Equal(SafeMigrationObservedState.Missing, preflightAssessment.ObservedState);
        Assert.Equal(SafeMigrationAction.Apply, preflightAssessment.Action);
        Assert.Equal(SafeMigrationReportStatus.Ready, postflight.Status);
        Assert.Equal(SafeMigrationObservedState.Matching, postflightAssessment.ObservedState);
        Assert.Equal(SafeMigrationAction.NoOp, postflightAssessment.Action);
    }

    /// <summary>Rejects a full-width key whose declared domain exceeds the native index budget.</summary>
    [Fact]
    public async Task OverlongUnprefixedIndex_IsRejectedBeforeDdl()
    {
        // Arrange
        var connectionString = await CreateDatabaseAsync(CancellationToken.None);
        await ExecuteSqlAsync(
            connectionString,
            """
            CREATE TABLE `overlong_index` (`id` int NOT NULL, `property` varchar(800)
            CHARACTER SET utf8mb4 NOT NULL,
            PRIMARY KEY (`id`)); INSERT INTO `overlong_index` VALUES (1, 'preserved');
            """,
            cancellationToken: CancellationToken.None);

        await using var context = CreateContext(connectionString);
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.CreateIndexIfNotExists("ix_overlong_property", "overlong_index", ["property"]);

        // Act
        var report = await context
            .GetService<ISafeMigrationRunner>()
            .AnalyzeAsync(
                context,
                builder.Operations,
                new SafeMigrationRunOptions("overlong-index"),
                CancellationToken.None);

        var exception = await AssertOwnedGuardFailureAsync(
            operationToken =>
                ExecuteOperationsAsync(context, builder.Operations, operationToken),
            cancellationToken: CancellationToken.None);

        // Assert
        var assessment = Assert.Single(report.Assessments);

        Assert.Equal(SafeMigrationReportStatus.Blocked, report.Status);
        Assert.Equal(SafeMigrationObservedState.Unsupported, assessment.ObservedState);
        Assert.Equal(SafeMigrationAction.RejectUnsupported, assessment.Action);
        Assert.Equal("index_prefix_required_for_key_limit", assessment.Code);
        Assert.Contains("doka_sm_unsupported", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(
            0,
            await ScalarIntAsync(
                connectionString,
                """
                SELECT COUNT(*) FROM INFORMATION_SCHEMA.STATISTICS
                WHERE TABLE_SCHEMA = DATABASE()
                AND TABLE_NAME = 'overlong_index'
                AND INDEX_NAME = 'ix_overlong_property';
                """,
                cancellationToken: CancellationToken.None));

        Assert.Equal(
            1,
            await ScalarIntAsync(
                connectionString,
                "SELECT COUNT(*) FROM `overlong_index`;",
                cancellationToken: CancellationToken.None));
    }

    /// <summary>Rejects a key one character beyond the physical limit with the stable prefix-required reason.</summary>
    [Fact]
    public async Task OneCharacterOverFullKeyLimit_IsRejectedBeforeDdl()
    {
        // Arrange
        var connectionString = await CreateDatabaseAsync(CancellationToken.None);
        await ExecuteSqlAsync(
            connectionString,
            "CREATE TABLE `one_over_index` ("
            + "`value` varchar(769) CHARACTER SET utf8mb4 NOT NULL);",
            cancellationToken: CancellationToken.None);

        await using var context = CreateContext(connectionString);
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.CreateIndexIfNotExists("ix_one_over_value", "one_over_index", ["value"]);

        // Act
        var report = await context
            .GetService<ISafeMigrationRunner>()
            .AnalyzeAsync(
                context,
                builder.Operations,
                new SafeMigrationRunOptions("one-over-index"),
                CancellationToken.None);

        var exception = await AssertOwnedGuardFailureAsync(
            operationToken =>
                ExecuteOperationsAsync(context, builder.Operations, operationToken),
            cancellationToken: CancellationToken.None);

        // Assert
        var assessment = Assert.Single(report.Assessments);

        Assert.Equal(SafeMigrationObservedState.Unsupported, assessment.ObservedState);
        Assert.Equal("index_prefix_required_for_key_limit", assessment.Code);
        Assert.Contains("doka_sm_unsupported", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(
            0,
            await ScalarIntAsync(
                connectionString,
                """
                SELECT COUNT(*) FROM INFORMATION_SCHEMA.STATISTICS
                WHERE TABLE_SCHEMA = DATABASE()
                AND TABLE_NAME = 'one_over_index'
                AND INDEX_NAME = 'ix_one_over_value';
                """,
                cancellationToken: CancellationToken.None));
    }

    /// <summary>Preserves composite prefix and single-byte key values at the exact native budget boundary.</summary>
    [Fact]
    public async Task CompositePrefixesAndSingleByteFullKey_ConvergeAtTheExactLimit()
    {
        // Arrange
        var connectionString = await CreateDatabaseAsync(CancellationToken.None);
        await ExecuteSqlAsync(
            connectionString,
            """
            CREATE TABLE `encoded_width_indexes` (`latin_value` varchar(800) CHARACTER
            SET latin1 NOT NULL,
            `left_value` varchar(500) CHARACTER SET utf8mb4 NOT NULL, `right_value`
            varchar(500) CHARACTER SET utf8mb4 NOT NULL);
            """,
            cancellationToken: CancellationToken.None);

        await using var context = CreateContext(connectionString);
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.CreateIndexIfNotExists(
            "ix_encoded_latin_full",
            "encoded_width_indexes",
            ["latin_value"]);

        builder.EnsureIndex(
            new ExpectedIndexDefinition(
                "ix_encoded_composite_prefix",
                "encoded_width_indexes",
                [
                    new ExpectedIndexKeyDefinition(column: "left_value", prefixLength: 384),
                    new ExpectedIndexKeyDefinition(column: "right_value", prefixLength: 384),
                ]),
            SafeMigrationPolicy.ThrowIfDifferent);

        // Act
        await ExecuteOperationsAsync(context, builder.Operations, CancellationToken.None);
        await ExecuteOperationsAsync(context, builder.Operations, CancellationToken.None);

        var report = await context
            .GetService<ISafeMigrationRunner>()
            .AnalyzeAsync(
                context,
                builder.Operations,
                new SafeMigrationRunOptions("encoded-width-indexes"),
                CancellationToken.None);

        // Assert
        Assert.Equal(SafeMigrationReportStatus.Ready, report.Status);
        Assert.All(report.Assessments, static assessment => Assert.Equal(SafeMigrationAction.NoOp, assessment.Action));
        Assert.Equal(
            3,
            await ScalarIntAsync(
                connectionString,
                """
                SELECT COUNT(*) FROM INFORMATION_SCHEMA.STATISTICS
                WHERE TABLE_SCHEMA = DATABASE()
                AND TABLE_NAME = 'encoded_width_indexes'
                AND INDEX_NAME IN ('ix_encoded_latin_full', 'ix_encoded_composite_prefix');
                """,
                cancellationToken: CancellationToken.None));
    }

    /// <summary>Rejects composite overflow and invalid scalar prefixes before creating target indexes.</summary>
    /// <param name="variantIndex">The independently exercised invalid key shape.</param>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task CompositeOverLimitAndScalarPrefix_AreRejectedBeforeDdl(
        int variantIndex
    )
    {
        // Arrange
        var connectionString = await CreateDatabaseAsync(CancellationToken.None);
        await ExecuteSqlAsync(
            connectionString,
            """
            CREATE TABLE `invalid_index_shapes` (`left_value` varchar(500) CHARACTER
            SET utf8mb4 NOT NULL,
            `right_value` varchar(500) CHARACTER SET utf8mb4 NOT NULL, `numeric_value`
            int NOT NULL);
            """,
            cancellationToken: CancellationToken.None);

        await using var context = CreateContext(connectionString);
        var definitions = new[]
        {
            new ExpectedIndexDefinition(
                "ix_invalid_composite_width",
                "invalid_index_shapes",
                [
                    new ExpectedIndexKeyDefinition(column: "left_value", prefixLength: 384),
                    new ExpectedIndexKeyDefinition(column: "right_value", prefixLength: 385),
                ]),
            new ExpectedIndexDefinition(
                "ix_invalid_scalar_prefix",
                "invalid_index_shapes",
                [new ExpectedIndexKeyDefinition(column: "numeric_value", prefixLength: 1)]),
        };

        var definition = definitions[variantIndex];
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.EnsureIndex(definition, SafeMigrationPolicy.ThrowIfDifferent);

        // Act
        var report = await context
            .GetService<ISafeMigrationRunner>()
            .AnalyzeAsync(
                context,
                builder.Operations,
                new SafeMigrationRunOptions("invalid-index-shape"),
                CancellationToken.None);

        var exception = await AssertOwnedGuardFailureAsync(
            operationToken =>
                ExecuteOperationsAsync(context, builder.Operations, operationToken),
            cancellationToken: CancellationToken.None);

        // Assert
        var assessment = Assert.Single(report.Assessments);

        Assert.Equal(SafeMigrationObservedState.Unsupported, assessment.ObservedState);
        Assert.Equal("index_prefix_required_for_key_limit", assessment.Code);
        Assert.Contains("doka_sm_unsupported", exception.Message, StringComparison.OrdinalIgnoreCase);

        Assert.Equal(
            0,
            await ScalarIntAsync(
                connectionString,
                """
                SELECT COUNT(*) FROM INFORMATION_SCHEMA.STATISTICS
                WHERE TABLE_SCHEMA = DATABASE()
                AND TABLE_NAME = 'invalid_index_shapes';
                """,
                cancellationToken: CancellationToken.None));
    }

    /// <summary>Installs exact-limit and explicitly prefixed indexes once and treats replay as matching.</summary>
    [Fact]
    public async Task ExactLimitAndExplicitPrefixIndexes_AreAppliedAndIdempotent()
    {
        // Arrange
        var connectionString = await CreateDatabaseAsync(CancellationToken.None);
        await ExecuteSqlAsync(
            connectionString,
            """
            CREATE TABLE `bounded_indexes` (`id` int NOT NULL, `exact_value` varchar(768)
            CHARACTER SET utf8mb4 NOT NULL,
            `wide_value` varchar(800) CHARACTER SET utf8mb4 NOT NULL, PRIMARY KEY (`id`));
            """,
            cancellationToken: CancellationToken.None);

        await using var context = CreateContext(connectionString);
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.CreateIndexIfNotExists("ix_bounded_exact", "bounded_indexes", ["exact_value"]);
        builder.EnsureIndex(
            new ExpectedIndexDefinition(
                "ix_bounded_prefix",
                "bounded_indexes",
                [new ExpectedIndexKeyDefinition(column: "wide_value", prefixLength: 768)]),
            SafeMigrationPolicy.ThrowIfDifferent);

        // Act
        await ExecuteOperationsAsync(context, builder.Operations, CancellationToken.None);
        await ExecuteOperationsAsync(context, builder.Operations, CancellationToken.None);

        var report = await context
            .GetService<ISafeMigrationRunner>()
            .AnalyzeAsync(
                context,
                builder.Operations,
                new SafeMigrationRunOptions("bounded-indexes"),
                CancellationToken.None);

        // Assert
        Assert.Equal(SafeMigrationReportStatus.Ready, report.Status);
        Assert.All(report.Assessments, static assessment => Assert.Equal(SafeMigrationAction.NoOp, assessment.Action));
        Assert.Equal(
            768,
            await ScalarIntAsync(
                connectionString,
                """
                SELECT SUB_PART FROM INFORMATION_SCHEMA.STATISTICS
                WHERE TABLE_SCHEMA = DATABASE()
                AND TABLE_NAME = 'bounded_indexes'
                AND INDEX_NAME = 'ix_bounded_prefix';
                """,
                cancellationToken: CancellationToken.None));
    }

    /// <summary>Uses the smaller compact-row budget instead of authorizing a key with the dynamic-row limit.</summary>
    [Fact]
    public async Task CompactRowFormat_UsesItsSmallerLimitAndAcceptsExplicitPrefix()
    {
        // Arrange
        var connectionString = await CreateDatabaseAsync(CancellationToken.None);
        await ExecuteSqlAsync(
            connectionString,
            "CREATE TABLE `compact_index_limit` ("
            + "`value` varchar(192) CHARACTER SET utf8mb4 NOT NULL) ROW_FORMAT=COMPACT;",
            cancellationToken: CancellationToken.None);

        await using var context = CreateContext(connectionString);
        var fullKey = new MigrationBuilder(context.Database.ProviderName!);
        fullKey.CreateIndexIfNotExists("ix_compact_full", "compact_index_limit", ["value"]);

        // Act
        var blocked = await context
            .GetService<ISafeMigrationRunner>()
            .AnalyzeAsync(
                context,
                fullKey.Operations,
                new SafeMigrationRunOptions("compact-full-key"),
                CancellationToken.None);

        var exception = await AssertOwnedGuardFailureAsync(
            operationToken =>
                ExecuteOperationsAsync(context, fullKey.Operations, operationToken),
            cancellationToken: CancellationToken.None);

        var prefix = new MigrationBuilder(context.Database.ProviderName!);
        prefix.EnsureIndex(
            new ExpectedIndexDefinition(
                "ix_compact_prefix",
                "compact_index_limit",
                [new ExpectedIndexKeyDefinition(column: "value", prefixLength: 191)]),
            SafeMigrationPolicy.ThrowIfDifferent);

        await ExecuteOperationsAsync(context, prefix.Operations, CancellationToken.None);
        await ExecuteOperationsAsync(context, prefix.Operations, CancellationToken.None);

        var ready = await context
            .GetService<ISafeMigrationRunner>()
            .AnalyzeAsync(
                context,
                prefix.Operations,
                new SafeMigrationRunOptions("compact-prefix"),
                CancellationToken.None);

        var storedPrefixLength = await ScalarIntAsync(
            connectionString,
            """
            SELECT SUB_PART FROM INFORMATION_SCHEMA.STATISTICS
            WHERE TABLE_SCHEMA = DATABASE()
            AND TABLE_NAME = 'compact_index_limit'
            AND INDEX_NAME = 'ix_compact_prefix';
            """,
            cancellationToken: CancellationToken.None);

        // Assert
        Assert.Equal(
            "index_prefix_required_for_key_limit",
            Assert.Single(blocked.Assessments)
                .Code);

        Assert.Contains("doka_sm_unsupported", exception.Message, StringComparison.OrdinalIgnoreCase);

        Assert.Equal(SafeMigrationReportStatus.Ready, ready.Status);
        Assert.Equal(
            SafeMigrationAction.NoOp,
            Assert.Single(ready.Assessments)
                .Action);

        Assert.Equal(191, storedPrefixLength);
    }

    /// <summary>
    /// Rejects a prefix longer than its declared column rather than letting native DDL choose a different shape.
    /// </summary>
    [Fact]
    public async Task PrefixBeyondColumnLength_IsRejectedBeforeDdl()
    {
        // Arrange
        var connectionString = await CreateDatabaseAsync(CancellationToken.None);
        await ExecuteSqlAsync(
            connectionString,
            "CREATE TABLE `invalid_prefix` (`value` varchar(80) CHARACTER SET utf8mb4 NOT NULL);",
            cancellationToken: CancellationToken.None);

        await using var context = CreateContext(connectionString);
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.EnsureIndex(
            new ExpectedIndexDefinition(
                "ix_invalid_prefix",
                "invalid_prefix",
                [new ExpectedIndexKeyDefinition(column: "value", prefixLength: 81)]),
            SafeMigrationPolicy.ThrowIfDifferent);

        // Act
        var report = await context
            .GetService<ISafeMigrationRunner>()
            .AnalyzeAsync(
                context,
                builder.Operations,
                new SafeMigrationRunOptions("invalid-prefix"),
                CancellationToken.None);

        // Assert
        var assessment = Assert.Single(report.Assessments);

        Assert.Equal(SafeMigrationObservedState.Unsupported, assessment.ObservedState);
        Assert.Equal("index_prefix_required_for_key_limit", assessment.Code);
        Assert.Equal(
            0,
            await ScalarIntAsync(
                connectionString,
                """
                SELECT COUNT(*) FROM INFORMATION_SCHEMA.STATISTICS
                WHERE TABLE_SCHEMA = DATABASE()
                AND TABLE_NAME = 'invalid_prefix'
                AND INDEX_NAME = 'ix_invalid_prefix';
                """,
                cancellationToken: CancellationToken.None));
    }

    /// <summary>
    /// Identifies each independently observable index-facet difference without accepting neighboring matches.
    /// </summary>
    /// <param name="variantIndex">The independently changed expected index facet.</param>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    public async Task ObservableIndexFacetDrift_IsRejectedOneFieldAtATime(
        int variantIndex
    )
    {
        // Arrange
        var connectionString = await CreateDatabaseAsync(CancellationToken.None);
        await ExecuteSqlAsync(
            connectionString,
            "CREATE TABLE `index_facets` ("
            + "`id` int NOT NULL, `alternate_id` varchar(80) NOT NULL, `value` varchar(80) NULL);",
            cancellationToken: CancellationToken.None);

        await using var context = CreateContext(connectionString);
        var canonical = new ExpectedIndexDefinition(
            "ix_index_facets",
            "index_facets",
            [
                new ExpectedIndexKeyDefinition(
                    column: "value",
                    sortOrder: SafeMigrationIndexSortOrder.Descending,
                    prefixLength: 12),
                new ExpectedIndexKeyDefinition(column: "id"),
            ],
            method: "BTREE");

        var create = new MigrationBuilder(context.Database.ProviderName!);
        create.EnsureIndex(canonical, SafeMigrationPolicy.ThrowIfDifferent);

        // Act
        await ExecuteOperationsAsync(context, create.Operations, CancellationToken.None);
        await ExecuteOperationsAsync(context, create.Operations, CancellationToken.None);

        var variants = new[]
        {
            new ExpectedIndexDefinition(
                canonical.Name,
                canonical.Table,
                canonical.Keys,
                unique: true,
                method: "BTREE"),
            new ExpectedIndexDefinition(
                canonical.Name,
                canonical.Table,
                [
                    new ExpectedIndexKeyDefinition(column: "value", prefixLength: 12),
                    new ExpectedIndexKeyDefinition(column: "id"),
                ],
                method: "HASH"),
            new ExpectedIndexDefinition(
                canonical.Name,
                canonical.Table,
                [
                    new ExpectedIndexKeyDefinition(
                        column: "value",
                        sortOrder: SafeMigrationIndexSortOrder.Descending,
                        prefixLength: 12),
                ],
                method: "BTREE"),
            new ExpectedIndexDefinition(
                canonical.Name,
                canonical.Table,
                [
                    new ExpectedIndexKeyDefinition(column: "id"),
                    new ExpectedIndexKeyDefinition(
                        column: "value",
                        sortOrder: SafeMigrationIndexSortOrder.Descending,
                        prefixLength: 12),
                ],
                method: "BTREE"),
            new ExpectedIndexDefinition(
                canonical.Name,
                canonical.Table,
                [
                    new ExpectedIndexKeyDefinition(
                        column: "alternate_id",
                        sortOrder: SafeMigrationIndexSortOrder.Descending,
                        prefixLength: 12),
                    new ExpectedIndexKeyDefinition(column: "id"),
                ],
                method: "BTREE"),
            new ExpectedIndexDefinition(
                canonical.Name,
                canonical.Table,
                [
                    new ExpectedIndexKeyDefinition(column: "value", prefixLength: 12),
                    new ExpectedIndexKeyDefinition(column: "id"),
                ],
                method: "BTREE"),
            new ExpectedIndexDefinition(
                canonical.Name,
                canonical.Table,
                [
                    new ExpectedIndexKeyDefinition(
                        column: "value",
                        sortOrder: SafeMigrationIndexSortOrder.Descending,
                        prefixLength: 13),
                    new ExpectedIndexKeyDefinition(column: "id"),
                ],
                method: "BTREE"),
        };

        var variant = variants[variantIndex];
        var drift = new MigrationBuilder(context.Database.ProviderName!);
        drift.EnsureIndex(variant, SafeMigrationPolicy.ThrowIfDifferent);

        var report = await context
            .GetService<ISafeMigrationRunner>()
            .AnalyzeAsync(
                context,
                drift.Operations,
                new SafeMigrationRunOptions("index-facet-drift"),
                CancellationToken.None);

        // Assert
        var assessment = Assert.Single(report.Assessments);

        Assert.Equal(SafeMigrationReportStatus.Blocked, report.Status);
        Assert.Equal(SafeMigrationObservedState.Different, assessment.ObservedState);
        Assert.Equal(SafeMigrationAction.RejectDifferent, assessment.Action);
    }

    /// <summary>Rejects unsupported index facets before selecting target DDL.</summary>
    /// <param name="variantIndex">The independently exercised unsupported index facet.</param>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public async Task UnsupportedIndexFacetMatrix_FailsClosedBeforeTargetDdl(
        int variantIndex
    )
    {
        // Arrange
        var connectionString = await CreateDatabaseAsync(CancellationToken.None);
        await ExecuteSqlAsync(
            connectionString,
            "CREATE TABLE `unsupported_index_facets` (`value` varchar(80) NULL);",
            cancellationToken: CancellationToken.None);

        await using var context = CreateContext(connectionString);
        var definitions = new[]
        {
            new ExpectedIndexDefinition(
                "ix_unsupported_filter",
                "unsupported_index_facets",
                [new ExpectedIndexKeyDefinition(column: "value")],
                filter: "value IS NOT NULL"),
            new ExpectedIndexDefinition(
                "ix_unsupported_include",
                "unsupported_index_facets",
                [new ExpectedIndexKeyDefinition(column: "value")],
                includedColumns: ["included_value"]),
            new ExpectedIndexDefinition(
                "ix_unsupported_nulls",
                "unsupported_index_facets",
                [new ExpectedIndexKeyDefinition(column: "value")],
                unique: true,
                nullsDistinct: false),
            new ExpectedIndexDefinition(
                "ix_unsupported_collation",
                "unsupported_index_facets",
                [
                    new ExpectedIndexKeyDefinition(
                        column: "value",
                        collation: new SafeMigrationCollationIdentifier("utf8mb4_bin")),
                ]),
            new ExpectedIndexDefinition(
                "ix_unsupported_operator",
                "unsupported_index_facets",
                [new ExpectedIndexKeyDefinition(column: "value", operatorClass: "text_pattern_ops")]),
        };

        var definition = definitions[variantIndex];
        var builder = new MigrationBuilder(context.Database.ProviderName!);
        builder.EnsureIndex(definition, SafeMigrationPolicy.ThrowIfDifferent);

        // Act
        var report = await context
            .GetService<ISafeMigrationRunner>()
            .AnalyzeAsync(
                context,
                builder.Operations,
                new SafeMigrationRunOptions("unsupported-index-facets"),
                CancellationToken.None);

        // Assert
        var assessment = Assert.Single(report.Assessments);

        Assert.Equal(SafeMigrationReportStatus.Blocked, report.Status);
        Assert.Equal(SafeMigrationObservedState.Unsupported, assessment.ObservedState);
        Assert.Equal(SafeMigrationAction.RejectUnsupported, assessment.Action);
        Assert.Equal(
            0,
            await ScalarIntAsync(
                connectionString,
                $"""
                SELECT COUNT(*) FROM INFORMATION_SCHEMA.STATISTICS
                WHERE TABLE_SCHEMA = DATABASE()
                AND TABLE_NAME = 'unsupported_index_facets'
                AND INDEX_NAME = '{definition.Name}';
                """,
                cancellationToken: CancellationToken.None));
    }

    /// <summary>Does not silently accept a changed functional expression as the existing index contract.</summary>
    [Fact]
    public async Task ExistingFunctionalIndex_IsMatchedAndExpressionDriftIsRejected()
    {
        // Arrange
        var connectionString = await CreateDatabaseAsync(CancellationToken.None);
        await ExecuteSqlAsync(
            connectionString,
            "CREATE TABLE `functional_drift` (`value` varchar(80) NULL);",
            cancellationToken: CancellationToken.None);

        await using var context = CreateContext(connectionString);
        var canonical = new ExpectedIndexDefinition(
            "ix_functional_drift",
            "functional_drift",
            [new ExpectedIndexKeyDefinition(structuredExpression: SqlFunction("lower", "value"))]);

        var create = new MigrationBuilder(context.Database.ProviderName!);
        create.EnsureIndex(canonical, SafeMigrationPolicy.ThrowIfDifferent);

        SafeMigrationRunReport? matching = null;
        SafeMigrationRunReport? different = null;

        // Act
        var report = await context
            .GetService<ISafeMigrationRunner>()
            .AnalyzeAsync(
                context,
                create.Operations,
                new SafeMigrationRunOptions("functional-drift"),
                CancellationToken.None);

        if (!Fixture.IsMariaDb)
        {
            await ExecuteSqlAsync(
                connectionString,
                "CREATE INDEX `ix_functional_drift` ON `functional_drift` ((lower(`value`)));",
                cancellationToken: CancellationToken.None);

            matching = await context
                .GetService<ISafeMigrationRunner>()
                .AnalyzeAsync(
                    context,
                    create.Operations,
                    new SafeMigrationRunOptions("functional-drift"),
                    CancellationToken.None);

            var drift = new MigrationBuilder(context.Database.ProviderName!);
            drift.EnsureIndex(
                new ExpectedIndexDefinition(
                    canonical.Name,
                    canonical.Table,
                    [new ExpectedIndexKeyDefinition(structuredExpression: SqlFunction("upper", "value"))]),
                SafeMigrationPolicy.ThrowIfDifferent);

            different = await context
                .GetService<ISafeMigrationRunner>()
                .AnalyzeAsync(
                    context,
                    drift.Operations,
                    new SafeMigrationRunOptions("functional-drift"),
                    CancellationToken.None);
        }

        // Assert
        if (Fixture.IsMariaDb)
        {
            Assert.Equal(SafeMigrationReportStatus.Blocked, report.Status);
            Assert.Equal(
                SafeMigrationObservedState.Unsupported,
                Assert.Single(report.Assessments)
                    .ObservedState);

            return;
        }

        Assert.NotNull(matching);
        Assert.NotNull(different);
        Assert.Equal(SafeMigrationReportStatus.Ready, matching.Status);
        Assert.Equal(
            SafeMigrationObservedState.Matching,
            Assert.Single(matching.Assessments)
                .ObservedState);

        Assert.Equal(SafeMigrationReportStatus.Blocked, different.Status);
        Assert.Equal(
            SafeMigrationObservedState.Different,
            Assert.Single(different.Assessments)
                .ObservedState);
    }
}
