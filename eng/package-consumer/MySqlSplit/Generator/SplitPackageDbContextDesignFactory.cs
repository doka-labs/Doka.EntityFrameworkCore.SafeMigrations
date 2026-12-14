namespace Doka.EntityFrameworkCore.SafeMigrations.MySql.SplitGenerator;

/// <summary>
/// Creates the split migration-owning context for EF Core design-time commands.
/// </summary>
/// <remarks>The EF Core tools find and create this factory by reflection.</remarks>
[UsedImplicitly]
public sealed class SplitPackageDbContextDesignFactory : IDesignTimeDbContextFactory<SplitPackageDbContext>
{
    /// <inheritdoc />
    public SplitPackageDbContext CreateDbContext(
        string[] args
    )
    {
        ArgumentNullException.ThrowIfNull(args);

        var optionsBuilder = new DbContextOptionsBuilder<SplitPackageDbContext>();

        optionsBuilder.UseMySql(
            "Server=127.0.0.1;User ID=package;Password=package;Database=package",
            MySqlServerVersion.MariaDb(new Version(12, 3, 3)));

        optionsBuilder.UseMySqlSafeMigrations(options => options
            .UseScaffoldingMode(SafeMigrationScaffoldingMode.LegacyConvergence)
            .UseLegacyConvergencePolicy(SafeMigrationPolicy.RepairIfSafe));

        return new SplitPackageDbContext(optionsBuilder.Options);
    }
}
