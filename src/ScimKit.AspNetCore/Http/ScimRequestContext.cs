using Microsoft.AspNetCore.Http;

namespace ScimKit.AspNetCore;

internal sealed record ScimBasePathMetadata(string BasePath);

public static class ScimRequestTenant
{
    public static ScimTenant? TryGetTenant(this HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.Items.TryGetValue(ScimAuthenticationDefaults.TenantItemKey, out var value) ? value as ScimTenant : null;
    }

    public static ScimTenant GetTenant(this HttpContext context) =>
        context.TryGetTenant() ?? throw new InvalidOperationException("No authenticated SCIM tenant is associated with this request.");

    public static ScimTenantContext GetTenantContext(this HttpContext context) => new(context.GetTenant().Id);

    internal static ScimTelemetryScope? GetTelemetryScope(this HttpContext context) =>
        context.Items.TryGetValue(ScimTelemetryScope.HttpContextKey, out var value) ? value as ScimTelemetryScope : null;
}

public static class ScimResourceLocation
{
    public static string GetBaseUri(HttpContext context, ScimKitOptions options)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(options);
        var request = context.Request;
        var scheme = string.IsNullOrEmpty(request.Scheme) ? "http" : request.Scheme;
        var host = request.Host.HasValue ? request.Host.Value : "localhost";
        var pathBase = request.PathBase.HasValue ? request.PathBase.Value!.TrimEnd('/') : string.Empty;
        var basePath = context.GetEndpoint()?.Metadata.GetMetadata<ScimBasePathMetadata>()?.BasePath ?? options.BasePath;
        basePath = string.IsNullOrEmpty(basePath) ? string.Empty : basePath;
        return $"{scheme}://{host}{pathBase}{basePath}";
    }

    public static string ResourceUri(HttpContext context, ScimKitOptions options, string resourceType, string id) =>
        $"{GetBaseUri(context, options)}/{resourceType}/{Uri.EscapeDataString(id)}";
}
