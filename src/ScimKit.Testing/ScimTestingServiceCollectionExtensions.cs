using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace ScimKit.Testing;

public static class ScimTestingServiceCollectionExtensions
{
    /// <summary>Registers the singleton in-memory store as both <see cref="IScimUserStore"/> and <see cref="IScimGroupStore"/>.</summary>
    public static IServiceCollection AddScimKitInMemoryStores(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddSingleton<InMemoryScimStore>();
        services.TryAddSingleton<IScimUserStore>(static provider => provider.GetRequiredService<InMemoryScimStore>());
        services.TryAddSingleton<IScimGroupStore>(static provider => provider.GetRequiredService<InMemoryScimStore>());
        return services;
    }
}
