namespace Doka.EntityFrameworkCore.SafeMigrations;

public sealed partial class SafeMigrationRunner
{
    /// <summary>Classifies extension groups without assuming later prerequisites.</summary>
    private static async Task<Dictionary<int, SafeMigrationAssessment>?> InspectExtensionsAsync(
        DbContext context,
        IReadOnlyList<MigrationOperation> operations,
        SafeMigrationReportMode mode,
        List<string>? migrationIds,
        CancellationToken cancellationToken
    )
    {
        if (!operations.Any(static operation => operation is SafeMigrationExtensionOperation))
        {
            return null;
        }

        Dictionary<int, SafeMigrationAssessment> assessments = [];
        Dictionary<(string Contract, string Key), SafeMigrationExtensionState> projected = [];
        var postflight = mode == SafeMigrationReportMode.Postflight;

        // WHY: Preflight consumes the preceding group's projected target. Postflight sees only the
        // latest definition of each object group, including an uninstall followed by a replacement.
        for (var index = 0; index < operations.Count; index++)
        {
            var ordinal = postflight
                ? operations.Count - 1 - index
                : index;

            if (operations[ordinal] is not SafeMigrationExtensionOperation envelope)
            {
                continue;
            }

            cancellationToken.ThrowIfCancellationRequested();
            var plan = new SafeMigrationExtensionPlan(context, envelope);
            var identity = (envelope.ContractId, plan.Key);
            var known = projected.TryGetValue(identity, out var state);
            var superseded = postflight && known;
            SafeMigrationFacetDifference? difference = null;
            if (!known)
            {
                var evidence = await plan
                    .InspectAsync(context, cancellationToken)
                    .ConfigureAwait(false);

                state = evidence.State;
                difference = evidence.Difference;
            }

            var action = superseded
                ? SafeMigrationAction.NoOp
                : plan.Decide(state);

            SafeMigrationDeferredOrigin? deferred = null;

            // WHY: A prior projected installation proves presence, not the next operation's definition.
            // Even a prospective no-op has to recheck ownership after preceding DDL.
            if (!postflight
                && (action is SafeMigrationAction.Apply || (action is SafeMigrationAction.NoOp && ordinal > 0)))
            {
                if (ordinal == 0)
                {
                    await plan
                        .Handler
                        .ValidatePrerequisitesAsync(plan.Operation, context, cancellationToken)
                        .ConfigureAwait(false);
                }
                else
                {
                    // WHY: Earlier DDL may create, rename or remove prerequisites. Only the guard
                    // at this command boundary can inspect their actual state after that DDL.
                    var preceding = operations[ordinal - 1]
                        .GetType();

                    deferred = new SafeMigrationDeferredOrigin(
                        migrationIds?[ordinal - 1],
                        ordinal - 1,
                        preceding.FullName ?? preceding.Name);

                    action = SafeMigrationAction.ValidateAtRuntime;
                }
            }

            var accepted = action is SafeMigrationAction.Apply
                or SafeMigrationAction.NoOp
                or SafeMigrationAction.ValidateAtRuntime;

            if (!superseded)
            {
                projected[identity] = accepted
                    ? plan.Target
                    : SafeMigrationExtensionState.Unknown;
            }

            assessments.Add(
                ordinal,
                AssessExtension(
                    plan,
                    ordinal,
                    migrationIds?[ordinal],
                    state,
                    action,
                    postflight,
                    superseded,
                    deferred,
                    difference));
        }

        return assessments;
    }

    private static SafeMigrationAssessment AssessExtension(
        SafeMigrationExtensionPlan plan,
        int ordinal,
        string? migrationId,
        SafeMigrationExtensionState state,
        SafeMigrationAction action,
        bool postflight,
        bool superseded,
        SafeMigrationDeferredOrigin? deferred,
        SafeMigrationFacetDifference? difference
    )
    {
        var observed = state switch
        {
            SafeMigrationExtensionState.Present => SafeMigrationObservedState.Matching,
            SafeMigrationExtensionState.Absent => SafeMigrationObservedState.Missing,
            SafeMigrationExtensionState.Different => SafeMigrationObservedState.Different,
            _ => SafeMigrationObservedState.Unsupported,
        };

        var code = superseded
            ? "extension_superseded"
            : $"extension_{action}";

        return new SafeMigrationAssessment(
            ordinal,
            plan.Operation.GetType()
                .FullName
            ?? plan.Operation.GetType()
                .Name,
            true,
            null,
            plan.Key,
            superseded || deferred is not null
                ? null
                : observed,
            action,
            postflight
                ? action == SafeMigrationAction.NoOp
                : null,
            code,
            code,
            code,
            SafeMigrationOperationalImpact.NotApplicable,
            difference is null
                ? null
                : [difference],
            deferred,
            migrationId: migrationId,
            policy: SafeMigrationPolicy.ThrowIfDifferent);
    }
}
