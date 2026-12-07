namespace Doka.EntityFrameworkCore.SafeMigrations.MySql.Tests;

/// <summary>Exercises pending typed-key migration identity in an independent class collection.</summary>
public sealed class MySqlModelManagedDataPendingKeyIdentityIntegrationTests : MySqlSafeMigrationIntegrationTests
{
    /// <summary>Uses the assembly-owned engine while retaining per-test database ownership.</summary>
    /// <param name="fixture">The initialized shared native engine.</param>
    public MySqlModelManagedDataPendingKeyIdentityIntegrationTests(
        MySqlEngineContainerFixture fixture
    ) : base(fixture) { }

    /// <summary>Two pending migrations may transition the same typed composite key in their migration order.</summary>
    [Fact]
    public async Task ModelManagedPendingKeyIdentityPreservesMigrationBoundariesAndCompositeOrdinals()
    {
        // Arrange
        var connectionString = await CreateDatabaseAsync(CancellationToken.None);
        await ExecuteSqlAsync(
            connectionString,
            """
            CREATE TABLE `managed_pending_keys` (`Id` int NOT NULL, `Code` int NOT NULL,
            `Marker` int NOT NULL, PRIMARY KEY (`Id`, `Code`)) ENGINE=InnoDB;
            """,
            cancellationToken: CancellationToken.None);

        await using var context = new ModelManagedPendingKeyDbContext(connectionString, Fixture.ServerVersion);
        var runner = context.GetService<ISafeMigrationRunner>();

        // Act
        var preflight = await runner.AnalyzePendingMigrationsAsync(
            context,
            new SafeMigrationRunOptions("model-managed-pending-key-identity"),
            CancellationToken.None);

        preflight.ThrowIfBlocked();
        await context.Database.MigrateAsync(cancellationToken: CancellationToken.None);
        var completed = await runner.AnalyzePendingMigrationsAsync(
            context,
            new SafeMigrationRunOptions("model-managed-pending-key-identity-completed"),
            CancellationToken.None);

        await context.Database.MigrateAsync(cancellationToken: CancellationToken.None);
        var rerun = await runner.AnalyzePendingMigrationsAsync(
            context,
            new SafeMigrationRunOptions("model-managed-pending-key-identity-rerun"),
            CancellationToken.None);

        var pending = await context.Database.GetPendingMigrationsAsync(CancellationToken.None);
        var applied = await context.Database.GetAppliedMigrationsAsync(CancellationToken.None);
        var historyRows = await ScalarIntAsync(
            connectionString,
            "SELECT COUNT(*) FROM `__ModelManagedPendingKeyHistory`;",
            cancellationToken: CancellationToken.None);

        var retainedRows = await ScalarIntAsync(
            connectionString,
            "SELECT COUNT(*) FROM `managed_pending_keys` WHERE `Id` = 1 AND `Code` = 7 AND `Marker` = 1;",
            cancellationToken: CancellationToken.None);

        var totalRows = await ScalarIntAsync(
            connectionString,
            "SELECT COUNT(*) FROM `managed_pending_keys`;",
            cancellationToken: CancellationToken.None);

        // Assert
        Assert.Equal(2, preflight.Assessments.Count);
        Assert.Equal(SafeMigrationObservedState.Missing, preflight.Assessments[0].ObservedState);
        Assert.Equal(SafeMigrationAction.Apply, preflight.Assessments[0].Action);

        // WHY: The accepted guarded Ensure establishes this exact row, not
        // table-wide completeness. Canonical paired keys let the following
        // explicit transition use that row proof rather than stale live absence.
        Assert.Equal(SafeMigrationObservedState.TransitionReady, preflight.Assessments[1].ObservedState);
        Assert.Equal("projected_transition_ready", preflight.Assessments[1].AnalysisCode);
        Assert.Equal(SafeMigrationAction.Apply, preflight.Assessments[1].Action);
        Assert.Equal(SafeMigrationReportStatus.Ready, preflight.Status);
        Assert.Equal(SafeMigrationReportStatus.NoOperations, completed.Status);
        Assert.Empty(completed.Assessments);
        Assert.Equal(SafeMigrationReportStatus.NoOperations, rerun.Status);
        Assert.Empty(rerun.Assessments);
        Assert.Empty(pending);
        var expectedApplied = new[] { "20261013000001_ModelManagedKeyEnsure", "20261013000002_ModelManagedKeyUpdate" };

        Assert.Equal(expectedApplied, applied);
        Assert.Equal(2, historyRows);
        Assert.Equal(1, retainedRows);
        Assert.Equal(1, totalRows);
        Assert.Empty(
            context
                .GetService<IDesignTimeModel>()
                .Model
                .GetEntityTypes());

        var snapshot = Assert.IsType<ModelManagedPendingKeyModelSnapshot>(
            context.GetService<IMigrationsAssembly>()
                .ModelSnapshot);

        Assert.Empty(snapshot.Model.GetEntityTypes());
    }
}

/// <summary>Provides an isolated real migration assembly and history for ordered typed-key transitions.</summary>
public sealed class ModelManagedPendingKeyDbContext : DbContext
{
    private readonly string _connectionString;
    private readonly MySqlServerVersion _serverVersion;
    private ServiceProvider? _ownedServices;

    /// <summary>Initializes the engine fixture without borrowing another test context's history.</summary>
    /// <param name="connectionString">The isolated test-owned native database.</param>
    /// <param name="serverVersion">The active MySQL or MariaDB server version.</param>
    public ModelManagedPendingKeyDbContext(
        string connectionString,
        MySqlServerVersion serverVersion
    )
    {
        _connectionString = connectionString;
        _serverVersion = serverVersion;

        // WHY: This data-only fixture needs a dedicated canonical migration identity.
        // Its context owns that service profile instead of retaining it in EF's global cache.
        _ownedServices = new ServiceCollection()
            .AddEntityFrameworkDokaMySql()
            .AddEntityFrameworkDokaMySqlSafeMigrations<ModelManagedPendingKeyDbContext>()
            .BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
    }

    /// <inheritdoc />
    protected override void OnConfiguring(
        DbContextOptionsBuilder optionsBuilder
    )
    {
        optionsBuilder.UseMySql(
            _connectionString,
            _serverVersion,
            provider => provider
                .MigrationsAssembly(typeof(ModelManagedPendingKeyDbContext).Assembly.FullName)
                .MigrationsHistoryTable("__ModelManagedPendingKeyHistory"));

        optionsBuilder.UseMySqlSafeMigrations<ModelManagedPendingKeyDbContext>();
        optionsBuilder.UseInternalServiceProvider(
            _ownedServices ?? throw new ObjectDisposedException(nameof(ModelManagedPendingKeyDbContext)));
    }

    /// <inheritdoc />
    public override void Dispose()
    {
        try
        {
            base.Dispose();
        }
        finally
        {
            // WHY: Release EF's scope before its privately owned singleton services.
            Interlocked
                .Exchange(ref _ownedServices, null)
                ?.Dispose();
        }
    }

    /// <inheritdoc />
    public override async ValueTask DisposeAsync()
    {
        try
        {
            await base.DisposeAsync();
        }
        finally
        {
            if (Interlocked.Exchange(ref _ownedServices, null) is { } services)
            {
                await services.DisposeAsync();
            }
        }
    }

    /// <inheritdoc />
    protected override void OnModelCreating(
        ModelBuilder modelBuilder
    )
    {
        // WHY: The physical owner is an existing brownfield table and each
        // operation freezes all column types explicitly. This data-only
        // fixture has an empty runtime model, snapshot and migration models;
        // it does not approximate provider conventions with a hand-built map.
        ArgumentNullException.ThrowIfNull(modelBuilder);
    }
}

/// <summary>Explicitly captures the unchanged empty model after the two typed-data migrations.</summary>
[DbContext(typeof(ModelManagedPendingKeyDbContext))]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class ModelManagedPendingKeyModelSnapshot : ModelSnapshot
{
    /// <inheritdoc />
    protected override void BuildModel(
        ModelBuilder modelBuilder
    ) => ArgumentNullException.ThrowIfNull(modelBuilder);
}

/// <summary>Introduces the original row using the physical Id/Code key order.</summary>
[DbContext(typeof(ModelManagedPendingKeyDbContext))]
[Migration("20261013000001_ModelManagedKeyEnsure")]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class ModelManagedPendingKeyEnsureMigration : Migration
{
    /// <inheritdoc />
    protected override void Up(
        MigrationBuilder migrationBuilder
    ) => migrationBuilder.EnsureModelManagedDataFromModel(
        "managed_pending_keys",
        ["Id", "Code"],
        ["int", "int"],
        ["Id", "Code", "Marker"],
        ["int", "int", "int"],
        new object?[,] { { 1, 7, 0 } });

    /// <inheritdoc />
    protected override void BuildTargetModel(
        ModelBuilder modelBuilder
    ) => ArgumentNullException.ThrowIfNull(modelBuilder);

    /// <inheritdoc />
    protected override void Down(
        MigrationBuilder migrationBuilder
    ) => throw new NotSupportedException("The anonymous typed-key fixture is forward-only.");
}

/// <summary>Transitions the same row using Code/Id order with correspondingly reordered typed key values.</summary>
[DbContext(typeof(ModelManagedPendingKeyDbContext))]
[Migration("20261013000002_ModelManagedKeyUpdate")]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class ModelManagedPendingKeyUpdateMigration : Migration
{
    /// <inheritdoc />
    protected override void Up(
        MigrationBuilder migrationBuilder
    ) => migrationBuilder.UpdateModelManagedDataFromModel(
        "managed_pending_keys",
        ["Code", "Id"],
        ["int", "int"],
        new object?[,] { { 7, 1 } },
        ["Marker"],
        ["int"],
        new object?[,] { { 0 } },
        new object?[,] { { 1 } });

    /// <inheritdoc />
    protected override void BuildTargetModel(
        ModelBuilder modelBuilder
    ) => ArgumentNullException.ThrowIfNull(modelBuilder);

    /// <inheritdoc />
    protected override void Down(
        MigrationBuilder migrationBuilder
    ) => throw new NotSupportedException("The anonymous typed-key fixture is forward-only.");
}
