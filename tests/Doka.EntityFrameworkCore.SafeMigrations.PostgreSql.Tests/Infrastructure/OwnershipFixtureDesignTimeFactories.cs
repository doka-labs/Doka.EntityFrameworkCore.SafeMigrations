namespace Doka.EntityFrameworkCore.SafeMigrations.PostgreSql.Tests;

/// <summary>Creates the Core ownership fixture for real EF tooling qualification.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class CoreOwnershipDesignTimeDbContextFactory
    : IDesignTimeDbContextFactory<CoreOwnershipDbContext>
{
    /// <inheritdoc />
    public CoreOwnershipDbContext CreateDbContext(
        string[] args
    )
    {
        var options = new DbContextOptionsBuilder<CoreOwnershipDbContext>();
        options.UseNpgsql(
            PostgreSqlDesignTimeContextConfiguration.ConnectionString(),
            provider => provider

                // WHY: Source and derived ownership histories must remain usable on the PostgreSQL14 matrix cell.
                .SetPostgresVersion(14, 0)
                .MigrationsAssembly(typeof(CoreOwnershipDbContext).Assembly.FullName!)
                .MigrationsHistoryTable("__SafeMigrationsCoreHistory"));

        options.UsePostgreSqlSafeMigrations();

        return new CoreOwnershipDbContext(options.Options);
    }
}

/// <summary>Creates the custom ownership fixture for real EF tooling qualification.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class CustomOwnershipDesignTimeDbContextFactory
    : IDesignTimeDbContextFactory<CustomOwnershipDbContext>
{
    /// <inheritdoc />
    public CustomOwnershipDbContext CreateDbContext(
        string[] args
    )
    {
        var options = new DbContextOptionsBuilder<CustomOwnershipDbContext>();
        options.UseNpgsql(
            PostgreSqlDesignTimeContextConfiguration.ConnectionString(),
            provider => provider

                // WHY: Source and derived ownership histories must remain usable on the PostgreSQL14 matrix cell.
                .SetPostgresVersion(14, 0)
                .MigrationsAssembly(typeof(CustomOwnershipDbContext).Assembly.FullName!)
                .MigrationsHistoryTable("__SafeMigrationsCustomHistory"));

        options.UsePostgreSqlSafeMigrations(safeMigrations =>
            safeMigrations.ExcludeModelManagedDataForExcludedTables());

        return new CustomOwnershipDbContext(options.Options);
    }
}
