using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using ScimKit.AspNetCore;

namespace ScimKit.Testing;

/// <summary>
/// WebApplicationFactory wrapper for applications that already call AddScimKit and MapScimKit.
/// It registers the in-memory store and ensures the default test tenants exist.
/// </summary>
public sealed class ScimWebApplicationFactory<TEntryPoint> : WebApplicationFactory<TEntryPoint>
    where TEntryPoint : class
{
    private readonly Action<ScimKitOptions>? _configureOptions;

    public ScimWebApplicationFactory(
        Action<ScimKitOptions>? configureOptions = null,
        string tenantId = ScimTestServer.DefaultTenantId,
        string token = ScimTestServer.DefaultToken,
        string otherTenantId = ScimTestServer.OtherTenantId,
        string otherToken = ScimTestServer.OtherToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ArgumentException.ThrowIfNullOrWhiteSpace(token);
        _configureOptions = configureOptions;
        TenantId = tenantId;
        Token = token;
        OtherTenantId = otherTenantId;
        OtherToken = otherToken;
    }

    public string TenantId { get; }

    public string Token { get; }

    public string OtherTenantId { get; }

    public string OtherToken { get; }

    public InMemoryScimStore Store => Services.GetRequiredService<InMemoryScimStore>();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.ConfigureTestServices(services =>
        {
            // Force the in-memory store even if the application under test registered EF Core or custom stores.
            services.RemoveAll<IScimUserStore>();
            services.RemoveAll<IScimGroupStore>();
            services.RemoveAll<InMemoryScimStore>();
            services.AddScimKitInMemoryStores();
            services.Configure<ScimKitOptions>(options =>
            {
                if (!options.Tenants.Any(tenant => string.Equals(tenant.Id, TenantId, StringComparison.Ordinal)))
                {
                    options.AddTenant(TenantId, Token);
                }

                if (!string.IsNullOrWhiteSpace(OtherTenantId) && !options.Tenants.Any(tenant => string.Equals(tenant.Id, OtherTenantId, StringComparison.Ordinal)))
                {
                    options.AddTenant(OtherTenantId, OtherToken);
                }

                _configureOptions?.Invoke(options);
            });
        });
    }

    public ScimTestClient CreateScimClient()
    {
        var options = Services.GetRequiredService<IOptions<ScimKitOptions>>().Value;
        return new ScimTestClient(CreateClient(), TenantId, Token, options.BasePath);
    }

    public ScimTestClient CreateScimClient(string tenantId, string token)
    {
        var options = Services.GetRequiredService<IOptions<ScimKitOptions>>().Value;
        return new ScimTestClient(CreateClient(), tenantId, token, options.BasePath);
    }
}
