namespace Doka.EntityFrameworkCore.SafeMigrations.MySql;

internal sealed partial class MySqlSafeMigrationCatalogSqlBuilder
{
    private static string? GetUnsupportedIndexFeature(
        SafeMigrationIntent intent,
        MySqlMigrationFeatureSet features
    )
    {
        if (intent is not EnsureIndexIntent index)
        {
            return null;
        }

        if (StringComparer.OrdinalIgnoreCase.Equals(index.Definition.Name, "PRIMARY"))
        {
            // WHY: MySQL reserves PRIMARY for the table's primary-key index.
            // Treating it as an ordinary unique-index alias would merge two
            // distinct migration contracts and make cross-kind drops unsafe.
            return "index_name_reserved_primary";
        }

        if ((index.Definition.Filter is not null || index.Definition.StructuredFilter is not null)
            && !Supported(features, MySqlMigrationFeature.FilteredIndexes))
        {
            return "filtered_index";
        }

        if (index.Definition.Keys.Any(static key => key.Expression is not null || key.StructuredExpression is not null)
            && !Supported(features, MySqlMigrationFeature.FunctionalIndexes))
        {
            return "functional_index";
        }

        if (index.Definition.Keys.Any(static key => key.PrefixLength is not null)
            && !Supported(features, MySqlMigrationFeature.IndexPrefixLengths))
        {
            return "index_prefix_length";
        }

        if (index.Definition.Keys.Any(static key => key.NullOrder != SafeMigrationIndexNullOrder.ProviderDefault))
        {
            return "index_null_order";
        }

        if (StringComparer.OrdinalIgnoreCase.Equals(index.Definition.Method, "HASH")
            && index.Definition.Keys.Any(static key => key.SortOrder != SafeMigrationIndexSortOrder.ProviderDefault))
        {
            return "index_sort_order";
        }

        if (index.Definition.Keys.Any(static key => key.SortOrder == SafeMigrationIndexSortOrder.Descending)
            && !Supported(features, MySqlMigrationFeature.DescendingIndexes))
        {
            return "descending_index";
        }

        if (index.Definition.IncludedColumns.Count > 0)
        {
            return "included_columns";
        }

        if (index.Definition.NullsDistinct == false)
        {
            return "nulls_not_distinct";
        }

        if (index.Definition.Keys.Any(static key => key.Collation is not null))
        {
            return "index_key_collation";
        }

        return index.Definition.Keys.Any(static key => key.OperatorClass is not null)
            ? "operator_class"
            : null;
    }

    private MySqlSafeMigrationRuntimePlan BuildEnsureIndex(
        EnsureIndexIntent intent,
        bool isMariaDb
    )
    {
        var definition = intent.Definition;
        var tableExists = BaseTableExists(definition.Table);
        var indexExists = IndexExists(definition.Table, definition.Name);
        var matching = BuildIndexMatches(definition, isMariaDb, requireExpectedName: true);
        var semanticAlias = BuildIndexMatches(definition, isMariaDb, requireExpectedName: false);
        var dataBlocked = definition.Unique
            ? UniqueIndexDataBlocked(definition)
            : "FALSE";

        var physicallyAchievable = BuildIndexPhysicalShapeSupported(definition);

        var physicalFailureCode = definition.Keys.Count switch
        {
            > MySqlProjectedIndexPhysicalShape.MaximumKeyParts => "index_too_many_key_parts",
            _ when definition.Keys.Any(static key => key.Expression is not null || key.StructuredExpression is not null)
                || (definition.Method is not null
                    && !StringComparer.OrdinalIgnoreCase.Equals(definition.Method, "BTREE")) =>
                "index_key_length_unverifiable",
            _ => "index_prefix_required_for_key_limit",
        };

        var satisfied = $"({matching}) OR (NOT ({indexExists}) AND ({semanticAlias}))";
        var semanticCandidates = BuildIndexMatchQuery(
            definition,
            isMariaDb,
            requireExpectedName: false);

        return Plan(
                $"""
                CASE WHEN NOT {tableExists}
                THEN 'prerequisite_missing'
                WHEN {indexExists}
                AND {matching}
                THEN 'matching'
                WHEN {indexExists}
                THEN 'different'
                WHEN {semanticAlias}
                THEN 'matching'
                WHEN {dataBlocked}
                THEN 'data_blocked'
                WHEN NOT ({physicallyAchievable})
                THEN 'unsupported' ELSE 'missing' END
                """,
                satisfied) with
            {
                IndexNameExistsExpression = indexExists,
                DiagnosticEvidenceExpression = BuildIndexDiagnosticEvidence(definition),
                MatchedObjectNameExpression = ResolveMatchingObjectName(
                    matching,
                    Literal(definition.Name),
                    semanticCandidates),
                UnsupportedCode = physicalFailureCode,

                // Ordered DropIndex -> EnsureIndex projection still needs the
                // live duplicate-row proof hidden by an exact-name shape clash.
                // The operation remains Different until the preceding drop is
                // accepted; this code carries evidence, not mutation authority.
                ClassificationCodeExpression = definition.Unique
                    ? $"""
                    CASE WHEN {indexExists}
                    AND NOT ({matching})
                    AND {dataBlocked}
                    THEN 'index_replacement_data_blocked'
                    ELSE NULL END
                    """
                    : null,
            };
    }

    private string BuildIndexDiagnosticEvidence(
        ExpectedIndexDefinition definition
    )
    {
        var expectedKeys = string.Join(
            ",",
            definition.Keys.Select(static key => key.Column ?? "[expression]"));

        var expectedPrefixes = string.Join(
            ",",
            definition.Keys.Select(static key => key.PrefixLength?.ToString(CultureInfo.InvariantCulture) ?? "full"));

        const string actualKeysExpression = """
            GROUP_CONCAT(COALESCE(s.COLUMN_NAME, '[expression]')
            ORDER BY s.SEQ_IN_INDEX SEPARATOR ',')
            """;

        var keyDiagnostics = BoundedIndexKeyDiagnostics(definition, expectedKeys, actualKeysExpression);

        var keyOrderMatches = BuildIndexDiagnosticKeyOrderMatches(definition);

        const string actualPrefixes = "LEFT(GROUP_CONCAT(COALESCE(CAST(s.SUB_PART AS CHAR), 'full') "
            + "ORDER BY s.SEQ_IN_INDEX SEPARATOR ','), 256)";

        return $"""
            (SELECT NULLIF(CONCAT_WS(CHAR(30), {DiagnosticRecord(
                $"NOT ({keyOrderMatches})",
                "index_key_order",
                keyDiagnostics.Expected,
                keyDiagnostics.Actual)}, {DiagnosticRecord(
                $"{actualPrefixes} <> {Literal(expectedPrefixes)}",
                "index_prefix_length",
                Literal(expectedPrefixes),
                actualPrefixes)},
            {DiagnosticRecord(
                $"MIN(s.NON_UNIQUE) <> {(definition.Unique ? "0" : "1")}",
                "index_uniqueness",
                definition.Unique
                    ? "'unique'"
                    : "'non_unique'",
                "CASE MIN(s.NON_UNIQUE) WHEN 0 THEN 'unique' WHEN 1 THEN 'non_unique' ELSE 'unknown' END"
            )}, {DiagnosticRecord(
            $"UPPER(MIN(s.INDEX_TYPE)) <> {Literal((definition.Method ?? "BTREE").ToUpperInvariant())}",
            "index_method",
            Literal((definition.Method ?? "BTREE").ToLowerInvariant()),
            "LOWER(LEFT(MIN(s.INDEX_TYPE), 256))")}), '')
            FROM INFORMATION_SCHEMA.STATISTICS s
            WHERE s.TABLE_SCHEMA = DATABASE()
            AND s.TABLE_NAME = {Literal(definition.Table)}
            AND s.INDEX_NAME = {Literal(definition.Name)} GROUP BY s.INDEX_NAME LIMIT
            1)
            """;
    }

    private string BuildIndexDiagnosticKeyOrderMatches(
        ExpectedIndexDefinition definition
    )
    {
        var conditions = new List<string>(definition.Keys.Count + 1)
        {
            $"COUNT(*) = {definition.Keys.Count.ToString(CultureInfo.InvariantCulture)}",
        };

        // WHY: Match declared key members to their one-based native catalog positions.
        // ReSharper disable once ForCanBeConvertedToForeach
        // ReSharper disable once LoopCanBeConvertedToQuery
        for (var ordinal = 0; ordinal < definition.Keys.Count; ordinal++)
        {
            var key = definition.Keys[ordinal];
            var keyPredicate = key.Column is null
                ? "s.COLUMN_NAME IS NULL"
                : $"s.COLUMN_NAME = {Literal(key.Column)}";

            conditions.Add(
                $"SUM(CASE WHEN s.SEQ_IN_INDEX = {(ordinal + 1).ToString(CultureInfo.InvariantCulture)} "
                + $"AND {keyPredicate} THEN 1 ELSE 0 END) = 1");
        }

        return $"({string.Join(" AND ", conditions)})";
    }

    private (string Expected, string Actual) BoundedIndexKeyDiagnostics(
        ExpectedIndexDefinition definition,
        string expected,
        string actualExpression
    )
    {
        if (expected.Length <= SafeMigrationFacetDifference.MaximumValueLength)
        {
            return (
                Literal(expected),
                $"LEFT({actualExpression}, {SafeMigrationFacetDifference.MaximumValueLength})");
        }

        var positions = Enumerable
            .Range(1, definition.Keys.Count)
            .Select(position =>
                $"MAX(CASE WHEN s.SEQ_IN_INDEX = {position.ToString(CultureInfo.InvariantCulture)} "
                + "THEN COALESCE(s.COLUMN_NAME, '[expression]') END)");

        var expectedPayload = $"count={definition.Keys.Count.ToString(CultureInfo.InvariantCulture)};{expected}";
        var actualPayload = $"CONCAT('count=', COUNT(*), ';', CONCAT_WS(',', {string.Join(", ", positions)}))";

        return (
            $"CONCAT('sha256:', LOWER(SHA2({Literal(expectedPayload)}, 256)))",
            $"CONCAT('sha256:', LOWER(SHA2({actualPayload}, 256)))");
    }

    private MySqlSafeMigrationRuntimePlan BuildDropIndex(
        DropIndexIntent intent,
        bool isMariaDb
    )
    {
        var exists = IndexExists(intent.Table, intent.Name);

        return Plan(
                $"""
                CASE WHEN NOT {BaseTableExists(intent.Table)}
                OR NOT {exists}
                THEN 'missing'
                WHEN {MultiValuedIndexDropRisk(intent, isMariaDb)}
                THEN 'unsupported' ELSE 'matching' END
                """,
                $"NOT {exists}") with
            {
                UnsupportedCode = "foreign_key_multi_valued_supporting_index",
            };
    }

    private MySqlSafeMigrationRuntimePlan BuildRenameIndex(
        RenameIndexIntent intent
    )
    {
        var source = IndexExists(intent.Table, intent.Name);
        var target = IndexExists(intent.Table, intent.NewName);

        // WHY: PRIMARY is an engine-reserved index identity, not an ordinary
        // renameable member. Preserve missing-source replay, but reject either
        // reserved endpoint before a native RENAME can fail after earlier DDL.
        var reservedEndpoint = StringComparer.OrdinalIgnoreCase.Equals(intent.Name, "PRIMARY")
            || StringComparer.OrdinalIgnoreCase.Equals(intent.NewName, "PRIMARY");

        var reservedGuard = reservedEndpoint
            ? "WHEN TRUE THEN 'different' "
            : string.Empty;

        return Plan(
            $"""
            CASE WHEN NOT {source}
            THEN 'missing' {reservedGuard}WHEN NOT {BaseTableExists(intent.Table)}
            THEN 'different'
            WHEN {target}
            THEN 'different' ELSE 'matching' END
            """,
            $"NOT {source}");
    }

    private string BuildIndexMatches(
        ExpectedIndexDefinition definition,
        bool isMariaDb,
        bool requireExpectedName = true
    ) => $"EXISTS ({BuildIndexMatchQuery(definition, isMariaDb, requireExpectedName)})";

    private string BuildIndexMatchQuery(
        ExpectedIndexDefinition definition,
        bool isMariaDb,
        bool requireExpectedName
    )
    {
        const string candidate = "s";
        var matching = BuildGroupedIndexCandidateMatches(definition, isMariaDb);
        var nameOperator = requireExpectedName
            ? "="
            : "<>";

        // WHY: Correlated scans for every key part make one index classification
        // repeatedly materialize INFORMATION_SCHEMA.STATISTICS on MySQL.
        return $"""
            SELECT {candidate}.INDEX_NAME AS candidate_name
            FROM INFORMATION_SCHEMA.STATISTICS {candidate}
            WHERE {candidate}.TABLE_SCHEMA = DATABASE()
            AND {candidate}.TABLE_NAME = {Literal(definition.Table)}
            AND {candidate}.INDEX_NAME <> 'PRIMARY'
            AND {candidate}.INDEX_NAME {nameOperator} {Literal(definition.Name)}
            GROUP BY {candidate}.INDEX_NAME HAVING {matching}
            """;
    }

    private string BuildGroupedIndexCandidateMatches(
        ExpectedIndexDefinition definition,
        bool isMariaDb
    )
    {
        var keyCount = definition.Keys.Count.ToString(CultureInfo.InvariantCulture);
        var visibility = isMariaDb
            ? "s.IGNORED = 'NO'"
            : "s.IS_VISIBLE = 'YES'";

        var conditions = new List<string>
        {
            $"COUNT(*) = {keyCount}",
            $"SUM(CASE WHEN s.NON_UNIQUE = {(definition.Unique ? "0" : "1")} "
            + $"THEN 1 ELSE 0 END) = {keyCount}",
            $"SUM(CASE WHEN s.SEQ_IN_INDEX = 1 AND {visibility} THEN 1 ELSE 0 END) = 1",
        };

        if (definition.Method is not null)
        {
            conditions.Add(
                $"SUM(CASE WHEN s.INDEX_TYPE = {Literal(definition.Method)} THEN 1 ELSE 0 END) = {keyCount}");
        }

        // WHY: Match declared key members to their one-based native catalog positions.
        // ReSharper disable once ForCanBeConvertedToForeach
        // ReSharper disable once LoopCanBeConvertedToQuery
        for (var ordinal = 0; ordinal < definition.Keys.Count; ordinal++)
        {
            var key = definition.Keys[ordinal];
            var position = (ordinal + 1).ToString(CultureInfo.InvariantCulture);
            var keyConditions = new List<string>
            {
                $"s.SEQ_IN_INDEX = {position}",
                key.Column switch
                {
                    { } column => $"s.COLUMN_NAME = {Literal(column)}",
                    _ when isMariaDb => "FALSE",
                    _ => BuildIndexExpressionMatches("s.EXPRESSION", key),
                },
                BuildIndexSortMatches(key),
                key.PrefixLength is null
                    ? "s.SUB_PART IS NULL"
                    : $"s.SUB_PART = {key.PrefixLength.Value.ToString(CultureInfo.InvariantCulture)}",
            };

            conditions.Add(
                $"SUM(CASE WHEN {string.Join(" AND ", keyConditions)} THEN 1 ELSE 0 END) = 1");
        }

        return $"({string.Join(" AND ", conditions)})";
    }

    private string BuildIndexCandidateMatches(
        ExpectedIndexDefinition definition,
        bool isMariaDb,
        string candidate
    )
    {
        var matching = BuildGroupedIndexCandidateMatches(definition, isMariaDb);

        return $"""
            EXISTS (SELECT 1 FROM INFORMATION_SCHEMA.STATISTICS s
            WHERE s.TABLE_SCHEMA = DATABASE()
            AND s.TABLE_NAME = {Literal(definition.Table)}
            AND s.INDEX_NAME = {candidate}.INDEX_NAME GROUP BY s.INDEX_NAME
            HAVING {matching})
            """;
    }

    private static string BuildIndexSortMatches(
        ExpectedIndexKeyDefinition key
    ) => key.SortOrder switch
    {
        SafeMigrationIndexSortOrder.ProviderDefault => "(s.COLLATION IS NULL OR s.COLLATION = 'A')",
        SafeMigrationIndexSortOrder.Ascending => "s.COLLATION = 'A'",
        SafeMigrationIndexSortOrder.Descending => "s.COLLATION = 'D'",
        _ => throw new ArgumentOutOfRangeException(nameof(key)),
    };

    private string UniqueIndexDataBlocked(
        ExpectedIndexDefinition definition
    )
    {
        var keys = definition
            .Keys
            .Select(IndexDataExpression)

            // WHY: Retain fluent materialization and its existing snapshot
            // ownership rather than replacing this boundary with a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray();

        var nonNull = string.Join(" AND ", keys.Select(static key => $"({key}) IS NOT NULL"));

        return DuplicateDataExists(definition.Table, definition.Schema, keys, nonNull);
    }

    private string IndexDataExpression(
        ExpectedIndexKeyDefinition key
    )
    {
        if (key.Expression is not null
            || key.StructuredExpression is not null)
        {
            return key.Expression ?? _expressionRenderer.Render(key.StructuredExpression!);
        }

        var column = Delimited(key.Column!);

        return key.PrefixLength is null
            ? column
            : $"LEFT({column}, {key.PrefixLength.Value.ToString(CultureInfo.InvariantCulture)})";
    }

    /// <summary>
    /// Uses native spellings and exact literal roles without weakening functional-key value identity.
    /// </summary>
    private string BuildIndexExpressionMatches(
        string catalogExpression,
        ExpectedIndexKeyDefinition key
    )
    {
        var expected = key.Expression ?? _expressionRenderer.Render(key.StructuredExpression!);
        var candidates = new[]
            {
                MySqlExpressionCanonicalizer.CreateComparisonCandidate(expected),
                MySqlExpressionCanonicalizer.CreateComparisonCandidate($"({expected})"),
            }
            .Concat(
                MySqlExpressionCanonicalizer.BuildComparisonCandidates(
                    expected,
                    includeMySqlEncodedDisplay: true));

        if (key.StructuredExpression is { } expression)
        {
            // WHY: Functional keys use the ordinary renderer, not the stable
            // DEFAULT/CHECK string conversion. Native key metadata compacts
            // argument separators and retains those ordinary literal values.
            var native = MySqlGeneratedExpressionDisplay.Render(
                expression,
                _expressionRenderer,
                isMariaDb: false,
                nativeIndexStringLiterals: true);

            candidates = candidates.Concat(
                MySqlExpressionCanonicalizer.BuildComparisonCandidates(
                    native,
                    includeMySqlEncodedDisplay: true));
        }

        // WHY: MySQL serializes literal tokens in functional keys just as it
        // does in CHECKs. Ordinary catalog collation would also fold their
        // payload case; recognize native spelling without weakening value identity.
        return MySqlExpressionCatalogComparison.Build(
            catalogExpression,
            candidates.DistinctBy(static candidate => candidate.Text, StringComparer.Ordinal),
            Literal);
    }

    private string IndexExists(
        string table,
        string name
    ) => $"""
        EXISTS (SELECT 1 FROM INFORMATION_SCHEMA.STATISTICS s
        WHERE s.TABLE_SCHEMA = DATABASE()
        AND s.TABLE_NAME = {Literal(table)}
        AND s.INDEX_NAME = {Literal(name)})
        """;

    private string BuildIndexPhysicalShapeSupported(
        ExpectedIndexDefinition definition
    )
    {
        if (definition.Keys.Count > MySqlProjectedIndexPhysicalShape.MaximumKeyParts
            || definition.Keys.Any(static key => key.Expression is not null || key.StructuredExpression is not null)
            || (definition.Method is not null
                && !StringComparer.OrdinalIgnoreCase.Equals(definition.Method, "BTREE")))
        {
            // Catalog matching remains available for existing provider-supported
            // indexes. Creation is rejected because SafeMigrations cannot prove
            // the physical key width for this access method or expression.
            return "FALSE";
        }

        var keyWidths = definition
            .Keys
            .Select(key => BuildIndexKeyWidth(definition.Table, key.Column!, key.PrefixLength))

            // WHY: Retain fluent materialization and its existing snapshot
            // ownership rather than replacing this boundary with a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray();

        var totalWidth = string.Join(" + ", keyWidths.Select(static width => $"COALESCE(({width}), 2147483647)"));
        var maximumWidth = BuildMaximumIndexKeyWidth("t");

        return $"""
            EXISTS (SELECT 1 FROM INFORMATION_SCHEMA.TABLES t
            WHERE t.TABLE_SCHEMA = DATABASE()
            AND t.TABLE_NAME = {Literal(definition.Table)}
            AND UPPER(t.ENGINE) = 'INNODB'
            AND ({totalWidth}) <= ({maximumWidth}))
            """;
    }

    private string BuildUnprefixedKeyPhysicalShapeSupported(
        string table,
        IReadOnlyList<string> columns
    )
    {
        if (columns.Count > MySqlProjectedIndexPhysicalShape.MaximumKeyParts)
        {
            return "FALSE";
        }

        var keyWidths = columns
            .Select(column => BuildIndexKeyWidth(table, column, prefixLengthValue: null))

            // WHY: Retain fluent materialization and its existing snapshot
            // ownership rather than replacing this boundary with a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray();

        var totalWidth = string.Join(
            " + ",
            keyWidths.Select(static width => $"COALESCE(({width}), 2147483647)"));

        var maximumWidth = BuildMaximumIndexKeyWidth("t");

        return $"""
            EXISTS (SELECT 1 FROM INFORMATION_SCHEMA.TABLES t
            WHERE t.TABLE_SCHEMA = DATABASE()
            AND t.TABLE_NAME = {Literal(table)}
            AND UPPER(t.ENGINE) = 'INNODB'
            AND ({totalWidth}) <= ({maximumWidth}))
            """;
    }

    private static string BuildMaximumIndexKeyWidth(
        string tableAlias
    ) => $"""
        CASE WHEN UPPER(COALESCE({tableAlias}.ROW_FORMAT, '')) IN
        ('COMPACT',
        'REDUNDANT') THEN 767
        WHEN @@innodb_page_size = 4096
        THEN 768
        WHEN @@innodb_page_size = 8192
        THEN 1536 ELSE 3072 END
        """;

    private string BuildIndexKeyWidth(
        string table,
        string column,
        int? prefixLengthValue
    )
    {
        var prefixLength = prefixLengthValue?.ToString(CultureInfo.InvariantCulture);
        var characterWidth = prefixLength is null
            ? "CASE WHEN c.DATA_TYPE IN ('tinytext', 'text', 'mediumtext', 'longtext') "
            + "THEN NULL ELSE c.CHARACTER_OCTET_LENGTH END"
            : $"""
            CASE WHEN {prefixLength} <= c.CHARACTER_MAXIMUM_LENGTH
            THEN {prefixLength} * CEIL(c.CHARACTER_OCTET_LENGTH / NULLIF(c.CHARACTER_MAXIMUM_LENGTH,
            0)) ELSE NULL END
            """;

        var binaryWidth = prefixLength is null
            ? "CASE WHEN c.DATA_TYPE IN ('tinyblob', 'blob', 'mediumblob', 'longblob') "
            + "THEN NULL ELSE c.CHARACTER_OCTET_LENGTH END"
            : $"CASE WHEN {prefixLength} <= c.CHARACTER_OCTET_LENGTH "
            + $"THEN {prefixLength} ELSE NULL END";

        const string decimalWidth = """
            (4 * FLOOR((c.NUMERIC_PRECISION - c.NUMERIC_SCALE) / 9)
            + CASE MOD(c.NUMERIC_PRECISION - c.NUMERIC_SCALE, 9)
            WHEN 0 THEN 0 WHEN 1 THEN 1 WHEN 2 THEN 1 WHEN 3 THEN 2 WHEN 4 THEN 2
            WHEN 5 THEN 3 WHEN 6 THEN 3 ELSE 4 END
            + 4 * FLOOR(c.NUMERIC_SCALE / 9) + CASE MOD(c.NUMERIC_SCALE, 9)
            WHEN 0 THEN 0 WHEN 1 THEN 1 WHEN 2 THEN 1 WHEN 3 THEN 2 WHEN 4 THEN 2
            WHEN 5 THEN 3 WHEN 6 THEN 3 ELSE 4 END)
            """;

        const string fractionalSeconds = """
            CASE COALESCE(c.DATETIME_PRECISION, 0)
            WHEN 0 THEN 0 WHEN 1 THEN 1 WHEN 2 THEN 1 WHEN 3 THEN 2 WHEN 4 THEN 2 ELSE 3 END
            """;

        // WHY: MariaDB UUID is a sixteen-byte scalar, not a character or binary
        // string. Keeping it in this arm preserves rejection of prefix keys.
        const string scalarWidth = $"""
            CASE WHEN c.DATA_TYPE = 'uuid'
            THEN 16
            WHEN c.DATA_TYPE = 'tinyint' THEN 1
            WHEN c.DATA_TYPE = 'smallint'
            THEN 2
            WHEN c.DATA_TYPE = 'mediumint'
            THEN 3
            WHEN c.DATA_TYPE IN ('int', 'integer')
            THEN 4
            WHEN c.DATA_TYPE = 'float' THEN CASE WHEN c.NUMERIC_PRECISION <= 24
            THEN 4 ELSE 8 END
            WHEN c.DATA_TYPE IN ('bigint', 'double', 'real')
            THEN 8
            WHEN c.DATA_TYPE IN ('decimal', 'numeric')
            THEN {decimalWidth}
            WHEN c.DATA_TYPE = 'bit' THEN CEIL(c.NUMERIC_PRECISION / 8)
            WHEN c.DATA_TYPE = 'date' THEN 3
            WHEN c.DATA_TYPE = 'year' THEN 1
            WHEN c.DATA_TYPE = 'time' THEN 3 + {fractionalSeconds}
            WHEN c.DATA_TYPE = 'datetime'
            THEN 5 + {fractionalSeconds}
            WHEN c.DATA_TYPE = 'timestamp'
            THEN 4 + {fractionalSeconds}
            WHEN c.DATA_TYPE = 'enum' THEN 2
            WHEN c.DATA_TYPE = 'set' THEN 8
            ELSE NULL END
            """;

        // Prefix lengths have character-count semantics for character keys and
        // byte-count semantics for binary keys. MySQL rejects prefixes on all
        // scalar families, so return NULL and let preflight fail closed before
        // a provider DDL command can discover that error after mutation begins.
        var width = prefixLength is null
            ? $"""
            CASE WHEN c.DATA_TYPE IN ('char', 'varchar', 'tinytext', 'text', 'mediumtext',
            'longtext') THEN {characterWidth}
            WHEN c.DATA_TYPE IN ('binary', 'varbinary', 'tinyblob', 'blob', 'mediumblob',
            'longblob') THEN {binaryWidth}
            ELSE {scalarWidth} END
            """
            : $"""
            CASE WHEN c.DATA_TYPE IN ('char', 'varchar', 'tinytext', 'text', 'mediumtext',
            'longtext') THEN {characterWidth}
            WHEN c.DATA_TYPE IN ('binary', 'varbinary', 'tinyblob', 'blob', 'mediumblob',
            'longblob') THEN {binaryWidth}
            ELSE NULL END
            """;

        return $"""
            SELECT {width}
            FROM INFORMATION_SCHEMA.COLUMNS c
            WHERE c.TABLE_SCHEMA = DATABASE()
            AND c.TABLE_NAME = {Literal(table)}
            AND c.COLUMN_NAME = {Literal(column)}
            """;
    }
}
