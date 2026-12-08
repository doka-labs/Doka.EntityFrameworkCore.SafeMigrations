namespace Doka.EntityFrameworkCore.SafeMigrations.MySql;

/// <summary>
/// Registers the SafeMigrations Doka operation handler for applications that
/// deliberately own EF Core's internal service provider.
/// </summary>
[PublicAPI]
public static class MySqlServiceCollectionExtensions
{
    /// <summary>
    /// Adds the scoped SafeMigrations handler additively and idempotently.
    /// </summary>
    /// <param name="services">The service collection to configure.</param>
    /// <returns>The same service collection so additional registrations can be chained.</returns>

    // WHY: Preserve shipped API/XML identities; extension-block qualification currently fails RS0016.
    // ReSharper disable once ConvertToExtensionBlock
    public static IServiceCollection AddEntityFrameworkDokaMySqlSafeMigrations(
        this IServiceCollection services
    ) => services.AddEntityFrameworkDokaMySqlSafeMigrations(canonicalContextType: null);

    /// <summary>
    /// Adds SafeMigrations and selects the context that owns migration discovery, history, and model validation.
    /// </summary>
    /// <param name="services">The service collection to configure.</param>
    /// <typeparam name="TCanonicalMigrationContext">The canonical migration context.</typeparam>
    /// <returns>The same service collection so additional registrations can be chained.</returns>

    // WHY: Preserve shipped API/XML identities; extension-block qualification currently fails RS0016.
    // ReSharper disable once ConvertToExtensionBlock
    public static IServiceCollection AddEntityFrameworkDokaMySqlSafeMigrations<TCanonicalMigrationContext>(
        this IServiceCollection services
    )
        where TCanonicalMigrationContext : DbContext
        => services.AddEntityFrameworkDokaMySqlSafeMigrations(typeof(TCanonicalMigrationContext));

    // WHY: Preserve shipped API/XML identities; extension-block qualification currently fails RS0016.
    // ReSharper disable once ConvertToExtensionBlock
    internal static IServiceCollection AddEntityFrameworkDokaMySqlSafeMigrations(
        this IServiceCollection services,
        Type? canonicalContextType
    )
    {
        ArgumentNullException.ThrowIfNull(services);

        SafeMigrationCanonicalContextConfiguration.Register(
            services,
            typeof(MySqlServiceCollectionExtensions),
            canonicalContextType);

        services.TryAddEnumerable(
            ServiceDescriptor.Scoped<IMySqlMigrationOperationHandler, MySqlSafeMigrationOperationHandler>());

        services.TryAddEnumerable(
            ServiceDescriptor
                .Scoped<IMySqlMigrationOperationHandler, MySqlSafeMigrationDesignTimeServicesGuardHandler>());

        services.TryAddScoped<MySqlSafeMigrationPlanCapture>();
        MySqlSafeMigrationServiceCollectionDecorator.DecorateMigrationsSqlGenerator(services);
        services.TryAddScoped<ISafeMigrationProviderAnalyzer, MySqlSafeMigrationProviderAnalyzer>();
        services.TryAddScoped<ISafeMigrationRunner, SafeMigrationRunner>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IInterceptor, MySqlSafeMigrationConnectionInterceptor>());
        services.Replace(ServiceDescriptor.Scoped<IMigrationsAssembly, SafeMigrationMigrationsAssembly>());
        SafeMigrationServiceCollectionDecorator.DecorateMigrationsModelDiffer(services);

        return services;
    }
}
