using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ScimKit.AspNetCore;

namespace ScimKit.Testing;

/// <summary>Self-contained TestServer host with ScimKit endpoints and the in-memory store.</summary>
public sealed class ScimTestServer : IAsyncDisposable
{
    public const string DefaultTenantId = "test-tenant";
    public const string DefaultToken = "test-token-0123456789";
    public const string OtherTenantId = "other-tenant";
    public const string OtherToken = "other-token-0123456789";

    private readonly WebApplication _app;

    private ScimTestServer(WebApplication app)
    {
        _app = app;
    }

    public IServiceProvider Services => _app.Services;

    public InMemoryScimStore Store => Services.GetRequiredService<InMemoryScimStore>();

    public ScimKitOptions Options => Services.GetRequiredService<ScimKitOptions>();

    public static async Task<ScimTestServer> CreateAsync(
        Action<ScimKitOptions>? configureOptions = null,
        Action<IServiceCollection>? configureServices = null,
        string? basePath = null,
        CancellationToken cancellationToken = default)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        builder.Services.AddScimKit(options =>
        {
            options.AddTenant(DefaultTenantId, DefaultToken);
            options.AddTenant(OtherTenantId, OtherToken);
            configureOptions?.Invoke(options);
            if (basePath is not null)
            {
                options.BasePath = basePath;
            }
        });
        builder.Services.AddScimKitInMemoryStores();
        configureServices?.Invoke(builder.Services);

        var app = builder.Build();
        app.MapScimKit();
        await app.StartAsync(cancellationToken);
        return new ScimTestServer(app);
    }

    public ScimTestClient CreateClient() => CreateClient(DefaultTenantId);

    public ScimTestClient CreateClient(string tenantId)
    {
        var tenant = Options.Tenants.FirstOrDefault(item => string.Equals(item.Id, tenantId, StringComparison.Ordinal))
            ?? throw new InvalidOperationException($"Tenant '{tenantId}' is not configured.");
        return CreateClient(tenantId, tenant.Tokens[0]);
    }

    public ScimTestClient CreateClient(string tenantId, string token)
    {
        var httpClient = _app.GetTestClient();
        return new ScimTestClient(httpClient, tenantId, token, Options.BasePath);
    }

    public HttpClient CreateAnonymousClient() => _app.GetTestClient();

    public async ValueTask DisposeAsync()
    {
        await _app.StopAsync();
        await _app.DisposeAsync();
    }
}
