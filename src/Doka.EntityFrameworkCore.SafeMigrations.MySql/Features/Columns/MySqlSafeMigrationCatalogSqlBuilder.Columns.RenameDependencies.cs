namespace Doka.EntityFrameworkCore.SafeMigrations.MySql;

internal sealed partial class MySqlSafeMigrationCatalogSqlBuilder
{
    /// <summary>Marks a rename whose dependent columns match the definitions the migration supplies.</summary>
    internal const string RestatedColumnsVerifiedCode = "column_rename_dependents_verified";

    /// <summary>Refuses an operation because an uncovered default expression reads the column.</summary>
    internal const string DefaultDependencyCode = "default_expression_column_dependency";

    /// <summary>Refuses an operation because a check constraint reads the column.</summary>
    internal const string CheckDependencyCode = "check_constraint_column_dependency";

    /// <summary>Refuses an operation because a functional index reads the column.</summary>
    internal const string FunctionalIndexDependencyCode = "functional_index_column_dependency";

    // WHY: MySQL's INFORMATION_SCHEMA prints stored expressions with one level of escaping: a string
    // literal is \'...\' and an identifier is always backtick-quoted, independent of ANSI_QUOTES. Matching
    // both token kinds from left to right and keeping only identifiers removes literal text that merely
    // contains a quoted column name. Possessive groups keep the regular-expression stack bounded.
    private const string MySqlExpressionTokens =
        @"(`(?:[^`]|``)*+`)|\\'(?:\\\\(?:\\.|[^\\])|[^\\]|\\[^\\'])*+\\'";

    private const string MariaDbExpressionTokens = @"(`(?:[^`]|``)*+`)|'(?:[^'\\]|''|\\.)*+'";

    /// <summary>Requires every dependent of a combined rename to match before anything changes.</summary>
    /// <param name="intent">The rename.</param>
    /// <param name="plan">The plan to qualify.</param>
    /// <param name="sourceExists">The predicate proving the source column exists.</param>
    /// <param name="isMariaDb">Whether MariaDB rewrites dependents itself.</param>
    /// <param name="contract">The authored dependent definitions.</param>
    /// <param name="model">The target-model shape supplying unrelated generated columns.</param>
    private MySqlSafeMigrationRuntimePlan QualifyRestatedColumns(
        RenameColumnIntent intent,
        MySqlSafeMigrationRuntimePlan plan,
        string sourceExists,
        bool isMariaDb,
        MySqlColumnRenameContract contract,
        MySqlGeneratedColumnDependencyContract? model
    )
    {
        var known = new HashSet<string>(contract.SettledColumns, StringComparer.OrdinalIgnoreCase);
        var dependentMatches = new List<string>();
        var generatedMatches = new List<string>();
        var restated = new ExpectedColumnDefinition[contract.Dependents.Count];
        for (var index = 0; index < restated.Length; index++)
        {
            var dependent = contract.Dependents[index];
            restated[index] = dependent.Restated;
            known.Add(dependent.Current.Name);
            if (dependent.ChangedEarlier)
            {
                // WHY: An earlier pending migration still has to change this column, so the live
                // definition is not the one this rename will meet. The ordered projection decides.
                continue;
            }

            dependentMatches.Add(BuildColumnMatches(
                intent.Table,
                dependent.Current,
                isMariaDb,
                requireNativeOwnerIdentity: true));
        }

        plan = plan with { RenameRestatedColumns = restated };

        var dependentsMatch = dependentMatches.Count == 0
            ? "TRUE"
            : string.Join(" AND ", dependentMatches);

        if (isMariaDb)
        {
            return plan with
            {
                ClassificationCodeExpression = $"""
                CASE WHEN ({plan.StateExpression}) = 'matching' AND {dependentsMatch}
                THEN '{RestatedColumnsVerifiedCode}' ELSE NULL END
                """,
            };
        }

        // WHY: Each candidate has a distinct name and must match the live column exactly. If the
        // number of matches equals the number of live generated columns, none of them is unknown.
        var independent = contract.IndependentGeneratedColumns.Concat(
            model?.GeneratedColumns.Where(column => column.ComputedExpression is { } expression
                && SafeMigrationSqlExpressionInspector.IsStructurallyComparable(expression)
                && MySqlGeneratedColumnDependencies.ReferencesOnlyLocalColumns(expression)
                && !SafeMigrationSqlExpressionInspector.ReferencesColumnIdentifier(
                    expression,
                    intent.Name,
                    StringComparer.OrdinalIgnoreCase)) ?? []);

        var excluded = BuildColumnNameExclusion(known);
        var refusals = BuildExpressionDependencies(
            intent.Table,
            intent.Name,
            isMariaDb,
            isDrop: false,
            known,
            contract.SettledObjects);

        var expressionDependency = string.Join(" OR ", refusals.Select(static refusal => refusal.Predicate));

        foreach (var column in independent)
        {
            if (known.Add(column.Name))
            {
                generatedMatches.Add($"""
                    CASE WHEN {BuildColumnMatches(
                        intent.Table,
                        column,
                        isMariaDb,
                        requireNativeOwnerIdentity: true)} THEN 1 ELSE 0 END
                    """);
            }
        }

        var generatedCovered = $"""
            (SELECT COUNT(*) FROM INFORMATION_SCHEMA.COLUMNS c
            WHERE {BuildRenameOwner("c", intent.Table)}
            AND c.GENERATION_EXPRESSION IS NOT NULL AND c.GENERATION_EXPRESSION <> ''
            {excluded}) = {(generatedMatches.Count == 0
                ? "0"
                : string.Join(" + ", generatedMatches))}
            """;

        return plan with
        {
            StateExpression = $"""
            CASE WHEN {sourceExists}
            AND NOT (({dependentsMatch}) AND ({generatedCovered}) AND NOT ({expressionDependency}))
            THEN 'unsupported' ELSE ({plan.StateExpression}) END
            """,
            ClassificationCodeExpression = $"""
            CASE WHEN NOT {sourceExists} THEN NULL
            WHEN NOT ({dependentsMatch}) THEN 'column_rename_dependent_mismatch'
            {BuildRefusalBranches(refusals)}
            WHEN NOT ({generatedCovered}) THEN 'generated_column_rename_unproven'
            WHEN ({plan.StateExpression}) = 'matching' THEN '{RestatedColumnsVerifiedCode}'
            ELSE NULL END
            """,
        };
    }

    /// <summary>Refuses an operation the server would reject because another expression reads the column.</summary>
    /// <param name="table">The owner table.</param>
    /// <param name="column">The renamed or dropped column.</param>
    /// <param name="plan">The plan to qualify.</param>
    /// <param name="columnExists">The predicate proving the column exists.</param>
    /// <param name="isMariaDb">Whether MariaDB owns the catalog spelling.</param>
    /// <param name="isDrop">Whether the column is dropped.</param>
    /// <param name="settledColumns">Columns whose dependency earlier operations already removed.</param>
    /// <param name="settledObjects">Constraints and indexes earlier operations already drop.</param>
    private MySqlSafeMigrationRuntimePlan QualifyExpressionDependencies(
        string table,
        string column,
        MySqlSafeMigrationRuntimePlan plan,
        string columnExists,
        bool isMariaDb,
        bool isDrop,
        IReadOnlyCollection<string> settledColumns,
        IReadOnlyCollection<string> settledObjects
    )
    {
        var refusals = BuildExpressionDependencies(
            table,
            column,
            isMariaDb,
            isDrop,
            settledColumns,
            settledObjects);

        var refused = $"{columnExists} AND ({string.Join(
            " OR ",
            refusals.Select(static refusal => refusal.Predicate))})";

        return plan with
        {
            StateExpression = $"CASE WHEN {refused} THEN 'unsupported' ELSE ({plan.StateExpression}) END",
            ClassificationCodeExpression = $"""
            CASE WHEN NOT {columnExists} THEN ({plan.ClassificationCodeExpression ?? "NULL"})
            {BuildRefusalBranches(refusals)}
            ELSE ({plan.ClassificationCodeExpression ?? "NULL"}) END
            """,
        };
    }

    private static string BuildRefusalBranches(
        IEnumerable<(string Predicate, string Code)> refusals
    ) => string.Join(
        "\n",
        refusals.Select(static refusal => $"WHEN {refusal.Predicate} THEN '{refusal.Code}'"));

    private List<(string Predicate, string Code)> BuildExpressionDependencies(
        string table,
        string column,
        bool isMariaDb,
        bool isDrop,
        IReadOnlyCollection<string> settledColumns,
        IReadOnlyCollection<string> settledObjects
    )
    {
        var refusals = new List<(string Predicate, string Code)>
        {
            ($"""
             EXISTS (SELECT 1 FROM INFORMATION_SCHEMA.COLUMNS c
             WHERE {BuildRenameOwner("c", table)}
             AND c.COLUMN_DEFAULT IS NOT NULL{(isMariaDb
                 ? string.Empty
                 : " AND c.EXTRA LIKE '%DEFAULT_GENERATED%'")}
             {BuildColumnNameExclusion(isDrop ? [column, .. settledColumns] : settledColumns)}
             AND {BuildColumnReference("c.COLUMN_DEFAULT", column, isMariaDb)})
             """, DefaultDependencyCode),
        };

        // WHY: The server drops a check together with its only column. It rejects the statement when the
        // check also reads another column. A rename is rejected in both cases.
        var checkReference = BuildColumnReference("k.CHECK_CLAUSE", column, isMariaDb)
            + (isDrop
                ? " AND " + BuildColumnReference("k.CHECK_CLAUSE", column, isMariaDb, besidesColumn: true)
                : string.Empty);

        refusals.Add((isMariaDb
            ? $"""
              EXISTS (SELECT 1 FROM INFORMATION_SCHEMA.CHECK_CONSTRAINTS k
              WHERE k.CONSTRAINT_SCHEMA = DATABASE() AND k.TABLE_NAME = {Literal(table)}
              AND {BuildRequiredColumnAddOwnerMatches("k.TABLE_NAME", Literal(table))}
              AND NOT (k.LEVEL = 'Column'
              AND {BuildNativeCaseInsensitiveIdentifierMatches("k.CONSTRAINT_NAME", Literal(column))})
              {BuildNameExclusion("k.CONSTRAINT_NAME", settledObjects)}
              AND {checkReference})
              """
            : $"""
              EXISTS (SELECT 1 FROM INFORMATION_SCHEMA.TABLE_CONSTRAINTS t
              JOIN INFORMATION_SCHEMA.CHECK_CONSTRAINTS k ON k.CONSTRAINT_SCHEMA = t.CONSTRAINT_SCHEMA
              AND k.CONSTRAINT_NAME = t.CONSTRAINT_NAME
              WHERE {BuildRenameOwner("t", table)} AND t.CONSTRAINT_TYPE = 'CHECK'
              {BuildNameExclusion("t.CONSTRAINT_NAME", settledObjects)}
              AND {checkReference})
              """, CheckDependencyCode));

        if (!isMariaDb)
        {
            refusals.Add(($"""
                EXISTS (SELECT 1 FROM INFORMATION_SCHEMA.STATISTICS i
                WHERE {BuildRenameOwner("i", table)} AND i.EXPRESSION IS NOT NULL
                {BuildNameExclusion("i.INDEX_NAME", settledObjects)}
                AND {BuildColumnReference("i.EXPRESSION", column, isMariaDb)})
                """, FunctionalIndexDependencyCode));
        }

        return refusals;
    }

    /// <summary>Finds a column identifier in a stored expression without matching string literals.</summary>
    /// <param name="expression">The catalog column holding the expression.</param>
    /// <param name="column">The column name.</param>
    /// <param name="isMariaDb">Whether MariaDB owns the catalog spelling.</param>
    /// <param name="besidesColumn">Whether to find any other identifier instead.</param>
    private static string BuildColumnReference(
        string expression,
        string column,
        bool isMariaDb,
        bool besidesColumn = false
    )
    {
        var name = column.Replace("`", "``", StringComparison.Ordinal);
        if (!isMariaDb)
        {
            name = name
                .Replace(@"\", @"\\", StringComparison.Ordinal)
                .Replace("'", @"\'", StringComparison.Ordinal);
        }

        // WHY: The texts contain backslashes. Hexadecimal literals mean the same under every SQL mode.
        var identifier = $"LOWER({HexText("`" + name + "`")})";
        var identifiers = $"LOWER(REGEXP_REPLACE(CONVERT({expression} USING utf8mb4), {HexText(isMariaDb
            ? MariaDbExpressionTokens
            : MySqlExpressionTokens)}, {HexText(isMariaDb
                ? @"\1"
                : "$1")}))";

        return besidesColumn
            ? $"LOCATE('`', REPLACE({identifiers}, {identifier}, '')) > 0"
            : $"LOCATE(CAST({identifier} AS BINARY), CAST({identifiers} AS BINARY)) > 0";
    }

    private string BuildRenameOwner(
        string alias,
        string table
    ) => $"""
        {alias}.TABLE_SCHEMA = DATABASE() AND {alias}.TABLE_NAME = {Literal(table)}
        AND {BuildRequiredColumnAddOwnerMatches($"{alias}.TABLE_SCHEMA", "DATABASE()")}
        AND {BuildRequiredColumnAddOwnerMatches($"{alias}.TABLE_NAME", Literal(table))}
        """;

    private string BuildColumnNameExclusion(
        IReadOnlyCollection<string> columns
    ) => BuildNameExclusion("c.COLUMN_NAME", columns);

    private string BuildNameExclusion(
        string name,
        IReadOnlyCollection<string> excluded
    ) => excluded.Count == 0
        ? string.Empty
        : $"AND CAST(LOWER({name}) AS BINARY) NOT IN ("
        + string.Join(", ", excluded.Select(value => $"CAST(LOWER({Literal(value)}) AS BINARY)"))
        + ")";

    private static string HexText(
        string value
    ) => $"CONVERT(0x{Convert.ToHexString(Encoding.UTF8.GetBytes(value))} USING utf8mb4)";
}
