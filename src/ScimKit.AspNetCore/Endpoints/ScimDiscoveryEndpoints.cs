namespace ScimKit.AspNetCore;

internal static class ScimDiscoveryEndpoints
{
    private static readonly string[] BulkMethods = ["GET", "POST", "PUT", "PATCH", "DELETE"];
    private static readonly string[] CatchAllMethods = ["GET", "POST", "PUT", "PATCH", "DELETE", "HEAD", "OPTIONS"];

    public static void Map(RouteGroupBuilder group)
    {
        group.MapGet("/ServiceProviderConfig", (RequestDelegate)(http => ScimRequestExecutor.ExecuteAsync(http, "ServiceProviderConfig", GetServiceProviderConfig)));
        group.MapGet("/ResourceTypes", (RequestDelegate)(http => ScimRequestExecutor.ExecuteAsync(http, "ResourceTypes", GetResourceTypes)));
        group.MapGet("/ResourceTypes/{id}", (RequestDelegate)(http => ScimRequestExecutor.ExecuteAsync(http, "ResourceTypes", GetResourceType)));
        group.MapGet("/Schemas", (RequestDelegate)(http => ScimRequestExecutor.ExecuteAsync(http, "Schemas", GetSchemas)));
        group.MapGet("/Schemas/{id}", (RequestDelegate)(http => ScimRequestExecutor.ExecuteAsync(http, "Schemas", GetSchema)));
        group.MapMethods("/Bulk", BulkMethods, (RequestDelegate)(http => ScimRequestExecutor.ExecuteAsync(http, "Bulk", BulkAsync)));
        group.MapMethods("/{**path}", CatchAllMethods, (RequestDelegate)(http => ScimRequestExecutor.ExecuteAsync(http, "Unknown", NotFoundAsync)));
    }

    private static async Task GetServiceProviderConfig(HttpContext http, ScimKitOptions options)
    {
        var baseUri = ScimResourceLocation.GetBaseUri(http, options);
        await ScimHttpResults.Raw(ScimDiscoveryDocuments.ServiceProviderConfig(baseUri, options.MaxPageSize)).ExecuteAsync(http);
    }

    private static async Task GetResourceTypes(HttpContext http, ScimKitOptions options)
    {
        var baseUri = ScimResourceLocation.GetBaseUri(http, options);
        await ScimHttpResults.Raw(ScimDiscoveryDocuments.ResourceTypes(baseUri)).ExecuteAsync(http);
    }

    private static async Task GetResourceType(HttpContext http, ScimKitOptions options)
    {
        var id = GetRouteId(http);
        var bytes = ScimDiscoveryDocuments.ResourceType(ScimResourceLocation.GetBaseUri(http, options), id)
            ?? throw new ScimNotFoundException("Resource type not found.");
        await ScimHttpResults.Raw(bytes).ExecuteAsync(http);
    }

    private static async Task GetSchemas(HttpContext http, ScimKitOptions options)
    {
        var baseUri = ScimResourceLocation.GetBaseUri(http, options);
        await ScimHttpResults.Raw(ScimDiscoveryDocuments.Schemas(baseUri)).ExecuteAsync(http);
    }

    private static async Task GetSchema(HttpContext http, ScimKitOptions options)
    {
        var id = GetRouteId(http);
        var bytes = ScimDiscoveryDocuments.Schema(ScimResourceLocation.GetBaseUri(http, options), id)
            ?? throw new ScimNotFoundException("Schema not found.");
        await ScimHttpResults.Raw(bytes).ExecuteAsync(http);
    }

    private static Task BulkAsync(HttpContext http, ScimKitOptions options) => throw new ScimNotImplementedException("Bulk operations are not supported.");

    private static Task NotFoundAsync(HttpContext http, ScimKitOptions options) => throw new ScimNotFoundException("Endpoint not found.");

    private static string GetRouteId(HttpContext http) =>
        http.Request.RouteValues.TryGetValue("id", out var value) && value is string id && id.Length > 0
            ? id
            : throw new ScimNotFoundException();
}
