namespace Doka.EntityFrameworkCore.SafeMigrations.SqlServer;

internal sealed partial class SqlServerSafeMigrationCatalogSqlBuilder
{
    /// <summary>Matches every authored column through one bounded catalog join.</summary>
    private string TableColumnsMatch(
        ExpectedTableDefinition definition
    )
    {
        List<ExpectedColumnDefinition>? computed = null;

        // WHY: Scan immutable column definitions without an interface enumerator.
        // ReSharper disable once ForCanBeConvertedToForeach
        // ReSharper disable once LoopCanBeConvertedToQuery
        for (var ordinal = 0; ordinal < definition.Columns.Count; ordinal++)
        {
            var column = definition.Columns[ordinal];
            if (SqlServerComputedColumnContract.IsComputed(column))
            {
                (computed ??= []).Add(column);
            }
        }

        if (computed is not null)
        {
            // WHY: Ordinary columns retain the shared aggregate fast path; only
            // computed members need native compiler-owned definition identities.
            var ordinary = definition
                .Columns
                .Where(static column
                    => !SqlServerComputedColumnContract.IsComputed(column))

                // WHY: Retain this explicit fluent snapshot instead of a collection-spread rewrite.
                // ReSharper disable once UseCollectionExpression
                .ToArray();

            var predicates = computed.Select(column => ColumnMatches(definition.Table, definition.Schema, column));
            if (ordinary.Length != 0)
            {
                predicates = predicates.Prepend(
                    TableColumnsMatch(
                        new ExpectedTableDefinition(
                            definition.Table,
                            ordinary,
                            definition.Schema)));
            }

            return "(" + string.Join(") AND (", predicates) + ")";
        }

        // WHY: Derived VALUES has no INSERT row-count limit. One catalog
        // join preserves the 1,024-column contract without compiling a
        // separate correlated column/default/identity probe for every row.
        var sql = new StringBuilder(2048 + definition.Columns.Count * 192)
            .Append("NOT EXISTS (SELECT 1 FROM (VALUES ");

        var hasIdentity = false;
        var hasDefaults = false;

        // WHY: Preserve expected column order while placing VALUES separators.
        // ReSharper disable once ForCanBeConvertedToForeach
        // ReSharper disable once LoopCanBeConvertedToQuery
        for (var index = 0; index < definition.Columns.Count; index++)
        {
            var column = definition.Columns[index];
            if (!TryGetColumnType(column, out var type)
                || !TryGetIdentity(column, out var identity, out var seed, out var increment))
            {
                return "1 = 0";
            }

            hasIdentity |= identity;
            if (index != 0)
            {
                sql.Append(", ");
            }

            sql
                .Append('(')
                .Append(Literal(column.Name))
                .Append(", ")
                .Append(Literal(type.Name))
                .Append(
                    column.IsNullable
                        ? ", 1"
                        : ", 0")
                .Append(
                    identity
                        ? ", 1, "
                        : ", 0, ");

            AppendTableColumnOptionalFacet(sql, type.Length);
            sql.Append(", ");
            AppendTableColumnOptionalFacet(sql, type.Precision);
            sql.Append(", ");
            AppendTableColumnOptionalFacet(sql, type.Scale);
            sql.Append(
                type.IsCharacter
                    ? ", 1, "
                    : ", 0, ");

            sql.Append(
                type.IsCharacter switch
                {
                    false => "CAST(NULL AS nvarchar(128))",
                    true when column.Collation is null
                        => "CONVERT(sysname, DATABASEPROPERTYEX(DB_NAME(), 'Collation'))",
                    true => Literal(column.Collation.Name),
                });

            sql.Append(", ");
            AppendTableColumnIdentityFacet(
                sql,
                identity
                    ? seed
                    : null);

            sql.Append(", ");
            AppendTableColumnIdentityFacet(
                sql,
                identity
                    ? increment
                    : null);

            sql.Append(", ");
            if (column.DefaultValue.Kind == SafeMigrationDefaultValueKind.None)
            {
                sql.Append("CAST(NULL AS nvarchar(64))");
            }
            else
            {
                hasDefaults = true;
                sql.Append(
                    Literal(
                        ContractFingerprint(
                            "default",
                            definition.Schema,
                            definition.Table,
                            column.Name,
                            DefaultExpression(column))));
            }

            sql.Append(')');
        }

        // WHY: Constant-folded boundary spaces survive cleanup; the raw command
        // only replaces existing SQL separator spaces with single LF characters.
        sql
            .Append(
                """
                ) expected(name, type_name, is_nullable, is_identity, max_length, precision_value, scale_value,
                is_character, collation_name, identity_seed, identity_increment, default_fingerprint)
                LEFT JOIN sys.columns c ON c.object_id =
                """
                + " ")
            .Append(TableId(definition.Table, definition.Schema))
            .Append(
                " "
                + """
                AND c.name = expected.name
                LEFT JOIN sys.types ty ON ty.user_type_id = c.user_type_id
                """
                + " ");

        // WHY: SQL Server expands these catalog views during compilation. Ordinary
        // no-identity/no-default contracts need only the sys.columns absence facets,
        // not optional metadata joins. Mixed authored contracts retain their proofs.
        if (hasIdentity)
        {
            sql.Append(
                """
                LEFT JOIN sys.identity_columns identity_column ON identity_column.object_id = c.object_id
                AND identity_column.column_id = c.column_id
                """
                + " ");
        }

        if (hasDefaults)
        {
            sql.Append(
                """
                LEFT JOIN sys.default_constraints dc ON dc.parent_object_id = c.object_id
                AND dc.parent_column_id = c.column_id
                LEFT JOIN sys.extended_properties ep ON ep.class = 1 AND ep.major_id = dc.object_id
                AND ep.minor_id = 0 AND ep.name = N'Doka:SafeMigrations:Contract'
                """
                + " ");
        }

        // WHY: NOT(predicate) would discard UNKNOWN. CASE treats absent
        // columns, missing identity metadata, and missing stamps as a
        // mismatch, preserving the original positive EXISTS semantics.
        sql
            .Append(
                """
                WHERE CASE WHEN c.column_id IS NOT NULL
                AND ty.name = expected.type_name AND ty.is_user_defined = 0 AND ty.is_assembly_type = 0
                AND c.is_nullable = expected.is_nullable AND c.is_identity = expected.is_identity
                AND c.is_computed = 0 AND c.is_sparse = 0 AND c.is_column_set = 0 AND c.is_rowguidcol = 0
                AND c.is_filestream = 0 AND c.is_hidden = 0 AND c.generated_always_type = 0
                """
                + " ")

            // WHY: Whole-table matching must reject the same unsupported storage as
            // standalone column matching, rather than certifying an encrypted or RULE-bound column.
            .Append(
                """
                AND c.rule_object_id = 0 AND c.encryption_type IS NULL
                AND (expected.max_length IS NULL OR c.max_length = expected.max_length)
                AND (expected.precision_value IS NULL OR c.precision = expected.precision_value)
                AND (expected.scale_value IS NULL OR c.scale = expected.scale_value)
                AND (expected.is_character = 0 OR c.collation_name = expected.collation_name)
                """
                + " ");

        if (hasIdentity)
        {
            sql.Append(
                """
                AND (expected.is_identity = 0 OR (identity_column.is_not_for_replication = 0
                AND TRY_CONVERT(decimal(38,0), identity_column.seed_value) = expected.identity_seed
                AND TRY_CONVERT(decimal(38,0), identity_column.increment_value)
                = expected.identity_increment))
                """
                + " ");
        }

        if (hasDefaults)
        {
            sql.Append(
                """
                AND ((expected.default_fingerprint IS NULL AND c.default_object_id = 0)
                OR (expected.default_fingerprint IS NOT NULL AND dc.object_id IS NOT NULL
                AND CONVERT(nvarchar(64), ep.value) = expected.default_fingerprint
                COLLATE Latin1_General_100_BIN2))
                """
                + " ");
        }
        else
        {
            sql.Append("AND c.default_object_id = 0 ");
        }

        sql.Append("THEN 0 ELSE 1 END = 1)");

        return sql.ToString();
    }

    /// <summary>Types optional numeric facets so absent VALUES entries cannot change inference.</summary>
    private static void AppendTableColumnOptionalFacet(
        StringBuilder sql,
        int? value
    ) => sql.Append(
        value is null
            ? "CAST(NULL AS int)"
            : value.Value.ToString(CultureInfo.InvariantCulture));

    /// <summary>Preserves full signed identity values without narrowing the catalog conversion.</summary>
    private static void AppendTableColumnIdentityFacet(
        StringBuilder sql,
        long? value
    )
    {
        sql
            .Append("CAST(")
            .Append(
                value is null
                    ? "NULL"
                    : value.Value.ToString(CultureInfo.InvariantCulture))
            .Append(" AS decimal(38,0))");
    }
}
