namespace Doka.EntityFrameworkCore.SafeMigrations;

/// <summary>Defines one versioned object group supplied by a trusted EF context options extension.</summary>
/// <remarks>
/// Implement this contract on an IDbContextOptionsExtension registered for both tooling and runtime.
/// The handler must be immutable and must never retain the borrowed context or change transaction state.
/// </remarks>
[PublicAPI]
public interface ISafeMigrationExtension
{
    /// <summary>Gets the exact custom operation type accepted by this contract.</summary>
    Type OperationType { get; }

    /// <summary>Gets the immutable name persisted by newly scaffolded migrations.</summary>
    string ContractId { get; }

    /// <summary>Gets the positive contract revision used to interpret persisted operations.</summary>
    int Version { get; }

    /// <summary>Gets the exact EF provider name required for this extension.</summary>
    string ProviderName { get; }

    /// <summary>Validates the operation and returns its stable physical object group identity.</summary>
    string GetObjectKey(
        MigrationOperation operation
    );

    /// <summary>Determines whether the target condition is complete absence.</summary>
    bool IsRemoval(
        MigrationOperation operation
    );

    /// <summary>Renders exactly one statement adding the typed operation to the named migration builder.</summary>
    string GenerateCode(
        MigrationOperation operation,
        string builderName
    );

    /// <summary>Returns complete, independent commands in execution order, without transaction control.</summary>
    IReadOnlyList<string> GenerateCommands(
        MigrationOperation operation
    );

    /// <summary>Reads the complete group, ownership and definition without changing the catalog.</summary>
    Task<SafeMigrationExtensionEvidence> InspectAsync(
        MigrationOperation operation,
        DbContext context,
        CancellationToken cancellationToken
    );

    /// <summary>Verifies prerequisites before execution and throws if evidence is missing or ambiguous.</summary>
    Task ValidatePrerequisitesAsync(
        MigrationOperation operation,
        DbContext context,
        CancellationToken cancellationToken
    );
}
