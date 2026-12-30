using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace ScimKit.AspNetCore;

public static class ScimServiceCollectionExtensions
{
    /// <summary>
    /// Registers ScimKit options, the ScimBearer authentication scheme (without changing default schemes),
    /// the ScimBearerPolicy authorization policy, token validation and SCIM services.
    /// Store implementations must be registered separately (for example AddScimKitInMemoryStores or AddScimKitEntityFrameworkCore).
    /// </summary>
    public static IServiceCollection AddScimKit(this IServiceCollection services, Action<ScimKitOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configure);

        services.AddOptions<ScimKitOptions>().Configure(configure).Validate(
            static options => options.Tenants.Count > 0,
            "At least one SCIM tenant must be configured.");
        services.TryAddSingleton(static provider => provider.GetRequiredService<Microsoft.Extensions.Options.IOptions<ScimKitOptions>>().Value);
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<ScimTelemetry>();
        services.TryAddSingleton<IScimTenantTokenValidator, ConfiguredTenantTokenValidator>();
        services.TryAddScoped<ScimUserService>();
        services.TryAddScoped<ScimGroupService>();

        services.AddOptions<LoggerFilterOptions>()
            .Configure<Microsoft.Extensions.Options.IOptions<ScimKitOptions>>(static (filters, scimOptions) =>
            {
                if (!scimOptions.Value.ReduceHostingRequestLogging)
                {
                    return;
                }

                const string category = "Microsoft.AspNetCore.Hosting.Diagnostics";
                if (!filters.Rules.Any(static rule => rule.ProviderName is null && rule.CategoryName == category && rule.LogLevel == LogLevel.Warning))
                {
                    filters.Rules.Add(new LoggerFilterRule(null, category, LogLevel.Warning, null));
                }
            });

        services.AddAuthentication()
            .AddScheme<ScimAuthenticationOptions, ScimBearerAuthenticationHandler>(ScimAuthenticationDefaults.AuthenticationScheme, static _ => { });
        services.AddAuthorization(static options =>
        {
            options.AddPolicy(ScimAuthenticationDefaults.PolicyName, static policy => policy
                .AddAuthenticationSchemes(ScimAuthenticationDefaults.AuthenticationScheme)
                .RequireAuthenticatedUser());
        });
        return services;
    }
}

public static class ScimEndpointRouteBuilderExtensions
{
    /// <summary>Maps SCIM Users, Groups and discovery endpoints at the configured base path (default /scim/v2).</summary>
    public static IEndpointRouteBuilder MapScimKit(this IEndpointRouteBuilder endpoints, string? pattern = null)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        var options = endpoints.ServiceProvider.GetService<ScimKitOptions>() ?? new ScimKitOptions();
        var basePath = options.BasePath;
        if (pattern is not null)
        {
            basePath = "/" + pattern.Trim().Trim('/');
            if (basePath == "/")
            {
                basePath = string.Empty;
            }
        }

        if (string.IsNullOrEmpty(basePath))
        {
            throw new InvalidOperationException("ScimKit BasePath must not be empty when mapping endpoints.");
        }

        var group = endpoints.MapGroup(basePath);
        group.WithMetadata(new ScimBasePathMetadata(basePath));
        group.RequireAuthorization(ScimAuthenticationDefaults.PolicyName);
        ScimUserEndpoints.Map(group);
        ScimGroupEndpoints.Map(group);
        ScimDiscoveryEndpoints.Map(group);
        return endpoints;
    }
}
