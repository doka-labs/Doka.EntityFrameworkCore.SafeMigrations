namespace Doka.EntityFrameworkCore.SafeMigrations.MySql.Tests;

/// <summary>Hosts three pending migrations whose renamed column a default and a generated column read.</summary>
public sealed class ColumnRenameDbContext : DbContext
{
    internal const string TableName = "column_rename_pending";
    internal const string HistoryTable = "__ColumnRenameHistory";
    internal const string CreateMigrationId = "20261020000201_CreateColumnRenameTable";
    internal const string FirstRenameMigrationId = "20261020000202_RenameOldSource";
    internal const string SecondRenameMigrationId = "20261020000203_RenameSource";

    private readonly string _connectionString;
    private readonly MySqlServerVersion _serverVersion;
    private ServiceProvider? _ownedServices;

    /// <summary>Initializes the isolated native database and its provider version.</summary>
    /// <param name="connectionString">The database lease owned by the calling test.</param>
    /// <param name="serverVersion">The active MySQL or MariaDB server version.</param>
    public ColumnRenameDbContext(
        string connectionString,
        MySqlServerVersion serverVersion
    )
    {
        _connectionString = connectionString;
        _serverVersion = serverVersion;

        // WHY: Tests vary the server version. The service roots belong to this context, not EF's process-wide provider cache.
        _ownedServices = new ServiceCollection()
            .AddEntityFrameworkDokaMySql()
            .AddEntityFrameworkDokaMySqlSafeMigrations<ColumnRenameDbContext>()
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
                .MigrationsAssembly(typeof(ColumnRenameDbContext).Assembly.FullName)
                .MigrationsHistoryTable(HistoryTable));

        optionsBuilder.UseMySqlSafeMigrations<ColumnRenameDbContext>();
        optionsBuilder.UseInternalServiceProvider(
            _ownedServices ?? throw new ObjectDisposedException(nameof(ColumnRenameDbContext)));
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
            // WHY: EF's scoped services may still need their root while the context is disposed.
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
    ) => ConfigureModel(modelBuilder, "origin");

    /// <summary>Defines the table for one name of the renamed column.</summary>
    /// <param name="modelBuilder">The context, migration or snapshot model.</param>
    /// <param name="source">The column name in effect after the owning migration.</param>
    internal static void ConfigureModel(
        ModelBuilder modelBuilder,
        string source
    )
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        modelBuilder.Entity(
            "ColumnRenameRow",
            entity =>
            {
                entity.ToTable(TableName);
                entity
                    .Property<int>("Id")
                    .HasColumnName("id")
                    .HasColumnType("int")
                    .ValueGeneratedNever()
                    .HasAnnotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None);

                entity
                    .Property<int?>("Source")
                    .HasColumnName(source)
                    .HasColumnType("int")
                    .HasAnnotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None);

                entity
                    .Property<int?>("Result")
                    .HasColumnName("result")
                    .HasColumnType("int")
                    .HasDefaultValueSql($"(`{source}` + 1)")
                    .ValueGeneratedOnAdd();

                entity
                    .Property<int?>("Twice")
                    .HasColumnName("twice")
                    .HasColumnType("int")
                    .HasComputedColumnSql($"`{source}` * 2", stored: true)
                    .ValueGeneratedOnAddOrUpdate();

                entity
                    .HasKey("Id")
                    .HasName("PRIMARY");
            });
    }
}
