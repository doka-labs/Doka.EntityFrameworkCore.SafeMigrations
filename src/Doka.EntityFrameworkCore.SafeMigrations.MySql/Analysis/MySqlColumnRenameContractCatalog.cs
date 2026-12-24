namespace Doka.EntityFrameworkCore.SafeMigrations.MySql;

/// <summary>Finds the columns a rename must restate from the column changes of the same migration.</summary>
/// <remarks>
/// EF Core scaffolds the rename before the change of a dependent column. That later change carries the
/// dependent's old definition, which is the only authored source for the statement MySQL requires.
/// </remarks>
internal static class MySqlColumnRenameContractCatalog
{
    private static readonly StringComparer s_columnComparer = StringComparer.OrdinalIgnoreCase;

    /// <summary>Builds the contracts of every column rename and drop in one ordered operation stream.</summary>
    /// <param name="operations">The complete ordered stream.</param>
    /// <param name="targetModels">The historical target per operation, which separates pending migrations.</param>
    /// <param name="currentDatabase">The guarded database used to bind equivalent qualifiers.</param>
    /// <param name="tableComparer">The table identity comparer.</param>
    /// <param name="restatedSources">
    /// Receives, per later alteration, its old definition with the names earlier renames gave the columns.
    /// </param>
    /// <returns>The contracts keyed by operation instance.</returns>
    internal static Dictionary<SafeMigrationOperation, MySqlColumnRenameContract> Create(
        IReadOnlyList<MigrationOperation> operations,
        IReadOnlyList<IModel?>? targetModels,
        string? currentDatabase,
        StringComparer tableComparer,
        Dictionary<SafeMigrationOperation, ExpectedColumnDefinition>? restatedSources = null
    )
    {
        var contracts = new Dictionary<SafeMigrationOperation, MySqlColumnRenameContract>(
            ReferenceEqualityComparer.Instance);

        if (!operations.Any(static operation => operation is SafeMigrationOperation
            {
                Intent: RenameColumnIntent or DropColumnIntent,
            }))
        {
            return contracts;
        }

        var repeated = new HashSet<SafeMigrationOperation>(ReferenceEqualityComparer.Instance);
        var identity = new MySqlTableIdentityComparer(tableComparer);
        var authored = new Dictionary<MySqlTableIdentity, Dictionary<string, ExpectedColumnDefinition?>>(identity);
        var liveNames = new Dictionary<MySqlTableIdentity, Dictionary<string, string>>(identity);
        var settledObjects = new Dictionary<MySqlTableIdentity, HashSet<string>>(identity);
        var liveIndexes = new Dictionary<MySqlTableIdentity, Dictionary<string, string>>(identity);
        var start = 0;
        while (start < operations.Count)
        {
            var end = start + 1;
            while (end < operations.Count
                && (targetModels is null || ReferenceEquals(targetModels[start], targetModels[end])))
            {
                end++;
            }

            // WHY: The generator only ever sees one migration. Contracts must not use
            // definitions from another pending migration, or preflight would accept a
            // rename that generation cannot render.
            AddSegment(start, end);
            start = end;
        }

        return contracts;

        void AddSegment(
            int first,
            int last
        )
        {
            var sources = CaptureSources(operations, first, last, currentDatabase, identity);
            for (var index = first; index < last; index++)
            {
                switch (ColumnChange.From(operations[index]))
                {
                    case { Kind: ColumnChangeKind.RenameTable } change:
                        var from = Key(change.Table, change.Schema);
                        var to = Key(change.NewTable!, change.NewSchema);
                        Move(sources, from, to);
                        Move(authored, from, to);
                        Move(liveNames, from, to);
                        Move(settledObjects, from, to);
                        Move(liveIndexes, from, to);
                        break;
                    case { Kind: ColumnChangeKind.ReplaceTable } change:
                        sources.Remove(Key(change.Table, change.Schema));
                        authored.Remove(Key(change.Table, change.Schema));
                        liveNames.Remove(Key(change.Table, change.Schema));
                        settledObjects.Remove(Key(change.Table, change.Schema));
                        liveIndexes.Remove(Key(change.Table, change.Schema));
                        break;
                    case { Kind: ColumnChangeKind.RenameIndex } change:
                        var indexes = GetOrAdd(liveIndexes, Key(change.Table, change.Schema));
                        indexes[change.NewColumn!] = indexes.GetValueOrDefault(change.Column!, change.Column!);
                        break;
                    case { Kind: ColumnChangeKind.DropObject } change:
                        var objectOwner = Key(change.Table, change.Schema);
                        if (!settledObjects.TryGetValue(objectOwner, out var dropped))
                        {
                            dropped = new HashSet<string>(s_columnComparer);
                            settledObjects.Add(objectOwner, dropped);
                        }

                        dropped.Add(GetOrAdd(liveIndexes, objectOwner)
                            .GetValueOrDefault(change.Column!, change.Column!));
                        break;
                    case { Kind: ColumnChangeKind.Define or ColumnChangeKind.Drop } change:
                        var owner = Key(change.Table, change.Schema);
                        if (operations[index] is SafeMigrationOperation alteration
                            && change.OldDefinition is not null
                            && GetOrAdd(liveNames, owner)
                                .ContainsKey(change.Column!)
                            && GetOrAdd(sources, owner)
                                .TryGetValue(change.Column!, out var restated))
                        {
                            restatedSources?.TryAdd(alteration, restated);
                        }

                        if (change.Kind == ColumnChangeKind.Drop
                            && operations[index] is SafeMigrationOperation drop)
                        {
                            Publish(
                                drop,
                                new MySqlColumnRenameContract(
                                    [],
                                    [],
                                    GetSettledColumns(
                                        GetOrAdd(authored, owner),
                                        GetOrAdd(liveNames, owner),
                                        change.Column!),
                                    [.. settledObjects.GetValueOrDefault(owner) ?? []]));
                        }

                        GetOrAdd(sources, owner)
                            .Remove(change.Column!);

                        GetOrAdd(authored, owner)[change.Column!] = change.Definition;
                        break;
                    case { Kind: ColumnChangeKind.RenameColumn } change:
                        var table = Key(change.Table, change.Schema);
                        var contract = Rename(
                            GetOrAdd(sources, table),
                            GetOrAdd(authored, table),
                            GetOrAdd(liveNames, table),
                            change.Column!,
                            change.NewColumn!);

                        if (operations[index] is SafeMigrationOperation operation)
                        {
                            Publish(
                                operation,
                                contract with { SettledObjects = [.. settledObjects.GetValueOrDefault(table) ?? []] });
                        }

                        break;
                }
            }
        }

        void Publish(
            SafeMigrationOperation operation,
            MySqlColumnRenameContract contract
        )
        {
            // WHY: One instance at two positions has two different prefixes.
            // Neither may supply the definition for the other.
            if (repeated.Add(operation))
            {
                contracts.Add(operation, contract);
            }
            else
            {
                contracts.Remove(operation);
            }
        }

        MySqlTableIdentity Key(
            string table,
            string? schema
        ) => MySqlTableIdentity.Create(table, schema, currentDatabase);
    }

    /// <summary>Advances the known definitions across one rename and returns what it must restate.</summary>
    /// <param name="sources">The definitions in effect, taken from later changes of the same migration.</param>
    /// <param name="authored">The definitions earlier operations established, or null after a drop.</param>
    /// <param name="liveNames">The live name of every column an earlier rename moved or restated.</param>
    /// <param name="source">The current column name.</param>
    /// <param name="target">The new column name.</param>
    private static MySqlColumnRenameContract Rename(
        Dictionary<string, ExpectedColumnDefinition> sources,
        Dictionary<string, ExpectedColumnDefinition?> authored,
        Dictionary<string, string> liveNames,
        string source,
        string target
    )
    {
        var dependents = new List<MySqlRestatedColumn>();
        var independent = new List<ExpectedColumnDefinition>();
        var settled = GetSettledColumns(authored, liveNames, source, sources);
        foreach (var (name, definition) in sources.ToArray())
        {
            if (!SafeMigrationColumnRenameRewriter.References(definition, source, s_columnComparer))
            {
                if (liveNames.ContainsKey(name))
                {
                    // WHY: The live definition still shows the state before the earlier rename.
                    Settle(name);
                }
                else
                {
                    AddIndependent(definition);
                }
            }
            else if ((definition.ComputedExpression is not { } expression
                    || MySqlGeneratedColumnDependencies.ReferencesOnlyLocalColumns(expression))
                && SafeMigrationColumnRenameRewriter.TryRestate(
                    definition,
                    source,
                    target,
                    s_columnComparer,
                    '`',
                    foldUnquotedIdentifiers: false,
                    out var restated))
            {
                var changedEarlier = authored.ContainsKey(name) || liveNames.ContainsKey(name);

                dependents.Add(new MySqlRestatedColumn(definition, restated, changedEarlier));
                if (changedEarlier)
                {
                    Settle(name);
                }

                sources[name] = restated;
                liveNames.TryAdd(name, name);
            }
        }

        MoveSource(sources, source, target);
        MoveAuthored(authored, source, target);
        liveNames.Remove(source, out var liveName);
        liveNames[target] = liveName ?? source;

        return new MySqlColumnRenameContract(dependents, independent, settled, []);

        void Settle(
            string name
        ) => AddLiveName(settled, liveNames, name);

        void AddIndependent(
            ExpectedColumnDefinition definition
        )
        {
            if (definition.ComputedExpression is { } expression
                && SafeMigrationSqlExpressionInspector.IsStructurallyComparable(expression)
                && MySqlGeneratedColumnDependencies.ReferencesOnlyLocalColumns(expression)
                && !SafeMigrationSqlExpressionInspector.ReferencesColumnIdentifier(
                    expression,
                    source,
                    s_columnComparer))
            {
                independent.Add(definition);
            }
        }
    }

    /// <summary>Lists the columns that provably no longer read one column when its operation runs.</summary>
    private static HashSet<string> GetSettledColumns(
        Dictionary<string, ExpectedColumnDefinition?> authored,
        Dictionary<string, string> liveNames,
        string column,
        Dictionary<string, ExpectedColumnDefinition>? sources = null
    )
    {
        var settled = new HashSet<string>(s_columnComparer);
        foreach (var (name, definition) in authored)
        {
            if (sources?.ContainsKey(name) != true
                && (definition is null
                    || (definition.DefaultValue.SqlExpression is null
                        && definition.ComputedColumnSql is null
                        && !SafeMigrationColumnRenameRewriter.References(definition, column, s_columnComparer))))
            {
                AddLiveName(settled, liveNames, name);
            }
        }

        return settled;
    }

    private static void AddLiveName(
        HashSet<string> settled,
        Dictionary<string, string> liveNames,
        string name
    )
    {
        settled.Add(name);
        if (liveNames.TryGetValue(name, out var live))
        {
            settled.Add(live);
        }
    }

    /// <summary>Collects the old definition of every column whose first change in the migration is an alteration.</summary>
    /// <remarks>The result is keyed by the table and column names in effect when the migration starts.</remarks>
    private static Dictionary<MySqlTableIdentity, Dictionary<string, ExpectedColumnDefinition>> CaptureSources(
        IReadOnlyList<MigrationOperation> operations,
        int first,
        int last,
        string? currentDatabase,
        MySqlTableIdentityComparer identity
    )
    {
        var result = new Dictionary<MySqlTableIdentity, Dictionary<string, ExpectedColumnDefinition>>(identity);
        var tables = new Dictionary<MySqlTableIdentity, TableNames>(identity);
        for (var index = first; index < last; index++)
        {
            if (ColumnChange.From(operations[index]) is not { } change)
            {
                continue;
            }

            var key = MySqlTableIdentity.Create(change.Table, change.Schema, currentDatabase);
            if (!tables.TryGetValue(key, out var names))
            {
                names = new TableNames(key);
                tables.Add(key, names);
            }

            switch (change.Kind)
            {
                case ColumnChangeKind.RenameTable:
                    tables.Remove(key);
                    tables[MySqlTableIdentity.Create(change.NewTable!, change.NewSchema, currentDatabase)] = names;
                    break;
                case ColumnChangeKind.ReplaceTable:
                    names.IsReplaced = true;
                    break;
                case ColumnChangeKind.DropObject:
                case ColumnChangeKind.RenameIndex:
                    break;
                case ColumnChangeKind.RenameColumn:
                    names.Originals[change.NewColumn!] = names.Find(change.Column!);
                    names.Originals[change.Column!] = null;
                    break;
                default:
                    var original = names.Find(change.Column!);
                    if (original is not null
                        && change.OldDefinition is { } old)
                    {
                        GetOrAdd(result, names.Original)[original] =
                            SafeMigrationPreflightProjection.CopyProjectedColumn(old, original);
                    }

                    names.Originals[change.Column!] = null;
                    break;
            }
        }

        return result;
    }

    private static Dictionary<string, TValue> GetOrAdd<TValue>(
        Dictionary<MySqlTableIdentity, Dictionary<string, TValue>> owners,
        MySqlTableIdentity key
    )
    {
        if (!owners.TryGetValue(key, out var columns))
        {
            columns = new Dictionary<string, TValue>(s_columnComparer);
            owners.Add(key, columns);
        }

        return columns;
    }

    private static void Move<TValue>(
        Dictionary<MySqlTableIdentity, TValue> owners,
        MySqlTableIdentity source,
        MySqlTableIdentity target
    )
    {
        if (owners.Remove(source, out var value))
        {
            owners[target] = value;
        }
    }

    private static void MoveSource(
        Dictionary<string, ExpectedColumnDefinition> columns,
        string source,
        string target
    )
    {
        if (columns.Remove(source, out var definition))
        {
            columns[target] = SafeMigrationPreflightProjection.CopyProjectedColumn(definition, target);
        }
    }

    private static void MoveAuthored(
        Dictionary<string, ExpectedColumnDefinition?> columns,
        string source,
        string target
    )
    {
        if (columns.Remove(source, out var definition))
        {
            columns[target] = definition is null
                ? null
                : SafeMigrationPreflightProjection.CopyProjectedColumn(definition, target);
        }
    }

    /// <summary>Maps the names in effect at one point of a migration back to its initial names.</summary>
    private sealed class TableNames
    {
        internal TableNames(
            MySqlTableIdentity original
        )
        {
            Original = original;
        }

        internal MySqlTableIdentity Original { get; }
        internal Dictionary<string, string?> Originals { get; } = new(s_columnComparer);
        internal bool IsReplaced { get; set; }

        /// <summary>Gets the initial name, or null once the migration defined or removed the column.</summary>
        internal string? Find(
            string column
        ) => IsReplaced
            ? null
            : Originals.GetValueOrDefault(column, column);
    }

    private enum ColumnChangeKind
    {
        Define,
        Drop,
        RenameColumn,
        RenameTable,
        ReplaceTable,
        DropObject,
        RenameIndex,
    }

    /// <summary>Gives safe and ordinary operations one shape for the rename analysis.</summary>
    private sealed record ColumnChange(
        ColumnChangeKind Kind,
        string Table,
        string? Schema,
        string? Column = null,
        ExpectedColumnDefinition? Definition = null,
        ExpectedColumnDefinition? OldDefinition = null,
        string? NewColumn = null,
        string? NewTable = null,
        string? NewSchema = null
    )
    {
        internal static ColumnChange? From(
            MigrationOperation operation
        ) => operation switch
        {
            SafeMigrationOperation safe => From(safe.Intent),
            AddColumnOperation value => new ColumnChange(
                ColumnChangeKind.Define,
                value.Table,
                value.Schema,
                value.Name,
                SafeMigrationExpectedDefinitionFactory.From(value)),
            AlterColumnOperation value => new ColumnChange(
                ColumnChangeKind.Define,
                value.Table,
                value.Schema,
                value.Name,
                SafeMigrationExpectedDefinitionFactory.From(value),
                SafeMigrationExpectedDefinitionFactory.From(value.OldColumn, value.Name)),
            DropColumnOperation value => new ColumnChange(
                ColumnChangeKind.Drop,
                value.Table,
                value.Schema,
                value.Name),
            RenameColumnOperation value => new ColumnChange(
                ColumnChangeKind.RenameColumn,
                value.Table,
                value.Schema,
                value.Name,
                NewColumn: value.NewName),
            RenameTableOperation value => new ColumnChange(
                ColumnChangeKind.RenameTable,
                value.Name,
                value.Schema,
                NewTable: value.NewName ?? value.Name,
                NewSchema: value.NewSchema ?? value.Schema),
            DropCheckConstraintOperation value => new ColumnChange(
                ColumnChangeKind.DropObject,
                value.Table,
                value.Schema,
                value.Name),
            DropIndexOperation { Table: { } indexTable } value => new ColumnChange(
                ColumnChangeKind.DropObject,
                indexTable,
                value.Schema,
                value.Name),
            RenameIndexOperation { Table: { } indexTable } value => new ColumnChange(
                ColumnChangeKind.RenameIndex,
                indexTable,
                value.Schema,
                value.Name,
                NewColumn: value.NewName),
            DropTableOperation value => new ColumnChange(ColumnChangeKind.ReplaceTable, value.Name, value.Schema),
            CreateTableOperation value => new ColumnChange(ColumnChangeKind.ReplaceTable, value.Name, value.Schema),
            _ => null,
        };

        private static ColumnChange? From(
            SafeMigrationIntent intent
        ) => intent switch
        {
            EnsureColumnIntent value => new ColumnChange(
                ColumnChangeKind.Define,
                value.Table,
                value.Schema,
                value.Definition.Name,
                value.Definition),
            AlterColumnIntent value => new ColumnChange(
                ColumnChangeKind.Define,
                value.Table,
                value.Schema,
                value.Definition.Name,
                value.Definition,
                value.OldDefinition),
            DropColumnIntent value => new ColumnChange(
                ColumnChangeKind.Drop,
                value.Table,
                value.Schema,
                value.Name),
            RenameColumnIntent value => new ColumnChange(
                ColumnChangeKind.RenameColumn,
                value.Table,
                value.Schema,
                value.Name,
                NewColumn: value.NewName),
            RenameTableIntent value => new ColumnChange(
                ColumnChangeKind.RenameTable,
                value.Name,
                value.Schema,
                NewTable: value.NewName ?? value.Name,
                NewSchema: value.NewSchema ?? value.Schema),
            EnsureTableIntent value => new ColumnChange(
                ColumnChangeKind.ReplaceTable,
                value.Definition.Table,
                value.Definition.Schema),
            DropCheckConstraintIntent value => new ColumnChange(
                ColumnChangeKind.DropObject,
                value.Table,
                value.Schema,
                value.Name),
            DropIndexIntent value => new ColumnChange(
                ColumnChangeKind.DropObject,
                value.Table,
                value.Schema,
                value.Name),
            RenameIndexIntent value => new ColumnChange(
                ColumnChangeKind.RenameIndex,
                value.Table,
                value.Schema,
                value.Name,
                NewColumn: value.NewName),
            DropTableIntent value => new ColumnChange(ColumnChangeKind.ReplaceTable, value.Table, value.Schema),
            _ => null,
        };
    }
}
