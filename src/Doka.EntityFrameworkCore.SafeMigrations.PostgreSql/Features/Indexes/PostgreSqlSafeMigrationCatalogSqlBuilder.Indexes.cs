namespace Doka.EntityFrameworkCore.SafeMigrations.PostgreSql;

internal sealed partial class PostgreSqlSafeMigrationCatalogSqlBuilder
{
    /// <summary>Transports one exact ordinary DROP role proof without exposing a new report contract.</summary>
    internal const string OrdinaryIndexDropProofCode = "doka_internal_ordinary_index_drop";

    private static string? GetUnsupportedIndexFeature(
        SafeMigrationIntent intent
    ) => intent is EnsureIndexIntent index && index.Definition.Keys.Any(static key => key.PrefixLength is not null)
        ? "index_prefix_length"
        : null;

    private PostgreSqlSafeMigrationRuntimePlan BuildEnsureIndex(
        EnsureIndexIntent intent,
        bool includeRuntimeInputGuard
    )
    {
        var definition = intent.Definition;
        var table = TableExists(definition.Table, definition.Schema);
        var exists = IndexExists(definition.Name, definition.Schema);
        var matching = IndexMatches(definition, requireExpectedName: true);
        var semanticAlias = IndexMatches(definition, requireExpectedName: false);
        var nonCanonicalAlias = IndexMatches(
            definition,
            requireExpectedName: false,
            requireIndependentIdentity: false);

        // PostgreSQL indexes share the schema relation namespace with tables,
        // views, sequences, and materialized views. Catalog classification must
        // reject any occupied name before CREATE INDEX can raise raw 42P07.
        var namespaceCollision = RelationNameExists(definition.Name, definition.Schema);

        // WHY: PostgreSQL binds GROUP BY before evaluating CASE. An occupied
        // but different index can request JSON, whose equality operator is
        // absent. Read-only analysis first classifies metadata, then submits
        // bounded row probes only for independently qualified native inputs.
        var dataBlocked = definition.Unique && includeRuntimeInputGuard
            ? UniqueIndexDataBlocked(definition)
            : "FALSE";

        List<string> unsupportedConditions = [];
        if (definition.NullsDistinct == false)
        {
            unsupportedConditions.Add("current_setting('server_version_num')::integer < 150000");
        }

        var unsupported = unsupportedConditions.Count == 0
            ? "FALSE"
            : $"({string.Join(" OR ", unsupportedConditions)})";

        var satisfied = $"({matching}) OR (NOT ({exists}) AND ({semanticAlias}))";
        var semanticCandidates = IndexMatchQuery(
            definition,
            requireExpectedName: false,
            requireIndependentIdentity: true);

        var plan = Plan(
                $"""
                CASE WHEN {unsupported}
                THEN 'unsupported'
                WHEN NOT {table}
                THEN 'prerequisite_missing'
                WHEN {exists}
                AND {matching}
                THEN 'matching'
                WHEN {exists}
                THEN 'different'
                WHEN {semanticAlias}
                THEN 'matching'
                WHEN {nonCanonicalAlias}
                THEN 'different'
                WHEN {namespaceCollision}
                THEN 'different'
                WHEN {dataBlocked}
                THEN 'data_blocked' ELSE 'missing' END
                """,
                satisfied) with
            {
                DiagnosticEvidenceExpression = BuildIndexDiagnosticEvidence(definition),
                MatchedObjectNameExpression = ResolveMatchingObjectName(
                    matching,
                    Literal(definition.Name),
                    semanticCandidates),

                // Ordered DropIndex -> EnsureIndex projection still needs the
                // duplicate-row proof hidden by an exact-name shape clash. The
                // code carries evidence into Core and never authorizes mutation.
                ClassificationCodeExpression = definition.Unique && includeRuntimeInputGuard
                    ? $"""
                    CASE WHEN {exists}
                    AND NOT ({matching})
                    AND {dataBlocked}
                    THEN 'index_replacement_data_blocked'
                    ELSE NULL END
                    """
                    : null,
            };

        return includeRuntimeInputGuard
            ? AddIndexInputRuntimeGuard(
                plan,
                definition,
                satisfied,
                exists + " OR " + nonCanonicalAlias + " OR " + namespaceCollision)
            : plan;
    }

    private string BuildIndexDiagnosticEvidence(
        ExpectedIndexDefinition definition
    )
    {
        var expectedKeys = string.Join(
            ",",
            definition.Keys.Select(static key => key.Column ?? "[expression]"));

        const string actualKeysExpression = """
            array_to_string(ARRAY(SELECT CASE WHEN key.attnum = 0
            THEN '[expression]' ELSE key_attribute.attname END
            FROM unnest(i.indkey) WITH ORDINALITY AS key(attnum, ord)
            LEFT JOIN pg_catalog.pg_attribute key_attribute
            ON key_attribute.attrelid = i.indrelid
            AND key_attribute.attnum = key.attnum
            WHERE key.ord <= i.indnkeyatts ORDER BY key.ord), ',')
            """;

        var actualKeys = expectedKeys.Length <= SafeMigrationFacetDifference.MaximumValueLength
            ? $"LEFT({actualKeysExpression}, {SafeMigrationFacetDifference.MaximumValueLength})"
            : $"'md5:' || pg_catalog.md5({actualKeysExpression})";

        var expectedKeysDiagnostic = expectedKeys.Length <= SafeMigrationFacetDifference.MaximumValueLength
            ? Literal(expectedKeys)
            : $"'md5:' || pg_catalog.md5({Literal(expectedKeys)})";

        return $"""
            (SELECT NULLIF(concat_ws(chr(30), {DiagnosticRecord(
                $"{actualKeysExpression} <> {Literal(expectedKeys)}",
                "index_key_order",
                expectedKeysDiagnostic,
                actualKeys)}, {DiagnosticRecord(
                $"i.indisunique <> {definition.Unique.ToString().ToUpperInvariant()}",
                "index_uniqueness",
                definition.Unique
                    ? "'unique'"
                    : "'non_unique'",
                "CASE WHEN i.indisunique THEN 'unique' ELSE 'non_unique' END")},
            {DiagnosticRecord(
                $"am.amname <> {Literal(definition.Method ?? "btree")}",
                "index_method",
                Literal(definition.Method ?? "btree"),
                "LEFT(am.amname, 256)")}), '')
            FROM pg_catalog.pg_index i JOIN pg_catalog.pg_class idx ON idx.oid = i.indexrelid
            JOIN pg_catalog.pg_class tbl ON tbl.oid = i.indrelid
            JOIN pg_catalog.pg_namespace n ON n.oid = idx.relnamespace
            JOIN pg_catalog.pg_am am ON am.oid = idx.relam
            WHERE n.nspname = {SchemaExpression(definition.Schema)}
            AND idx.relname = {Literal(definition.Name)}
            AND tbl.relname = {Literal(definition.Table)} LIMIT 1)
            """;
    }

    private PostgreSqlSafeMigrationRuntimePlan BuildDropIndex(
        DropIndexIntent intent,
        bool includeColumnProof
    )
    {
        var exists = IndexExists(intent.Name, intent.Schema);
        var belongsToTable = IndexExists(intent.Name, intent.Schema, intent.Table);
        var independentlyOwned = IndependentIndexExists(intent.Name, intent.Schema, intent.Table);

        return Plan(
                $"""
                CASE WHEN NOT {exists}
                THEN 'missing'
                WHEN {belongsToTable}
                AND {independentlyOwned}
                THEN 'matching' ELSE 'different' END
                """,
                $"NOT {exists}") with
            {
                // WHY: Core needs a private physical-role certificate, not an
                // inference that every accepted DROP preserves unrelated sources.
                ClassificationCodeExpression = includeColumnProof
                    ? "CASE WHEN "
                    + OrdinaryIndependentIndexExists(intent)
                    + " THEN '"
                    + OrdinaryIndexDropProofCode
                    + "' ELSE NULL END"
                    : null,
            };
    }

    /// <summary>Recognizes only an independently owned ordinary built-in Btree without expression roles.</summary>
    private string OrdinaryIndependentIndexExists(
        DropIndexIntent intent
    ) => $"""
        EXISTS (SELECT 1 FROM pg_catalog.pg_index i
        JOIN pg_catalog.pg_class idx ON idx.oid = i.indexrelid
        JOIN pg_catalog.pg_class tbl ON tbl.oid = i.indrelid
        JOIN pg_catalog.pg_namespace n ON n.oid = idx.relnamespace
        JOIN pg_catalog.pg_am am ON am.oid = idx.relam
        WHERE n.nspname = {SchemaExpression(intent.Schema)}
        AND idx.relname = {Literal(intent.Name)}
        AND tbl.relname = {Literal(intent.Table)}
        AND tbl.relkind = 'r' AND idx.relkind = 'i'
        AND am.amname = 'btree' AND i.indisvalid
        AND i.indisready AND i.indislive
        AND NOT i.indisunique AND NOT i.indisprimary
        AND NOT i.indisexclusion AND NOT i.indisreplident
        AND NOT i.indisclustered AND i.indexprs IS NULL
        AND i.indpred IS NULL AND i.indnatts = i.indnkeyatts
        AND NOT EXISTS (SELECT 1 FROM pg_catalog.pg_inherits inh
        WHERE inh.inhrelid IN (i.indexrelid, i.indrelid)
        OR inh.inhparent = i.indrelid)
        AND NOT EXISTS (SELECT 1 FROM pg_catalog.pg_constraint co
        WHERE co.conindid = i.indexrelid)
        AND NOT EXISTS (SELECT 1 FROM pg_catalog.unnest(i.indclass) role(opclass)
        JOIN pg_catalog.pg_opclass op ON op.oid = role.opclass
        JOIN pg_catalog.pg_namespace op_schema ON op_schema.oid = op.opcnamespace
        WHERE NOT op.opcdefault OR op_schema.nspname <> 'pg_catalog'))
        """;

    private PostgreSqlSafeMigrationRuntimePlan BuildRenameIndex(
        RenameIndexIntent intent
    )
    {
        var source = IndexExists(intent.Name, intent.Schema);
        var sourceOnTable = IndexExists(intent.Name, intent.Schema, intent.Table);
        var independentlyOwned = IndependentIndexExists(intent.Name, intent.Schema, intent.Table);
        var target = RelationNameExists(intent.NewName, intent.Schema);

        return Plan(
            $"""
            CASE WHEN NOT {source}
            THEN 'missing'
            WHEN NOT {sourceOnTable}
            THEN 'different'
            WHEN NOT {independentlyOwned}
            THEN 'different'
            WHEN {target}
            THEN 'different' ELSE 'matching' END
            """,
            $"NOT {source}");
    }

    private string IndexMatches(
        ExpectedIndexDefinition definition,
        bool requireExpectedName = true,
        bool requireIndependentIdentity = true
    ) => $"EXISTS ({IndexMatchQuery(definition, requireExpectedName, requireIndependentIdentity)})";

    private string IndexMatchQuery(
        ExpectedIndexDefinition definition,
        bool requireExpectedName,
        bool requireIndependentIdentity
    )
    {
        List<string> conditions =
        [
            "i.indisvalid",
            "i.indisready",
            "i.indislive",
            $"i.indisunique = {definition.Unique.ToString().ToUpperInvariant()}",
            $"i.indnkeyatts = {definition.Keys.Count.ToString(CultureInfo.InvariantCulture)}",
            "i.indnatts = "
            + (definition.Keys.Count + definition.IncludedColumns.Count).ToString(CultureInfo.InvariantCulture),
            $"am.amname = {Literal(definition.Method ?? "btree")}",
        ];

        if (requireIndependentIdentity)
        {
            // Attached partition indexes and constraint-owned backing indexes
            // are not independently managed EF indexes even when keys match.
            conditions.Add(
                "NOT EXISTS (SELECT 1 FROM pg_catalog.pg_inherits inh "
                + "WHERE inh.inhrelid = i.indexrelid)");

            conditions.Add(
                """
                NOT EXISTS (SELECT 1 FROM pg_catalog.pg_constraint co
                WHERE co.conindid = i.indexrelid
                AND co.conrelid = i.indrelid AND co.contype IN ('p'::"char", 'u'::"char",
                'x'::"char"))
                """);
        }

        var structuredFilter = GetStructuredIndexFilter(definition);
        conditions.Add(
            definition.Filter is null && definition.StructuredFilter is null
                ? "i.indpred IS NULL"
                : structuredFilter is not null
                    ? ExpressionMatches(
                        "pg_catalog.pg_get_expr(i.indpred, i.indrelid)",
                        structuredFilter,
                        relationOid: "i.indrelid")
                    : ExpressionMatches("pg_catalog.pg_get_expr(i.indpred, i.indrelid)", definition.Filter!));

        const string nullsNotDistinct =
            "POSITION('NULLS NOT DISTINCT' IN pg_catalog.pg_get_indexdef(i.indexrelid)) > 0";

        conditions.Add(
            definition.NullsDistinct == false
                ? nullsNotDistinct
                : $"NOT ({nullsNotDistinct})");

        var plainKeys = new List<(int Position, ExpectedIndexKeyDefinition Key)>(definition.Keys.Count);

        // WHY: Translate key ordinals to PostgreSQL's zero- and one-based catalog slots.
        // ReSharper disable once ForCanBeConvertedToForeach
        // ReSharper disable once LoopCanBeConvertedToQuery
        for (var index = 0; index < definition.Keys.Count; index++)
        {
            var position = index + 1;
            var optionIndex = index.ToString(CultureInfo.InvariantCulture);
            var propertyPosition = position.ToString(CultureInfo.InvariantCulture);
            var key = definition.Keys[index];

            // WHY: A key that names a column and leaves collation and operator class to the
            // provider needs only value comparisons, so it joins the correlated set instead of
            // opening its own catalog lookups.
            if (key.Column is not null
                && key.Collation is null
                && key.OperatorClass is null)
            {
                plainKeys.Add((position, key));

                continue;
            }

            var physicalMember = key.Column is null
                ? IndexPhysicalMember(key)
                : null;

            var storedColumn = key.Column ?? physicalMember?.Name;

            if (storedColumn is not null)
            {
                if (physicalMember is { } member)
                {
                    // WHY: Native ComputeIndexAttrs folds an explicitly
                    // qualified Var into the same physical indkey. Exact
                    // owner qualification must survive that normalization.
                    conditions.Add(IndexMemberOwnerPredicate(definition, member));
                }

                // WHY: Per-column deparsing omits COLLATE decorations; only the physical
                // catalog identity proves that a key uses its column's default collation.
                conditions.Add($"i.indkey[{optionIndex}] > 0");
                conditions.Add(
                    $"""
                    EXISTS (SELECT 1 FROM pg_catalog.pg_attribute key_attribute
                    WHERE key_attribute.attrelid = i.indrelid
                    AND key_attribute.attnum = i.indkey[{optionIndex}]
                    AND key_attribute.attname = {Literal(storedColumn)}{(key.Collation is null
                        && (key.Column is not null
                            || key.StructuredExpression is SafeMigrationSqlIdentifierExpression)
                            ? $" AND i.indcollation[{optionIndex}] = key_attribute.attcollation)"
                            : ")")}
                    """);
            }
            else
            {
                var expected = IndexExpressionSql(key, "i.indrelid");
                conditions.Add($"i.indkey[{optionIndex}] = 0");
                conditions.Add(
                    "pg_catalog.pg_get_indexdef(i.indexrelid, "
                    + $"{position.ToString(CultureInfo.InvariantCulture)}, TRUE) "
                    + $"IN ({string.Join(", ", expected)})");
            }

            conditions.Add(IndexSortMatches(propertyPosition, key));
            conditions.Add(IndexNullOrderMatches(propertyPosition, key));

            if (key.Collation is not null)
            {
                conditions.Add(
                    CatalogIdentifierMatches(
                        $"i.indcollation[{optionIndex}]",
                        "pg_catalog.pg_collation",
                        "coll",
                        "collnamespace",
                        "collname",
                        key.Collation!));
            }
            else if (key.Column is null
                && key.StructuredExpression is not SafeMigrationSqlIdentifierExpression)
            {
                conditions.Add(
                    ExpressionIndexDefaultCollationMatches(definition, key, optionIndex));
            }

            conditions.Add(
                key.OperatorClass is null
                    ? $"""
                    EXISTS (SELECT 1 FROM pg_catalog.pg_opclass opc
                    WHERE opc.oid = i.indclass[{optionIndex}]
                    AND opc.opcdefault)
                    """
                    : CatalogPathMatches(
                        $"i.indclass[{optionIndex}]",
                        "pg_catalog.pg_opclass",
                        "opc",
                        "opcnamespace",
                        "opcname",
                        key.OperatorClass!));
        }

        if (plainKeys.Count > 0)
        {
            conditions.Add(PlainIndexKeysMatch(plainKeys));
        }

        // WHY: Place INCLUDE members after key members in native index ordinal order.
        // ReSharper disable once ForCanBeConvertedToForeach
        // ReSharper disable once LoopCanBeConvertedToQuery
        for (var index = 0; index < definition.IncludedColumns.Count; index++)
        {
            var position = definition.Keys.Count + index + 1;
            var column = definition.IncludedColumns[index];
            conditions.Add(
                $"""
                pg_catalog.pg_get_indexdef(i.indexrelid, {position.ToString(CultureInfo.InvariantCulture)}, TRUE)
                IN ({Literal(column)},
                {Literal(_sqlGenerationHelper.DelimitIdentifier(column))})
                """);
        }

        return $"""
            SELECT idx.relname AS candidate_name
            FROM pg_catalog.pg_index i JOIN pg_catalog.pg_class idx ON idx.oid = i.indexrelid
            JOIN pg_catalog.pg_class tbl ON tbl.oid = i.indrelid
            JOIN pg_catalog.pg_namespace n ON n.oid = idx.relnamespace
            JOIN pg_catalog.pg_am am ON am.oid = idx.relam
            WHERE n.nspname = {SchemaExpression(definition.Schema)}
            AND idx.relname {(requireExpectedName ? "=" : "<>")} {Literal(definition.Name)}
            AND tbl.relname = {Literal(definition.Table)}
            AND {string.Join(" AND ", conditions)}
            """;
    }

    private static string IndexSortMatches(
        string position,
        ExpectedIndexKeyDefinition key
    )
    {
        var orderable = $"pg_catalog.pg_index_column_has_property(i.indexrelid, {position}, 'orderable')";
        var matches = "pg_catalog.pg_index_column_has_property(i.indexrelid, "
            + $"{position}, '{IndexSortProperty(key)}') IS TRUE";

        return key.SortOrder == SafeMigrationIndexSortOrder.ProviderDefault
            ? $"({orderable} IS NOT TRUE OR {matches})"
            : $"({orderable} IS TRUE AND {matches})";
    }

    private static string IndexNullOrderMatches(
        string position,
        ExpectedIndexKeyDefinition key
    )
    {
        var orderable = $"pg_catalog.pg_index_column_has_property(i.indexrelid, {position}, 'orderable')";
        var matches = "pg_catalog.pg_index_column_has_property(i.indexrelid, "
            + $"{position}, '{IndexNullOrderProperty(key)}') IS TRUE";

        return key.NullOrder == SafeMigrationIndexNullOrder.ProviderDefault
            ? $"({orderable} IS NOT TRUE OR {matches})"
            : $"({orderable} IS TRUE AND {matches})";
    }

    /// <summary>Resolves the catalog sort property one expected index key requires.</summary>
    /// <param name="key">The expected index key.</param>
    /// <returns>The index-column property name the catalog must report as true.</returns>
    private static string IndexSortProperty(
        ExpectedIndexKeyDefinition key
    ) => key.SortOrder switch
    {
        SafeMigrationIndexSortOrder.ProviderDefault => "asc",
        SafeMigrationIndexSortOrder.Ascending => "asc",
        SafeMigrationIndexSortOrder.Descending => "desc",
        _ => throw new ArgumentOutOfRangeException(nameof(key)),
    };

    /// <summary>Resolves the catalog null-order property one expected index key requires.</summary>
    /// <param name="key">The expected index key.</param>
    /// <returns>The index-column property name the catalog must report as true.</returns>
    private static string IndexNullOrderProperty(
        ExpectedIndexKeyDefinition key
    ) => key.NullOrder switch
    {
        SafeMigrationIndexNullOrder.ProviderDefault when key.SortOrder == SafeMigrationIndexSortOrder.Descending =>
            "nulls_first",
        SafeMigrationIndexNullOrder.ProviderDefault => "nulls_last",
        SafeMigrationIndexNullOrder.First => "nulls_first",
        SafeMigrationIndexNullOrder.Last => "nulls_last",
        _ => throw new ArgumentOutOfRangeException(nameof(key)),
    };

    /// <summary>Verifies every plain index key through one correlated set instead of one scan each.</summary>
    /// <remarks>
    /// WHY: A plain key -- a column without an explicit collation or operator class -- needs only
    /// value comparisons, so the whole set can be driven from a VALUES list while the catalog
    /// lookups appear once. Keys carrying an expression, a collation or an operator class render
    /// per key and keep their own conditions.
    /// The catalog's indkey and indclass vectors are zero-based while
    /// pg_index_column_has_property and pg_get_indexdef take one-based positions, so the row
    /// carries the one-based position and the vector lookups subtract one.
    /// </remarks>
    /// <param name="keys">The plain keys with their one-based positions.</param>
    /// <returns>A predicate that is true when every plain key matches at its own position.</returns>
    private string PlainIndexKeysMatch(
        IReadOnlyList<(int Position, ExpectedIndexKeyDefinition Key)> keys
    )
    {
        var rows = keys
            .Select(entry => $"({entry.Position.ToString(CultureInfo.InvariantCulture)}, "
                + $"CAST({Literal(entry.Key.Column!)} AS pg_catalog.name), "
                + $"{Literal(IndexSortProperty(entry.Key))}, "
                + $"{(entry.Key.SortOrder == SafeMigrationIndexSortOrder.ProviderDefault ? "TRUE" : "FALSE")}, "
                + $"{Literal(IndexNullOrderProperty(entry.Key))}, "
                + $"{(entry.Key.NullOrder == SafeMigrationIndexNullOrder.ProviderDefault ? "TRUE" : "FALSE")})")

            // WHY: Keep explicit fluent materialization and its existing
            // ownership/evaluation boundary instead of an implicit spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray();

        const string orderable = "pg_catalog.pg_index_column_has_property(i.indexrelid, key.pos, 'orderable')";
        const string sortMatches =
            "pg_catalog.pg_index_column_has_property(i.indexrelid, key.pos, key.sort_property) IS TRUE";

        const string nullMatches =
            "pg_catalog.pg_index_column_has_property(i.indexrelid, key.pos, key.null_property) IS TRUE";

        const string facets = $"""
            i.indkey[key.pos - 1] > 0 AND EXISTS (SELECT 1
            FROM pg_catalog.pg_attribute key_attribute
            WHERE key_attribute.attrelid = i.indrelid
            AND key_attribute.attnum = i.indkey[key.pos - 1]
            AND key_attribute.attname = key.attname
            AND i.indcollation[key.pos - 1] = key_attribute.attcollation)
            AND CASE WHEN key.sort_default
            THEN ({orderable} IS NOT TRUE
            OR {sortMatches})
            ELSE ({orderable} IS TRUE
            AND {sortMatches}) END
            AND CASE WHEN key.null_default
            THEN ({orderable} IS NOT TRUE
            OR {nullMatches})
            ELSE ({orderable} IS TRUE
            AND {nullMatches}) END
            AND EXISTS (SELECT 1 FROM pg_catalog.pg_opclass opc
            WHERE opc.oid = i.indclass[key.pos - 1]
            AND opc.opcdefault)
            """;

        // WHY: Per-column pg_get_indexdef omits collation decorations. Compare physical OIDs
        // with the column default instead, including zero for noncollatable keys, so an explicit
        // index collation cannot silently satisfy a different default-collation contract.
        // A facet can evaluate to NULL. The per-key form required every condition to be true,
        // so the absent test coalesces to FALSE and keeps that verdict.
        return $"""
            NOT EXISTS (SELECT 1 FROM (VALUES {string.Join(", ", rows)}) AS key(pos,
            attname, sort_property, sort_default, null_property, null_default)
            WHERE NOT COALESCE({facets}, FALSE))
            """;
    }

    /// <summary>Builds the duplicate-row predicate after the caller has qualified its native input binding.</summary>
    /// <param name="definition">The exact requested unique key, predicate and NULL semantics.</param>
    /// <returns>A read-only Boolean duplicate-row probe.</returns>
    internal string UniqueIndexDataBlocked(
        ExpectedIndexDefinition definition
    )
    {
        var keys = definition
            .Keys
            .Select(IndexDataExpression)

            // WHY: Keep explicit fluent materialization and its existing
            // ownership/evaluation boundary instead of an implicit spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray();

        List<string> predicates = [];
        if (definition.Filter is not null
            || definition.StructuredFilter is not null)
        {
            predicates.Add($"({definition.Filter ?? _expressionRenderer.Render(definition.StructuredFilter!)})");
        }

        if (definition.NullsDistinct != false)
        {
            predicates.AddRange(keys.Select(static key => $"({key}) IS NOT NULL"));
        }

        return DuplicateDataExists(
            definition.Table,
            definition.Schema,
            keys,
            predicates.Count == 0
                ? "TRUE"
                : string.Join(" AND ", predicates));
    }

    private string IndexDataExpression(
        ExpectedIndexKeyDefinition key
    ) => key.Column is not null
        ? Delimited(key.Column)
        : key.Expression ?? _expressionRenderer.Render(key.StructuredExpression!);

    /// <summary>Proves an expression key's derived default collation without evaluating table rows.</summary>
    /// <param name="definition">The index's qualified table contract.</param>
    /// <param name="key">The expression key without an explicit key-level collation.</param>
    /// <param name="optionIndex">The key's zero-based catalog vector position.</param>
    /// <returns>A comparison against the expression's PostgreSQL-derived collation identity.</returns>
    private string ExpressionIndexDefaultCollationMatches(
        ExpectedIndexDefinition definition,
        ExpectedIndexKeyDefinition key,
        string optionIndex
    )
    {
        // WHY: Per-column deparsing omits key-level COLLATE. PostgreSQL derives the scalar
        // subquery's type and collation even with LIMIT 0; pg_collation_for reads that metadata,
        // not its NULL value. This avoids tuple reads and row-wise evaluation, not general
        // planner constant folding. The noncollatable branch avoids integer/boolean type errors.
        var expression = IndexDataExpression(key);
        var table = Qualified(definition.Table, definition.Schema);

        return $"""
            CASE WHEN i.indcollation[{optionIndex}] = 0
            THEN TRUE ELSE i.indcollation[{optionIndex}] = pg_catalog.to_regcollation(
            pg_catalog.pg_collation_for((SELECT {expression}
            FROM {table} LIMIT 0)))::oid END
            """;
    }

    private List<string> IndexExpressionSql(
        ExpectedIndexKeyDefinition key,
        string relationOid
    )
    {
        var storedExpression = IndexStoredExpression(key);
        var expression = key.Expression ?? _expressionRenderer.Render(storedExpression!);
        List<(string Sql, bool IsValueExpression)> roots =
        [
            (expression, false),
            ($"({expression})", false),
        ];

        if (storedExpression is not null)
        {
            var catalogCandidate = _expressionRenderer.RenderCatalogCandidateSql(storedExpression, Literal);
            var deparsedCandidate = _expressionRenderer.RenderCatalogDeparsedCandidateSql(
                storedExpression,
                Literal);

            roots.Add((catalogCandidate, true));
            roots.Add(($"({Literal("(")} || {catalogCandidate} || {Literal(")")})", true));
            roots.Add((deparsedCandidate, true));
            roots.Add(($"({Literal("(")} || {deparsedCandidate} || {Literal(")")})", true));
            if (_expressionRenderer.RenderCatalogNativeDeparsedCandidateSql(
                    storedExpression,
                    Literal,
                    relationOid,
                    prettyIndexBooleanOperands: true) is { } nativeCandidate)
            {
                // WHY: Index keys use the same source-aware native special forms
                // and coercions as CHECK/generated expressions. Keep the ordinary
                // and pretty candidates; only add this finite exact native form.
                roots.Add((nativeCandidate, true));
                roots.Add(($"({Literal("(")} || {nativeCandidate} || {Literal(")")})", true));
            }

            if (_expressionRenderer.RenderCatalogIndexCastCandidateSql(storedExpression, Literal) is { } indexCast)
            {
                roots.Add((indexCast, true));
            }

            if (_expressionRenderer.RenderCatalogTemporalPrecisionCandidateSql(
                    storedExpression,
                    Literal,
                    relationOid,
                    prettyIndexBooleanOperands: true) is { } temporalPrecision)
            {
                roots.Add((temporalPrecision, true));
                roots.Add(($"({Literal("(")} || {temporalPrecision} || {Literal(")")})", true));
            }
        }

        // WHY: pg_get_indexdef with a column position returns only the expression. Collation
        // and operator-class decorations are matched separately by physical catalog identity.
        return roots
            .Select(root => root.IsValueExpression
                ? root.Sql
                : Literal(root.Sql))
            .Distinct(StringComparer.Ordinal)

            // WHY: Keep explicit fluent materialization and its existing
            // ownership/evaluation boundary instead of an implicit spread.
            // ReSharper disable once UseCollectionExpression
            .ToList();
    }

    /// <summary>Resolves the expression shape PostgreSQL stores after removing top-level collation nodes.</summary>
    /// <param name="key">The immutable authored index key.</param>
    /// <returns>The stored structured operand; raw expressions and column keys return null.</returns>
    private static SafeMigrationSqlExpression? IndexStoredExpression(
        ExpectedIndexKeyDefinition key
    )
    {
        // WHY: ComputeIndexAttrs captures exprCollation before stripping top-level CollateExpr.
        // Nested collations remain part of the expression. Keep the authored tree intact for the
        // derived-collation proof, prerequisites, execution and contract fingerprint.
        var expression = key.StructuredExpression;
        while (expression is SafeMigrationSqlCollateExpression collate)
        {
            expression = collate.Operand;
        }

        return expression;
    }

    private string CatalogPathMatches(
        string oidExpression,
        string catalog,
        string alias,
        string namespaceColumn,
        string nameColumn,
        string expectedPath
    )
    {
        var parts = expectedPath.Split('.');
        if (parts.Length is < 1 or > 2
            || parts.Any(static part => string.IsNullOrWhiteSpace(part)))
        {
            throw new NotSupportedException(
                "A PostgreSQL catalog identifier must be an unqualified name or schema-qualified name.");
        }

        var name = parts[^1];

        // WHY: Same-spelling classes in another schema are not the native
        // unqualified ResolveOpClass binding. Visibility is checked against
        // the actual stored OID; explicit schemas retain exact identities.
        var namespaceCondition = parts.Length == 1
            ? $" AND pg_catalog.pg_opclass_is_visible({alias}.oid)"
            : $" AND ns.nspname = {Literal(parts[0])}";

        return $"""
            EXISTS (SELECT 1 FROM {catalog} {alias}
            JOIN pg_catalog.pg_namespace ns ON ns.oid = {alias}.{namespaceColumn}
            WHERE {alias}.oid = {oidExpression}
            AND {alias}.{nameColumn} = {Literal(name)}{namespaceCondition})
            """;
    }

    private string CatalogIdentifierMatches(
        string oidExpression,
        string catalog,
        string alias,
        string namespaceColumn,
        string nameColumn,
        SafeMigrationCollationIdentifier expected
    )
    {
        var namespaceCondition = expected.Schema is null

            // WHY: The same collation name in a different schema can implement
            // different equality. Match the actual visible unqualified binding,
            // not any object that happens to carry the requested name.
            ? $" AND pg_catalog.pg_collation_is_visible({alias}.oid)"
            : $" AND ns.nspname = {Literal(expected.Schema)}";

        return $"""
            EXISTS (SELECT 1 FROM {catalog} {alias}
            JOIN pg_catalog.pg_namespace ns ON ns.oid = {alias}.{namespaceColumn}
            WHERE {alias}.oid = {oidExpression}
            AND {alias}.{nameColumn} = {Literal(expected.Name)}{namespaceCondition})
            """;
    }

    private string IndexExists(
        string name,
        string? schema
    ) => $"""
        EXISTS (SELECT 1 FROM pg_catalog.pg_class idx
        JOIN pg_catalog.pg_namespace n ON n.oid = idx.relnamespace
        WHERE n.nspname = {SchemaExpression(schema)}
        AND idx.relname = {Literal(name)}
        AND idx.relkind IN ('i', 'I'))
        """;

    private string IndexExists(
        string name,
        string? schema,
        string table
    ) => $"""
        EXISTS (SELECT 1 FROM pg_catalog.pg_index i
        JOIN pg_catalog.pg_class idx ON idx.oid = i.indexrelid
        JOIN pg_catalog.pg_class tbl ON tbl.oid = i.indrelid
        JOIN pg_catalog.pg_namespace n ON n.oid = idx.relnamespace
        WHERE n.nspname = {SchemaExpression(schema)}
        AND idx.relname = {Literal(name)}
        AND tbl.relname = {Literal(table)}
        AND idx.relkind IN ('i', 'I'))
        """;

    private string IndependentIndexExists(
        string name,
        string? schema,
        string table
    ) => $"""
        EXISTS (SELECT 1 FROM pg_catalog.pg_index i
        JOIN pg_catalog.pg_class idx ON idx.oid = i.indexrelid
        JOIN pg_catalog.pg_class tbl ON tbl.oid = i.indrelid
        JOIN pg_catalog.pg_namespace n ON n.oid = idx.relnamespace
        WHERE n.nspname = {SchemaExpression(schema)}
        AND idx.relname = {Literal(name)}
        AND tbl.relname = {Literal(table)}
        AND idx.relkind IN ('i', 'I')
        AND NOT EXISTS (SELECT 1 FROM pg_catalog.pg_inherits inh
        WHERE inh.inhrelid = i.indexrelid)
        AND NOT EXISTS (SELECT 1 FROM pg_catalog.pg_constraint co
        WHERE co.conindid = i.indexrelid
        AND co.conrelid = i.indrelid AND co.contype IN ('p'::"char", 'u'::"char",
        'x'::"char")))
        """;

    private string ExpressionMatches(
        string catalogExpression,
        string expected
    ) => $"({catalogExpression} = {Literal(expected)} " + $"OR {catalogExpression} = {Literal($"({expected})")})";

    private string ExpressionMatches(
        string catalogExpression,
        SafeMigrationSqlExpression expected,
        string? relationOid = null,
        string? capturedSql = null
    )
    {
        if (capturedSql is not null)
        {
            // WHY: Captured EF SQL is the native source contract, not merely
            // another spelling of an AST rendered through CLR literal types.
            // Only the source-aware native deparser can certify its alternate.
            var capturedNative = _expressionRenderer.RenderCatalogCapturedNativeDeparsedCandidateSql(
                expected,
                Literal,
                relationOid);

            return $"({ExpressionMatches(catalogExpression, capturedSql)} "
                + $"OR {catalogExpression} = {capturedNative} "
                + $"OR {catalogExpression} = ({Literal("(")} || {capturedNative} || {Literal(")")}))";
        }

        var rendered = _expressionRenderer.Render(expected);
        var catalogCandidate = _expressionRenderer.RenderCatalogCandidateSql(expected, Literal);
        var deparsedCandidate = _expressionRenderer.RenderCatalogDeparsedCandidateSql(expected, Literal);
        var nativeCandidate = _expressionRenderer.RenderCatalogNativeDeparsedCandidateSql(
            expected,
            Literal,
            relationOid);

        IEnumerable<string> candidates = (string[])
        [
            Literal(rendered),
            Literal($"({rendered})"),
            catalogCandidate,
            $"({Literal("(")} || {catalogCandidate} || {Literal(")")})",
            deparsedCandidate,
            $"({Literal("(")} || {deparsedCandidate} || {Literal(")")})",
        ];

        if (nativeCandidate is not null)
        {
            // WHY: Simple structured expressions keep the existing six-slot
            // allocation shape. Only affected native literal/special forms
            // append their additional exact candidate and outer parentheses.
            candidates = candidates.Concat(
            [
                nativeCandidate,
                $"({Literal("(")} || {nativeCandidate} || {Literal(")")})",
            ]);
        }

        if (_expressionRenderer.RenderCatalogTemporalPrecisionCandidateSql(expected, Literal, relationOid)
            is { } temporalPrecision)
        {
            candidates = candidates.Concat(
            [
                temporalPrecision,
                $"({Literal("(")} || {temporalPrecision} || {Literal(")")})",
            ]);
        }

        var predicates = candidates
            .Distinct(StringComparer.Ordinal)
            .Select(candidate => $"{catalogExpression} = {candidate}");

        return $"({string.Join(" OR ", predicates)})";
    }
}
