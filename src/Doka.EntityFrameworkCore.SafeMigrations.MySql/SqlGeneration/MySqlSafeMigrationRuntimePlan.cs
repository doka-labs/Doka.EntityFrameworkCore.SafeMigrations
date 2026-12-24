namespace Doka.EntityFrameworkCore.SafeMigrations.MySql;

/// <summary>Represents one parameterized MySQL or MariaDB runtime catalog plan.</summary>
/// <param name="StateExpression">The expression that classifies current state.</param>
/// <param name="Postcondition">The expression that verifies final state.</param>
/// <param name="RepairCapability">The provider-proven repair capability.</param>
/// <param name="RepairPrecondition">The expression that gates repair execution.</param>
/// <param name="UnsupportedCode">The stable unsupported-feature code, when present.</param>
internal sealed record MySqlSafeMigrationRuntimePlan(
    string StateExpression,
    string Postcondition,
    SafeMigrationRepairCapability RepairCapability,
    string RepairPrecondition,
    string? UnsupportedCode = null
)
{
    internal const string DataProbePlaceholder = "__DOKA_SM_DATA_PROBE__";
    internal const string TransitionInvariantPlaceholder = "__DOKA_SM_TRANSITION_INVARIANT__";
    internal const string NullabilityDataProbePlaceholder = "__DOKA_SM_NULLABILITY_DATA_PROBE__";
    internal const string ColumnRepairInvariantPlaceholder = "__DOKA_SM_COLUMN_REPAIR_INVARIANT__";
    internal const string RequiredColumnAddStatusPlaceholder = "__DOKA_SM_REQUIRED_ADD_STATUS__";
    private static readonly SearchValues<char> s_proofTokenStarts = SearchValues.Create("_'\"`");

    /// <summary>Gets the captured parameter values in placeholder order.</summary>
    public MySqlCatalogParameterValue[] ParameterValues { get; init; } = [];

    /// <summary>Gets the dependent columns a rename restates once the catalog has matched them.</summary>
    public IReadOnlyList<ExpectedColumnDefinition> RenameRestatedColumns { get; init; } = [];

    /// <summary>Gets exact native binary-default proofs owned only by this operation.</summary>
    public IReadOnlyList<MySqlSafeMigrationBinaryDefaultProof> BinaryDefaultProofs { get; init; } = [];

    /// <summary>Gets native MariaDB parse-only certificates for captured unquoted identifier roots.</summary>
    public IReadOnlyList<MySqlSafeMigrationIdentifierReferenceProof> IdentifierReferenceProofs { get; init; } = [];

    /// <summary>Gets the catalog relation binding, or null to read the live INFORMATION_SCHEMA.</summary>
    /// <remarks>
    /// WHY: Batched classification may read a snapshot of the scoped catalog rather than the live
    /// views. The binding travels with the plan so every render path resolves identically without
    /// threading a resolver through each call site. See D-014.
    /// </remarks>
    public Func<string, string>? CatalogRelations { get; init; }

    /// <summary>Gets the catalog-only prerequisite expression.</summary>
    public string PrerequisiteExpression { get; init; } = "TRUE";

    /// <summary>
    /// Gets the immediate postcondition for an applied operation when it
    /// differs from the terminal migration contract.
    /// </summary>
    public string? ExecutionPostcondition { get; init; }

    /// <summary>Gets the exact selected-database identity guard for qualified operations.</summary>
    public string? CurrentDatabaseQualificationExpression { get; init; }

    /// <summary>Gets the stable code emitted when the selected-database identity guard fails.</summary>
    public string? CurrentDatabaseQualificationFailureCode { get; init; }

    /// <summary>Gets the catalog-only guard that must pass before state SQL can be evaluated.</summary>
    public string StateEvaluationGuardExpression { get; init; } = "TRUE";

    /// <summary>
    /// Gets an optional catalog expression that returns a precise internal
    /// classification code for state-dependent outcomes.
    /// </summary>
    public string? ClassificationCodeExpression { get; init; }

    /// <summary>Gets the state expression used when the evaluation guard fails.</summary>
    public string? StateEvaluationGuardFailureExpression { get; init; }

    /// <summary>Gets whether runtime SQL must defer state evaluation behind the guard.</summary>
    public bool RequiresLazyStateEvaluation { get; init; }

    /// <summary>Gets the optional bounded live-data probe required by classification.</summary>
    public MySqlSafeMigrationDataProbe? DataProbe { get; init; }

    /// <summary>Gets the operation-local proof shared by nullability classification and repair.</summary>
    public MySqlSafeMigrationNullabilityDataProbe? NullabilityDataProbe { get; init; }

    /// <summary>Gets the exact owned staging protocol for a required column without a default.</summary>
    public MySqlSafeMigrationRequiredColumnAddPlan? RequiredColumnAddPlan { get; init; }

    /// <summary>Gets whether classification reads live table data.</summary>
    public bool RequiresDataProbe => DataProbe is not null;

    /// <summary>Gets whether a nullable-to-required repair can require live row evidence.</summary>
    public bool MayRequireNullabilityDataProof { get; init; }

    /// <summary>Gets the conservative execution-impact classification for an accepted repair.</summary>
    public SafeMigrationOperationalImpact RepairOperationalImpact { get; init; } =
        SafeMigrationOperationalImpact.Unknown;

    /// <summary>Gets optional bounded catalog-only facet-difference evidence.</summary>
    public string? DiagnosticEvidenceExpression { get; init; }

    /// <summary>Gets the physical index environment captured for ordered projection.</summary>
    public SafeMigrationIndexPhysicalEnvironment? IndexPhysicalEnvironment { get; init; }

    /// <summary>Gets the already-rendered exact native index-name predicate without evaluating row data.</summary>
    public string? IndexNameExistsExpression { get; init; }

    /// <summary>Gets whether a generated-key stream needs independent native index identity evidence.</summary>
    public bool CaptureProjectedIndexIdentity { get; init; }

    /// <summary>Gets the operation-local index identity captured before missing key members short-circuit.</summary>
    public SafeMigrationObservedState? CapturedIndexIdentity { get; init; }

    /// <summary>Gets the fresh catalog predicate for an empty surviving generated-member set after DROP.</summary>
    public string? DropLeavesNoGeneratedColumnsExpression { get; init; }

    /// <summary>Gets owner-independent native source grammar qualification before missing prerequisites.</summary>
    public string? CapturedSourceSyntaxExpression { get; init; }

    /// <summary>Gets optional constant evidence for a privacy-sensitive Different result.</summary>
    public SafeMigrationFacetDifference? DifferentDifference { get; init; }

    /// <summary>Gets the uniquely resolved physical object name for a matching ensure operation.</summary>
    public string? MatchedObjectNameExpression { get; init; }

    /// <summary>
    /// Gets whether the complete operation is unsupported independently of
    /// catalog state and therefore has no executable baseline.
    /// </summary>
    public bool IsStaticallyUnsupported { get; init; }

    /// <summary>Gets the guarded data-mutation SQL template, when the operation mutates model-managed data.</summary>
    public string? MutationSql { get; init; }

    /// <summary>Gets optional compact row-state evidence for ordered model-data projection.</summary>
    public string? ModelManagedRowEvidenceExpression { get; init; }

    /// <summary>Gets optional live dependency counts for ordered model-data projection.</summary>
    public string? ModelManagedDependencyCountsExpression { get; init; }

    /// <summary>Gets the expected number of compact row-state entries.</summary>
    public int ModelManagedRowCount { get; init; }

    /// <summary>Gets the expected number of dependency-count entries.</summary>
    public int ModelManagedDependencyCount { get; init; }

    /// <summary>Renders only surviving generated-member metadata, without reading application rows.</summary>

    // WHY: Bind the nullable plan member once before invoking the template renderer.
    // ReSharper disable once InlineTemporaryVariable
    internal string RenderDropLeavesNoGeneratedColumnsExpression(
        Func<MySqlCatalogParameterValue, string> renderValue
    ) => DropLeavesNoGeneratedColumnsExpression is { } expression
        ? RenderTemplate(expression, ParameterValues, renderValue)
        : throw new InvalidOperationException("The DROP plan has no generated-member completeness predicate.");

    /// <summary>Renders native source grammar without substituting a missing application table for evidence.</summary>

    // WHY: Keep the proven non-null syntax fragment bound to this one render operation.
    // ReSharper disable once InlineTemporaryVariable
    internal string RenderCapturedSourceSyntaxExpression(
        Func<MySqlCatalogParameterValue, string> renderValue
    ) => CapturedSourceSyntaxExpression is { } syntax
        ? RenderTemplate(syntax, ParameterValues, renderValue)
        : "TRUE";

    /// <summary>Renders only name/semantic index identity, never physical width or unique-row predicates.</summary>

    // WHY: Retain the non-null name predicate captured by this branch rather than rereading the plan member.
    // ReSharper disable once InlineTemporaryVariable
    internal string RenderProjectedIndexIdentityExpression(
        Func<MySqlCatalogParameterValue, string> renderValue
    ) => IndexNameExistsExpression is { } exists
        ? $"""
        CASE WHEN ({RenderPostcondition(renderValue)})
        THEN 'matching'
        WHEN ({RenderTemplate(exists, ParameterValues, renderValue)})
        THEN 'different' ELSE 'missing' END
        """
        : throw new InvalidOperationException("The generated-key identity capture requires an index-name predicate.");

    /// <summary>Renders the prerequisite expression with provider literals.</summary>
    /// <param name="renderValue">The provider literal renderer.</param>
    /// <returns>The rendered expression.</returns>
    public string RenderPrerequisiteExpression(
        Func<MySqlCatalogParameterValue, string> renderValue
    ) => RenderTemplate(PrerequisiteExpression, ParameterValues, renderValue);

    /// <summary>Renders the selected-database identity guard with provider literals.</summary>
    /// <param name="renderValue">The provider literal renderer.</param>
    /// <returns>The rendered expression.</returns>
    public string RenderCurrentDatabaseQualificationExpression(
        Func<MySqlCatalogParameterValue, string> renderValue
    ) => RenderTemplate(
        CurrentDatabaseQualificationExpression
        ?? throw new InvalidOperationException("The runtime plan has no database qualification expression."),
        ParameterValues,
        renderValue);

    /// <summary>Renders the state expression with provider literals.</summary>
    /// <param name="renderValue">The provider literal renderer.</param>
    /// <returns>The rendered expression.</returns>
    public string RenderStateExpression(
        Func<MySqlCatalogParameterValue, string> renderValue
    ) => RenderTransitionExpressions(StateExpression, renderValue, dataBlocked: null, transitionEligible: null);

    /// <summary>Renders the state expression with an already resolved analysis probe.</summary>
    /// <param name="renderValue">The provider literal renderer.</param>
    /// <param name="dataBlocked">Whether the grouped analysis probe found blocking data.</param>
    /// <param name="transitionEligible">Whether the catalog proved the lossless transition invariant.</param>
    /// <returns>The rendered expression.</returns>
    public string RenderStateExpression(
        Func<MySqlCatalogParameterValue, string> renderValue,
        bool dataBlocked,
        bool transitionEligible
    ) => RenderTransitionExpressions(StateExpression, renderValue, dataBlocked, transitionEligible);

    /// <summary>Renders the state-evaluation guard with provider literals.</summary>
    /// <param name="renderValue">The provider literal renderer.</param>
    /// <returns>The rendered expression.</returns>
    public string RenderStateEvaluationGuardExpression(
        Func<MySqlCatalogParameterValue, string> renderValue
    ) => RenderTemplate(StateEvaluationGuardExpression, ParameterValues, renderValue);

    /// <summary>Renders the guard-failure state expression with provider literals.</summary>
    /// <param name="renderValue">The provider literal renderer.</param>
    /// <returns>The rendered expression.</returns>
    public string RenderStateEvaluationGuardFailureExpression(
        Func<MySqlCatalogParameterValue, string> renderValue
    ) => RenderTemplate(
        StateEvaluationGuardFailureExpression
        ?? throw new InvalidOperationException("The state-evaluation guard has no failure expression."),
        ParameterValues,
        renderValue);

    /// <summary>Renders the state-dependent classification-code expression.</summary>
    /// <param name="renderValue">The provider literal renderer.</param>
    /// <returns>The rendered expression.</returns>
    public string RenderClassificationCodeExpression(
        Func<MySqlCatalogParameterValue, string> renderValue
    ) => RenderWithDataProbe(
        ClassificationCodeExpression
        ?? throw new InvalidOperationException("The runtime plan has no classification-code expression."),
        renderValue,
        dataBlocked: null);

    /// <summary>Renders the classification code with an already resolved analysis probe.</summary>
    /// <param name="renderValue">The provider literal renderer.</param>
    /// <param name="dataBlocked">Whether the grouped analysis probe found blocking data.</param>
    /// <returns>The rendered expression.</returns>
    public string RenderClassificationCodeExpression(
        Func<MySqlCatalogParameterValue, string> renderValue,
        bool dataBlocked
    ) => RenderWithDataProbe(
        ClassificationCodeExpression
        ?? throw new InvalidOperationException("The runtime plan has no classification-code expression."),
        renderValue,
        dataBlocked);

    /// <summary>Renders lazy-guard diagnostics using only facts available before live row probes.</summary>
    /// <param name="renderValue">The bounded catalog parameter renderer.</param>
    /// <returns>The catalog-safe code expression, or SQL NULL when any required proof is unavailable.</returns>
    /// <remarks>
    /// Quoted marker-shaped names remain literal; required-add status must already be bound.
    /// Binary-default and row proofs are unavailable when the earlier catalog guard fails.
    /// </remarks>
    internal string RenderStateEvaluationGuardClassificationCodeExpression(
        Func<MySqlCatalogParameterValue, string> renderValue
    )
    {
        ArgumentNullException.ThrowIfNull(renderValue);
        if (ClassificationCodeExpression is null)
        {
            return "NULL";
        }

        var classification = MySqlSafeMigrationIdentifierReferenceBinding.Bind(
            ClassificationCodeExpression,
            IdentifierReferenceProofs);

        var statusBinding = RequiredColumnAddPlan?.StatusBinding;
        var position = 0;
        while (FindNextProofMarker(classification.AsSpan(), position) is { Index: >= 0 } marker)
        {
            // WHY: A failed catalog guard can mean the row source is absent.
            // Diagnostic rendering must not inline its later row probe or
            // manufacture a Boolean result for an unavailable proof. Checking
            // first also avoids registering unconsumed payload parameters.
            if (marker.Kind != 4
                || statusBinding is null)
            {
                return "NULL";
            }

            position = marker.Index + marker.Length;
        }

        var rendered = MySqlCatalogSqlTemplate.Render(classification, ParameterValues, renderValue, CatalogRelations);

        return ReplaceTransitionPlaceholders(
            rendered,
            DataProbePlaceholder,
            TransitionInvariantPlaceholder,
            NullabilityDataProbePlaceholder,
            ColumnRepairInvariantPlaceholder,
            statusBinding);
    }

    /// <summary>Renders bounded catalog-only facet-difference evidence.</summary>
    /// <param name="renderValue">The provider literal renderer.</param>
    /// <returns>The rendered expression.</returns>
    public string RenderDiagnosticEvidenceExpression(
        Func<MySqlCatalogParameterValue, string> renderValue
    ) => RenderTemplate(
        DiagnosticEvidenceExpression
        ?? throw new InvalidOperationException("The runtime plan has no diagnostic evidence expression."),
        ParameterValues,
        renderValue);

    /// <summary>Renders the uniquely resolved physical object name.</summary>
    /// <param name="renderValue">The provider literal renderer.</param>
    /// <returns>The rendered expression.</returns>
    public string RenderMatchedObjectNameExpression(
        Func<MySqlCatalogParameterValue, string> renderValue
    ) => RenderTemplate(
        MatchedObjectNameExpression
        ?? throw new InvalidOperationException("The runtime plan has no matched-object expression."),
        ParameterValues,
        renderValue);

    /// <summary>Renders compact model-managed row evidence.</summary>
    /// <param name="renderValue">The provider literal renderer.</param>
    /// <returns>The rendered expression.</returns>
    public string RenderModelManagedRowEvidenceExpression(
        Func<MySqlCatalogParameterValue, string> renderValue
    ) => RenderTemplate(
        ModelManagedRowEvidenceExpression
        ?? throw new InvalidOperationException("The runtime plan has no model-managed row evidence."),
        ParameterValues,
        renderValue);

    /// <summary>Renders compact model-managed dependency counts.</summary>
    /// <param name="renderValue">The provider literal renderer.</param>
    /// <returns>The rendered expression.</returns>
    public string RenderModelManagedDependencyCountsExpression(
        Func<MySqlCatalogParameterValue, string> renderValue
    ) => RenderTemplate(
        ModelManagedDependencyCountsExpression
        ?? throw new InvalidOperationException("The runtime plan has no model-managed dependency evidence."),
        ParameterValues,
        renderValue);

    /// <summary>Renders the postcondition with provider literals.</summary>
    /// <param name="renderValue">The provider literal renderer.</param>
    /// <returns>The rendered expression.</returns>
    public string RenderPostcondition(
        Func<MySqlCatalogParameterValue, string> renderValue
    ) => RenderTemplate(Postcondition, ParameterValues, renderValue);

    /// <summary>Renders the catalog barrier before a native DEFAULT(column) proof may be prepared.</summary>
    /// <param name="proof">The exact proof owned by this plan.</param>
    /// <param name="renderValue">The bounded catalog-value renderer.</param>
    /// <returns>The current-column eligibility predicate.</returns>
    public string RenderBinaryDefaultEligibilityExpression(
        MySqlSafeMigrationBinaryDefaultProof proof,
        Func<MySqlCatalogParameterValue, string> renderValue
    ) => MySqlCatalogSqlTemplate.Render(proof.EligibilityExpression, ParameterValues, renderValue);

    /// <summary>Renders the fresh native-default binding barrier using prepared literal values.</summary>
    /// <param name="proof">The exact proof owned by this plan.</param>
    /// <param name="renderedValues">The literal values in captured placeholder order.</param>
    /// <returns>The current-column eligibility predicate, independent of catalog snapshots.</returns>
    public static string RenderPreparedBinaryDefaultEligibilityExpression(
        MySqlSafeMigrationBinaryDefaultProof proof,
        IReadOnlyList<string> renderedValues
    ) => MySqlCatalogSqlTemplate.RenderPrepared(proof.EligibilityExpression, renderedValues);

    /// <summary>Renders the repair precondition with provider literals.</summary>
    /// <param name="renderValue">The provider literal renderer.</param>
    /// <returns>The rendered expression.</returns>
    public string RenderRepairPrecondition(
        Func<MySqlCatalogParameterValue, string> renderValue
    ) => RenderTransitionExpressions(RepairPrecondition, renderValue, dataBlocked: null, transitionEligible: null);

    /// <summary>Renders the repair precondition with an already resolved analysis probe.</summary>
    /// <param name="renderValue">The provider literal renderer.</param>
    /// <param name="dataBlocked">Whether the grouped analysis probe found blocking data.</param>
    /// <param name="transitionEligible">Whether the catalog proved the lossless transition invariant.</param>
    /// <returns>The rendered expression.</returns>
    public string RenderRepairPrecondition(
        Func<MySqlCatalogParameterValue, string> renderValue,
        bool dataBlocked,
        bool transitionEligible
    ) => RenderTransitionExpressions(RepairPrecondition, renderValue, dataBlocked, transitionEligible);

    /// <summary>Renders the prerequisite expression with prepared literal values.</summary>
    /// <param name="renderedValues">The rendered literal values in placeholder order.</param>
    /// <returns>The rendered expression.</returns>
    public string RenderPreparedPrerequisiteExpression(
        IReadOnlyList<string> renderedValues
    ) => RenderPreparedTemplate(PrerequisiteExpression, renderedValues);

    /// <summary>Renders the selected-database identity guard with prepared literal values.</summary>
    /// <param name="renderedValues">The rendered literal values in placeholder order.</param>
    /// <returns>The rendered expression.</returns>
    public string RenderPreparedCurrentDatabaseQualificationExpression(
        IReadOnlyList<string> renderedValues
    ) => RenderPreparedTemplate(
        CurrentDatabaseQualificationExpression
        ?? throw new InvalidOperationException("The runtime plan has no database qualification expression."),
        renderedValues);

    /// <summary>Renders the state expression with prepared literal values.</summary>
    /// <param name="renderedValues">The rendered literal values in placeholder order.</param>
    /// <returns>The rendered expression.</returns>
    public string RenderPreparedStateExpression(
        IReadOnlyList<string> renderedValues
    ) => RenderPreparedTransitionExpressions(StateExpression, renderedValues);

    /// <summary>Renders the state expression against a previously evaluated data-probe expression.</summary>
    /// <param name="renderedValues">The rendered literal values in placeholder order.</param>
    /// <param name="dataBlockedExpression">The Boolean SQL expression containing the cached probe result.</param>
    /// <param name="transitionEligibleExpression">The Boolean SQL expression containing transition eligibility.</param>
    /// <returns>The rendered expression.</returns>
    public string RenderPreparedStateExpression(
        IReadOnlyList<string> renderedValues,
        string dataBlockedExpression,
        string transitionEligibleExpression
    ) => RenderPreparedTransitionExpressions(
        StateExpression,
        renderedValues,
        dataBlockedExpression,
        transitionEligibleExpression);

    /// <summary>Renders the state-evaluation guard with prepared literal values.</summary>
    /// <param name="renderedValues">The rendered literal values in placeholder order.</param>
    /// <returns>The rendered expression.</returns>
    public string RenderPreparedStateEvaluationGuardExpression(
        IReadOnlyList<string> renderedValues
    ) => RenderPreparedTemplate(StateEvaluationGuardExpression, renderedValues);

    /// <summary>Renders the guard-failure state expression with prepared literal values.</summary>
    /// <param name="renderedValues">The rendered literal values in placeholder order.</param>
    /// <returns>The rendered expression.</returns>
    public string RenderPreparedStateEvaluationGuardFailureExpression(
        IReadOnlyList<string> renderedValues
    ) => RenderPreparedTemplate(
        StateEvaluationGuardFailureExpression
        ?? throw new InvalidOperationException("The state-evaluation guard has no failure expression."),
        renderedValues);

    /// <summary>Renders the postcondition with prepared literal values.</summary>
    /// <param name="renderedValues">The rendered literal values in placeholder order.</param>
    /// <returns>The rendered expression.</returns>
    public string RenderPreparedPostcondition(
        IReadOnlyList<string> renderedValues
    ) => RenderPreparedTemplate(Postcondition, renderedValues);

    /// <summary>Renders the immediate execution postcondition with prepared literal values.</summary>
    /// <param name="renderedValues">The rendered literal values in placeholder order.</param>
    /// <returns>The rendered expression.</returns>
    public string RenderPreparedExecutionPostcondition(
        IReadOnlyList<string> renderedValues
    ) => RenderPreparedTemplate(ExecutionPostcondition ?? Postcondition, renderedValues);

    /// <summary>Renders the exact catalog-only ownership proof for an interrupted required-column add.</summary>
    /// <param name="renderValue">The catalog value renderer.</param>
    /// <returns>The qualified ownership predicate without a table-row probe.</returns>
    public string RenderRequiredColumnAddResumeExpression(
        Func<MySqlCatalogParameterValue, string> renderValue
    ) => "(" + RenderRequiredColumnAddStatusExpression(renderValue) + ") = 'staged'";

    /// <summary>Renders complete catalog status independently of any previously bound status.</summary>
    /// <param name="renderValue">The catalog value renderer.</param>
    /// <returns>The raw catalog-only classifier for one fresh materialization.</returns>
    public string RenderRequiredColumnAddStatusExpression(
        Func<MySqlCatalogParameterValue, string> renderValue
    ) => ValidateRequiredColumnAddStatusExpression(
        MySqlCatalogSqlTemplate.Render(
            RequiredColumnAddPlan?.StatusExpression
            ?? throw new InvalidOperationException("The runtime plan has no required-column add protocol."),
            ParameterValues,
            renderValue,
            CatalogRelations));

    /// <summary>Renders the raw status classifier for prepared operation-local materialization.</summary>
    /// <param name="renderedValues">The rendered values in captured placeholder order.</param>
    /// <returns>The raw classifier, never a previously bound variable or literal.</returns>
    public string RenderPreparedRequiredColumnAddStatusExpression(
        IReadOnlyList<string> renderedValues
    ) => ValidateRequiredColumnAddStatusExpression(
        MySqlCatalogSqlTemplate.RenderPrepared(
            RequiredColumnAddPlan?.StatusExpression
            ?? throw new InvalidOperationException("The runtime plan has no required-column add protocol."),
            renderedValues,
            CatalogRelations));

    /// <summary>Renders the bound recovery predicate for prepared runtime SQL.</summary>
    /// <param name="renderedValues">The rendered values in captured placeholder order.</param>
    /// <returns>The bound predicate, or the raw catalog-only predicate when unbound.</returns>
    public string RenderPreparedRequiredColumnAddResumeExpression(
        IReadOnlyList<string> renderedValues
    ) => RenderPreparedTemplate(
        RequiredColumnAddPlan is not null
            ? MySqlSafeMigrationRequiredColumnAddPlan.ResumeExpression
            : throw new InvalidOperationException("The runtime plan has no required-column add protocol."),
        renderedValues);

    /// <summary>Renders the repair precondition with prepared literal values.</summary>
    /// <param name="renderedValues">The rendered literal values in placeholder order.</param>
    /// <returns>The rendered expression.</returns>
    public string RenderPreparedRepairPrecondition(
        IReadOnlyList<string> renderedValues
    ) => RenderPreparedTransitionExpressions(RepairPrecondition, renderedValues);

    /// <summary>Renders the repair precondition against a previously evaluated data-probe expression.</summary>
    /// <param name="renderedValues">The rendered literal values in placeholder order.</param>
    /// <param name="dataBlockedExpression">The Boolean SQL expression containing the cached probe result.</param>
    /// <param name="transitionEligibleExpression">The Boolean SQL expression containing transition eligibility.</param>
    /// <returns>The rendered expression.</returns>
    public string RenderPreparedRepairPrecondition(
        IReadOnlyList<string> renderedValues,
        string dataBlockedExpression,
        string transitionEligibleExpression
    ) => RenderPreparedTransitionExpressions(
        RepairPrecondition,
        renderedValues,
        dataBlockedExpression,
        transitionEligibleExpression);

    /// <summary>Renders the physical invariant that permits the lossless transition.</summary>
    /// <param name="renderedValues">The rendered literal values in placeholder order.</param>
    /// <returns>The rendered predicate.</returns>
    public string RenderPreparedTransitionInvariantExpression(
        IReadOnlyList<string> renderedValues
    ) => RenderPreparedTemplate(
        DataProbe?.TransitionInvariantExpression
        ?? throw new InvalidOperationException("The runtime plan has no data probe."),
        renderedValues);

    /// <summary>Renders the catalog-only predicate that determines whether a row probe is required.</summary>
    /// <param name="renderedValues">The rendered literal values in placeholder order.</param>
    /// <returns>The rendered predicate.</returns>
    public string RenderPreparedDataProbeRequiredExpression(
        IReadOnlyList<string> renderedValues
    ) => RenderPreparedTemplate(
        DataProbe?.NarrowingExpression ?? throw new InvalidOperationException("The runtime plan has no data probe."),
        renderedValues);

    /// <summary>Renders the bounded row probe used only after catalog qualification.</summary>
    /// <param name="renderedValues">The rendered literal values in placeholder order.</param>
    /// <returns>The rendered predicate.</returns>
    public string RenderPreparedDataProbeBlockedExpression(
        IReadOnlyList<string> renderedValues
    ) => RenderPreparedTemplate(
        DataProbe?.BuildBlockedExpression()
        ?? throw new InvalidOperationException("The runtime plan has no data probe."),
        renderedValues);

    /// <summary>Renders the model-managed data mutation with prepared literal values.</summary>
    /// <param name="renderedValues">The rendered literal values in placeholder order.</param>
    /// <returns>The rendered mutation SQL.</returns>
    public string RenderPreparedMutationSql(
        IReadOnlyList<string> renderedValues
    ) => RenderPreparedTemplate(
        MutationSql ?? throw new InvalidOperationException("The runtime plan has no model-managed data mutation."),
        renderedValues);

    private string RenderWithDataProbe(
        string expression,
        Func<MySqlCatalogParameterValue, string> renderValue,
        bool? dataBlocked
    )
    {
        var rendered = RenderTemplate(expression, ParameterValues, renderValue);
        if (DataProbe is null)
        {
            return rendered;
        }

        var replacement = dataBlocked switch
        {
            null => RenderTemplate(DataProbe.BuildBlockedExpression(), ParameterValues, renderValue),
            true => "TRUE",
            false => "FALSE",
        };

        return rendered.Replace(DataProbePlaceholder, replacement, StringComparison.Ordinal);
    }

    /// <summary>Renders the catalog predicate that distinguishes physically nullable columns.</summary>
    /// <param name="renderedValues">The rendered literal values in placeholder order.</param>
    /// <returns>The catalog-only physical-nullability predicate.</returns>
    public string RenderPreparedNullabilityColumnExpression(
        IReadOnlyList<string> renderedValues
    ) => RenderPreparedTemplate(
        NullabilityDataProbe?.NullableColumnExpression
        ?? throw new InvalidOperationException("The runtime plan has no nullability data probe."),
        renderedValues);

    /// <summary>Renders NULL-proof eligibility against the existing physical repair invariant.</summary>
    /// <param name="renderedValues">The rendered literal values in placeholder order.</param>
    /// <returns>The repair invariant using previously materialized transition evidence.</returns>
    public string RenderPreparedNullabilityRepairInvariantExpression(
        IReadOnlyList<string> renderedValues
    ) => RenderPreparedTransitionExpressions(
        NullabilityDataProbe?.RepairInvariantExpression
        ?? throw new InvalidOperationException("The runtime plan has no nullability data probe."),
        renderedValues,
        "@doka_sm_data_blocked",
        "@doka_sm_transition_eligible");

    /// <summary>Renders the row proof evaluated only after catalog and identifier qualification.</summary>
    /// <param name="renderedValues">The rendered literal values in placeholder order.</param>
    /// <returns>The Boolean expression that detects a NULL value.</returns>
    public string RenderPreparedNullabilityDataProbeBlockedExpression(
        IReadOnlyList<string> renderedValues
    ) => RenderPreparedTemplate(
        NullabilityDataProbe?.BlockedExpression
        ?? throw new InvalidOperationException("The runtime plan has no nullability data probe."),
        renderedValues);

    /// <summary>Expands analysis proofs inline without relying on runtime session variables.</summary>
    private string RenderTransitionExpressions(
        string expression,
        Func<MySqlCatalogParameterValue, string> renderValue,
        bool? dataBlocked,
        bool? transitionEligible
    )
    {
        var rendered = RenderTemplate(expression, ParameterValues, renderValue);
        if (DataProbe is null
            && NullabilityDataProbe is null)
        {
            return rendered;
        }

        var dataReplacement = DataProbe switch
        {
            null => "FALSE",

            // WHY: One probe binding supplies both native-null and externally completed proof paths.
            // ReSharper disable once InlineTemporaryVariable
            var probe => dataBlocked switch
            {
                null => RenderTemplate(probe.BuildBlockedExpression(), ParameterValues, renderValue),
                true => "TRUE",
                false => "FALSE",
            },
        };

        var transitionReplacement = DataProbe switch
        {
            null => "FALSE",

            // WHY: Keep the transition invariant bound to the same probe tested by this switch.
            // ReSharper disable once InlineTemporaryVariable
            var probe => transitionEligible switch
            {
                null => RenderTemplate(
                    probe.TransitionInvariantExpression
                    ?? throw new InvalidOperationException("The runtime plan has no transition evidence."),
                    ParameterValues,
                    renderValue),
                true => "TRUE",
                false => "FALSE",
            },
        };

        var repairInvariantReplacement = NullabilityDataProbe is null
            ? "FALSE"
            : ReplaceTransitionPlaceholders(
                RenderTemplate(NullabilityDataProbe.RepairInvariantExpression, ParameterValues, renderValue),
                dataReplacement,
                transitionReplacement,
                "FALSE",
                "FALSE");

        // WHY: A required target does not imply the live column is nullable.
        // Keep the row-reading branch behind the same physical catalog gate
        // as prepared execution, including repair-invariant qualification.
        var nullabilityReplacement = NullabilityDataProbe is null
            ? "FALSE"
            : $"""
            CASE WHEN ({RenderTemplate(NullabilityDataProbe.NullableColumnExpression, ParameterValues, renderValue)})
            AND ({repairInvariantReplacement})
            THEN ({RenderTemplate(NullabilityDataProbe.BlockedExpression, ParameterValues, renderValue)})
            ELSE FALSE END
            """;

        return ReplaceTransitionPlaceholders(
            rendered,
            dataReplacement,
            transitionReplacement,
            nullabilityReplacement,
            repairInvariantReplacement);
    }

    /// <summary>Expands runtime expressions against independently materialized operation-local proofs.</summary>
    private string RenderPreparedTransitionExpressions(
        string expression,
        IReadOnlyList<string> renderedValues,
        string? dataBlockedExpression = null,
        string? transitionEligibleExpression = null
    )
    {
        var rendered = RenderPreparedTemplate(expression, renderedValues);
        if (DataProbe is null
            && NullabilityDataProbe is null)
        {
            return rendered;
        }

        var dataReplacement = DataProbe is null
            ? "FALSE"
            : dataBlockedExpression ?? RenderPreparedTemplate(DataProbe.BuildBlockedExpression(), renderedValues);

        var transitionReplacement = DataProbe is null
            ? "FALSE"
            : transitionEligibleExpression
            ?? RenderPreparedTemplate(
                DataProbe.TransitionInvariantExpression
                ?? throw new InvalidOperationException("The runtime plan has no transition evidence."),
                renderedValues);

        return ReplaceTransitionPlaceholders(
            rendered,
            dataReplacement,
            transitionReplacement,
            "@doka_sm_nullability_blocked",
            "@doka_sm_column_repair_eligible");
    }

    /// <summary>Replaces all proof markers in one exact-size allocation without intermediate SQL copies.</summary>
    private static string ReplaceTransitionPlaceholders(
        string expression,
        string dataReplacement,
        string transitionReplacement,
        string nullabilityReplacement,
        string repairInvariantReplacement,
        string? requiredAddStatusReplacement = null
    )
    {
        if (!expression.Contains("__DOKA_SM_", StringComparison.Ordinal))
        {
            return expression;
        }

        var resultLength = expression.Length;
        var position = 0;
        var hasMarkers = false;
        while (FindNextProofMarker(expression.AsSpan(), position) is { Index: >= 0 } marker)
        {
            hasMarkers = true;
            var replacement = marker.Kind switch
            {
                0 => dataReplacement,
                1 => transitionReplacement,
                2 => nullabilityReplacement,
                3 => repairInvariantReplacement,
                4 => requiredAddStatusReplacement ?? RequiredColumnAddStatusPlaceholder,
                _ => throw new InvalidOperationException(
                    "Binary-default and identifier-reference proofs must be bound before replacement."),
            };

            resultLength = checked(resultLength + replacement.Length - marker.Length);
            position = marker.Index + marker.Length;
        }

        if (!hasMarkers)
        {
            return expression;
        }

        // WHY: Sequential string.Replace calls materialize the complete state
        // expression repeatedly. A single exact-size pass bounds allocation
        // growth even when length and nullability proofs occur together.
        return string.Create(
            resultLength,
            (Expression: expression, Data: dataReplacement, Transition: transitionReplacement,
                Nullability: nullabilityReplacement, RepairInvariant: repairInvariantReplacement,
                RequiredAddStatus: requiredAddStatusReplacement ?? RequiredColumnAddStatusPlaceholder),
            static (destination,
                state) =>
            {
                var source = state.Expression.AsSpan();
                var sourceOffset = 0;
                var destinationOffset = 0;
                while (sourceOffset < source.Length)
                {
                    var marker = FindNextProofMarker(source, sourceOffset);
                    if (marker.Index < 0)
                    {
                        source[sourceOffset..]
                            .CopyTo(destination[destinationOffset..]);

                        break;
                    }

                    var before = source.Slice(sourceOffset, marker.Index - sourceOffset);
                    before.CopyTo(destination[destinationOffset..]);
                    destinationOffset += before.Length;

                    var replacement = marker.Kind switch
                    {
                        0 => state.Data,
                        1 => state.Transition,
                        2 => state.Nullability,
                        3 => state.RepairInvariant,
                        4 => state.RequiredAddStatus,
                        _ => throw new InvalidOperationException(
                            "Binary-default and identifier-reference proofs must be bound before replacement."),
                    };

                    replacement
                        .AsSpan()
                        .CopyTo(destination[destinationOffset..]);

                    destinationOffset += replacement.Length;
                    sourceOffset = marker.Index + marker.Length;
                }
            });
    }

    /// <summary>Locates structural proof tokens without interpreting quoted identifiers or SQL literals.</summary>
    /// <param name="sql">The owned SQL template with doubled-quote literal and identifier escaping.</param>
    /// <param name="start">The first position not consumed by the preceding marker.</param>
    /// <returns>The next marker's position, closed kind and length, or a negative position when none remains.</returns>
    internal static (int Index, int Kind, int Length) FindNextProofMarker(
        ReadOnlySpan<char> sql,
        int start
    )
    {
        // WHY: Advance exact UTF-16 offsets across quoted tokens so escapes cannot expose a false SQL boundary.
        // ReSharper disable once ForCanBeConvertedToForeach
        // ReSharper disable once LoopCanBeConvertedToQuery
        for (var index = start; index < sql.Length; index++)
        {
            var next = sql[index..]
                .IndexOfAny(s_proofTokenStarts);

            if (next < 0)
            {
                break;
            }

            index += next;
            var character = sql[index];
            if (character is '\'' or '"' or '`')
            {
                // WHY: Valid names and values may equal an internal proof token.
                // Doka renders mode-independent literals (quote doubling or hex),
                // and identifiers escape quotes by doubling, never by backslash.
                var closed = false;
                while (++index < sql.Length)
                {
                    if (sql[index] != character)
                    {
                        continue;
                    }

                    if (index + 1 < sql.Length
                        && sql[index + 1] == character)
                    {
                        index++;

                        continue;
                    }

                    closed = true;

                    break;
                }

                if (!closed)
                {
                    throw new InvalidOperationException(
                        "The MySQL proof template contains an unterminated quoted token.");
                }

                continue;
            }

            if (character != '_')
            {
                continue;
            }

            var remaining = sql[index..];
            if (remaining.StartsWith(DataProbePlaceholder, StringComparison.Ordinal))
            {
                return (index, 0, DataProbePlaceholder.Length);
            }

            if (remaining.StartsWith(TransitionInvariantPlaceholder, StringComparison.Ordinal))
            {
                return (index, 1, TransitionInvariantPlaceholder.Length);
            }

            if (remaining.StartsWith(NullabilityDataProbePlaceholder, StringComparison.Ordinal))
            {
                return (index, 2, NullabilityDataProbePlaceholder.Length);
            }

            if (remaining.StartsWith(ColumnRepairInvariantPlaceholder, StringComparison.Ordinal))
            {
                return (index, 3, ColumnRepairInvariantPlaceholder.Length);
            }

            if (remaining.StartsWith(RequiredColumnAddStatusPlaceholder, StringComparison.Ordinal))
            {
                return (index, 4, RequiredColumnAddStatusPlaceholder.Length);
            }

            if (remaining.StartsWith(MySqlSafeMigrationBinaryDefaultProof.MarkerPrefix, StringComparison.Ordinal))
            {
                var end = MySqlSafeMigrationBinaryDefaultProof.MarkerPrefix.Length;
                var digits = end;
                while (end < remaining.Length
                    && char.IsAsciiDigit(remaining[end]))
                {
                    end++;
                }

                if (end == digits
                    || !remaining[end..]
                        .StartsWith("__", StringComparison.Ordinal))
                {
                    throw new InvalidOperationException("The MySQL binary-default proof token is malformed.");
                }

                // WHY: Every consumer must see the same proof domain. Guard
                // diagnostics must not render a later proof as catalog fact,
                // and ordinary replacement must never alias it to add status.
                return (index, 5, end + 2);
            }

            if (remaining.StartsWith(MySqlSafeMigrationIdentifierReferenceProof.MarkerPrefix, StringComparison.Ordinal))
            {
                var end = MySqlSafeMigrationIdentifierReferenceProof.MarkerPrefix.Length;
                var digits = end;
                while (end < remaining.Length
                    && char.IsAsciiDigit(remaining[end]))
                {
                    end++;
                }

                if (end == digits
                    || !remaining[end..]
                        .StartsWith("__", StringComparison.Ordinal))
                {
                    throw new InvalidOperationException("The MySQL identifier-reference proof token is malformed.");
                }

                return (index, 6, end + 2);
            }
        }

        return (-1, 0, 0);
    }

    private string RenderTemplate(
        string template,
        IReadOnlyList<MySqlCatalogParameterValue> values,
        Func<MySqlCatalogParameterValue, string> renderValue
    )
    {
        var rendered = MySqlSafeMigrationBinaryDefaultProof.Bind(
            MySqlCatalogSqlTemplate.Render(template, values, renderValue, CatalogRelations),
            BinaryDefaultProofs);

        rendered = MySqlSafeMigrationIdentifierReferenceBinding.Bind(rendered, IdentifierReferenceProofs);
        if (!HasRequiredColumnAddStatusMarker(rendered))
        {
            return rendered;
        }

        var protocol = RequiredColumnAddPlan
            ?? throw new InvalidOperationException("The status marker requires a required-column add protocol.");

        var status = protocol.StatusBinding ?? "(" + RenderRequiredColumnAddStatusExpression(renderValue) + ")";

        return ReplaceTransitionPlaceholders(
            rendered,
            DataProbePlaceholder,
            TransitionInvariantPlaceholder,
            NullabilityDataProbePlaceholder,
            ColumnRepairInvariantPlaceholder,
            status);
    }

    private string RenderPreparedTemplate(
        string template,
        IReadOnlyList<string> renderedValues
    )
    {
        var rendered = MySqlSafeMigrationBinaryDefaultProof.Bind(
            MySqlCatalogSqlTemplate.RenderPrepared(template, renderedValues, CatalogRelations),
            BinaryDefaultProofs);

        rendered = MySqlSafeMigrationIdentifierReferenceBinding.Bind(rendered, IdentifierReferenceProofs);
        if (!HasRequiredColumnAddStatusMarker(rendered))
        {
            return rendered;
        }

        var protocol = RequiredColumnAddPlan
            ?? throw new InvalidOperationException("The status marker requires a required-column add protocol.");

        var status = protocol.StatusBinding
            ?? "(" + RenderPreparedRequiredColumnAddStatusExpression(renderedValues) + ")";

        return ReplaceTransitionPlaceholders(
            rendered,
            DataProbePlaceholder,
            TransitionInvariantPlaceholder,
            NullabilityDataProbePlaceholder,
            ColumnRepairInvariantPlaceholder,
            status);
    }

    /// <summary>Uses the shared quote-aware scanner before expanding an operation-local catalog status.</summary>
    private static bool HasRequiredColumnAddStatusMarker(
        string expression
    )
    {
        if (!expression.Contains(RequiredColumnAddStatusPlaceholder, StringComparison.Ordinal))
        {
            return false;
        }

        var position = 0;
        while (FindNextProofMarker(expression.AsSpan(), position) is { Index: >= 0 } marker)
        {
            if (marker.Kind == 4)
            {
                return true;
            }

            position = marker.Index + marker.Length;
        }

        return false;
    }

    /// <summary>Rejects recursive status templates while preserving tokens inside authored SQL values.</summary>
    /// <param name="expression">The raw rendered catalog classifier.</param>
    /// <returns>The nonrecursive classifier.</returns>
    private string ValidateRequiredColumnAddStatusExpression(
        string expression
    )
    {
        // WHY: The raw status renderer intentionally bypasses bound status to
        // prevent recursion. Other proof domains still need their own binding
        // and ownership checks, including an absent binary result becoming FALSE.
        expression = MySqlSafeMigrationBinaryDefaultProof.Bind(expression, BinaryDefaultProofs);
        expression = MySqlSafeMigrationIdentifierReferenceBinding.Bind(expression, IdentifierReferenceProofs);
        if (HasRequiredColumnAddStatusMarker(expression))
        {
            throw new InvalidOperationException("A required-column add status cannot depend on its own status marker.");
        }

        return expression;
    }
}

/// <summary>Describes a shared, operation-local nullable-to-required row proof.</summary>
/// <param name="NullableColumnExpression">The physical nullable-column predicate.</param>
/// <param name="RepairInvariantExpression">The existing physical repair invariant, retained without copying.</param>
/// <param name="BlockedExpression">The bounded row query that detects a NULL value.</param>
internal sealed record MySqlSafeMigrationNullabilityDataProbe(
    string NullableColumnExpression,
    string RepairInvariantExpression,
    string BlockedExpression
);

/// <summary>Describes one deduplicatable MySQL/MariaDB narrowing proof.</summary>
/// <param name="Table">The validated relational table name.</param>
/// <param name="Column">The validated relational column name.</param>
/// <param name="TargetLength">The positive target character length.</param>
/// <param name="DelimitedTable">The provider-delimited table identifier.</param>
/// <param name="DelimitedColumn">The provider-delimited column identifier.</param>
/// <param name="TransitionInvariantExpression">
/// The optional physical catalog predicate for a lossless transition.
/// </param>
/// <param name="NarrowingExpression">The catalog predicate that identifies a narrowing transition.</param>
internal sealed record MySqlSafeMigrationDataProbe(
    string Table,
    string Column,
    int TargetLength,
    string DelimitedTable,
    string DelimitedColumn,
    string? TransitionInvariantExpression,
    string NarrowingExpression
)
{
    /// <summary>Builds the bounded row probe used only after catalog qualification.</summary>
    /// <returns>The provider-delimited Boolean SQL expression.</returns>
    public string BuildBlockedExpression() => $"""
        EXISTS(SELECT 1 FROM {DelimitedTable}
        WHERE {DelimitedColumn} IS NOT NULL
        AND CHAR_LENGTH({DelimitedColumn}) > {TargetLength.ToString(CultureInfo.InvariantCulture)}
        LIMIT 1)
        """;
}
