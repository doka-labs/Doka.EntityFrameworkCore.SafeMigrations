namespace Doka.EntityFrameworkCore.SafeMigrations;

/// <summary>Persists the handler contract in generated migration code.</summary>
[PublicAPI]
public static class SafeMigrationExtensions
{
    /// <summary>Seals the most recently added custom operation against a specific handler revision.</summary>
    /// <param name="builder">The active migration builder.</param>
    /// <param name="contractId">The extension contract selected during scaffolding.</param>
    /// <param name="version">The exact extension revision selected during scaffolding.</param>
    /// <param name="fingerprint">The exact ordered command and object contract captured by the scaffolder.</param>
    public static void Bind(
        MigrationBuilder builder,
        string contractId,
        int version,
        string fingerprint
    )
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(contractId);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(version);
        SafeMigrationContractFingerprint.Validate(fingerprint, nameof(fingerprint));

        if (builder.Operations.Count == 0)
        {
            throw new InvalidOperationException("The extension did not supply an operation.");
        }

        var operation = builder.Operations[^1];
        SafeMigrationExtensionOperation.ValidateType(operation.GetType());
        builder.Operations[^1] = new SafeMigrationExtensionOperation(operation, contractId, version, fingerprint);
    }
}
