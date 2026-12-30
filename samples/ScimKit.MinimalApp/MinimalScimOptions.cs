using Microsoft.Extensions.Configuration;
using ScimKit.AspNetCore;

namespace ScimKit.MinimalApp;

public sealed class MinimalScimOptions
{
    public string BasePath { get; set; } = "/scim/v2";

    public string DatabasePath { get; set; } = "data/scimkit-minimal.db";

    public bool TrustForwardedHeaders { get; set; }

    public List<MinimalScimTenant> Tenants { get; set; } = [];
}

public sealed class MinimalScimTenant
{
    public string Id { get; set; } = string.Empty;

    public string Provider { get; set; } = string.Empty;

    public List<string> Tokens { get; set; } = [];
}

public static class MinimalScimConfiguration
{
    private const int MinimumTokenLength = 16;
    private const int MaximumTenantIdLength = 128;
    private static readonly string[] UrlConfigurationKeys = ["urls", "ASPNETCORE_URLS"];
    private static readonly string[] PortConfigurationKeys =
    [
        "HTTP_PORTS",
        "HTTPS_PORTS",
        "ASPNETCORE_HTTP_PORTS",
        "ASPNETCORE_HTTPS_PORTS",
    ];
    private const string DemoTokenGuardMessage =
        "demo bearer tokens cannot be used when TrustForwardedHeaders is enabled, Kestrel endpoints or HTTP/HTTPS port settings are configured, no explicit URL is configured, or a configured URL is not loopback. Replace demo tokens before exposing the app.";

    public static bool TryMapProvider(string? provider, out ScimPatchDialect dialect)
    {
        var normalized = (provider ?? string.Empty).Trim();
        if (normalized.Equals("EntraId", StringComparison.OrdinalIgnoreCase))
        {
            dialect = ScimPatchDialect.EntraId;
            return true;
        }

        if (normalized.Equals("Okta", StringComparison.OrdinalIgnoreCase))
        {
            dialect = ScimPatchDialect.Okta;
            return true;
        }

        if (normalized.Equals("GoogleWorkspace", StringComparison.OrdinalIgnoreCase)
            || normalized.Equals("Google", StringComparison.OrdinalIgnoreCase)
            || normalized.Equals("Generic", StringComparison.OrdinalIgnoreCase))
        {
            dialect = ScimPatchDialect.Auto;
            return true;
        }

        dialect = ScimPatchDialect.Auto;
        return false;
    }

    public static string? Validate(MinimalScimOptions options, IConfiguration configuration, out List<string> demoTenantIds)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(configuration);
        demoTenantIds = [];

        if (options.Tenants is null || options.Tenants.Count == 0)
        {
            return "At least one SCIM tenant must be configured.";
        }

        if (string.IsNullOrWhiteSpace(options.BasePath) || options.BasePath.Trim().Trim('/').Length == 0)
        {
            return "BasePath must not be empty.";
        }

        if (string.IsNullOrWhiteSpace(options.DatabasePath))
        {
            return "DatabasePath must not be empty.";
        }

        var tenantIds = new HashSet<string>(StringComparer.Ordinal);
        var tokens = new HashSet<string>(StringComparer.Ordinal);
        var hasDemoToken = false;

        for (var index = 0; index < options.Tenants.Count; index++)
        {
            var tenant = options.Tenants[index];
            if (tenant is null)
            {
                return $"Tenant at index {index} is null.";
            }

            var tenantId = (tenant.Id ?? string.Empty).Trim();
            if (tenantId.Length == 0)
            {
                return $"Tenant at index {index} must have a non-empty Id.";
            }

            if (tenantId.Length > MaximumTenantIdLength)
            {
                return $"Tenant Id '{tenantId}' exceeds {MaximumTenantIdLength} characters.";
            }

            if (!tenantIds.Add(tenantId))
            {
                return $"Duplicate tenant Id '{tenantId}'.";
            }

            if (!TryMapProvider(tenant.Provider, out _))
            {
                return $"Tenant '{tenantId}' has an unrecognized Provider.";
            }

            if (tenant.Tokens is null || tenant.Tokens.Count == 0)
            {
                return $"Tenant '{tenantId}' must configure at least one bearer token.";
            }

            var normalizedTokens = new List<string>(tenant.Tokens.Count);
            foreach (var rawToken in tenant.Tokens)
            {
                var token = (rawToken ?? string.Empty).Trim();
                if (token.Length < MinimumTokenLength)
                {
                    return $"Tenant '{tenantId}' has an empty or shorter than {MinimumTokenLength} character bearer token.";
                }

                if (!tokens.Add(token))
                {
                    return $"A bearer token is configured for more than one tenant (tenant '{tenantId}').";
                }

                if (IsDemoToken(token))
                {
                    hasDemoToken = true;
                }

                normalizedTokens.Add(token);
            }

            tenant.Id = tenantId;
            tenant.Tokens = normalizedTokens;

            if (normalizedTokens.Exists(IsDemoToken) && !demoTenantIds.Contains(tenantId, StringComparer.Ordinal))
            {
                demoTenantIds.Add(tenantId);
            }
        }

        if (hasDemoToken && !IsDemoTokenConfigurationAllowed(options, configuration))
        {
            return DemoTokenGuardMessage;
        }

        return null;
    }

    private static bool IsDemoToken(string token) =>
        token.Contains("change-me", StringComparison.OrdinalIgnoreCase)
        || token.StartsWith("demo-", StringComparison.OrdinalIgnoreCase);

    private static bool IsDemoTokenConfigurationAllowed(MinimalScimOptions options, IConfiguration configuration)
    {
        if (options.TrustForwardedHeaders)
        {
            return false;
        }

        // Any Kestrel endpoint configuration can override Urls (for example to 0.0.0.0), so fail closed.
        if (configuration.GetSection("Kestrel:Endpoints").GetChildren().Any()
            || !string.IsNullOrWhiteSpace(configuration["Kestrel:Endpoints"]))
        {
            return false;
        }

        // HTTP_PORTS/HTTPS_PORTS are used by the host when no explicit URL is configured.
        foreach (var key in PortConfigurationKeys)
        {
            if (!string.IsNullOrWhiteSpace(configuration[key]))
            {
                return false;
            }
        }

        return HasOnlyExplicitLoopbackUrls(configuration);
    }

    private static bool HasOnlyExplicitLoopbackUrls(IConfiguration configuration)
    {
        var urlCount = 0;
        foreach (var key in UrlConfigurationKeys)
        {
            var value = configuration[key];
            if (string.IsNullOrWhiteSpace(value))
            {
                continue;
            }

            foreach (var segment in value.Split(';'))
            {
                var url = segment.Trim();
                if (url.Length == 0 || !IsLoopbackUrl(url))
                {
                    return false;
                }

                urlCount++;
            }
        }

        // Fail closed when no explicit URL is configured; do not assume Kestrel's loopback default.
        return urlCount > 0;
    }

    private static bool IsLoopbackUrl(string url)
    {
        var schemeIndex = url.IndexOf("://", StringComparison.Ordinal);
        if (schemeIndex < 0)
        {
            return false;
        }

        var rest = url[(schemeIndex + 3)..];
        var slashIndex = rest.IndexOfAny(['/', '?', '#']);
        var authority = slashIndex >= 0 ? rest[..slashIndex] : rest;
        if (authority.Length == 0)
        {
            return false;
        }

        var atIndex = authority.LastIndexOf('@');
        if (atIndex >= 0)
        {
            authority = authority[(atIndex + 1)..];
        }

        string host;
        if (authority.StartsWith('['))
        {
            var closeIndex = authority.IndexOf(']');
            if (closeIndex < 0)
            {
                return false;
            }

            host = authority[1..closeIndex];
        }
        else
        {
            var colonIndex = authority.LastIndexOf(':');
            host = colonIndex >= 0 ? authority[..colonIndex] : authority;
        }

        return host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
            || host == "127.0.0.1"
            || host == "::1";
    }
}
