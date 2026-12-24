namespace Doka.EntityFrameworkCore.SafeMigrations;

/// <summary>Rewrites one column reference inside another column's default or generated expression.</summary>
internal static class SafeMigrationColumnRenameRewriter
{
    /// <summary>Determines whether a default or generated expression provably reads the named column.</summary>
    /// <param name="definition">The definition owning the expressions.</param>
    /// <param name="column">The physical column member to find.</param>
    /// <param name="comparer">The provider's column identity comparer.</param>
    /// <returns>Whether a parsed expression contains the column as an identifier.</returns>
    internal static bool References(
        ExpectedColumnDefinition definition,
        string column,
        IEqualityComparer<string> comparer
    ) => ReferencesDefault(definition, column, comparer)
        || (definition.ComputedExpression is { } computed
            && SafeMigrationSqlExpressionInspector.IsStructurallyComparable(computed)
            && SafeMigrationSqlExpressionInspector.ReferencesColumnIdentifier(computed, column, comparer));

    /// <summary>Determines whether a parsed default expression reads the named column.</summary>
    /// <param name="definition">The definition owning the default.</param>
    /// <param name="column">The physical column member to find.</param>
    /// <param name="comparer">The provider's column identity comparer.</param>
    /// <returns>Whether the default contains the column as an identifier.</returns>
    internal static bool ReferencesDefault(
        ExpectedColumnDefinition definition,
        string column,
        IEqualityComparer<string> comparer
    ) => definition.DefaultValue.StructuredExpression is { } expression
        && SafeMigrationSqlExpressionInspector.IsStructurallyComparable(expression)
        && SafeMigrationSqlExpressionInspector.ReferencesColumnIdentifier(expression, column, comparer);

    /// <summary>Restates a dependent definition with only the renamed column reference replaced.</summary>
    /// <param name="definition">The definition that reads the renamed column.</param>
    /// <param name="source">The current column name.</param>
    /// <param name="target">The new column name.</param>
    /// <param name="comparer">The provider's column identity comparer.</param>
    /// <param name="unquotedDelimiter">The delimiter applied to a rewritten bare identifier.</param>
    /// <param name="foldUnquotedIdentifiers">Whether bare identifiers follow native case folding.</param>
    /// <param name="restated">The definition that is equivalent after the rename.</param>
    /// <returns>Whether every reference was rewritten without guessing at opaque SQL.</returns>
    internal static bool TryRestate(
        ExpectedColumnDefinition definition,
        string source,
        string target,
        IEqualityComparer<string> comparer,
        char? unquotedDelimiter,
        bool foldUnquotedIdentifiers,
        [NotNullWhen(true)] out ExpectedColumnDefinition? restated
    )
    {
        restated = null;

        var computed = definition.ComputedExpression;
        var captured = definition.CapturedComputedSql;
        if (definition.ComputedColumnSql is not null
            || definition.DefaultValue.SqlExpression is not null
            || (computed is not null && !SafeMigrationSqlExpressionInspector.IsStructurallyComparable(computed)))
        {
            return false;
        }

        if (computed is not null
            && SafeMigrationSqlExpressionInspector.ReferencesColumnIdentifier(computed, source, comparer))
        {
            if (captured is null)
            {
                computed = SafeMigrationSqlExpressionInspector.RenameColumnIdentifier(
                    computed,
                    source,
                    target,
                    comparer);
            }
            else if (SafeMigrationSqlExpressionParser.TryRenameColumnIdentifier(
                captured,
                source,
                target,
                comparer,
                out var renamedSql,
                out var renamedExpression,
                unquotedDelimiter,
                foldUnquotedIdentifiers))
            {
                // WHY: Rewriting identifier tokens keeps every other source byte.
                // Rendering the tree again could change the native numeric domain.
                captured = renamedSql;
                computed = renamedExpression;
            }
            else
            {
                return false;
            }
        }

        if (definition.DefaultValue.StructuredExpression is { } expression
            && !SafeMigrationSqlExpressionInspector.IsStructurallyComparable(expression))
        {
            return false;
        }

        restated = Copy(
            definition,
            RenameDefault(definition.DefaultValue, source, target, comparer),
            computed,
            captured);

        return true;
    }

    /// <summary>Renames a column reference in a default and leaves unparsed or unrelated defaults unchanged.</summary>
    /// <param name="definition">The definition owning the default.</param>
    /// <param name="source">The current column name.</param>
    /// <param name="target">The new column name.</param>
    /// <param name="comparer">The provider's column identity comparer.</param>
    /// <returns>The same instance when the default does not read the column.</returns>
    internal static ExpectedColumnDefinition RenameDefault(
        ExpectedColumnDefinition definition,
        string source,
        string target,
        IEqualityComparer<string> comparer
    ) => ReferencesDefault(definition, source, comparer)
        ? Copy(
            definition,
            RenameDefault(definition.DefaultValue, source, target, comparer),
            definition.ComputedExpression,
            definition.CapturedComputedSql)
        : definition;

    private static SafeMigrationDefaultValue RenameDefault(
        SafeMigrationDefaultValue value,
        string source,
        string target,
        IEqualityComparer<string> comparer
    ) => value.StructuredExpression is { } expression
        && SafeMigrationSqlExpressionInspector.ReferencesColumnIdentifier(expression, source, comparer)
            ? SafeMigrationDefaultValue.Sql(
                SafeMigrationSqlExpressionInspector.RenameColumnIdentifier(expression, source, target, comparer))
            : value;

    private static ExpectedColumnDefinition Copy(
        ExpectedColumnDefinition definition,
        SafeMigrationDefaultValue defaultValue,
        SafeMigrationSqlExpression? computedExpression,
        string? capturedComputedSql
    ) => new(
        definition.Name,
        definition.ClrType,
        definition.IsNullable,
        definition.StoreType,
        definition.IsUnicode,
        definition.MaxLength,
        definition.IsFixedLength,
        definition.IsRowVersion,
        definition.Precision,
        definition.Scale,
        definition.Collation,
        definition.Comment,
        defaultValue,
        definition.ComputedColumnSql,
        definition.IsStored,
        computedExpression)
    {
        ProviderAnnotations = definition.ProviderAnnotations,
        CapturedComputedSql = capturedComputedSql,
    };
}
