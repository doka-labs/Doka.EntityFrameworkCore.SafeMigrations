namespace Doka.EntityFrameworkCore.SafeMigrations;

/// <summary>Holds the resolved contract for one invocation and centralizes exact reject-or-apply semantics.</summary>
internal sealed class SafeMigrationExtensionPlan
{
    internal SafeMigrationExtensionPlan(
        DbContext context,
        SafeMigrationExtensionOperation envelope
    ) : this(envelope.Resolve(context), envelope.Operation)
    {
        if (!StringComparer.Ordinal.Equals(envelope.Fingerprint, Fingerprint))
        {
            throw new InvalidOperationException(
                $"SafeMigrations extension '{Handler.ContractId}' changed the definition of '{Key}'.");
        }
    }

    internal SafeMigrationExtensionPlan(
        ISafeMigrationExtension handler,
        MigrationOperation operation
    )
    {
        Handler = handler;
        Operation = operation;
        Key = Handler.GetObjectKey(Operation);
        ArgumentException.ThrowIfNullOrWhiteSpace(Key);
        Target = Handler.IsRemoval(Operation)
            ? SafeMigrationExtensionState.Absent
            : SafeMigrationExtensionState.Present;

        // WHY: A version match alone cannot detect an updated handler silently changing a historical
        // definition. Freeze command boundaries before hashing and use this very snapshot at execution.
        var statements = handler.GenerateCommands(operation);
        if (statements.Count == 0)
        {
            throw new InvalidOperationException("A guarded migration extension must supply at least one command.");
        }

        using var writer = new CanonicalHashWriter();
        writer.Add("safe-migration-extension-v1");
        writer.Add(handler.ProviderName);
        writer.Add(handler.ContractId);
        writer.Add(handler.Version);
        writer.Add(
            operation.GetType()
                .FullName);

        writer.Add(Key);

        // WHY: Two removals can share the same DROP command while requiring different owners.
        // Include the complete typed representation with a stable builder name, including on replay.
        var definition = handler.GenerateCode(operation, "migrationBuilder");
        ArgumentException.ThrowIfNullOrWhiteSpace(definition);
        writer.Add(definition);
        writer.Add((int)Target);
        writer.Add(statements.Count);

        var snapshot = new string[statements.Count];
        for (var index = 0; index < snapshot.Length; index++)
        {
            var statement = statements[index];
            ArgumentException.ThrowIfNullOrWhiteSpace(statement);
            snapshot[index] = statement;
            writer.Add(statement);
        }

        Commands = snapshot;
        Fingerprint = writer.GetHash();
    }

    internal ISafeMigrationExtension Handler { get; }
    internal MigrationOperation Operation { get; }
    internal string Key { get; }
    internal IReadOnlyList<string> Commands { get; }
    internal string Fingerprint { get; }
    internal SafeMigrationExtensionState Target { get; }

    internal SafeMigrationAction Decide(
        SafeMigrationExtensionState state
    ) => state switch
    {
        SafeMigrationExtensionState.Absent or SafeMigrationExtensionState.Present when state == Target =>
            SafeMigrationAction.NoOp,
        SafeMigrationExtensionState.Absent or SafeMigrationExtensionState.Present => SafeMigrationAction.Apply,
        SafeMigrationExtensionState.Different => SafeMigrationAction.RejectDifferent,
        _ => SafeMigrationAction.RejectUnsupported,
    };

    internal Task<SafeMigrationExtensionEvidence> InspectAsync(
        DbContext context,
        CancellationToken cancellationToken
    ) => Handler.InspectAsync(Operation, context, cancellationToken);

    internal InvalidOperationException Failure(
        SafeMigrationExtensionEvidence observed
    )
    {
        var detail = observed.Difference is { } difference
            ? $" {difference.Facet}: expected '{difference.Expected}', observed '{difference.Actual}'."
            : string.Empty;

        return new InvalidOperationException(
            $"SafeMigrations extension '{Handler.ContractId}' expected '{Key}' to be {Target}, "
            + $"observed {observed.State}.{detail}");
    }
}
