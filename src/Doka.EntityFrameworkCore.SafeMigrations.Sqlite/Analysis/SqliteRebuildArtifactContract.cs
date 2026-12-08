namespace Doka.EntityFrameworkCore.SafeMigrations.Sqlite;

/// <summary>
/// Captures model-owned and operation-projected artifacts required for safe
/// SQLite table rebuilds.
/// </summary>
internal sealed class SqliteRebuildArtifactContract
{
    private static readonly StringComparer s_identifierComparer = SqliteIdentifierComparer.Instance;

    private readonly IReadOnlyDictionary<string, AddedTableArtifacts> _addedArtifacts;
    private readonly IReadOnlyList<MigrationOperation> _operations;
    private readonly HashSet<SafeMigrationOperation>? _potentialColumnRebuilds;
    private readonly IReadOnlyDictionary<string, RemovedTableArtifacts> _removedArtifacts;
    private readonly IReadOnlySet<string> _removedTables;
    private readonly SqliteTableRetirementContract _retirement;
    private readonly SqliteTableConstraintTransitions _tableConstraintTransitions;
    private readonly IReadOnlyDictionary<string, RebuildTableContract> _tables;
    private Dictionary<string, List<string>>? _retirementIncoming;
    private SqliteCatalogSnapshot? _retirementSnapshot;
    private Dictionary<string, string?>? _retirementVerdicts;

    private SqliteRebuildArtifactContract(
        IReadOnlyDictionary<string, RebuildTableContract> tables,
        IReadOnlyDictionary<string, AddedTableArtifacts> addedArtifacts,
        IReadOnlyDictionary<string, RemovedTableArtifacts> removedArtifacts,
        IReadOnlySet<string> removedTables,
        IReadOnlyList<MigrationOperation> operations,
        IReadOnlyList<MigrationOperation> constraintOperations
    )
    {
        _tables = tables;
        _addedArtifacts = addedArtifacts;
        _operations = operations;
        _removedArtifacts = removedArtifacts;
        _removedTables = removedTables;
        _tableConstraintTransitions = new SqliteTableConstraintTransitions(constraintOperations);
        _retirement = SqliteTableRetirementContract.Capture(tables, constraintOperations);
        _potentialColumnRebuilds = ReadPotentialColumnRebuilds(operations);
    }

    /// <summary>Creates a rebuild contract from the target model and ordered operations.</summary>
    /// <param name="model">The model describing rebuild-owned artifacts.</param>
    /// <param name="operations">The ordered rebuild history, or null for an empty stream.</param>
    /// <param name="constraintOperations">
    /// Only the current structural segment, or null to reuse the operation history.
    /// </param>
    /// <returns>The immutable rebuild and bounded table-transition contract.</returns>
    public static SqliteRebuildArtifactContract FromModel(
        IModel? model,
        IReadOnlyList<MigrationOperation>? operations = null,
        IReadOnlyList<MigrationOperation>? constraintOperations = null
    )
    {
        var tables = new Dictionary<string, RebuildTableContract>(s_identifierComparer);
        if (model is not null)
        {
            foreach (var table in model.GetRelationalModel()
                .Tables)
            {
                if (table.Schema is not null
                    && !s_identifierComparer.Equals(table.Schema, "main"))
                {
                    continue;
                }

                tables[table.Name] = new RebuildTableContract(
                    table.Columns.ToDictionary(static column => column.Name, s_identifierComparer),
                    table.Indexes.ToDictionary(static index => index.Name, s_identifierComparer),
                    table.PrimaryKey?.Name,
                    table
                        .PrimaryKey
                        ?.Columns
                        .Select(static column => column.Name)

                        // WHY: Preserve explicit fluent materialization for the ordered snapshot.
                        // ReSharper disable once UseCollectionExpression
                        .ToArray()
                    ?? [],
                    table
                        .UniqueConstraints
                        .Where(static constraint => !constraint.GetIsPrimaryKey())
                        .Select(static constraint => new NamedColumns(
                            constraint.Name,
                            constraint
                                .Columns
                                .Select(static column => column.Name)

                                // WHY: Preserve explicit fluent materialization for the ordered snapshot.
                                // ReSharper disable once UseCollectionExpression
                                .ToArray()))

                        // WHY: Preserve explicit fluent materialization for the ordered snapshot.
                        // ReSharper disable once UseCollectionExpression
                        .ToArray(),
                    table
                        .ForeignKeyConstraints
                        .Select(static foreignKey => new ForeignKeyShape(
                            foreignKey.Name,
                            foreignKey.PrincipalTable.Name,
                            foreignKey
                                .Columns
                                .Select(static column => column.Name)

                                // WHY: Preserve explicit fluent materialization for the ordered snapshot.
                                // ReSharper disable once UseCollectionExpression
                                .ToArray(),
                            foreignKey
                                .PrincipalColumns
                                .Select(static column => column.Name)

                                // WHY: Preserve explicit fluent materialization for the ordered snapshot.
                                // ReSharper disable once UseCollectionExpression
                                .ToArray(),
                            ReferentialAction.NoAction,
                            foreignKey.OnDeleteAction))

                        // WHY: Preserve explicit fluent materialization for the ordered snapshot.
                        // ReSharper disable once UseCollectionExpression
                        .ToArray(),
                    table
                        .CheckConstraints
                        .Select(static check => new CheckShape(check.Name, check.Sql))

                        // WHY: Preserve explicit fluent materialization for the ordered snapshot.
                        // ReSharper disable once UseCollectionExpression
                        .ToArray());
            }
        }

        return CreateWithOperationHistory(tables, operations, constraintOperations);
    }

    /// <summary>Shares captured model artifacts while creating fresh evidence for another ordered window.</summary>
    /// <param name="operations">The cumulative operation history to snapshot independently.</param>
    /// <param name="constraintOperations">The current structural window, or null to use the captured history.</param>
    /// <returns>A new reference-bound contract without reused operation or transition evidence.</returns>
    internal SqliteRebuildArtifactContract WithOperationHistory(
        IReadOnlyList<MigrationOperation> operations,
        IReadOnlyList<MigrationOperation>? constraintOperations = null
    )
    {
        ArgumentNullException.ThrowIfNull(operations);

        // WHY: Initialized EF model artifacts are immutable, but operation
        // snapshots, authored additions/removals and transition certificates
        // belong to one cumulative prefix and its exact current window.
        return CreateWithOperationHistory(_tables, operations, constraintOperations);
    }

    /// <summary>Captures all operation-bound state independently of the immutable model table substrate.</summary>
    private static SqliteRebuildArtifactContract CreateWithOperationHistory(
        IReadOnlyDictionary<string, RebuildTableContract> tables,
        IReadOnlyList<MigrationOperation>? operations,
        IReadOnlyList<MigrationOperation>? constraintOperations
    )
    {
        // WHY: Preserve explicit fluent materialization for the ordered snapshot.
        // ReSharper disable once UseCollectionExpression
        var operationSnapshot = operations?.ToArray() ?? [];

        return new SqliteRebuildArtifactContract(
            tables,
            ReadAddedArtifacts(operationSnapshot),
            ReadRemovedArtifacts(operationSnapshot),
            ReadRemovedTables(operationSnapshot),
            operationSnapshot,
            constraintOperations ?? operationSnapshot);
    }

    /// <summary>Creates a bounded operation-only contract when no target model applies.</summary>
    public static SqliteRebuildArtifactContract FromOperations(
        IReadOnlyList<MigrationOperation>? operations
    )
    {
        // WHY: Preserve explicit fluent materialization for the ordered snapshot.
        // ReSharper disable once UseCollectionExpression
        var operationSnapshot = operations?.ToArray() ?? [];

        return new SqliteRebuildArtifactContract(
            new Dictionary<string, RebuildTableContract>(s_identifierComparer),
            new Dictionary<string, AddedTableArtifacts>(s_identifierComparer),
            new Dictionary<string, RemovedTableArtifacts>(s_identifierComparer),
            new HashSet<string>(s_identifierComparer),
            operationSnapshot,
            operationSnapshot);
    }

    /// <summary>Gets authored table constraints from the current structural window only.</summary>
    /// <param name="operation">The exact table creator in that window.</param>
    /// <returns>The bounded transition contract, or null for a non-table operation.</returns>
    public SafeMigrationExpectedTableConstraints? GetTableConstraintTransitions(
        SafeMigrationOperation operation
    ) => _tableConstraintTransitions.Find(operation);

    /// <summary>
    /// Checks whether an earlier authored source addition could make this native-missing DROP execute.
    /// </summary>
    /// <param name="operation">The exact authored operation whose conditional row proof is being captured.</param>
    /// <returns>Whether row analysis is warranted, never whether execution is authorized.</returns>
    public bool MayRebuildMissingColumn(
        SafeMigrationOperation operation
    ) => _potentialColumnRebuilds?.Contains(operation) == true;

    /// <summary>Identifies exact FK rebuilds subsumed by the same atomic batch's later owner deletion.</summary>
    /// <param name="operation">The exact operation after successful live analysis and policy selection.</param>
    /// <returns>Whether native FK removal is unnecessary because its unchanged owner is explicitly retired.</returns>
    public bool ElidesRetiringForeignKey(
        SafeMigrationOperation operation
    ) => _retirement.Contains(operation);

    /// <summary>Certifies an unchanged terminal owner against its complete native retirement component.</summary>
    /// <param name="snapshot">The exact immutable catalog used by this analysis boundary.</param>
    /// <param name="operation">The reference-bound terminal table removal after its certified FK removal.</param>
    /// <returns>Whether native DROP analysis remains authoritative after independent renames.</returns>
    public bool PreservesRetirementDropAnalysis(
        SqliteCatalogSnapshot snapshot,
        SafeMigrationOperation operation
    ) => _retirement.ContainsTableDrop(operation)
        && operation.Intent is DropTableIntent drop
        && GetUnsupportedRetirementFeature(snapshot, drop.Table) is null;

    /// <summary>
    /// Indexes potential ADD-to-DROP transitions once instead of rescanning the stream per absent column.
    /// </summary>
    private static HashSet<SafeMigrationOperation>? ReadPotentialColumnRebuilds(
        IReadOnlyList<MigrationOperation> operations
    )
    {
        if (operations.All(static operation => operation is not SafeMigrationOperation { Intent: DropColumnIntent }))
        {
            return null;
        }

        Dictionary<string, HashSet<string>>? added = null;
        HashSet<SafeMigrationOperation>? candidates = null;

        // WHY: Traverse the stable ordered source by ordinal without materializing another collection.
        // ReSharper disable once ForCanBeConvertedToForeach
        // ReSharper disable once LoopCanBeConvertedToQuery
        for (var operationIndex = 0; operationIndex < operations.Count; operationIndex++)
        {
            var operation = operations[operationIndex];
            switch (operation)
            {
                case SafeMigrationOperation { Intent: EnsureColumnIntent value }:
                    AddSource(ref added, value.Table, value.Definition.Name);
                    break;
                case AddColumnOperation value:
                    AddSource(ref added, value.Table, value.Name);
                    break;
                case SafeMigrationOperation { Intent: DropColumnIntent value } safe
                    when added?.TryGetValue(value.Table, out var columns) == true && columns.Contains(value.Name):
                    candidates ??= new HashSet<SafeMigrationOperation>(ReferenceEqualityComparer.Instance);
                    _ = candidates.Add(safe);
                    break;
                case DropTableOperation value:
                    _ = added?.Remove(value.Name);
                    break;
                case CreateTableOperation value:
                    _ = added?.Remove(value.Name);
                    break;
                case SafeMigrationOperation { Intent: RenameTableIntent value }:
                    AliasOwner(added, value.Name, value.NewName ?? value.Name);
                    break;
                case RenameTableOperation value:
                    MoveOwner(added, value.Name, value.NewName ?? value.Name);
                    break;
                case SafeMigrationOperation { Intent: RenameColumnIntent value }:
                    AliasColumn(added, value.Table, value.Name, value.NewName);
                    break;
                case RenameColumnOperation value:
                    AliasColumn(added, value.Table, value.Name, value.NewName);
                    break;
                case InsertDataOperation or UpdateDataOperation or DeleteDataOperation:
                case SafeMigrationOperation:
                    // WHY: Typed DML and known safe segment boundaries do not
                    // erase source possibilities. Row evidence expires separately;
                    // neutral projection still owns actual accepted presence.
                    break;
                default:
                    if (!SqliteSafeMigrationOperationClassifier.CanParticipateInStructuralBatch(operation))
                    {
                        added?.Clear();
                    }

                    break;
            }
        }

        return candidates;

        static void AddSource(
            ref Dictionary<string, HashSet<string>>? added,
            string table,
            string column
        )
        {
            added ??= new Dictionary<string, HashSet<string>>(s_identifierComparer);
            if (!added.TryGetValue(table, out var columns))
            {
                columns = new HashSet<string>(s_identifierComparer);
                added.Add(table, columns);
            }

            // WHY: These are candidate wishes, not accepted effects. Retaining
            // an earlier addition across a rejected DROP can only request a row
            // probe; neutral projection still decides actual source presence.
            _ = columns.Add(column);
        }

        static void MoveOwner(
            Dictionary<string, HashSet<string>>? added,
            string oldName,
            string newName
        )
        {
            if (added?.Remove(oldName, out var columns) == true)
            {
                added[newName] = columns;
            }
        }

        static void AliasOwner(
            Dictionary<string, HashSet<string>>? added,
            string oldName,
            string newName
        )
        {
            if (added is null
                || !added.TryGetValue(oldName, out var columns))
            {
                return;
            }

            // WHY: A conditional rename is only an authored possibility. Its
            // old owner may remain, and a destination may have independent ADD
            // wishes. Sharing or merging sets over-approximates potential probes
            // without claiming either alias has accepted physical ownership.
            if (added.TryGetValue(newName, out var destination))
            {
                if (!ReferenceEquals(columns, destination))
                {
                    destination.UnionWith(columns);
                }
            }
            else
            {
                added.Add(newName, columns);
            }
        }

        static void AliasColumn(
            Dictionary<string, HashSet<string>>? added,
            string table,
            string oldName,
            string newName
        )
        {
            if (added is null
                || !added.TryGetValue(table, out var columns)
                || !columns.Contains(oldName))
            {
                return;
            }

            // WHY: Only a previously authored source wish can flow through a
            // rename. Retain the old candidate as well: a conditional rename
            // may be rejected, and Core alone decides accepted column lineage.
            _ = columns.Add(newName);
        }
    }

    /// <summary>Determines whether projected dependents still reference a principal table.</summary>
    public bool HasUnresolvedIncomingForeignKey(
        SqliteCatalogSnapshot snapshot,
        string principalTable,
        SafeMigrationOperation currentOperation
    )
    {
        var tables = snapshot.Tables.Keys.ToHashSet(s_identifierComparer);
        var foreignKeys = snapshot
            .Tables
            .Values
            .SelectMany(table => table.ForeignKeys.Select(foreignKey => new ProjectedForeignKey(
                table.Name,
                foreignKey.Name,
                foreignKey.PrincipalTable)))

            // WHY: Retain explicit list materialization for the mutable ordered working set.
            // ReSharper disable once UseCollectionExpression
            .ToList();

        // WHY: Traverse the stable ordered source by ordinal without materializing another collection.
        // ReSharper disable once ForCanBeConvertedToForeach
        // ReSharper disable once LoopCanBeConvertedToQuery
        for (var operationIndex = 0; operationIndex < _operations.Count; operationIndex++)
        {
            var operation = _operations[operationIndex];
            if (ReferenceEquals(operation, currentOperation))
            {
                break;
            }

            switch (operation)
            {
                case SafeMigrationOperation { Intent: EnsureTableIntent value }:
                    if (tables.Add(value.Definition.Table))
                    {
                        // WHY: Traverse the stable ordered source by ordinal without materializing another collection.
                        // ReSharper disable once ForCanBeConvertedToForeach
                        // ReSharper disable once LoopCanBeConvertedToQuery
                        for (var foreignKeyIndex = 0;
                            foreignKeyIndex < value.Definition.ForeignKeys.Count;
                            foreignKeyIndex++)
                        {
                            var foreignKey = value.Definition.ForeignKeys[foreignKeyIndex];
                            AddProjectedForeignKey(foreignKeys, foreignKey);
                        }
                    }

                    break;
                case CreateTableOperation value:
                    if (tables.Add(value.Name))
                    {
                        // WHY: Traverse the stable ordered source by ordinal without materializing another collection.
                        // ReSharper disable once ForCanBeConvertedToForeach
                        // ReSharper disable once LoopCanBeConvertedToQuery
                        for (var foreignKeyIndex = 0; foreignKeyIndex < value.ForeignKeys.Count; foreignKeyIndex++)
                        {
                            var foreignKey = value.ForeignKeys[foreignKeyIndex];
                            AddProjectedForeignKey(foreignKeys, foreignKey);
                        }
                    }

                    break;
                case SafeMigrationOperation { Intent: EnsureForeignKeyIntent value }:
                    AddProjectedForeignKey(foreignKeys, value.Definition);
                    break;
                case AddForeignKeyOperation value:
                    AddProjectedForeignKey(foreignKeys, value);
                    break;
                case SafeMigrationOperation { Intent: DropForeignKeyIntent value }:
                    RemoveProjectedForeignKey(foreignKeys, value.Table, value.Name);
                    break;
                case DropForeignKeyOperation value:
                    RemoveProjectedForeignKey(foreignKeys, value.Table, value.Name);
                    break;
                case SafeMigrationOperation { Intent: RenameTableIntent value }:
                    RenameProjectedTable(foreignKeys, tables, value.Name, value.NewName ?? value.Name);
                    break;
                case RenameTableOperation value:
                    RenameProjectedTable(foreignKeys, tables, value.Name, value.NewName ?? value.Name);
                    break;
                case SafeMigrationOperation { Intent: DropTableIntent value }:
                    RemoveProjectedTable(foreignKeys, tables, value.Table);
                    break;
                case DropTableOperation value:
                    RemoveProjectedTable(foreignKeys, tables, value.Name);
                    break;
            }
        }

        return tables.Contains(principalTable)
            && foreignKeys.Any(foreignKey => tables.Contains(foreignKey.Table)
                && !s_identifierComparer.Equals(foreignKey.Table, principalTable)
                && s_identifierComparer.Equals(foreignKey.PrincipalTable, principalTable));
    }

    private static void AddProjectedForeignKey(
        List<ProjectedForeignKey> foreignKeys,
        ExpectedForeignKeyDefinition definition
    )
    {
        RemoveProjectedForeignKey(foreignKeys, definition.Table, definition.Name);
        foreignKeys.Add(new ProjectedForeignKey(definition.Table, definition.Name, definition.PrincipalTable));
    }

    private static void AddProjectedForeignKey(
        List<ProjectedForeignKey> foreignKeys,
        AddForeignKeyOperation operation
    )
    {
        RemoveProjectedForeignKey(foreignKeys, operation.Table, operation.Name);
        foreignKeys.Add(new ProjectedForeignKey(operation.Table, operation.Name, operation.PrincipalTable));
    }

    private static void RemoveProjectedForeignKey(
        List<ProjectedForeignKey> foreignKeys,
        string table,
        string name
    ) => foreignKeys.RemoveAll(foreignKey => s_identifierComparer.Equals(foreignKey.Table, table)
        && foreignKey.Name is not null
        && s_identifierComparer.Equals(foreignKey.Name, name));

    private static void RenameProjectedTable(
        List<ProjectedForeignKey> foreignKeys,
        HashSet<string> tables,
        string source,
        string target
    )
    {
        if (tables.Remove(source))
        {
            _ = tables.Add(target);
        }

        // WHY: Replace each projected FK in its existing list slot without invalidating enumeration.
        // ReSharper disable once ForCanBeConvertedToForeach
        // ReSharper disable once LoopCanBeConvertedToQuery
        for (var index = 0; index < foreignKeys.Count; index++)
        {
            var foreignKey = foreignKeys[index];
            foreignKeys[index] = foreignKey with
            {
                Table = s_identifierComparer.Equals(foreignKey.Table, source)
                    ? target
                    : foreignKey.Table,
                PrincipalTable = s_identifierComparer.Equals(foreignKey.PrincipalTable, source)
                    ? target
                    : foreignKey.PrincipalTable,
            };
        }
    }

    private static void RemoveProjectedTable(
        List<ProjectedForeignKey> foreignKeys,
        HashSet<string> tables,
        string table
    )
    {
        _ = tables.Remove(table);
        foreignKeys.RemoveAll(foreignKey => s_identifierComparer.Equals(foreignKey.Table, table));
    }

    /// <summary>Determines whether a live foreign key survives the projected operation stream.</summary>
    public bool RetainsForeignKey(
        string table,
        SqliteForeignKeySnapshot foreignKey
    ) => !_removedTables.Contains(table) && !IsRemovedForeignKey(table, foreignKey.Name);

    /// <summary>Resolves a projected table name back to its current live catalog name.</summary>
    public string ResolveLiveTableName(
        string projectedTable,
        SafeMigrationOperation currentOperation
    )
    {
        var currentIndex = -1;

        // WHY: Locate the exact current operation before walking its earlier rename history.
        // ReSharper disable once ForCanBeConvertedToForeach
        // ReSharper disable once LoopCanBeConvertedToQuery
        for (var index = 0; index < _operations.Count; index++)
        {
            if (ReferenceEquals(_operations[index], currentOperation))
            {
                currentIndex = index;
                break;
            }
        }

        if (currentIndex < 0)
        {
            return projectedTable;
        }

        var result = projectedTable;

        // WHY: Undo earlier table renames in reverse stream order to recover the live source name.
        // ReSharper disable once ForCanBeConvertedToForeach
        // ReSharper disable once LoopCanBeConvertedToQuery
        for (var index = currentIndex - 1; index >= 0; index--)
        {
            result = _operations[index] switch
            {
                SafeMigrationOperation { Intent: RenameTableIntent value } when s_identifierComparer.Equals(
                    value.NewName ?? value.Name,
                    result) => value.Name,
                RenameTableOperation value when s_identifierComparer.Equals(value.NewName ?? value.Name, result) =>
                    value.Name,
                _ => result,
            };
        }

        return result;
    }

    /// <summary>Gets the first live artifact that prevents a lossless table rebuild.</summary>
    /// <param name="snapshot">The current physical database catalog.</param>
    /// <param name="table">The target table name.</param>
    /// <param name="columnMatches">The provider's exact model-column comparator.</param>
    /// <param name="indexMatches">The provider's exact model-index comparator.</param>
    /// <param name="modelExpressionMatches">
    /// The provider's bounded model-expression proof, or null to retain textual comparison.
    /// </param>
    /// <param name="operation">The exact current operation, or null when no retirement certificate may apply.</param>
    /// <returns>The first unsupported artifact code, or null when every artifact is owned.</returns>
    public string? GetUnsupportedRebuildFeature(
        SqliteCatalogSnapshot snapshot,
        string table,
        Func<SqliteColumnSnapshot, IColumn, bool> columnMatches,
        Func<SqliteIndexSnapshot, ITableIndex, bool> indexMatches,
        Func<string, string, bool>? modelExpressionMatches = null,
        SafeMigrationOperation? operation = null
    )
    {
        ArgumentNullException.ThrowIfNull(columnMatches);
        ArgumentNullException.ThrowIfNull(indexMatches);

        // WHY: The analyzer can prove bounded model expressions across native
        // identifier spellings. Callers without that provider proof retain the
        // original textual contract rather than accepting arbitrary SQL.
        var checkMatches = modelExpressionMatches ?? SqlEquivalent;

        if (!snapshot.Tables.TryGetValue(table, out var tableSnapshot))
        {
            return null;
        }

        if (operation is not null
            && _retirement.Contains(operation))
        {
            return GetUnsupportedRetirementFeature(snapshot, table);
        }

        var nativeUnsupported = GetUnsupportedNativeRebuildFeature(snapshot, tableSnapshot);
        if (nativeUnsupported is not null)
        {
            return nativeUnsupported;
        }

        if (!_tables.TryGetValue(table, out var expected))
        {
            return "table_rebuild_model_missing";
        }

        _ = _addedArtifacts.TryGetValue(table, out var added);
        _ = _removedArtifacts.TryGetValue(table, out var removed);

        if (tableSnapshot.HasUnmodeledConstraintOptions)
        {
            return "table_rebuild_provider_constraint_option";
        }

        foreach (var actual in tableSnapshot.Columns.Values)
        {
            if (!expected.Columns.TryGetValue(actual.Name, out var expectedColumn))
            {
                if (removed?.Columns.Contains(actual.Name) != true)
                {
                    return "table_rebuild_unmanaged_column";
                }

                continue;
            }

            if (!columnMatches(actual, expectedColumn)
                && !IsReplacement(removed?.Columns, added?.Columns, actual.Name))
            {
                return "table_rebuild_column_drift";
            }
        }

        if (expected.Columns.Keys.Any(column => !tableSnapshot.Columns.ContainsKey(column)
            && added?.Columns.Contains(column) != true))
        {
            return "table_rebuild_unmodeled_target_column";
        }

        foreach (var actual in tableSnapshot.Indexes.Where(static index => index.Origin == "c"))
        {
            if (!expected.Indexes.TryGetValue(actual.Name, out var expectedIndex))
            {
                if (removed?.Indexes.Contains(actual.Name) != true)
                {
                    return "table_rebuild_unmanaged_index";
                }

                continue;
            }

            if (!indexMatches(actual, expectedIndex)
                && !IsReplacement(removed?.Indexes, added?.Indexes, actual.Name))
            {
                return "table_rebuild_index_drift";
            }
        }

        if (expected.Indexes.Keys.Any(index
            => tableSnapshot.Indexes.All(actual => !s_identifierComparer.Equals(actual.Name, index))
            && added?.Indexes.Contains(index) != true))
        {
            return "table_rebuild_unmodeled_target_index";
        }

        var primaryKeySemanticsMatch = SqliteCatalogEquivalence.IdentifiersEqual(
            tableSnapshot.PrimaryKeyColumns,
            expected.PrimaryKeyColumns);

        if (tableSnapshot.PrimaryKeyColumns.Count > 0
            && !primaryKeySemanticsMatch
            && removed?.PrimaryKey != true)
        {
            return "table_rebuild_unmanaged_primary_key";
        }

        if (primaryKeySemanticsMatch
            && tableSnapshot.PrimaryKeyColumns.Count > 0
            && !PrimaryKeyMatches(tableSnapshot, expected)
            && !(removed?.PrimaryKey == true
                && expected.PrimaryKeyName is not null
                && added?.PrimaryKeys.Contains(expected.PrimaryKeyName) == true))
        {
            return "table_rebuild_primary_key_drift";
        }

        // WHY: Traverse the stable ordered source by ordinal without materializing another collection.
        // ReSharper disable once ForCanBeConvertedToForeach
        // ReSharper disable once LoopCanBeConvertedToQuery
        for (var uniqueIndex = 0; uniqueIndex < tableSnapshot.UniqueConstraints.Count; uniqueIndex++)
        {
            var unique = tableSnapshot.UniqueConstraints[uniqueIndex];
            var expectedUnique = expected.UniqueConstraints.FirstOrDefault(shape
                => SqliteCatalogEquivalence.IdentifiersEqual(unique.Columns, shape.Columns));

            if (expectedUnique is null)
            {
                if (unique.Name is null
                    || removed?.UniqueConstraints.Contains(unique.Name) != true)
                {
                    return "table_rebuild_unmanaged_unique_constraint";
                }

                continue;
            }

            if (!UniqueConstraintMatches(unique, expectedUnique, expected.Columns)
                && !IsConstraintReplacement(
                    removed?.UniqueConstraints,
                    added?.UniqueConstraints,
                    unique.Name,
                    expectedUnique.Name))
            {
                return "table_rebuild_unique_constraint_drift";
            }
        }

        // WHY: Traverse the stable ordered source by ordinal without materializing another collection.
        // ReSharper disable once ForCanBeConvertedToForeach
        // ReSharper disable once LoopCanBeConvertedToQuery
        for (var foreignKeyIndex = 0; foreignKeyIndex < tableSnapshot.ForeignKeys.Count; foreignKeyIndex++)
        {
            var foreignKey = tableSnapshot.ForeignKeys[foreignKeyIndex];
            var expectedForeignKey =
                expected.ForeignKeys.FirstOrDefault(shape => ForeignKeySemanticsMatch(snapshot, foreignKey, shape));

            if (expectedForeignKey is null)
            {
                if (foreignKey.Name is null
                    || removed?.ForeignKeys.Contains(foreignKey.Name) != true)
                {
                    return "table_rebuild_unmanaged_foreign_key";
                }

                continue;
            }

            if (!ConstraintNamesEqual(foreignKey.Name, expectedForeignKey.Name)
                && !IsConstraintReplacement(
                    removed?.ForeignKeys,
                    added?.ForeignKeys,
                    foreignKey.Name,
                    expectedForeignKey.Name))
            {
                return "table_rebuild_foreign_key_drift";
            }
        }

        // WHY: Traverse the stable ordered source by ordinal without materializing another collection.
        // ReSharper disable once ForCanBeConvertedToForeach
        // ReSharper disable once LoopCanBeConvertedToQuery
        for (var checkIndex = 0; checkIndex < tableSnapshot.Checks.Count; checkIndex++)
        {
            var check = tableSnapshot.Checks[checkIndex];
            var expectedCheck = expected.Checks.FirstOrDefault(shape => checkMatches(check.Expression, shape.Sql));
            if (expectedCheck is null)
            {
                if (check.Name is null
                    || removed?.Checks.Contains(check.Name) != true)
                {
                    return "table_rebuild_unmanaged_check_constraint";
                }

                continue;
            }

            if (!ConstraintNamesEqual(check.Name, expectedCheck.Name)
                && !IsConstraintReplacement(removed?.Checks, added?.Checks, check.Name, expectedCheck.Name))
            {
                return "table_rebuild_check_constraint_drift";
            }
        }

        if (expected.PrimaryKeyColumns.Count > 0
            && !primaryKeySemanticsMatch
            && (expected.PrimaryKeyName is null || added?.PrimaryKeys.Contains(expected.PrimaryKeyName) != true))
        {
            return "table_rebuild_unmodeled_target_primary_key";
        }

        if (expected.UniqueConstraints.Any(unique
            => tableSnapshot.UniqueConstraints.All(actual
                => !SqliteCatalogEquivalence.IdentifiersEqual(actual.Columns, unique.Columns))
            && added?.UniqueConstraints.Contains(unique.Name) != true))
        {
            return "table_rebuild_unmodeled_target_unique_constraint";
        }

        if (expected.ForeignKeys.Any(foreignKey => tableSnapshot.ForeignKeys.All(actual
                => !SqliteCatalogEquivalence.ForeignKeyMatches(
                    snapshot,
                    actual,
                    foreignKey.PrincipalTable,
                    foreignKey.Columns,
                    foreignKey.PrincipalColumns,
                    foreignKey.OnUpdate,
                    foreignKey.OnDelete))
            && added?.ForeignKeys.Contains(foreignKey.Name) != true))
        {
            return "table_rebuild_unmodeled_target_foreign_key";
        }

        return expected.Checks.Any(check
            => tableSnapshot.Checks.All(actual => !checkMatches(actual.Expression, check.Sql))
            && (check.Name is null || added?.Checks.Contains(check.Name) != true))
            ? "table_rebuild_unmodeled_target_check_constraint"
            : null;
    }

    /// <summary>Shares physical-shape exclusions between rebuilds and complete retirement components.</summary>
    private static string? GetUnsupportedNativeRebuildFeature(
        SqliteCatalogSnapshot snapshot,
        SqliteTableSnapshot table
    )
    {
        if (table.IsStrict)
        {
            return "strict_table_rebuild";
        }

        if (table.WithoutRowId)
        {
            return "without_rowid_table_rebuild";
        }

        if (snapshot.OtherObjects.Any(value => value.Type == "trigger"
            && (s_identifierComparer.Equals(value.Table, table.Name)
                || SqliteSqlIdentifierScanner.ReferencesIdentifier(value.Sql, table.Name))))
        {
            return "table_rebuild_trigger";
        }

        return snapshot.OtherObjects.Any(value => value.Type == "view"
            && SqliteSqlIdentifierScanner.ReferencesIdentifier(value.Sql, table.Name))
            ? "table_rebuild_view"
            : null;
    }

    /// <summary>Validates every retiring owner in the native FK component without inspecting unrelated drops.</summary>
    private string? GetUnsupportedRetirementFeature(
        SqliteCatalogSnapshot snapshot,
        string root
    )
    {
        if (!ReferenceEquals(_retirementSnapshot, snapshot))
        {
            // WHY: Each window is exclusive to its DbContext operation. Reuse only its exact immutable
            // snapshot, and publish the identity last so a failed index capture cannot expose partial evidence.
            var incoming = ReadRetiringIncomingOwners(snapshot);
            var verdicts = new Dictionary<string, string?>(s_identifierComparer);

            _retirementIncoming = incoming;
            _retirementVerdicts = verdicts;
            _retirementSnapshot = snapshot;
        }

        if (_retirementVerdicts!.TryGetValue(root, out var known))
        {
            return known;
        }

        var visited = new HashSet<string>(s_identifierComparer);
        var pending = new Stack<string>();
        _ = visited.Add(root);
        pending.Push(root);
        string? unsupported = null;

        while (pending.TryPop(out var owner))
        {
            if (!snapshot.Tables.TryGetValue(owner, out var table))
            {
                continue;
            }

            unsupported ??= GetUnsupportedNativeRebuildFeature(snapshot, table)
                ?? GetUnsupportedRetirementTableFeature(table);

            // WHY: The immutable native FK list supplies direct indexed neighbor identities.
            // ReSharper disable once ForCanBeConvertedToForeach
            // ReSharper disable once LoopCanBeConvertedToQuery
            for (var index = 0; index < table.ForeignKeys.Count; index++)
            {
                AddRetiringOwner(table.ForeignKeys[index].PrincipalTable);
            }

            // WHY: Removing one edge can make the entire cycle droppable. A child-side unknown artifact
            // must not disappear merely because its owner never needed a standalone FK-removal command.
            if (_retirementIncoming!.TryGetValue(owner, out var incoming))
            {
                // WHY: This owned adjacency list is stable throughout the current snapshot's graph walk.
                // ReSharper disable once ForCanBeConvertedToForeach
                // ReSharper disable once LoopCanBeConvertedToQuery
                for (var index = 0; index < incoming.Count; index++)
                {
                    AddRetiringOwner(incoming[index]);
                }
            }
        }

        foreach (var owner in visited)
        {
            _retirementVerdicts[owner] = unsupported;
        }

        return unsupported;

        void AddRetiringOwner(
            string candidateOwner
        )
        {
            if (!_retirement.Retires(candidateOwner))
            {
                return;
            }

            if (_retirement.ChangesLifetime(candidateOwner))
            {
                // WHY: A later renamed/recreated neighbor is not its current native owner. Its old graph
                // cannot prove artifact safety for the final owner merely because the destination is dropped.
                unsupported ??= "table_retirement_owner_lifetime";

                return;
            }

            if (visited.Add(candidateOwner))
            {
                pending.Push(candidateOwner);
            }
        }
    }

    /// <summary>Indexes retiring incoming edges once instead of rescanning the catalog per graph vertex.</summary>
    private Dictionary<string, List<string>> ReadRetiringIncomingOwners(
        SqliteCatalogSnapshot snapshot
    )
    {
        var incoming = new Dictionary<string, List<string>>(s_identifierComparer);
        foreach (var table in snapshot.Tables.Values)
        {
            if (!_retirement.Retires(table.Name))
            {
                continue;
            }

            // WHY: Preserve each native FK's direct list access while indexing incoming owner identities.
            // ReSharper disable once ForCanBeConvertedToForeach
            // ReSharper disable once LoopCanBeConvertedToQuery
            for (var index = 0; index < table.ForeignKeys.Count; index++)
            {
                var foreignKey = table.ForeignKeys[index];
                if (!_retirement.Retires(foreignKey.PrincipalTable))
                {
                    continue;
                }

                if (!incoming.TryGetValue(foreignKey.PrincipalTable, out var owners))
                {
                    owners = [];
                    incoming.Add(foreignKey.PrincipalTable, owners);
                }

                owners.Add(table.Name);
            }
        }

        return incoming;
    }

    /// <summary>Retains native-shape exclusions for unmodeled tables whose FK removal is physically subsumed.</summary>
    private static string? GetUnsupportedRetirementTableFeature(
        SqliteTableSnapshot table
    )
    {
        if (table.Sql.StartsWith("CREATE VIRTUAL TABLE", StringComparison.OrdinalIgnoreCase))
        {
            return "virtual_table";
        }

        if (table.HasUnmodeledConstraintOptions)
        {
            return "table_rebuild_provider_constraint_option";
        }

        if (table.Columns.Values.Any(static column => column.HiddenKind != 0 || column.GeneratedSql is not null))
        {
            return "table_retirement_generated_column";
        }

        return table.Indexes.Any(static index
            => index.Partial || index.Keys.Any(static key => key.Expression is not null))
            ? "table_retirement_index_expression"
            : null;
    }

    private static bool PrimaryKeyMatches(
        SqliteTableSnapshot actual,
        RebuildTableContract expected
    ) => ConstraintNamesEqual(actual.PrimaryKeyName, expected.PrimaryKeyName)
        && KeyShapeMatches(actual.PrimaryKeyKeys, expected.PrimaryKeyColumns, expected.Columns);

    private static bool UniqueConstraintMatches(
        SqliteUniqueSnapshot actual,
        NamedColumns expected,
        IReadOnlyDictionary<string, IColumn> expectedColumns
    ) => ConstraintNamesEqual(actual.Name, expected.Name)
        && KeyShapeMatches(actual.Keys, expected.Columns, expectedColumns);

    private static bool KeyShapeMatches(
        IReadOnlyList<SqliteIndexKeySnapshot> actual,
        IReadOnlyList<string> expected,
        IReadOnlyDictionary<string, IColumn> expectedColumns
    )
    {
        if (actual.Count != expected.Count)
        {
            return false;
        }

        // WHY: Compare actual and expected key facets at the same ordered key position.
        // ReSharper disable once ForCanBeConvertedToForeach
        // ReSharper disable once LoopCanBeConvertedToQuery
        for (var ordinal = 0; ordinal < actual.Count; ordinal++)
        {
            var actualKey = actual[ordinal];
            if (!expectedColumns.TryGetValue(expected[ordinal], out var expectedColumn)
                || actualKey.Expression is not null
                || actualKey.Descending
                || !s_identifierComparer.Equals(actualKey.Column, expected[ordinal])
                || !s_identifierComparer.Equals(actualKey.Collation, expectedColumn.Collation ?? "BINARY"))
            {
                return false;
            }
        }

        return true;
    }

    private static bool ForeignKeySemanticsMatch(
        SqliteCatalogSnapshot snapshot,
        SqliteForeignKeySnapshot actual,
        ForeignKeyShape expected
    ) => s_identifierComparer.Equals(actual.Match, "NONE")
        && SqliteCatalogEquivalence.ForeignKeyMatches(
            snapshot,
            actual,
            expected.PrincipalTable,
            expected.Columns,
            expected.PrincipalColumns,
            expected.OnUpdate,
            expected.OnDelete);

    private static bool ConstraintNamesEqual(
        string? left,
        string? right
    ) => left is null
        ? right is null
        : right is not null && s_identifierComparer.Equals(left, right);

    private static bool IsConstraintReplacement(
        HashSet<string>? removed,
        HashSet<string>? added,
        string? actualName,
        string? expectedName
    ) => actualName is not null
        && expectedName is not null
        && removed?.Contains(actualName) == true
        && added?.Contains(expectedName) == true;

    /// <summary>Determines whether an expression references columns not yet materialized.</summary>
    public bool HasUnmaterializedReferencedColumns(
        SqliteCatalogSnapshot snapshot,
        string table,
        string expression
    )
    {
        if (!_tables.TryGetValue(table, out var expected)
            || !snapshot.Tables.TryGetValue(table, out var actual))
        {
            return false;
        }

        return expected.Columns.Keys.Any(column => !actual.Columns.ContainsKey(column)
            && SqliteSqlIdentifierScanner.ReferencesIdentifier(expression, column));
    }

    private static Dictionary<string, AddedTableArtifacts> ReadAddedArtifacts(
        MigrationOperation[] operations
    )
    {
        var result = new Dictionary<string, AddedTableArtifacts>(s_identifierComparer);
        foreach (var operation in operations)
        {
            // WHY: Keep artifact-ledger mutations as statements; unmatched operations have no synthetic result.
            // ReSharper disable once ConvertSwitchStatementToSwitchExpression
            switch (operation)
            {
                case SafeMigrationOperation { Intent: EnsureColumnIntent value }:
                    _ = Add(result, value.Table)
                        .Columns
                        .Add(value.Definition.Name);

                    break;
                case SafeMigrationOperation { Intent: RenameColumnIntent value }:
                    _ = Add(result, value.Table)
                        .Columns
                        .Add(value.NewName);

                    break;
                case SafeMigrationOperation { Intent: AlterColumnIntent value }:
                    _ = Add(result, value.Table)
                        .Columns
                        .Add(value.Definition.Name);

                    break;
                case SafeMigrationOperation { Intent: EnsureIndexIntent value }:
                    _ = Add(result, value.Definition.Table)
                        .Indexes
                        .Add(value.Definition.Name);

                    break;
                case SafeMigrationOperation { Intent: RenameIndexIntent value }:
                    _ = Add(result, value.Table)
                        .Indexes
                        .Add(value.NewName);

                    break;
                case SafeMigrationOperation { Intent: EnsurePrimaryKeyIntent value }:
                    _ = Add(result, value.Definition.Table)
                        .PrimaryKeys
                        .Add(value.Definition.Name);

                    break;
                case SafeMigrationOperation { Intent: EnsureUniqueConstraintIntent value }:
                    _ = Add(result, value.Definition.Table)
                        .UniqueConstraints
                        .Add(value.Definition.Name);

                    break;
                case SafeMigrationOperation { Intent: EnsureCheckConstraintIntent value }:
                    _ = Add(result, value.Definition.Table)
                        .Checks
                        .Add(value.Definition.Name);

                    break;
                case SafeMigrationOperation { Intent: EnsureForeignKeyIntent value }:
                    _ = Add(result, value.Definition.Table)
                        .ForeignKeys
                        .Add(value.Definition.Name);

                    break;
                case AddColumnOperation value:
                    _ = Add(result, value.Table)
                        .Columns
                        .Add(value.Name);

                    break;
                case AlterColumnOperation value:
                    _ = Add(result, value.Table)
                        .Columns
                        .Add(value.Name);

                    break;
                case RenameColumnOperation value:
                    _ = Add(result, value.Table)
                        .Columns
                        .Add(value.NewName);

                    break;
                case CreateIndexOperation value:
                    _ = Add(result, value.Table)
                        .Indexes
                        .Add(value.Name);

                    break;
                case RenameIndexOperation { Table: { } table } value:
                    _ = Add(result, table)
                        .Indexes
                        .Add(value.NewName);

                    break;
                case AddPrimaryKeyOperation value:
                    _ = Add(result, value.Table)
                        .PrimaryKeys
                        .Add(value.Name);

                    break;
                case AddUniqueConstraintOperation value:
                    _ = Add(result, value.Table)
                        .UniqueConstraints
                        .Add(value.Name);

                    break;
                case AddCheckConstraintOperation value:
                    _ = Add(result, value.Table)
                        .Checks
                        .Add(value.Name);

                    break;
                case AddForeignKeyOperation value:
                    _ = Add(result, value.Table)
                        .ForeignKeys
                        .Add(value.Name);

                    break;
            }
        }

        return result;
    }

    private static Dictionary<string, RemovedTableArtifacts> ReadRemovedArtifacts(
        MigrationOperation[] operations
    )
    {
        var result = new Dictionary<string, RemovedTableArtifacts>(s_identifierComparer);
        foreach (var operation in operations)
        {
            switch (operation)
            {
                case SafeMigrationOperation { Intent: DropColumnIntent value }:
                    _ = Remove(result, value.Table)
                        .Columns
                        .Add(value.Name);

                    break;
                case SafeMigrationOperation { Intent: RenameColumnIntent value }:
                    _ = Remove(result, value.Table)
                        .Columns
                        .Add(value.Name);

                    break;
                case SafeMigrationOperation { Intent: AlterColumnIntent value }:
                    _ = Remove(result, value.Table)
                        .Columns
                        .Add(value.Definition.Name);

                    break;
                case SafeMigrationOperation { Intent: DropIndexIntent value }:
                    _ = Remove(result, value.Table)
                        .Indexes
                        .Add(value.Name);

                    break;
                case SafeMigrationOperation { Intent: RenameIndexIntent value }:
                    _ = Remove(result, value.Table)
                        .Indexes
                        .Add(value.Name);

                    break;
                case SafeMigrationOperation { Intent: DropPrimaryKeyIntent value }:
                    Remove(result, value.Table)
                        .PrimaryKey = true;

                    break;
                case SafeMigrationOperation { Intent: DropUniqueConstraintIntent value }:
                    _ = Remove(result, value.Table)
                        .UniqueConstraints
                        .Add(value.Name);

                    break;
                case SafeMigrationOperation { Intent: DropCheckConstraintIntent value }:
                    _ = Remove(result, value.Table)
                        .Checks
                        .Add(value.Name);

                    break;
                case SafeMigrationOperation { Intent: DropForeignKeyIntent value }:
                    _ = Remove(result, value.Table)
                        .ForeignKeys
                        .Add(value.Name);

                    break;
                case DropColumnOperation value:
                    _ = Remove(result, value.Table)
                        .Columns
                        .Add(value.Name);

                    break;
                case AlterColumnOperation value:
                    _ = Remove(result, value.Table)
                        .Columns
                        .Add(value.Name);

                    break;
                case RenameColumnOperation value:
                    _ = Remove(result, value.Table)
                        .Columns
                        .Add(value.Name);

                    break;
                case DropIndexOperation { Table: { } table } value:
                    _ = Remove(result, table)
                        .Indexes
                        .Add(value.Name);

                    break;
                case RenameIndexOperation { Table: { } table } value:
                    _ = Remove(result, table)
                        .Indexes
                        .Add(value.Name);

                    break;
                case DropPrimaryKeyOperation value:
                    Remove(result, value.Table)
                        .PrimaryKey = true;

                    break;
                case DropUniqueConstraintOperation value:
                    _ = Remove(result, value.Table)
                        .UniqueConstraints
                        .Add(value.Name);

                    break;
                case DropCheckConstraintOperation value:
                    _ = Remove(result, value.Table)
                        .Checks
                        .Add(value.Name);

                    break;
                case DropForeignKeyOperation value:
                    _ = Remove(result, value.Table)
                        .ForeignKeys
                        .Add(value.Name);

                    break;
            }
        }

        return result;
    }

    private static HashSet<string> ReadRemovedTables(
        MigrationOperation[] operations
    )
    {
        var result = new HashSet<string>(s_identifierComparer);
        foreach (var operation in operations)
        {
            // WHY: Keep retirement-set mutations as statements without inventing a fallback result.
            // ReSharper disable once ConvertSwitchStatementToSwitchExpression
            switch (operation)
            {
                case SafeMigrationOperation { Intent: DropTableIntent value }:
                    _ = result.Add(value.Table);
                    break;
                case DropTableOperation value:
                    _ = result.Add(value.Name);
                    break;
            }
        }

        return result;
    }

    private static AddedTableArtifacts Add(
        Dictionary<string, AddedTableArtifacts> result,
        string table
    )
    {
        if (!result.TryGetValue(table, out var artifacts))
        {
            artifacts = new AddedTableArtifacts();
            result.Add(table, artifacts);
        }

        return artifacts;
    }

    private static RemovedTableArtifacts Remove(
        Dictionary<string, RemovedTableArtifacts> result,
        string table
    )
    {
        if (!result.TryGetValue(table, out var artifacts))
        {
            artifacts = new RemovedTableArtifacts();
            result.Add(table, artifacts);
        }

        return artifacts;
    }

    private static bool IsReplacement(
        HashSet<string>? removed,
        HashSet<string>? added,
        string name
    ) => removed?.Contains(name) == true && added?.Contains(name) == true;

    private bool IsRemovedForeignKey(
        string table,
        string? name
    ) => name is not null
        && _removedArtifacts.TryGetValue(table, out var removed)
        && removed.ForeignKeys.Contains(name)
        && (!_addedArtifacts.TryGetValue(table, out var added) || !added.ForeignKeys.Contains(name));

    private static bool SqlEquivalent(
        string left,
        string right
    ) => SqliteSqlNormalizer.Equivalent(left, right);

    private sealed record RebuildTableContract(
        IReadOnlyDictionary<string, IColumn> Columns,
        IReadOnlyDictionary<string, ITableIndex> Indexes,
        string? PrimaryKeyName,
        IReadOnlyList<string> PrimaryKeyColumns,
        IReadOnlyList<NamedColumns> UniqueConstraints,
        IReadOnlyList<ForeignKeyShape> ForeignKeys,
        IReadOnlyList<CheckShape> Checks
    );

    private sealed record NamedColumns(
        string Name,
        IReadOnlyList<string> Columns
    );

    private sealed record ForeignKeyShape(
        string Name,
        string PrincipalTable,
        IReadOnlyList<string> Columns,
        IReadOnlyList<string> PrincipalColumns,
        ReferentialAction OnUpdate,
        ReferentialAction OnDelete
    );

    private sealed record CheckShape(
        string? Name,
        string Sql
    );

    private sealed record ProjectedForeignKey(
        string Table,
        string? Name,
        string PrincipalTable
    );

    private sealed class AddedTableArtifacts
    {
        public HashSet<string> Checks { get; } = new(s_identifierComparer);

        public HashSet<string> Columns { get; } = new(s_identifierComparer);

        public HashSet<string> ForeignKeys { get; } = new(s_identifierComparer);

        public HashSet<string> Indexes { get; } = new(s_identifierComparer);

        public HashSet<string> PrimaryKeys { get; } = new(s_identifierComparer);

        public HashSet<string> UniqueConstraints { get; } = new(s_identifierComparer);
    }

    private sealed class RemovedTableArtifacts
    {
        public HashSet<string> Checks { get; } = new(s_identifierComparer);

        public HashSet<string> Columns { get; } = new(s_identifierComparer);

        public HashSet<string> ForeignKeys { get; } = new(s_identifierComparer);

        public HashSet<string> Indexes { get; } = new(s_identifierComparer);

        public bool PrimaryKey { get; set; }

        public HashSet<string> UniqueConstraints { get; } = new(s_identifierComparer);
    }
}
