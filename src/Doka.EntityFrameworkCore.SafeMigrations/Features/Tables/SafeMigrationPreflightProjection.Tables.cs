namespace Doka.EntityFrameworkCore.SafeMigrations;

internal sealed partial class SafeMigrationPreflightProjection
{
    private SafeMigrationProviderAnalysis Project(
        EnsureTableIntent intent,
        SafeMigrationProviderAnalysis liveAnalysis
    )
    {
        intent = (EnsureTableIntent)SafeMigrationCapturedExpressionNormalization.NormalizeIntent(
            intent,
            _objectIdentityNormalizer?.FoldUnquotedCapturedSqlIdentifiers == true);

        var key = new TableKey(intent.Definition.Table, intent.Definition.Schema);
        if (_projectedMissingTables.Contains(key))
        {
            return Analysis(SafeMigrationObservedState.Missing);
        }

        if (intent.Definition.ProviderAnnotations.Count > 0
            && liveAnalysis.ObservedState == SafeMigrationObservedState.Unsupported
            && (!_prerequisites.TryGetValue(key, out var physicalLifetime) || !physicalLifetime.NewlyCreated))
        {
            // WHY: Accepted column/key work does not replace the physical engine.
            // Keep its mandatory live contract refusal instead of converting it
            // to ignorable Different under a convergence ExistenceOnly policy.
            return liveAnalysis;
        }

        if (IsProjectedTableStructureUnknown(intent.Definition.Table, intent.Definition.Schema))
        {
            return intent is
                { Mode: SafeMigrationTableMode.ConvergenceContainer, Definition.ProviderAnnotations.Count: 0 }
                ? Analysis(SafeMigrationObservedState.Matching)
                : StructureStateUnknown();
        }

        if (!TryGet(intent.Definition.Table, intent.Definition.Schema, out var table))
        {
            if (_prerequisites.TryGetValue(key, out var prerequisites))
            {
                if (intent is
                    { Mode: SafeMigrationTableMode.ConvergenceContainer, Definition.ProviderAnnotations.Count: 0 })
                {
                    return Analysis(SafeMigrationObservedState.Matching);
                }

                // WHY: A matching convergence container is only an existence
                // proof and does not itself stale the provider's live strict
                // analysis. A created or structurally changed table does.
                if (prerequisites.NewlyCreated)
                {
                    return StructureStateUnknown();
                }

                if (!_projectedStructurallyModifiedTables.Contains(key))
                {
                    return liveAnalysis;
                }

                return HasProjectedStrictTableDifference(intent.Definition)
                    ? Analysis(SafeMigrationObservedState.Different)
                    : StructureStateUnknown();
            }

            return liveAnalysis;
        }

        var newlyCreated = _prerequisites.TryGetValue(key, out var acceptedLifetime) && acceptedLifetime.NewlyCreated;
        var providerFailure = _projectedDependencyAnalyzer?.ValidateProjectedTableProviderMetadata(
            intent,
            table.ProviderAnnotations,
            newlyCreated,
            liveAnalysis);

        if (providerFailure is not null)
        {
            return providerFailure;
        }

        if (_projectedDependencyAnalyzer is null
            && intent.Definition.ProviderAnnotations.Count > 0
            && !SafeMigrationDefinitionEquivalence.ProviderAnnotations(
                table.ProviderAnnotations,
                intent.Definition.ProviderAnnotations))
        {
            return StructureStateUnknown();
        }

        return Analysis(
            intent.Mode == SafeMigrationTableMode.ConvergenceContainer
            || SafeMigrationDefinitionEquivalence.TableIntrinsic(table.Definition, intent.Definition)
                ? SafeMigrationObservedState.Matching
                : SafeMigrationObservedState.Different);
    }

    private SafeMigrationProviderAnalysis Project(
        DropTableIntent intent,
        SafeMigrationProviderAnalysis liveAnalysis
    )
    {
        var key = new TableKey(intent.Table, intent.Schema);
        if (_projectedMissingTables.Contains(key))
        {
            return Analysis(SafeMigrationObservedState.Missing);
        }

        return TryGet(intent.Table, intent.Schema, out _) || _prerequisites.ContainsKey(key)
            ? Analysis(SafeMigrationObservedState.Matching)
            : liveAnalysis;
    }

    private SafeMigrationProviderAnalysis Project(
        RenameTableIntent intent,
        SafeMigrationProviderAnalysis liveAnalysis
    )
    {
        var source = new TableKey(intent.Name, intent.Schema);
        if (_projectedMissingTables.Contains(source))
        {
            return Analysis(SafeMigrationObservedState.Missing);
        }

        if (!TryGet(intent.Name, intent.Schema, out _)
            && !_prerequisites.ContainsKey(source))
        {
            return liveAnalysis;
        }

        var target = new TableKey(intent.NewName ?? intent.Name, intent.NewSchema ?? intent.Schema);

        if (liveAnalysis.ObservedState == SafeMigrationObservedState.Unsupported)
        {
            return liveAnalysis;
        }

        if (liveAnalysis.RenameApplyUnsupportedCode is { } unsupportedCode)
        {
            return new SafeMigrationProviderAnalysis(
                SafeMigrationObservedState.Unsupported,
                SafeMigrationRepairCapability.None,
                postconditionSatisfied: false,
                unsupportedCode);
        }

        var intermediate = new TableKey(intent.NewName ?? intent.Name, intent.Schema);
        if ((liveAnalysis.RenameIntermediateTargetExists is { } intermediateExists
                && ((intermediateExists && !_projectedMissingTables.Contains(intermediate))
                    || _tables.ContainsKey(intermediate)
                    || _prerequisites.ContainsKey(intermediate)))
            || ((liveAnalysis.ObservedState == SafeMigrationObservedState.Different
                    || liveAnalysis.RenameTargetExists == true)
                && !_projectedMissingTables.Contains(target)))
        {
            return Analysis(SafeMigrationObservedState.Different);
        }

        if (liveAnalysis is { ObservedState: SafeMigrationObservedState.Missing, RenameTargetExists: null }
            && !_projectedMissingTables.Contains(target))
        {
            // WHY: Missing source is also the replay state. It contains no
            // destination evidence, so creating the source earlier in this
            // batch cannot turn it into permission to overwrite a live name.
            return StructureStateUnknown();
        }

        return Analysis(
            Contains(intent.NewName ?? intent.Name, intent.NewSchema ?? intent.Schema)
            || _prerequisites.ContainsKey(target)
                ? SafeMigrationObservedState.Different
                : SafeMigrationObservedState.Matching);
    }

    private void Observe(
        EnsureTableIntent intent,
        SafeMigrationProviderAnalysis liveAnalysis,
        SafeMigrationProviderAnalysis analysis,
        bool hasExactTargetDefinition
    )
    {
        intent = (EnsureTableIntent)SafeMigrationCapturedExpressionNormalization.NormalizeIntent(
            intent,
            _objectIdentityNormalizer?.FoldUnquotedCapturedSqlIdentifiers == true);

        var key = new TableKey(intent.Definition.Table, intent.Definition.Schema);
        if (analysis.ObservedState == SafeMigrationObservedState.Missing)
        {
            _renamedTableSources.Remove(key);
            _projectedMissingTables.Remove(key);

            // WHY: Row mutations belong to the old physical lifetime, not a
            // newly created relation that happens to reuse the same name.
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
            RemoveProjectedColumnDefinitions(intent.Definition.Table, intent.Definition.Schema);

            // WHY: This immutable definition snapshot is indexed; retain its authored order without interface
            // enumeration.
            // ReSharper disable once ForCanBeConvertedToForeach
            // ReSharper disable once LoopCanBeConvertedToQuery
            for (var columnIndex = 0; columnIndex < intent.Definition.Columns.Count; columnIndex++)
            {
                var column = intent.Definition.Columns[columnIndex];

                SetProjectedColumnDefinition(intent.Definition.Table, intent.Definition.Schema, column);
            }

            var table = new ProjectedTable(
                intent.Definition,
                dataMutationVersion: DataMutationVersion,
                objectIdentityNormalizer: _objectIdentityNormalizer,
                sharesUniqueIndexIdentity: SharesUniqueConstraintAndIndexIdentity)
            {
                CanReuseCreationCharacterSet = !_creationCharacterSetChanged,
            };

            CaptureSharedUniqueKeys(table, intent.Definition);
            _tables[key] = table;

            var prerequisites = new ProjectedPrerequisites(
                newlyCreated: true,
                dataMutationVersion: DataMutationVersion,
                objectIdentityNormalizer: _objectIdentityNormalizer,
                sharesUniqueIndexIdentity: SharesUniqueConstraintAndIndexIdentity)
            {
                GeneratedColumnsComplete = true,
            };

            // WHY: This immutable definition snapshot is indexed; retain its authored order without interface
            // enumeration.
            // ReSharper disable once ForCanBeConvertedToForeach
            // ReSharper disable once LoopCanBeConvertedToQuery
            for (var columnIndex1 = 0; columnIndex1 < intent.Definition.Columns.Count; columnIndex1++)
            {
                var column = intent.Definition.Columns[columnIndex1];

                prerequisites.Columns[column.Name] = ProjectedColumn.From(column, addedToExistingTable: false);
            }

            CaptureConstraintPrerequisites(prerequisites, intent.Definition, liveAnalysis);

            _prerequisites[key] = prerequisites;

            return;
        }

        if (intent.Mode == SafeMigrationTableMode.StrictDefinition
            && analysis.ObservedState == SafeMigrationObservedState.Matching)
        {
            _projectedMissingTables.Remove(key);
            _projectedUnknownTableStructures.Remove(key);
            RemoveProjectedColumnDefinitions(intent.Definition.Table, intent.Definition.Schema);

            // WHY: This immutable definition snapshot is indexed; retain its authored order without interface
            // enumeration.
            // ReSharper disable once ForCanBeConvertedToForeach
            // ReSharper disable once LoopCanBeConvertedToQuery
            for (var columnIndex2 = 0; columnIndex2 < intent.Definition.Columns.Count; columnIndex2++)
            {
                var column = intent.Definition.Columns[columnIndex2];

                SetProjectedColumnDefinition(intent.Definition.Table, intent.Definition.Schema, column);
            }

            // WHY: A repeated semantic table NoOp cannot reset physical aliases,
            // tombstones or row-proof epochs established by preceding operations.
            var prerequisites = GetOrCreateProviderPrerequisites(intent.Definition.Table, intent.Definition.Schema);
            if (hasExactTargetDefinition)
            {
                prerequisites.GeneratedColumnsComplete = true;
            }

            // WHY: This immutable definition snapshot is indexed; retain its authored order without interface
            // enumeration.
            // ReSharper disable once ForCanBeConvertedToForeach
            // ReSharper disable once LoopCanBeConvertedToQuery
            for (var columnIndex3 = 0; columnIndex3 < intent.Definition.Columns.Count; columnIndex3++)
            {
                var column = intent.Definition.Columns[columnIndex3];

                prerequisites.Columns[column.Name] = ProjectedColumn.From(column, addedToExistingTable: false);
            }

            CaptureConstraintPrerequisites(prerequisites, intent.Definition, liveAnalysis);
            _prerequisites[key] = prerequisites;
        }

        if (intent.Mode == SafeMigrationTableMode.ConvergenceContainer
            && analysis.ObservedState == SafeMigrationObservedState.Matching)
        {
            _projectedMissingTables.Remove(key);
            _prerequisites.TryAdd(
                key,
                new ProjectedPrerequisites(
                    newlyCreated: false,

                    // WHY: Matching proves that the table exists; it does not
                    // re-establish row-level safety after provider data DML.
                    dataMutationVersion: 0,
                    objectIdentityNormalizer: _objectIdentityNormalizer,
                    sharesUniqueIndexIdentity: SharesUniqueConstraintAndIndexIdentity));
        }
    }

    private void Observe(
        DropTableIntent intent,
        SafeMigrationDecision decision
    )
    {
        if (decision.Action == SafeMigrationAction.Apply)
        {
            var key = new TableKey(intent.Table, intent.Schema);
            CaptureDroppedTableIndexNames(key);
            _tables.Remove(key);
            _renamedTableSources.Remove(key);
            _projectedUnknownPhysicalKeys.Remove(key);
            _prerequisites.Remove(key);
            _projectedDataMutationTables.Remove(key);
            _modelManagedLocalOrigins?.Remove(key);
            _projectedModelManagedUniqueKeys.Remove(key);
            _projectedUnknownTableStructures.Remove(key);
            _projectedStructurallyModifiedTables.Remove(key);
            _projectedColumnDropOnlyTables?.Remove(key);
            _projectedColumnRenameTables?.Remove(key);
            _projectedColumnChangeOnlyTables?.Remove(key);
            _projectedForeignKeyDropOnlyTables?.Remove(key);
            _projectedIntrinsicColumnSourceTables?.Remove(key);
            _projectedIndexDropOnlyTables?.Remove(key);
            _projectedChangedColumns.Remove(key);
            RemoveProjectedColumnDefinitions(intent.Table, intent.Schema);
            _projectedMissingTables.Add(key);
            InvalidateModelManagedDataProjection();
        }
    }

    private void Observe(
        RenameTableIntent intent,
        SafeMigrationDecision decision
    )
    {
        if (decision.Action != SafeMigrationAction.Apply)
        {
            return;
        }

        var source = new TableKey(intent.Name, intent.Schema);
        if (_prerequisites.TryGetValue(source, out var prerequisites)
            && prerequisites.NewlyCreated
            && _tables.Remove(source, out var table))
        {
            var targetTable = intent.NewName ?? intent.Name;
            var targetSchema = intent.NewSchema ?? intent.Schema;
            var target = new TableKey(targetTable, targetSchema);
            RenameModelManagedTable(source, target);
            var physicalSource = _renamedTableSources.Remove(source, out var originalSource)
                ? originalSource
                : source;

            _renamedTableSources[target] = physicalSource;
            if (_projectedUnknownPhysicalKeys.Remove(source))
            {
                _projectedUnknownPhysicalKeys.Add(target);
            }

            _projectedMissingTables.Add(source);
            _projectedMissingTables.Remove(target);

            if (_projectedUnknownTableStructures.Remove(source))
            {
                _projectedUnknownTableStructures.Add(target);
            }

            RenameProjectedTableColumnDefinitions(intent.Name, intent.Schema, targetTable, targetSchema);

            if (_projectedDataMutationTables.Remove(source))
            {
                _projectedDataMutationTables.Add(target);
            }

            _prerequisites.Remove(source);
            prerequisites.RenameKeys(targetTable, targetSchema);
            _prerequisites[target] = prerequisites;
            table.RenameTable(targetTable, targetSchema);
            foreach (var projection in _tables.Values)
            {
                projection.RenamePrincipalTable(intent.Name, intent.Schema, targetTable, targetSchema);
            }

            _tables[target] = table;

            return;
        }

        if (_renamedTableAnalyzer is not null)
        {
            var target = new TableKey(intent.NewName ?? intent.Name, intent.NewSchema ?? intent.Schema);
            var physical = _renamedTableSources.Remove(source, out var original)
                ? original
                : source;

            _renamedTableSources[target] = physical;
            if (_projectedUnknownPhysicalKeys.Remove(source))
            {
                _projectedUnknownPhysicalKeys.Add(target);
            }

            _projectedMissingTables.Add(source);
            _projectedMissingTables.Remove(target);
            if (_prerequisites.Remove(source, out var existing))
            {
                existing.RenameKeys(target.Table, target.Schema);
                _prerequisites[target] = existing;
            }

            RenameProjectedTableColumnDefinitions(intent.Name, intent.Schema, target.Table, target.Schema);
            if (_projectedDataMutationTables.Remove(source))
            {
                _projectedDataMutationTables.Add(target);
            }

            if (_projectedStructurallyModifiedTables.Remove(source))
            {
                _projectedStructurallyModifiedTables.Add(target);
            }

            if (_projectedUnknownTableStructures.Remove(source))
            {
                _projectedUnknownTableStructures.Add(target);
            }

            _hasOpaqueProviderPostcondition = true;
            InvalidateModelManagedDataProjection();

            return;
        }

        // WHY: A rename on an existing table can rewrite provider-owned foreign
        // keys outside the locally projected table. Retaining the pre-batch
        // snapshot would let a later safe operation act on stale identities.
        SetOpaqueProviderPostcondition(mayMutateData: false);
    }

    private bool TryBindRenamedTableAnalysis(
        SafeMigrationOperation operation,
        [NotNullWhen(true)] out SafeMigrationProviderAnalysis? analysis
    )
    {
        var owner = operation.Intent switch
        {
            AlterColumnIntent value => new TableKey(value.Table, value.Schema),
            EnsureIndexIntent value => new TableKey(value.Definition.Table, value.Definition.Schema),
            _ => (TableKey?)null,
        };

        if (owner is { } table
            && _renamedTableSources.TryGetValue(table, out var source)
            && !IsProjectedTableStructureUnknown(table.Table, table.Schema)
            && _renamedTableAnalyzer is not null)
        {
            return _renamedTableAnalyzer.TryGetRenamedTableAnalysis(
                operation,
                source.Table,
                source.Schema,
                out analysis);
        }

        analysis = null;

        return false;
    }

    private sealed partial class ProjectedTable
    {
        public void RenameTable(
            string table,
            string? schema
        )
        {
            var oldTable = Table;
            var oldSchema = Schema;

            PrimaryKey = PrimaryKey is null
                ? null
                : Copy(PrimaryKey, table: table, schema: schema);

            ReplaceValues(UniqueConstraints, value => Copy(value, table: table, schema: schema));
            ReplaceValues(CheckConstraints, value => Copy(value, table: table, schema: schema));
            ReplaceValues(
                ForeignKeys,
                value => Copy(
                    value,
                    table: table,
                    schema: schema,
                    principalTable: SameIdentity(value.PrincipalTable, value.PrincipalSchema, oldTable, oldSchema)
                        ? table
                        : value.PrincipalTable,
                    principalSchema: SameIdentity(value.PrincipalTable, value.PrincipalSchema, oldTable, oldSchema)
                        ? schema
                        : value.PrincipalSchema));

            ReplaceValues(Indexes, value => Copy(value, table: table, schema: schema));

            Table = table;
            Schema = schema;
        }

        public void RenamePrincipalTable(
            string oldTable,
            string? oldSchema,
            string newTable,
            string? newSchema
        )
        {
            ReplaceValues(
                ForeignKeys,
                value => SameIdentity(value.PrincipalTable, value.PrincipalSchema, oldTable, oldSchema)
                    ? Copy(value, principalTable: newTable, principalSchema: newSchema)
                    : value);
        }
    }
}
