namespace Doka.EntityFrameworkCore.SafeMigrations;

/// <summary>Stops a published extension operation from falling through to an unguarded provider handler.</summary>
internal sealed class SafeMigrationExtensionOperation : MigrationOperation
{
    internal SafeMigrationExtensionOperation(
        MigrationOperation operation,
        string contractId,
        int version,
        string fingerprint
    )
    {
        Operation = operation;
        ContractId = contractId;
        Version = version;
        Fingerprint = fingerprint;
        IsDestructiveChange = operation.IsDestructiveChange;
    }

    internal MigrationOperation Operation { get; }
    internal string ContractId { get; }
    internal int Version { get; }
    internal string Fingerprint { get; }

    internal static void ValidateType(
        Type type
    )
    {
        // WHY: An extension must not claim raw SQL, a built-in operation or a derived form of either.
        if (type.BaseType != typeof(MigrationOperation)
            || type.Assembly == typeof(MigrationOperation).Assembly
            || type.Assembly == typeof(SafeMigrationOperation).Assembly)
        {
            throw new InvalidOperationException("SafeMigrations extensions require a dedicated operation type.");
        }
    }

    internal ISafeMigrationExtension Resolve(
        DbContext context
    )
    {
        var options = context.GetService<IDbContextOptions>();
        var provider = context.Database.ProviderName;
        var adapter = options
            .Extensions
            .OfType<ISafeMigrationScaffoldingOptions>()
            .SingleOrDefault();

        // WHY: Snapshot immutable registrations once for version and contract uniqueness checks.
        // ReSharper disable once UseCollectionExpression
        return Resolve(
            options
                .Extensions
                .OfType<ISafeMigrationExtension>()
                .ToArray(),
            adapter?.ExtensionProviderName == provider
                ? provider
                : null,
            Operation,
            ContractId,
            Version);
    }

    /// <summary>Resolves the latest revision for new code and exactly the persisted revision on replay.</summary>
    internal static ISafeMigrationExtension Resolve(
        ISafeMigrationExtension[] handlers,
        string? providerName,
        MigrationOperation operation,
        string? contractId = null,
        int? version = null
    )
    {
        var type = operation.GetType();
        ValidateType(type);
        ISafeMigrationExtension? selected = null;
        HashSet<int> revisions = [];
        var registered = false;

        foreach (var candidate in handlers)
        {
            if (candidate.OperationType != type)
            {
                continue;
            }

            registered = true;
            if (string.IsNullOrWhiteSpace(candidate.ContractId)
                || candidate.Version <= 0
                || string.IsNullOrWhiteSpace(providerName)
                || candidate.ProviderName != providerName)
            {
                throw new InvalidOperationException(
                    $"Incompatible SafeMigrations extension for '{type.FullName}' on '{providerName}'.");
            }

            contractId ??= candidate.ContractId;
            if (candidate.ContractId != contractId
                || !revisions.Add(candidate.Version))
            {
                throw new InvalidOperationException($"Ambiguous SafeMigrations extensions for '{type.FullName}'.");
            }

            if (version is null
                ? selected is null || candidate.Version > selected.Version
                : version == candidate.Version)
            {
                selected = candidate;
            }
        }

        if (!registered)
        {
            throw SafeMigrationOperationCompatibility.Unsupported(operation);
        }

        if (selected is null)
        {
            throw new InvalidOperationException(
                $"No registered revision {version} of SafeMigrations extension '{contractId}'.");
        }

        // WHY: Projections are keyed by contract and physical identity. Sharing a contract
        // across unrelated operation types would merge their evidence during reduction.
        if (Array.Exists(handlers, other => other.ContractId == selected.ContractId && other.OperationType != type))
        {
            throw new InvalidOperationException($"Ambiguous SafeMigrations contract '{selected.ContractId}'.");
        }

        return selected;
    }
}
