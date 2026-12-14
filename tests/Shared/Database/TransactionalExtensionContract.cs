namespace Doka.EntityFrameworkCore.SafeMigrations.Testing;

/// <summary>Arranges the same guarded table contract for each transactional adapter.</summary>
internal static class TransactionalExtensionContract
{
    internal static MigrationCommand GenerateSingle(
        DbContext context,
        IReadOnlyList<MigrationOperation> operations
    ) => context
        .GetService<IMigrationsSqlGenerator>()
        .Generate(operations, context.Model)
        .Single();

    internal static ServiceProvider CreateDesignTimeServices(
        DbContext context
    )
    {
        var services = new ServiceCollection();

        // WHY: The design-time C# helper needs the same provider type mappings as the model.
        services.AddSingleton(context.GetService<ITypeMappingSource>());
        services.AddEntityFrameworkDesignTimeServices();
        services.AddDbContextDesignTimeServices(context);
        new SafeMigrationDesignTimeServices().ConfigureDesignTimeServices(services);

        return services.BuildServiceProvider();
    }

    internal static Task<SafeMigrationExtensionEvidence> InspectAsync(
        DbContext context,
        CancellationToken cancellationToken
    ) => Probe(context)
        .InspectAsync(new TransactionalProbeOperation(), context, cancellationToken);

    private static TransactionalProbe Probe(
        DbContext context
    ) => context
            .GetService<IDbContextOptions>()
            .FindExtension<TransactionalProbe>()
        ?? throw new InvalidOperationException("Missing probe.");

    internal static List<MigrationOperation> CreateStream(
        DbContext context,
        bool remove = false
    )
    {
        var handler = Probe(context);
        var builder = new MigrationBuilder(handler.ProviderName);
        var operation = new TransactionalProbeOperation { Remove = remove };
        builder.Operations.Add(operation);
        var plan = new SafeMigrationExtensionPlan(handler, operation);
        SafeMigrationExtensions.Bind(builder, handler.ContractId, handler.Version, plan.Fingerprint);

        return builder.Operations;
    }
}

/// <summary>Identifies the test-owned object and the requested direction.</summary>
public sealed class TransactionalProbeOperation : MigrationOperation
{
    /// <summary>Gets whether to remove the test table.</summary>
    public bool Remove { get; init; }
}

/// <summary>Reads provider catalog evidence through the active EF transaction.</summary>
internal sealed class TransactionalProbe : ISafeMigrationExtension, IDbContextOptionsExtension
{
    private readonly string _inspectionSql;

    internal TransactionalProbe(
        string provider,
        string inspectionSql
    )
    {
        ProviderName = provider;
        _inspectionSql = inspectionSql;
    }

    public DbContextOptionsExtensionInfo Info => new ProbeInfo(this);

    public void ApplyServices(
        IServiceCollection services
    ) { }

    public void Validate(
        IDbContextOptions options
    ) { }

    public Type OperationType => typeof(TransactionalProbeOperation);
    public string ProviderName { get; }
    public string ContractId => "transactional-probe";
    public int Version => 1;

    public string GetObjectKey(
        MigrationOperation operation
    ) => "sm_guard";

    public bool IsRemoval(
        MigrationOperation operation
    ) => ((TransactionalProbeOperation)operation).Remove;

    public string GenerateCode(
        MigrationOperation operation,
        string builderName
    )
    {
        var remove = IsRemoval(operation)
            ? "true"
            : "false";

        return $$"""
            {{builderName}}.Operations.Add(
                new global::Doka.EntityFrameworkCore.SafeMigrations.Testing.TransactionalProbeOperation
                {
                    Remove = {{remove}},
                });
            """;
    }

    public IReadOnlyList<string> GenerateCommands(
        MigrationOperation operation
    ) => IsRemoval(operation)
        ? ["DROP TABLE sm_guard"]
        : ["CREATE TABLE sm_guard (owned_id INT NOT NULL PRIMARY KEY)"];

    public Task ValidatePrerequisitesAsync(
        MigrationOperation operation,
        DbContext context,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();

        return Task.CompletedTask;
    }

    public async Task<SafeMigrationExtensionEvidence> InspectAsync(
        MigrationOperation operation,
        DbContext context,
        CancellationToken cancellationToken
    )
    {
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = context.Database.CurrentTransaction?.GetDbTransaction();
        command.CommandText = _inspectionSql;
        var result = await command.ExecuteScalarAsync(cancellationToken);

        return Convert.ToInt32(result, CultureInfo.InvariantCulture) switch
        {
            0 => new SafeMigrationExtensionEvidence(SafeMigrationExtensionState.Absent),
            1 => new SafeMigrationExtensionEvidence(SafeMigrationExtensionState.Present),
            _ => new SafeMigrationExtensionEvidence(
                SafeMigrationExtensionState.Different,
                new SafeMigrationFacetDifference("column", "owned_id", "other")),
        };
    }

    private sealed class ProbeInfo : DbContextOptionsExtensionInfo
    {
        internal ProbeInfo(
            IDbContextOptionsExtension extension
        ) : base(extension) { }

        public override bool IsDatabaseProvider => false;
        public override string LogFragment => "transactional-probe ";
        public override int GetServiceProviderHashCode() => 0;

        public override bool ShouldUseSameServiceProvider(
            DbContextOptionsExtensionInfo other
        ) => other is ProbeInfo;

        public override void PopulateDebugInfo(
            IDictionary<string, string> debugInfo
        ) { }
    }
}
