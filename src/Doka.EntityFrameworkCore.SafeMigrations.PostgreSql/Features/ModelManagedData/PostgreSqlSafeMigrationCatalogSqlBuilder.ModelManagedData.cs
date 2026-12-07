namespace Doka.EntityFrameworkCore.SafeMigrations.PostgreSql;

internal sealed partial class PostgreSqlSafeMigrationCatalogSqlBuilder
{
    /// <summary>Classifies temporal mapping failures before rendering a seed relation or mutation.</summary>
    private string? GetUnsupportedModelManagedTemporalFeature(
        SafeMigrationIntent intent
    )
    {
        if (intent is not ModelManagedDataIntent managed)
        {
            return null;
        }

        return GetUnsupportedTemporalValues(managed.KeyColumnTypes, managed.KeyValues)
            ?? intent switch
            {
                EnsureModelManagedDataIntent value => GetUnsupportedTemporalValues(value.ColumnTypes, value.Values),
                UpdateModelManagedDataIntent value => GetUnsupportedTemporalValues(value.ColumnTypes, value.OldValues)
                    ?? GetUnsupportedTemporalValues(value.ColumnTypes, value.NewValues),
                DeleteModelManagedDataIntent value => GetUnsupportedTemporalValues(value.ColumnTypes, value.OldValues),
                _ => null,
            };
    }

    /// <summary>Scans only value-sensitive temporal columns with their native mappings and matrix ordinals.</summary>
    private string? GetUnsupportedTemporalValues(
        IReadOnlyList<string> types,
        ModelManagedDataMatrix values
    )
    {
        // WHY: The native type and each immutable matrix cell share this ordinal.
        // Other column families never need a row scan or a per-cell mapping lookup.
        // ReSharper disable once ForCanBeConvertedToForeach
        // ReSharper disable once LoopCanBeConvertedToQuery
        for (var column = 0; column < types.Count; column++)
        {
            var mapping = _typeMappingSource.FindMapping(types[column]);
            if (mapping is null)
            {
                continue;
            }

            var temporal = PostgreSqlTemporalLiteral.IsNativeTemporalMapping(mapping)
                || (mapping.ElementTypeMapping is RelationalTypeMapping element
                    && PostgreSqlTemporalLiteral.IsNativeTemporalMapping(element));

            if (!temporal)
            {
                continue;
            }

            // WHY: Use the immutable matrix's native row/column access without copying values.
            // ReSharper disable once ForCanBeConvertedToForeach
            // ReSharper disable once LoopCanBeConvertedToQuery
            for (var row = 0; row < values.RowCount; row++)
            {
                var value = values.GetUnsafeValue(row, column);
                if (value is not (DateOnly or TimeOnly or DateTime or DateTimeOffset or TimeSpan))
                {
                    continue;
                }

                var valueMapping = mapping.ClrType.IsInstanceOfType(value)
                    ? mapping
                    : _typeMappingSource.FindMapping(value.GetType(), types[column]);

                if (valueMapping is null)
                {
                    return "temporal_literal_mapping";
                }

                if (PostgreSqlTemporalLiteral.GetUnsupportedFeature(valueMapping, value) is { } feature)
                {
                    return feature;
                }
            }
        }

        return null;
    }

    private PostgreSqlSafeMigrationRuntimePlan BuildEnsureModelManagedData(
        EnsureModelManagedDataIntent intent
    )
    {
        var relation = ExpectedRelation(intent, ("t", intent.Columns, intent.ColumnTypes, intent.Values));
        var table = Qualified(intent.Table, intent.Schema);
        var keyMatch = KeyMatch(intent, "doka_actual", "doka_expected");
        var targetMatch = ColumnMatch(
            intent.Columns,
            intent.ColumnTypes,
            "doka_actual",
            "doka_expected",
            "t");

        var found = $"doka_actual.{Delimited(intent.KeyColumns[0])} IS NOT NULL";
        var uniqueCollision = UniqueCollision(intent, intent.UniqueKeys, relation, "t");
        var state = $"""
            (SELECT CASE WHEN COALESCE(BOOL_OR(({found})
            AND NOT ({targetMatch})), FALSE)
            THEN 'different'
            WHEN {uniqueCollision}
            THEN 'data_blocked'
            WHEN COALESCE(BOOL_OR(NOT ({found})), FALSE)
            THEN 'missing' ELSE 'matching' END
            FROM {relation}
            LEFT JOIN {table} AS doka_actual ON {keyMatch})
            """;

        var postcondition = $"""
            NOT EXISTS (SELECT 1 FROM {relation}
            LEFT JOIN {table} AS doka_actual ON {keyMatch}
            WHERE NOT ({found})
            OR NOT ({targetMatch}))
            """;

        var rowEvidence = $"""
            (SELECT STRING_AGG(CASE WHEN NOT ({found})
            THEN '0'
            WHEN ({targetMatch})
            THEN '2' ELSE '3' END, '' ORDER BY doka_expected.{Delimited("r")})
            FROM {relation}
            LEFT JOIN {table} AS doka_actual ON {keyMatch})
            """;

        return Plan(state, postcondition) with
        {
            DifferentDifference = ModelManagedRowContentDifference(),
            ModelManagedRowEvidenceExpression = rowEvidence,
            ModelManagedRowCount = intent.RowCount,
        };
    }

    private PostgreSqlSafeMigrationRuntimePlan BuildUpdateModelManagedData(
        UpdateModelManagedDataIntent intent
    )
    {
        var relation = ExpectedRelation(
            intent,
            ("o", intent.Columns, intent.ColumnTypes, intent.OldValues),
            ("n", intent.Columns, intent.ColumnTypes, intent.NewValues));

        var table = Qualified(intent.Table, intent.Schema);
        var keyMatch = KeyMatch(intent, "doka_actual", "doka_expected");
        var sourceMatch = ColumnMatch(
            intent.Columns,
            intent.ColumnTypes,
            "doka_actual",
            "doka_expected",
            "o");

        var targetMatch = ColumnMatch(
            intent.Columns,
            intent.ColumnTypes,
            "doka_actual",
            "doka_expected",
            "n");

        var found = $"doka_actual.{Delimited(intent.KeyColumns[0])} IS NOT NULL";
        var uniqueCollision = UniqueCollision(intent, intent.UniqueKeys, relation, "n");
        var state = $"""
            (SELECT CASE WHEN COALESCE(BOOL_OR(NOT ({found})),
            FALSE) THEN 'prerequisite_missing'
            WHEN COALESCE(BOOL_OR(NOT ({sourceMatch})
            AND NOT ({targetMatch})), FALSE)
            THEN 'different'
            WHEN {uniqueCollision}
            THEN 'data_blocked'
            WHEN NOT COALESCE(BOOL_OR(NOT ({targetMatch})), FALSE)
            THEN 'matching' ELSE 'transition_ready' END
            FROM {relation}
            LEFT JOIN {table} AS doka_actual ON {keyMatch})
            """;

        var postcondition = $"""
            NOT EXISTS (SELECT 1 FROM {relation}
            LEFT JOIN {table} AS doka_actual ON {keyMatch}
            WHERE NOT ({found})
            OR NOT ({targetMatch}))
            """;

        var rowEvidence = $"""
            (SELECT STRING_AGG(CASE WHEN NOT ({found})
            THEN '0'
            WHEN ({targetMatch})
            THEN '2'
            WHEN ({sourceMatch})
            THEN '1' ELSE '3' END, '' ORDER BY doka_expected.{Delimited("r")})
            FROM {relation}
            LEFT JOIN {table} AS doka_actual ON {keyMatch})
            """;

        return Plan(state, postcondition) with
        {
            DifferentDifference = ModelManagedRowContentDifference(),
            ModelManagedRowEvidenceExpression = rowEvidence,
            ModelManagedRowCount = intent.RowCount,
        };
    }

    private PostgreSqlSafeMigrationRuntimePlan BuildDeleteModelManagedData(
        DeleteModelManagedDataIntent intent
    )
    {
        var relation = ExpectedRelation(intent, ("o", intent.Columns, intent.ColumnTypes, intent.OldValues));
        var table = Qualified(intent.Table, intent.Schema);
        var keyMatch = KeyMatch(intent, "doka_actual", "doka_expected");
        var sourceMatch = ColumnMatch(
            intent.Columns,
            intent.ColumnTypes,
            "doka_actual",
            "doka_expected",
            "o");

        var found = $"doka_actual.{Delimited(intent.KeyColumns[0])} IS NOT NULL";
        var dependencyExists = DependencyExists(intent, relation);
        var unmodeledDependency = UnmodeledIncomingForeignKey(intent);
        var unsafeEnforcement = UnsafeIncomingForeignKeyEnforcement(intent);
        var state = $"""
            (SELECT CASE WHEN ({unmodeledDependency})
            OR ({unsafeEnforcement})
            THEN 'unsupported'
            WHEN COALESCE(BOOL_OR(({found})
            AND NOT ({sourceMatch})), FALSE)
            THEN 'different'
            WHEN {dependencyExists}
            THEN 'data_blocked'
            WHEN NOT COALESCE(BOOL_OR({found}), FALSE)
            THEN 'missing' ELSE 'transition_ready' END
            FROM {relation}
            LEFT JOIN {table} AS doka_actual ON {keyMatch})
            """;

        var postcondition = $"""
            NOT EXISTS (SELECT 1 FROM {relation}
            JOIN {table} AS doka_actual ON {keyMatch})
            """;

        var rowEvidence = $"""
            (SELECT STRING_AGG(CASE WHEN NOT ({found})
            THEN '0'
            WHEN ({sourceMatch})
            THEN '1' ELSE '3' END, '' ORDER BY doka_expected.{Delimited("r")})
            FROM {relation}
            LEFT JOIN {table} AS doka_actual ON {keyMatch})
            """;

        return Plan(state, postcondition) with
        {
            DifferentDifference = ModelManagedRowContentDifference(),
            ModelManagedRowEvidenceExpression = rowEvidence,
            ModelManagedDependencyCountsExpression = DependencyCounts(intent, relation),
            ModelManagedRowCount = intent.RowCount,
            ModelManagedDependencyCount = intent.ForeignKeys.Count,
            ModelManagedDeleteLockTable = table,
        };
    }

    private static SafeMigrationFacetDifference ModelManagedRowContentDifference() => new(
        "model_managed_row_content",
        "modeled",
        "different_or_conflicting");

    internal string BuildModelManagedDataMutationSql(
        ModelManagedDataIntent intent
    ) => intent switch
    {
        EnsureModelManagedDataIntent value => BuildEnsureMutation(value),
        UpdateModelManagedDataIntent value => BuildUpdateMutation(value),
        DeleteModelManagedDataIntent value => BuildDeleteMutation(value),
        _ => throw new ArgumentOutOfRangeException(nameof(intent)),
    };

    private string BuildEnsureMutation(
        EnsureModelManagedDataIntent intent
    )
    {
        var relation = ExpectedRelation(intent, ("t", intent.Columns, intent.ColumnTypes, intent.Values));
        var table = Qualified(intent.Table, intent.Schema);
        var keyMatch = KeyMatch(intent, "doka_actual", "doka_expected");
        var insertColumns = string.Join(", ", intent.Columns.Select(Delimited));
        var insertValues = string.Join(", ", ColumnAliases(intent.Columns.Count, "doka_expected", "t"));

        return $"""
            INSERT INTO {table} ({insertColumns}) SELECT
            {insertValues}
            FROM {relation}
            WHERE NOT EXISTS (SELECT 1 FROM {table} AS doka_actual
            WHERE {keyMatch})
            """;
    }

    private string BuildUpdateMutation(
        UpdateModelManagedDataIntent intent
    )
    {
        var relation = ExpectedRelation(
            intent,
            ("o", intent.Columns, intent.ColumnTypes, intent.OldValues),
            ("n", intent.Columns, intent.ColumnTypes, intent.NewValues));

        var table = Qualified(intent.Table, intent.Schema);
        var keyMatch = KeyMatch(intent, "doka_actual", "doka_expected");
        var sourceMatch = ColumnMatch(
            intent.Columns,
            intent.ColumnTypes,
            "doka_actual",
            "doka_expected",
            "o");

        var targetMatch = ColumnMatch(
            intent.Columns,
            intent.ColumnTypes,
            "doka_actual",
            "doka_expected",
            "n");

        var assignments = string.Join(
            ", ",
            intent.Columns.Select((column, ordinal) =>
                $"{Delimited(column)} = doka_expected.{Delimited($"n{ordinal}")}"));

        return $"""
            UPDATE {table} AS doka_actual SET {assignments}
            FROM {relation}
            WHERE {keyMatch}
            AND ({sourceMatch})
            AND NOT ({targetMatch})
            """;
    }

    private string BuildDeleteMutation(
        DeleteModelManagedDataIntent intent
    )
    {
        var relation = ExpectedRelation(intent, ("o", intent.Columns, intent.ColumnTypes, intent.OldValues));
        var table = Qualified(intent.Table, intent.Schema);
        var keyMatch = KeyMatch(intent, "doka_actual", "doka_expected");
        var sourceMatch = ColumnMatch(
            intent.Columns,
            intent.ColumnTypes,
            "doka_actual",
            "doka_expected",
            "o");

        var dependencyExists = DependencyExists(intent, relation);

        return $"""
            DELETE FROM {table} AS doka_actual USING {relation}
            WHERE {keyMatch}
            AND ({sourceMatch})
            AND NOT ({dependencyExists})
            """;
    }

    private string BuildModelManagedDataPrerequisite(
        ModelManagedDataIntent intent
    )
    {
        var columns = intent
            .KeyColumns
            .Concat(intent.Columns)
            .Distinct(StringComparer.Ordinal)

            // WHY: Keep explicit fluent materialization and its existing
            // ownership/evaluation boundary instead of an implicit spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray();

        List<string> predicates =
        [
            TableAndColumnsExist(intent.Table, intent.Schema, columns),
        ];

        if (intent is DeleteModelManagedDataIntent deletion)
        {
            predicates.AddRange(
                deletion.ForeignKeys.Select(foreignKey =>
                    TableAndColumnsExist(foreignKey.Table, foreignKey.Schema, foreignKey.Columns)));
        }

        return string.Join(" AND ", predicates.Select(static predicate => $"({predicate})"));
    }

    private string ExpectedRelation(
        ModelManagedDataIntent intent,
        params (string Prefix, IReadOnlyList<string> Columns, IReadOnlyList<string> Types,
            ModelManagedDataMatrix Values)[] matrices
    )
    {
        var aliases = new List<string>(
            1 + intent.KeyColumns.Count + matrices.Sum(static matrix => matrix.Columns.Count))
        {
            "r",
        };

        aliases.AddRange(
            Enumerable
                .Range(0, intent.KeyColumns.Count)
                .Select(static ordinal => $"k{ordinal}"));

        foreach (var matrix in matrices)
        {
            aliases.AddRange(
                Enumerable
                    .Range(0, matrix.Columns.Count)
                    .Select(ordinal => $"{matrix.Prefix}{ordinal}"));
        }

        var rows = new string[intent.RowCount];

        // WHY: Keep each authored row's protocol ordinal and output position aligned.
        // ReSharper disable once ForCanBeConvertedToForeach
        // ReSharper disable once LoopCanBeConvertedToQuery
        for (var row = 0; row < intent.RowCount; row++)
        {
            var values = new List<string>(aliases.Count)
            {
                row.ToString(CultureInfo.InvariantCulture),
            };

            // WHY: Read each key matrix cell with its corresponding declared store type.
            // ReSharper disable once ForCanBeConvertedToForeach
            // ReSharper disable once LoopCanBeConvertedToQuery
            for (var column = 0; column < intent.KeyColumns.Count; column++)
            {
                values.Add(TypedValue(intent.KeyValues.GetUnsafeValue(row, column), intent.KeyColumnTypes[column]));
            }

            foreach (var matrix in matrices)
            {
                // WHY: Keep matrix values and declared types aligned by column ordinal.
                // ReSharper disable once ForCanBeConvertedToForeach
                // ReSharper disable once LoopCanBeConvertedToQuery
                for (var column = 0; column < matrix.Columns.Count; column++)
                {
                    values.Add(TypedValue(matrix.Values.GetUnsafeValue(row, column), matrix.Types[column]));
                }
            }

            rows[row] = $"({string.Join(", ", values)})";
        }

        return $"(VALUES {string.Join(", ", rows)}) AS doka_expected("
            + $"{string.Join(", ", aliases.Select(Delimited))})";
    }

    private string TypedValue(
        object? value,
        string storeType
    )
    {
        var mapping = value is null
            ? _typeMappingSource.FindMapping(storeType)
            : _typeMappingSource.FindMapping(value.GetType(), storeType);

        var mappedStoreType = (mapping
                ?? throw new NotSupportedException(
                    $"PostgreSQL has no type mapping for store type '{storeType}'."))
            .StoreType;

        return $"{ValueLiteral(value, storeType)}::{mappedStoreType}";
    }

    private string KeyMatch(
        ModelManagedDataIntent intent,
        string actualAlias,
        string expectedAlias
    ) => string.Join(
        " AND ",
        intent.KeyColumns.Select((column, ordinal) =>
            $"""
            {actualAlias}.{Delimited(column)} IS NOT DISTINCT
            FROM {expectedAlias}.{Delimited($"k{ordinal}")}
            """));

    private string ColumnMatch(
        IReadOnlyList<string> columns,
        IReadOnlyList<string> columnTypes,
        string actualAlias,
        string expectedAlias,
        string prefix
    ) => string.Join(
        " AND ",
        columns.Select((column, ordinal) => ColumnValueMatch(
            $"{actualAlias}.{Delimited(column)}",
            $"{expectedAlias}.{Delimited($"{prefix}{ordinal}")}",
            columnTypes[ordinal])));

    private static string ColumnValueMatch(
        string actual,
        string expected,
        string storeType
    )
    {
        var normalizedStoreType = storeType.Trim();
        if (!StringComparer.OrdinalIgnoreCase.Equals(normalizedStoreType, "json")
            && !StringComparer.OrdinalIgnoreCase.Equals(normalizedStoreType, "jsonb"))
        {
            return $"{actual} IS NOT DISTINCT FROM {expected}";
        }

        // WHY: PostgreSQL defines ordinary comparison operators for jsonb but
        // not json. Comparing both native JSON types through jsonb provides one
        // null-safe document contract while preserving SQL NULL separately.
        return $"({actual})::jsonb IS NOT DISTINCT FROM ({expected})::jsonb";
    }

    private IEnumerable<string> ColumnAliases(
        int count,
        string alias,
        string prefix
    ) => Enumerable
        .Range(0, count)
        .Select(ordinal => $"{alias}.{Delimited($"{prefix}{ordinal}")}");

    private string UniqueCollision(
        ModelManagedDataIntent intent,
        IReadOnlyList<ExpectedModelManagedDataUniqueKeyDefinition> uniqueKeys,
        string relation,
        string targetPrefix
    )
    {
        if (uniqueKeys.Count == 0)
        {
            return "FALSE";
        }

        var collisions = uniqueKeys.Select(uniqueKey =>
        {
            var uniqueMatch = string.Join(
                " AND ",
                uniqueKey.Columns.Select(column =>
                {
                    var ordinal = ColumnOrdinal(intent.Columns, column);

                    return $"doka_conflict.{Delimited(column)} IS NOT DISTINCT FROM "
                        + $"doka_expected.{Delimited($"{targetPrefix}{ordinal}")}";
                }));

            var nonNullTarget = string.Join(
                " AND ",
                uniqueKey.Columns.Select(column =>
                {
                    var ordinal = ColumnOrdinal(intent.Columns, column);

                    return $"doka_expected.{Delimited($"{targetPrefix}{ordinal}")} IS NOT NULL";
                }));

            var sameKey = KeyMatch(intent, "doka_conflict", "doka_expected");

            return $"""
                EXISTS (SELECT 1 FROM {relation}
                JOIN {Qualified(intent.Table, intent.Schema)} AS doka_conflict ON {uniqueMatch}
                WHERE ({nonNullTarget})
                AND NOT ({sameKey}))
                """;
        });

        return $"({string.Join(" OR ", collisions)})";
    }

    private string DependencyExists(
        DeleteModelManagedDataIntent intent,
        string relation
    )
    {
        if (intent.ForeignKeys.Count == 0)
        {
            return "FALSE";
        }

        var dependencies = intent.ForeignKeys.Select(foreignKey =>
        {
            var match = string.Join(
                " AND ",
                foreignKey.Columns.Select((column, ordinal) =>
                {
                    var principalOrdinal = ColumnOrdinal(intent.Columns, foreignKey.PrincipalColumns[ordinal]);

                    return $"doka_dependent.{Delimited(column)} IS NOT DISTINCT FROM "
                        + $"doka_expected.{Delimited($"o{principalOrdinal}")}";
                }));

            return $"""
                EXISTS (SELECT 1 FROM {relation}
                JOIN {Qualified(foreignKey.Table, foreignKey.Schema)} AS doka_dependent ON {match})
                """;
        });

        return $"({string.Join(" OR ", dependencies)})";
    }

    private string DependencyCounts(
        DeleteModelManagedDataIntent intent,
        string relation
    )
    {
        if (intent.ForeignKeys.Count == 0)
        {
            return "''";
        }

        var counts = intent.ForeignKeys.Select(foreignKey =>
        {
            var match = string.Join(
                " AND ",
                foreignKey.Columns.Select((column, ordinal) =>
                {
                    var principalOrdinal = ColumnOrdinal(intent.Columns, foreignKey.PrincipalColumns[ordinal]);

                    return $"doka_dependent.{Delimited(column)} IS NOT DISTINCT FROM "
                        + $"doka_expected.{Delimited($"o{principalOrdinal}")}";
                }));

            return $"""
                (SELECT COUNT(*) FROM {relation}
                JOIN {Qualified(foreignKey.Table, foreignKey.Schema)} AS doka_dependent ON {match})::text
                """;
        });

        return $"CONCAT_WS(',', {string.Join(", ", counts)})";
    }

    private string UnmodeledIncomingForeignKey(
        DeleteModelManagedDataIntent intent
    )
    {
        var modeledShapes = intent.ForeignKeys.Select(ModelManagedForeignKeyShape);

        var modeled = intent.ForeignKeys.Count == 0
            ? "FALSE"
            : $"({string.Join(" OR ", modeledShapes)})";

        // PostgreSQL can expose incoming constraints that are absent from the
        // source model. Without frozen dependent columns no static CAS delete
        // can exclude their side effects, so that catalog shape is unsupported.
        return $"""
            EXISTS (SELECT 1 FROM pg_catalog.pg_constraint constraint_row
            JOIN pg_catalog.pg_class dependent_table ON dependent_table.oid = constraint_row.conrelid
            JOIN pg_catalog.pg_namespace dependent_namespace ON dependent_namespace.oid
            = dependent_table.relnamespace
            WHERE constraint_row.contype = 'f'::"char"
            AND constraint_row.confrelid = {QualifiedRegclass(intent.Table, intent.Schema)}
            AND NOT ({modeled}))
            """;
    }

    /// <summary>Rejects incoming native relationships whose enforcement cannot support the delete fence.</summary>
    /// <param name="intent">The source-frozen parent delete with its captured dependent relationships.</param>
    /// <returns>A catalog-only missing-enforcement or native-trigger/session-bypass predicate.</returns>
    private string UnsafeIncomingForeignKeyEnforcement(
        DeleteModelManagedDataIntent intent
    )
    {
        var missingModeled = intent.ForeignKeys.Count == 0
            ? "FALSE"
            : string.Join(
                " OR ",
                intent.ForeignKeys.Select(foreignKey =>
                    $"""
                    NOT EXISTS (SELECT 1 FROM pg_catalog.pg_constraint constraint_row
                    JOIN pg_catalog.pg_class dependent_table ON dependent_table.oid = constraint_row.conrelid
                    JOIN pg_catalog.pg_namespace dependent_namespace
                    ON dependent_namespace.oid = dependent_table.relnamespace
                    WHERE constraint_row.contype = 'f'::"char"
                    AND constraint_row.confrelid = {QualifiedRegclass(intent.Table, intent.Schema)}
                    AND ({ModelManagedForeignKeyShape(foreignKey)})
                    AND ({ModelManagedForeignKeyEnforcementContract()}))
                    """));

        // WHY: Native FK checks supply the parent-lock fence. A missing,
        // disabled, or NOT ENFORCED counterpart cannot certify an empty child.
        // JSON keeps older catalogs parseable; an unknown enforcement verdict
        // on PostgreSQL 18 or newer fails closed. Privileged child-trigger
        // reconfiguration after qualification is outside the ordinary-writer
        // fence and must remain an independently coordinated enforcement change.

        return $"""
            (EXISTS (SELECT 1 FROM pg_catalog.pg_constraint constraint_row
            WHERE constraint_row.contype = 'f'::"char"
            AND constraint_row.confrelid = {QualifiedRegclass(intent.Table, intent.Schema)}
            AND (NOT ({ModelManagedForeignKeyEnforcementContract()})
            OR pg_catalog.current_setting('session_replication_role') = 'replica'
            OR EXISTS (SELECT 1 FROM pg_catalog.pg_trigger native_trigger
            WHERE native_trigger.tgconstraint = constraint_row.oid
            AND native_trigger.tgisinternal
            AND native_trigger.tgenabled NOT IN ('O'::"char", 'A'::"char")
            AND ((native_trigger.tgrelid = constraint_row.conrelid
            AND (native_trigger.tgtype & 20) <> 0)
            OR (native_trigger.tgrelid = constraint_row.confrelid
            AND (native_trigger.tgtype & 8) <> 0))))))
            OR ({missingModeled})
            """;
    }

    /// <summary>Compares a captured incoming relationship with the native FK column ordinals.</summary>
    /// <param name="foreignKey">The exact source-model relationship to compare.</param>
    /// <returns>The shared native shape predicate used by topology and enforcement qualification.</returns>
    private string ModelManagedForeignKeyShape(
        ExpectedModelManagedDataForeignKeyDefinition foreignKey
    ) => $"""
        (dependent_namespace.nspname = {SchemaExpression(foreignKey.Schema)}
        AND dependent_table.relname = {Literal(foreignKey.Table)} AND ARRAY(SELECT attribute.attname
        FROM unnest(constraint_row.conkey) WITH ORDINALITY AS key(attnum, ord)
        JOIN pg_catalog.pg_attribute attribute
        ON attribute.attrelid = constraint_row.conrelid AND attribute.attnum = key.attnum
        ORDER BY key.ord) = {NameArray(foreignKey.Columns)} AND ARRAY(SELECT attribute.attname
        FROM unnest(constraint_row.confkey) WITH ORDINALITY AS key(attnum, ord)
        JOIN pg_catalog.pg_attribute attribute
        ON attribute.attrelid = constraint_row.confrelid AND attribute.attnum = key.attnum
        ORDER BY key.ord) = {NameArray(foreignKey.PrincipalColumns)})
        """;

    /// <summary>Checks native enforcement without referring to a field absent before PostgreSQL 18.</summary>
    /// <returns>The version-qualified enforcement proof for the current native constraint alias.</returns>
    private static string ModelManagedForeignKeyEnforcementContract()
        => "COALESCE((pg_catalog.to_jsonb(constraint_row)->>'conenforced')::boolean, "
            + "pg_catalog.current_setting('server_version_num')::integer < 180000)";

    private static int ColumnOrdinal(
        IReadOnlyList<string> columns,
        string column
    )
    {
        // WHY: Return the actual matching column ordinal without a temporary projection.
        // ReSharper disable once ForCanBeConvertedToForeach
        // ReSharper disable once LoopCanBeConvertedToQuery
        for (var ordinal = 0; ordinal < columns.Count; ordinal++)
        {
            if (StringComparer.Ordinal.Equals(columns[ordinal], column))
            {
                return ordinal;
            }
        }

        throw new InvalidOperationException(
            $"Model-managed metadata references column '{column}' outside the captured value set.");
    }
}
