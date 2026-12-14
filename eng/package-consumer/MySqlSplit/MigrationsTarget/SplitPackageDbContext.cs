namespace Doka.EntityFrameworkCore.SafeMigrations.MySql.SplitTarget;

/// <summary>
/// Represents the migration-owning context in the split package-consumer
/// qualification fixture.
/// </summary>
public sealed class SplitPackageDbContext : DbContext
{
    /// <summary>Initializes the migration-owning context with the configured provider options.</summary>
    /// <param name="options">The provider and migration-lineage options.</param>
    public SplitPackageDbContext(
        DbContextOptions<SplitPackageDbContext> options
    ) : base(options) { }

    /// <inheritdoc />
    protected override void OnModelCreating(
        ModelBuilder modelBuilder
    )
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        modelBuilder.Entity<SplitPackageEntity>(entity =>
        {
            entity.HasKey(value => value.Id);
            entity
                .Property(value => value.Name)
                .HasMaxLength(128)
                .IsRequired();
        });
    }
}

/// <summary>Represents one row owned by the split qualification context.</summary>
public sealed class SplitPackageEntity
{
    /// <summary>Gets or sets the row identifier.</summary>
    public int Id { get; init; }

    /// <summary>Gets or sets the required display name.</summary>
    public string Name { get; init; } = string.Empty;
}
