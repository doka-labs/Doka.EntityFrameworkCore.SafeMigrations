namespace Doka.EntityFrameworkCore.SafeMigrations.MySql;

internal sealed partial class MySqlSafeMigrationOperationHandler
{
    /// <summary>Renames a column and restates its dependents in one statement.</summary>
    /// <remarks>
    /// MySQL rejects the rename while a default or generated expression still reads the old name, and
    /// rejects the new expression while the column does not exist. Only one ALTER TABLE satisfies both.
    /// </remarks>
    private IReadOnlyList<MySqlMigrationCommandSpec> RenderCombinedRename(
        RenameColumnIntent intent,
        IReadOnlyList<ExpectedColumnDefinition> restatedColumns,
        MySqlMigrationOperationContext context
    )
    {
        var suppressTransaction = false;
        var rename = GetSingleFragments(RenderNativeOperation(
            context,
            SafeMigrationStandardOperationFactory.Create(intent),
            intent));

        var body = new StringBuilder(rename.BodyCommand);
        var setup = rename.SetupCommands;
        var cleanup = rename.CleanupCommands;
        var prefix = $"ALTER TABLE {_sqlGenerationHelper.DelimitIdentifier(intent.Table)} ";
        if (!rename.BodyCommand.StartsWith(prefix, StringComparison.Ordinal))
        {
            throw UnexpectedCombinedRename(intent);
        }

        foreach (var column in restatedColumns)
        {
            var modify = GetSingleFragments(RenderNativeOperation(
                context,
                SafeMigrationStandardOperationFactory.CreateRestatement(
                    intent.Table,
                    intent.Schema,
                    column,
                    RenderStructuredExpression,
                    static collation => collation.Schema is null
                        ? collation.Name
                        : null),
                intent));

            if (!modify.BodyCommand.StartsWith(prefix + "MODIFY COLUMN ", StringComparison.Ordinal))
            {
                throw UnexpectedCombinedRename(intent);
            }

            body
                .Append(", ")
                .Append(modify.BodyCommand, prefix.Length, modify.BodyCommand.Length - prefix.Length);

            if (modify.SetupCommands.Count > 0)
            {
                // WHY: The provider's only column-level scope fixes the SQL mode for comment text.
                // It is identical for every column, so one instance covers the whole statement.
                setup = modify.SetupCommands;
                cleanup = modify.CleanupCommands;
            }
        }

        // WHY: Fragments list cleanup in execution order, while the factory expects it as a stack.
        return
        [
            setup.Count == 0
                ? Command(body.ToString(), suppressTransaction)
                : MySqlMigrationCommandSpec.CreateScoped(
                    setup,
                    body.ToString(),
                    cleanup.Reverse(),
                    suppressTransaction),
        ];

        BaselineFragments GetSingleFragments(
            IReadOnlyList<MySqlMigrationCommandSpec> commands
        )
        {
            var batch = GetBaselineBatch(commands);
            suppressTransaction |= batch.TransactionSuppressed;

            return batch.Commands.Count == 1
                ? batch.Commands[0]
                : throw UnexpectedCombinedRename(intent);
        }
    }

    private static InvalidOperationException UnexpectedCombinedRename(
        RenameColumnIntent intent
    ) => new(
        $"The MySQL provider rendered no single statement for renaming column '{intent.Name}' of table "
        + $"'{intent.Table}' together with its dependent columns.");
}
