using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace ScimKit.EntityFrameworkCore;

public static class ScimEfCoreServiceCollectionExtensions
{
    /// <summary>
    /// Registers the EF Core user and group stores for <typeparamref name="TContext"/>.
    /// The application must register the DbContext itself (for example AddDbContext&lt;ScimDbContext&gt; or a derived context).
    /// </summary>
    public static IServiceCollection AddScimKitEntityFrameworkCore<TContext>(this IServiceCollection services)
        where TContext : ScimDbContext
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddScoped<IScimUserStore, ScimEfCoreUserStore<TContext>>();
        services.TryAddScoped<IScimGroupStore, ScimEfCoreGroupStore<TContext>>();
        return services;
    }
}
