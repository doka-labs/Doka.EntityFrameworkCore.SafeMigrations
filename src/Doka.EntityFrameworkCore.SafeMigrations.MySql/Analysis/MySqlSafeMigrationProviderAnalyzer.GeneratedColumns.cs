namespace Doka.EntityFrameworkCore.SafeMigrations.MySql;

internal sealed partial class MySqlSafeMigrationProviderAnalyzer
{
    private const string UnclassifiedPrerequisiteCode = "classified_prerequisite_missing";

    private HashSet<(string? Schema, string Table)>? _changedGeneratedColumnOwners;
    private HashSet<(string? Schema, string Table, string Column)>? _changedGeneratedColumnSources;
    private Dictionary<SafeMigrationOperation, GeneratedColumnSourceProof>? _generatedColumnSourceProofs;
    private bool _generatedColumnSourcesUnknown;
    private Dictionary<(string? Schema, string Table, string Column), string>? _renamedGeneratedColumnSources;

    /// <summary>Binds only actual native qualified results to their exact generated-column operations.</summary>
    private void CaptureGeneratedColumnSourceProofs(
        IReadOnlyList<SafeMigrationOperation> operations,
        SafeMigrationProviderAnalysis[] analyses,
        bool isMariaDb
    )
    {
        _generatedColumnSourceProofs = null;
        _changedGeneratedColumnSources = null;
        _changedGeneratedColumnOwners = null;
        _renamedGeneratedColumnSources = null;
        _generatedColumnSourcesUnknown = false;

        // WHY: Keep captured proofs and plan slots tied to the exact owning operation ordinal.
        // ReSharper disable once ForCanBeConvertedToForeach
        // ReSharper disable once LoopCanBeConvertedToQuery
        for (var index = 0; index < operations.Count; index++)
        {
            if (!TryGetColumnDependencyTarget(
                    operations[index].Intent,
                    out var table,
                    out var schema,
                    out var definition))
            {
                continue;
            }

            if (definition.ComputedExpression is null)
            {
                if (GetRenamedDefaultSources(operations, index, analyses[index]) is { } defaultSources)
                {
                    (_generatedColumnSourceProofs ??=
                            new Dictionary<SafeMigrationOperation, GeneratedColumnSourceProof>(
                                ReferenceEqualityComparer.Instance))
                        [operations[index]] = new GeneratedColumnSourceProof(
                            table,
                            schema,
                            definition.Name,
                            defaultSources,
                            [],
                            LiveQualified: false,
                            ForbidIdentitySources: false,
                            OriginallyMissing: false,
                            LiveMatchingAnalysis: null);
                }

                continue;
            }

            IReadOnlyList<string> valueSources = Array.Empty<string>();
            if (isMariaDb
                && !definition.IsNullable
                && !MariaDbGeneratedColumnNullability.TryGetRequiredIntegerSources(definition, out valueSources))
            {
                continue;
            }

            var sources = MySqlGeneratedColumnDependencies.Collect(definition);
            var analysis = analyses[index];
            var qualified = analysis.ObservedState == SafeMigrationObservedState.Missing
                || analysis is { ObservedState: SafeMigrationObservedState.Matching, PostconditionSatisfied: true };

            (_generatedColumnSourceProofs ??=
                    new Dictionary<SafeMigrationOperation, GeneratedColumnSourceProof>(
                        ReferenceEqualityComparer.Instance))
                [operations[index]] = new GeneratedColumnSourceProof(
                    table,
                    schema,
                    definition.Name,
                    sources,
                    valueSources,
                    qualified,
                    !isMariaDb,
                    analysis.ObservedState == SafeMigrationObservedState.Missing,
                    analysis is { ObservedState: SafeMigrationObservedState.Matching, PostconditionSatisfied: true }
                        ? analysis
                        : null);
        }
    }

    /// <summary>Refuses stale live dependency evidence before Core may reuse an unchanged computed target.</summary>
    private SafeMigrationProviderAnalysis? ValidateCapturedGeneratedColumn(
        SafeMigrationOperation operation,
        SafeMigrationProviderAnalysis liveAnalysis,
        ISafeMigrationProjectedColumnSource columns
    )
    {
        if (liveAnalysis.ObservedState is not (SafeMigrationObservedState.Missing or SafeMigrationObservedState.Matching
                )
            || _generatedColumnSourceProofs is not { } proofs
            || !proofs.TryGetValue(operation, out var proof))
        {
            return null;
        }

        return GeneratedColumnSourcesAreCurrent(proof, columns)
            ? null
            : GeneratedColumnDependencyUnproven();
    }

    /// <summary>Qualifies generated targets and newly supplied dependencies after neutral projection.</summary>
    private SafeMigrationProviderAnalysis ValidateProjectedGeneratedColumn(
        SafeMigrationOperation operation,
        SafeMigrationProviderAnalysis projected,
        ISafeMigrationProjectedColumnSource columns
    )
    {
        if (_generatedColumnSourceProofs is not { } proofs
            || !proofs.TryGetValue(operation, out var proof))
        {
            return projected;
        }

        if (projected.ObservedState == SafeMigrationObservedState.Matching
            && columns is ISafeMigrationProjectedTableSource renamed
            && renamed.RetainsColumnsAfterRename(proof.Table, proof.Schema)
            && columns.TryGetProjectedColumn(proof.Table, proof.Schema, proof.TargetName, out _))
        {
            // WHY: The accepted rename already verified this existing generated column and restated
            // its expression, so its sources exist and no further statement is needed.
            return projected;
        }

        if (projected.ObservedState is SafeMigrationObservedState.Missing or SafeMigrationObservedState.Matching)
        {
            return GeneratedColumnSourcesAreCurrent(proof, columns)
                ? projected
                : GeneratedColumnDependencyUnproven();
        }

        // WHY: Each branch requires a different current-source certificate; preserve their native-refusal precedence.
        // ReSharper disable once ConvertIfStatementToSwitchStatement
        if (projected is
            {
                ObservedState: SafeMigrationObservedState.PrerequisiteMissing,
                Code: "projected_structure_state_unknown",
            }
            && proof.LiveMatchingAnalysis is { } matching
            && !_generatedColumnSourcesUnknown
            && _changedGeneratedColumnOwners?.Contains((NormalizeProofSchema(proof.Schema), proof.Table)) != true
            && _changedGeneratedColumnSources?.Contains(
                (NormalizeProofSchema(proof.Schema), proof.Table, proof.TargetName))
            != true
            && GeneratedColumnSourcesAreCurrent(proof, columns))
        {
            // WHY: An unrelated member DROP invalidates the complete physical
            // layout, not this independently matched generated definition.
            // Reuse only its unchanged native identity and current operand
            // facts; missing targets and replaced members have no such proof.
            return matching;
        }

        if (projected is
            {
                ObservedState: SafeMigrationObservedState.PrerequisiteMissing,
                Code: UnclassifiedPrerequisiteCode,
            }
            && operation.Intent is EnsureColumnIntent { Definition.ComputedExpression: null }
            && _livePrerequisiteColumns?.TryGetValue(
                (NormalizeProofSchema(proof.Schema), proof.Table, proof.TargetName),
                out var target)
            == true
            && target is { OwnerPresent: true, StoreType: null }
            && GeneratedColumnSourcesAreCurrent(proof, columns))
        {
            // WHY: Before the rename the default reads a column the catalog does not contain yet.
            // The new column is absent and every source exists under its earlier name.
            return new SafeMigrationProviderAnalysis(
                SafeMigrationObservedState.Missing,
                SafeMigrationRepairCapability.None,
                false,
                "projected_default_column_dependencies_proven");
        }

        if (projected is
                {
                    ObservedState: SafeMigrationObservedState.Unsupported,
                    IsInvariantUnsupported: false,
                    Code: "generated_column_nullability",
                }
                or
                {
                    ObservedState: SafeMigrationObservedState.PrerequisiteMissing,
                    Code: "generated_column_dependency_missing",
                }
            && GeneratedColumnSourcesAreCurrent(proof, columns))
        {
            // WHY: This dynamic native result proves an absent generated target,
            // not an unsupported expression. Earlier accepted source tightening
            // can discharge it, but only complete current projected metadata may
            // replace the original, independently rejected source assumptions.
            return new SafeMigrationProviderAnalysis(
                SafeMigrationObservedState.Missing,
                SafeMigrationRepairCapability.None,
                false,
                "projected_generated_column_dependencies_proven");
        }

        return projected;
    }

    /// <summary>Uses accepted source definitions first and never resurrects dropped or renamed live members.</summary>
    private bool GeneratedColumnSourcesAreCurrent(
        GeneratedColumnSourceProof proof,
        ISafeMigrationProjectedColumnSource columns
    )
    {
        var normalizedSchema = NormalizeProofSchema(proof.Schema);
        var liveOwnerCurrent = !_generatedColumnSourcesUnknown
            && _changedGeneratedColumnOwners?.Contains((normalizedSchema, proof.Table)) != true;

        if (columns is ISafeMigrationProjectedTableSource tables
            && tables.TryGetProjectedTableState(proof.Table, proof.Schema, out var state)
            && state.IsNewlyCreated)
        {
            // WHY: Known member-only DDL can make Core's complete table shape
            // unknown while preserving untouched integral source columns. The
            // dedicated member/owner tombstones and opaque-operation flag below
            // retain the narrower physical lifetime without resurrecting members.
            liveOwnerCurrent = false;
        }

        // WHY: Index this stable list while preserving its order and ownership.
        // ReSharper disable once ForCanBeConvertedToForeach
        // ReSharper disable once LoopCanBeConvertedToQuery
        for (var sourceIndex = 0; sourceIndex < proof.Sources.Count; sourceIndex++)
        {
            var source = proof.Sources[sourceIndex];

            if (columns.TryGetProjectedColumn(proof.Table, proof.Schema, source, out var definition))
            {
                if ((proof.ForbidIdentitySources && MySqlGeneratedColumnDependencies.IsIdentitySource(definition))
                    || (IsRequiredValueSource(proof, source)
                        && !MariaDbGeneratedColumnNullability.IsRequiredOrdinaryInteger(definition)))
                {
                    return false;
                }

                continue;
            }

            // WHY: A renamed source keeps every physical fact captured under its original name.
            var liveSource = source;
            var wasRenamed = _renamedGeneratedColumnSources?.TryGetValue(
                (normalizedSchema, proof.Table, source),
                out liveSource) == true;

            if (!liveOwnerCurrent
                || _changedGeneratedColumnSources?.Contains((normalizedSchema, proof.Table, source)) == true)
            {
                return false;
            }

            if (wasRenamed || !proof.LiveQualified)
            {
                if (_livePrerequisiteColumns is not { } facts
                    || !facts.TryGetValue((normalizedSchema, proof.Table, liveSource!), out var captured)
                    || !captured.OwnerPresent
                    || captured.StoreType is null
                    || (IsRequiredValueSource(proof, source)
                        && (captured.IsNullable
                            || captured.IsGenerated
                            || !MariaDbGeneratedColumnNullability.IsSignedIntegerStoreType(captured.StoreType))))
                {
                    return false;
                }
            }
        }

        return true;
    }

    /// <summary>Requests sparse facts only when an earlier metadata change might discharge a dynamic refusal.</summary>
    private static bool RequiresGeneratedSourceCapture(
        SafeMigrationIntent intent,
        SafeMigrationProviderAnalysis analysis
    ) => intent is EnsureColumnIntent { Definition.ComputedExpression: not null }
        && analysis is
        {
            IsInvariantUnsupported: false,
            Code: "generated_column_dependency_missing" or "generated_column_nullability",
        };

    /// <summary>Separates ordinary binding from dependencies that must guarantee integral non-NULL.</summary>
    private static bool IsRequiredValueSource(
        GeneratedColumnSourceProof proof,
        string source
    )
    {
        // WHY: Index this stable list while preserving its order and ownership.
        // ReSharper disable once ForCanBeConvertedToForeach
        // ReSharper disable once LoopCanBeConvertedToQuery
        for (var requiredIndex = 0; requiredIndex < proof.ValueSources.Count; requiredIndex++)
        {
            var required = proof.ValueSources[requiredIndex];

            if (StringComparer.OrdinalIgnoreCase.Equals(required, source))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Expires exact sources on accepted structural changes, including nullable-only transitions.</summary>
    private void ObserveGeneratedColumnSources(
        SafeMigrationOperation operation,
        SafeMigrationDecision decision
    )
    {
        if (_generatedColumnSourceProofs is null
            || decision.Action is not (SafeMigrationAction.Apply or SafeMigrationAction.Repair))
        {
            return;
        }

        switch (operation.Intent)
        {
            case EnsureColumnIntent value:
                Changed(value.Table, value.Schema, value.Definition.Name);
                break;
            case AlterColumnIntent value:
                Changed(value.Table, value.Schema, value.Definition.Name);
                break;
            case DropColumnIntent value:
                Changed(value.Table, value.Schema, value.Name);
                break;
            case RenameColumnIntent value:
                SourceRenamed(value);
                break;
            case DropTableIntent value:
                OwnerChanged(value.Table, value.Schema);
                break;
            case RenameTableIntent value:
                OwnerChanged(value.Name, value.Schema);
                OwnerChanged(value.NewName ?? value.Name, value.NewSchema ?? value.Schema);
                break;
        }
    }

    /// <summary>Records a changed physical member using the native column and owner identity rules.</summary>
    private void Changed(
        string table,
        string? schema,
        string name
    )
    {
        var member = (NormalizeProofSchema(schema), table, name);

        _renamedGeneratedColumnSources?.Remove(member);
        (_changedGeneratedColumnSources ??=
            new HashSet<(string? Schema, string Table, string Column)>(PhysicalMemberComparer)).Add(member);
    }

    /// <summary>Carries an otherwise unchanged source to its new name and expires the old one.</summary>
    private void SourceRenamed(
        RenameColumnIntent intent
    )
    {
        var schema = NormalizeProofSchema(intent.Schema);
        var source = (schema, intent.Table, intent.Name);
        var target = (schema, intent.Table, intent.NewName);
        string? liveName = null;
        if (_renamedGeneratedColumnSources?.Remove(source, out liveName) != true
            && _changedGeneratedColumnSources?.Contains(source) != true)
        {
            liveName = intent.Name;
        }

        Changed(intent.Table, intent.Schema, intent.Name);
        if (liveName is null)
        {
            Changed(intent.Table, intent.Schema, intent.NewName);

            return;
        }

        _changedGeneratedColumnSources?.Remove(target);
        (_renamedGeneratedColumnSources ??=
            new Dictionary<(string? Schema, string Table, string Column), string>(PhysicalMemberComparer))[target] =
            liveName;
    }

    /// <summary>Lists default sources only when an earlier rename explains why the live catalog lacks one.</summary>
    /// <param name="operations">The complete ordered stream.</param>
    /// <param name="ordinal">The position of the column operation.</param>
    /// <param name="analysis">Its live observation.</param>
    /// <returns>The referenced columns, or null when no rename applies.</returns>
    private IReadOnlyList<string>? GetRenamedDefaultSources(
        IReadOnlyList<SafeMigrationOperation> operations,
        int ordinal,
        SafeMigrationProviderAnalysis analysis
    ) => operations[ordinal].Intent is EnsureColumnIntent
        {
            Definition: { ComputedExpression: null, DefaultValue.StructuredExpression: not null },
        } intent
        && analysis is
        {
            ObservedState: SafeMigrationObservedState.PrerequisiteMissing,
            Code: UnclassifiedPrerequisiteCode,
        }
        && SafeMigrationPrerequisiteColumns.Local(intent) is { Count: > 0 } sources
        && GetSourcesBeforeRenames(operations, ordinal, intent, sources)
            .Any()
            ? sources
            : null;

    /// <summary>Lists the live names that the sources of a new generated column had before earlier renames.</summary>
    /// <param name="operations">The complete ordered stream.</param>
    /// <param name="ordinal">The position of the generated-column operation.</param>
    /// <param name="intent">The column to add.</param>
    /// <param name="sources">The columns its expression reads.</param>
    private IEnumerable<string> GetSourcesBeforeRenames(
        IReadOnlyList<SafeMigrationOperation> operations,
        int ordinal,
        EnsureColumnIntent intent,
        IReadOnlyList<string> sources
    )
    {
        foreach (var source in sources)
        {
            var name = source;
            for (var index = ordinal - 1; index >= 0; index--)
            {
                if (operations[index].Intent is RenameColumnIntent rename
                    && StringComparer.OrdinalIgnoreCase.Equals(rename.NewName, name)
                    && PhysicalOwnerComparer.Equals(
                        (NormalizeProofSchema(rename.Schema), rename.Table),
                        (NormalizeProofSchema(intent.Schema), intent.Table)))
                {
                    name = rename.Name;
                }
            }

            if (!ReferenceEquals(name, source))
            {
                yield return name;
            }
        }
    }

    /// <summary>Invalidates source fallback across physical owner lifetimes.</summary>
    private void OwnerChanged(
        string table,
        string? schema
    ) => (_changedGeneratedColumnOwners ??= new HashSet<(string? Schema, string Table)>(PhysicalOwnerComparer)).Add(
        (NormalizeProofSchema(schema), table));

    /// <summary>Retains a precise rejection code instead of inventing a live generated-column certificate.</summary>
    private static SafeMigrationProviderAnalysis GeneratedColumnDependencyUnproven() => new(
        SafeMigrationObservedState.PrerequisiteMissing,
        SafeMigrationRepairCapability.None,
        false,
        "projected_generated_column_dependency_unproven");

    /// <summary>Retains exact target matching and the minimal reference-bound native dependency facts.</summary>
    private sealed record GeneratedColumnSourceProof(
        string Table,
        string? Schema,
        string TargetName,
        IReadOnlyList<string> Sources,
        IReadOnlyList<string> ValueSources,
        bool LiveQualified,
        bool ForbidIdentitySources,
        bool OriginallyMissing,
        SafeMigrationProviderAnalysis? LiveMatchingAnalysis
    );
}
