using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Klyroo.Query;

/// <summary>Registers the services of <c>Klyroo.Query</c> in the dependency injection container.</summary>
public static class KlyrooQueryServiceCollectionExtensions
{
    /// <summary>
    /// Registers <see cref="QueryState"/> as a scoped service (one per Blazor Server circuit, one per WebAssembly app) unless one is already registered. Call it once at startup.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <returns>The same collection, to chain.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="services"/> is <see langword="null"/>.</exception>
    public static IServiceCollection AddKlyrooQuery(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddSingleton<KlyrooQueryOptions>();
        services.TryAddScoped<QueryState>();
        return services;
    }

    /// <summary>
    /// Registers <see cref="QueryState"/> and configures <see cref="KlyrooQueryOptions"/> (for example setting
    /// <see cref="KlyrooQueryOptions.AlwaysInteractive"/> on Windows .NET MAUI Blazor Hybrid).
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="configure">Configures the options.</param>
    /// <returns>The same collection, to chain.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="services"/> or <paramref name="configure"/> is <see langword="null"/>.</exception>
    public static IServiceCollection AddKlyrooQuery(this IServiceCollection services, Action<KlyrooQueryOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configure);
        var options = new KlyrooQueryOptions();
        configure(options);
        services.Replace(ServiceDescriptor.Singleton(options));
        services.TryAddScoped<QueryState>();
        return services;
    }
}
