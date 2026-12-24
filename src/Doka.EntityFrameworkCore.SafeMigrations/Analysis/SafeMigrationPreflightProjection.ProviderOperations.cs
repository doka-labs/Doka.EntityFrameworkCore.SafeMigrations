namespace Doka.EntityFrameworkCore.SafeMigrations;

internal sealed partial class SafeMigrationPreflightProjection
{
    private void ObserveProviderDataMutation()
    {
        // WHY: EF's typed data operations cannot change schema prerequisites, but
        // triggers can change rows beyond the named table. Preserve structural
        // facts while invalidating every data-dependent proof that existed
        // before this operation. The epoch invalidates generic table proofs in
        // O(1); exact rows are cleared only at these unconfined boundaries.
        DataMutationVersion++;
        _certifiedColumnDropOrigins?.Clear();
        InvalidateModelManagedDataProjection();
    }

    private void ObserveProviderPostcondition(
        CreateTableOperation operation
    )
    {
        var key = new TableKey(operation.Name, operation.Schema);
        _renamedTableSources.Remove(key);
        var prerequisites = new ProjectedPrerequisites(
            newlyCreated: true,
            dataMutationVersion: DataMutationVersion,
            objectIdentityNormalizer: _objectIdentityNormalizer,
            sharesUniqueIndexIdentity: SharesUniqueConstraintAndIndexIdentity);

        ExpectedTableDefinition? definition = null;

        try
        {
            definition = SafeMigrationExpectedDefinitionFactory.From(operation);
            var table = new ProjectedTable(
                definition,
                dataMutationVersion: DataMutationVersion,
                objectIdentityNormalizer: _objectIdentityNormalizer,
                sharesUniqueIndexIdentity: SharesUniqueConstraintAndIndexIdentity)
            {
                CanReuseCreationCharacterSet = !_creationCharacterSetChanged,
            };

            CaptureSharedUniqueKeys(table, definition);
            _tables[key] = table;
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException)
        {
            // WHY: The existence postcondition remains valid, but strict shape
            // comparison must fail closed when any provider facet is opaque.
            _tables.Remove(key);
        }

        RemoveProjectedColumnDefinitions(operation.Name, operation.Schema);
        RemoveDroppedPhysicalKeys(operation.Name, operation.Schema);
        _projectedMissingTables.Remove(key);
        _projectedDataMutationTables.Remove(key);
        _modelManagedLocalOrigins?.Remove(key);
        _projectedUnknownTableStructures.Remove(key);
        _projectedUnknownPhysicalKeys.Remove(key);
        _projectedStructurallyModifiedTables.Remove(key);
        _projectedColumnDropOnlyTables?.Remove(key);
        _projectedColumnRenameTables?.Remove(key);
        _projectedColumnChangeOnlyTables?.Remove(key);
        _projectedForeignKeyDropOnlyTables?.Remove(key);
        _projectedIntrinsicColumnSourceTables?.Remove(key);
        _projectedIndexDropOnlyTables?.Remove(key);
        _projectedChangedColumns.Remove(key);

        foreach (var column in operation.Columns)
        {
            prerequisites.Columns[column.Name] = ProjectedColumn.From(
                column,
                addedToExistingTable: false);

            CaptureProjectedProviderColumnDefinition(
                operation.Name,
                operation.Schema,
                column);
        }

        if (definition is not null)
        {
            CaptureConstraintPrerequisites(prerequisites, definition);
        }

        _prerequisites[key] = prerequisites;
    }

    private void ObserveProviderPostcondition(
        AddColumnOperation operation
    )
    {
        var key = new TableKey(operation.Table, operation.Schema);

        _tables.Remove(key);
        _projectedMissingTables.Remove(key);
        CaptureProjectedProviderColumnDefinition(operation.Table, operation.Schema, operation);

        var prerequisites = GetOrCreateProviderPrerequisites(operation.Table, operation.Schema);

        prerequisites.Columns[operation.Name] = ProjectedColumn.From(
            operation,
            addedToExistingTable: !prerequisites.NewlyCreated);

        InvalidateAcceptedIndexesForColumn(operation.Table, operation.Schema, operation.Name);
        MarkProjectedColumnChanged(operation.Table, operation.Schema, operation.Name);
    }

    private void ObserveProviderPostcondition(
        AlterColumnOperation operation
    )
    {
        if (operation.OldColumn.IsNullable
            && !operation.IsNullable
            && (operation.DefaultValue is not null
                || operation.DefaultValueSql is not null))
        {
            // WHY: A provider can backfill NULLs before changing nullability.
            // Row triggers may invalidate captured proofs on other tables too.
            ObserveProviderDataMutation();
        }

        var key = new TableKey(operation.Table, operation.Schema);

        _tables.Remove(key);
        _projectedMissingTables.Remove(key);
        CaptureProjectedProviderColumnDefinition(operation.Table, operation.Schema, operation);

        var prerequisites = GetOrCreateProviderPrerequisites(operation.Table, operation.Schema);

        // WHY: Altering an existing column proves presence but not how pre-existing
        // rows populate a later unique key. Keep that safety fact conservative.
        prerequisites.Columns[operation.Name] = ProjectedColumn.From(
            operation,
            addedToExistingTable: false);

        InvalidateAcceptedIndexesForColumn(operation.Table, operation.Schema, operation.Name);
        MarkProjectedColumnChanged(operation.Table, operation.Schema, operation.Name);
    }

    private void ObserveProviderPostcondition(
        AlterTableOperation operation
    )
    {
        // WHY: AlterTableOperation can carry provider annotations that the generic
        // projection cannot reconstruct. Preserve exact column and dropped-index
        // facts, but never reuse a historical complete-table observation.
        GetOrCreateProviderPrerequisites(operation.Name, operation.Schema);
        SetProjectedTableStructureUnknown(operation.Name, operation.Schema);
    }

    private void ObserveProviderPostcondition(
        DropColumnOperation operation
    )
    {
        // WHY: A provider drop can also remove local indexes or constraints. Mark
        // that table's aggregate structure unknown while retaining exact facts
        // for unrelated tables and the removed column itself.
        SetProjectedTableStructureUnknown(operation.Table, operation.Schema);
        RemoveDroppedPhysicalKeys(operation.Table, operation.Schema);
        InvalidateModelManagedDataProjection();

        var prerequisites = GetOrCreateProviderPrerequisites(operation.Table, operation.Schema);

        prerequisites.Columns.Remove(operation.Name);

        SetProjectedColumnMissing(operation.Table, operation.Schema, operation.Name);
    }

    private void ObserveProviderPostcondition(
        RenameColumnOperation operation
    )
    {
        var key = new TableKey(operation.Table, operation.Schema);
        if (_prerequisites.TryGetValue(key, out var prerequisites)
            && prerequisites.NewlyCreated
            && _tables.TryGetValue(key, out var table))
        {
            InvalidateModelManagedDataProjection();

            var column = prerequisites.Columns.Remove(operation.Name, out var projected)
                ? projected
                : ProjectedColumn.Unknown;

            prerequisites.Columns[operation.NewName] = column;
            RenameProjectedColumnDefinition(
                operation.Table,
                operation.Schema,
                operation.Name,
                operation.NewName);

            table.RenameColumn(operation.Name, operation.NewName);

            foreach (var projection in _tables.Values)
            {
                projection.RenamePrincipalColumn(
                    operation.Table,
                    operation.Schema,
                    operation.Name,
                    operation.NewName);
            }

            return;
        }

        // WHY: A column rename can rewrite local expressions and foreign keys in
        // other tables. No bounded table-local projection can prove every
        // provider-owned side effect, so later safe operations fail closed.
        SetOpaqueProviderPostcondition(mayMutateData: false);
    }

    private void ObserveProviderPostcondition(
        DropIndexOperation operation
    )
    {
        if (operation.Table is null)
        {
            // WHY: Some providers identify an index without its owning table. The
            // generic projection cannot bind that drop to one safe target, so
            // discard complete index knowledge instead of inventing ownership.
            SetOpaqueProviderPostcondition(mayMutateData: false);
            return;
        }

        var key = new IndexKey(operation.Table, operation.Schema, operation.Name);

        _droppedPhysicalKeys.Add(key);
        var prerequisites = GetOrCreateProviderPrerequisites(operation.Table, operation.Schema);

        prerequisites.Indexes.MarkPhysicalMissing(operation.Name);
        if (SharesUniqueConstraintAndIndexIdentity)
        {
            _ = DropSharedUniqueIndex(prerequisites, operation.Name);
            _projectedCandidateKeyMutationTables.Add(
                new TableKey(operation.Table, operation.Schema));
        }

        if (_tables.TryGetValue(new TableKey(operation.Table, operation.Schema), out var table))
        {
            table.Indexes.Remove(operation.Name);
            if (SharesUniqueConstraintAndIndexIdentity)
            {
                _ = DropSharedUniqueIndex(table, operation.Name);
                _projectedCandidateKeyMutationTables.Add(
                    new TableKey(operation.Table, operation.Schema));
            }
        }
    }

    /// <summary>Removes only the precisely bound CHECK after ordinary EF DDL without erasing source columns.</summary>
    private void ObserveProviderPostcondition(
        DropCheckConstraintOperation operation
    )
    {
        if (string.IsNullOrWhiteSpace(operation.Table)
            || string.IsNullOrWhiteSpace(operation.Name)
            || operation
                .GetAnnotations()
                .Any())
        {
            // WHY: Unknown owner identity or opaque provider annotations can
            // broaden a typed operation's effects. Do not infer a local proof
            // from its CLR type alone; the provider observer has already run.
            SetOpaqueProviderPostcondition(mayMutateData: false);

            return;
        }

        var prerequisites = GetOrCreateProviderPrerequisites(operation.Table, operation.Schema);
        prerequisites.CheckConstraints.MarkPhysicalMissing(operation.Name, CurrentOperationOrdinal);
        if (_tables.TryGetValue(new TableKey(operation.Table, operation.Schema), out var table))
        {
            // WHY: CHECK removal changes its inventory, not unrelated source
            // metadata. Native DDL-trigger and dependency qualification still
            // runs independently; this is not a table-preservation opt-in.
            table.CheckConstraints.Remove(operation.Name);
        }
    }

    private void ObserveProviderPostcondition(
        DropTableOperation operation
    )
    {
        var key = new TableKey(operation.Name, operation.Schema);

        _tables.Remove(key);
        _prerequisites.Remove(key);
        _projectedDataMutationTables.Remove(key);
        _modelManagedLocalOrigins?.Remove(key);
        _projectedMissingTables.Add(key);
        _projectedUnknownTableStructures.Remove(key);
        _projectedStructurallyModifiedTables.Remove(key);
        _projectedColumnDropOnlyTables?.Remove(key);
        _projectedColumnRenameTables?.Remove(key);
        _projectedColumnChangeOnlyTables?.Remove(key);
        _projectedForeignKeyDropOnlyTables?.Remove(key);
        _projectedIntrinsicColumnSourceTables?.Remove(key);
        _projectedIndexDropOnlyTables?.Remove(key);
        _projectedChangedColumns.Remove(key);
        RemoveProjectedColumnDefinitions(operation.Name, operation.Schema);
        RemoveDroppedPhysicalKeys(operation.Name, operation.Schema);
        InvalidateModelManagedDataProjection();
    }

    private void ObserveProviderPostcondition(
        RenameTableOperation operation
    )
    {
        var source = new TableKey(operation.Name, operation.Schema);
        if (_prerequisites.TryGetValue(source, out var prerequisites)
            && prerequisites.NewlyCreated
            && _tables.Remove(source, out var table))
        {
            var targetTable = operation.NewName ?? operation.Name;
            var targetSchema = operation.NewSchema ?? operation.Schema;
            var target = new TableKey(targetTable, targetSchema);

            RenameModelManagedTable(source, target);

            _projectedMissingTables.Add(source);
            _projectedMissingTables.Remove(target);
            if (_projectedDataMutationTables.Remove(source))
            {
                // WHY: A rename moves the populated relation, not an empty
                // replacement. Keep its local row-safety invalidation attached.
                _projectedDataMutationTables.Add(target);
            }

            RenameProjectedTableColumnDefinitions(
                operation.Name,
                operation.Schema,
                targetTable,
                targetSchema);

            _prerequisites.Remove(source);
            _prerequisites[target] = prerequisites;
            table.RenameTable(targetTable, targetSchema);

            foreach (var projection in _tables.Values)
            {
                projection.RenamePrincipalTable(
                    operation.Name,
                    operation.Schema,
                    targetTable,
                    targetSchema);
            }

            _tables[target] = table;

            return;
        }

        // WHY: A table rename can rewrite foreign keys in any referencing table.
        // Without a complete database-wide projection, retaining narrower
        // facts would make pre-batch catalog evidence appear current.
        SetOpaqueProviderPostcondition(mayMutateData: false);
    }

    private ProjectedPrerequisites GetOrCreateProviderPrerequisites(
        string table,
        string? schema
    )
    {
        var key = new TableKey(table, schema);
        if (_prerequisites.TryGetValue(key, out var prerequisites))
        {
            return prerequisites;
        }

        prerequisites = new ProjectedPrerequisites(
            newlyCreated: false,

            // WHY: The table already existed when this prerequisite was first
            // observed. A preceding data operation may therefore have changed
            // its rows, even when the structural provider operation is newer.
            dataMutationVersion: 0,
            objectIdentityNormalizer: _objectIdentityNormalizer,
            sharesUniqueIndexIdentity: SharesUniqueConstraintAndIndexIdentity);

        _prerequisites.Add(key, prerequisites);

        return prerequisites;
    }

    private void RemoveDroppedPhysicalKeys(
        string table,
        string? schema
    ) => _droppedPhysicalKeys.RemoveWhere(key => IdentifierEquals(_objectIdentityNormalizer, key.Table, table)
        && SameSchema(key.Schema, schema));

    private void InvalidateAcceptedIndexesForColumn(
        string table,
        string? schema,
        string column
    )
    {
        var key = new TableKey(table, schema);
        var acceptedDefinitionsExist = _prerequisites.TryGetValue(key, out var prerequisites)
            && (prerequisites.Indexes.HasAcceptedDefinitions
                || (SharesUniqueConstraintAndIndexIdentity && prerequisites.UniqueConstraints.HasAcceptedDefinitions));

        if (!acceptedDefinitionsExist
            && (!_tables.TryGetValue(key, out var projectedTable) || projectedTable.Indexes.Count == 0))
        {
            return;
        }

        // WHY: Keep capturing predicates in a separate method so the common no-index
        // column stream does not allocate their closure before reaching this fast path.
        InvalidatePopulatedIndexesForColumn(table, schema, column);
    }

    private void InvalidatePopulatedIndexesForColumn(
        string table,
        string? schema,
        string column
    )
    {
        var key = new TableKey(table, schema);
        var candidateKeyInvalidated = false;

        // WHY: A provider can keep table owners case-sensitive while folding
        // column members. Retire every spelling of the changed member without
        // transferring that invalidation to a distinct physical owner.
        var columnComparer = _objectIdentityNormalizer?.ColumnIdentifierComparer ?? StringComparer.Ordinal;

        if (_prerequisites.TryGetValue(key, out var prerequisites))
        {
            if (prerequisites.Indexes.RemoveWhere(index => index.Keys.Any(indexKey =>
                indexKey.Column is not null
                && columnComparer.Equals(indexKey.Column, column))))
            {
                _projectedUnknownPhysicalKeys.Add(key);
            }

            if (SharesUniqueConstraintAndIndexIdentity)
            {
                candidateKeyInvalidated = prerequisites.UniqueConstraints.RemoveWhere(constraint =>
                    constraint.Columns.Any(candidate => columnComparer.Equals(candidate, column)));

                if (candidateKeyInvalidated)
                {
                    _projectedUnknownPhysicalKeys.Add(key);
                }
            }
        }

        if (!_tables.TryGetValue(key, out var projectedTable))
        {
            if (candidateKeyInvalidated)
            {
                _projectedCandidateKeyMutationTables.Add(key);
            }

            return;
        }

        var names = projectedTable
            .Indexes
            .Where(pair => pair.Value.Keys.Any(indexKey =>
                indexKey.Column is not null && columnComparer.Equals(indexKey.Column, column)))
            .Select(static pair => pair.Key)

            // WHY: Retain the existing LINQ snapshot and ownership contract instead of spread-based materialization.
            // ReSharper disable once UseCollectionExpression
            .ToArray();

        foreach (var name in names)
        {
            _projectedUnknownPhysicalKeys.Add(key);
            projectedTable.Indexes.Remove(name);
            candidateKeyInvalidated |= DropSharedUniqueIndex(projectedTable, name);
        }

        if (candidateKeyInvalidated)
        {
            _projectedCandidateKeyMutationTables.Add(key);
        }
    }

    private void CaptureProjectedProviderColumnDefinition(
        string table,
        string? schema,
        ColumnOperation operation
    )
    {
        if (operation
                .GetAnnotations()
                .Any()
            && _prerequisites.TryGetValue(new TableKey(table, schema), out var prerequisites))
        {
            // WHY: Generic capture can retain typed columns, but cannot prove
            // arbitrary provider annotations introduce no generated members.
            prerequisites.GeneratedColumnsComplete = false;
        }

        try
        {
            SetProjectedColumnDefinition(
                table,
                schema,
                SafeMigrationExpectedDefinitionFactory.From(operation));
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException)
        {
            // WHY: Ordinary EF operations remain provider-owned and executable
            // even when an annotation cannot be snapshotted. Only a later safe
            // operation must not trust a definition captured incompletely.
            SetProjectedColumnUnknown(table, schema, operation.Name);
        }
    }

    private void SetOpaqueProviderPostcondition(
        bool mayMutateData
    )
    {
        if (mayMutateData)
        {
            ObserveProviderDataMutation();
        }

        _tables.Clear();
        _projectedForeignKeyOwners.Clear();
        _projectedForeignKeyColumns = null;
        _renamedTableSources.Clear();
        _prerequisites.Clear();
        _droppedPhysicalKeys.Clear();
        _projectedCandidateKeyMutationTables.Clear();
        _projectedColumnStates.Clear();
        _projectedMissingTables.Clear();
        _projectedUnknownTableStructures.Clear();
        _projectedUnknownPhysicalKeys.Clear();
        _projectedStructurallyModifiedTables.Clear();
        _projectedColumnDropOnlyTables?.Clear();
        _projectedColumnRenameTables?.Clear();
        _projectedColumnChangeOnlyTables?.Clear();
        _projectedForeignKeyDropOnlyTables?.Clear();
        _projectedIntrinsicColumnSourceTables?.Clear();
        _projectedIndexDropOnlyTables?.Clear();
        _projectedChangedColumns.Clear();
        _hasOpaqueProviderPostcondition = true;
        InvalidateModelManagedDataProjection();
    }
}
