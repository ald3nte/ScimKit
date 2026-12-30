using ScimKit.Filter;
using ScimKit.Projection;

namespace ScimKit.AspNetCore;

internal static class ScimGroupEndpoints
{
    public static void Map(RouteGroupBuilder group)
    {
        group.MapGet("/Groups", (RequestDelegate)(http => ScimRequestExecutor.ExecuteAsync(http, "Groups", ListAsync)));
        group.MapPost("/Groups", (RequestDelegate)(http => ScimRequestExecutor.ExecuteAsync(http, "Groups", CreateAsync)));
        group.MapGet("/Groups/{id}", (RequestDelegate)(http => ScimRequestExecutor.ExecuteAsync(http, "Groups", GetAsync)));
        group.MapPut("/Groups/{id}", (RequestDelegate)(http => ScimRequestExecutor.ExecuteAsync(http, "Groups", ReplaceAsync)));
        group.MapPatch("/Groups/{id}", (RequestDelegate)(http => ScimRequestExecutor.ExecuteAsync(http, "Groups", PatchAsync)));
        group.MapDelete("/Groups/{id}", (RequestDelegate)(http => ScimRequestExecutor.ExecuteAsync(http, "Groups", DeleteAsync)));
    }

    private static async Task ListAsync(HttpContext http, ScimKitOptions options)
    {
        var groups = http.RequestServices.GetRequiredService<ScimGroupService>();
        var parsed = ScimQueryParameters.Parse(http.Request.Query, options);
        http.GetTelemetryScope()?.SetFilterComplexity(ScimFilterMetrics.CountNodes(parsed.Filter));
        var list = await groups.ListAsync(http.GetTenantContext(), parsed, ScimResourceLocation.GetBaseUri(http, options), http.RequestAborted);
        await ScimHttpResults.GroupList(list).ExecuteAsync(http);
    }

    private static async Task CreateAsync(HttpContext http, ScimKitOptions options)
    {
        var groups = http.RequestServices.GetRequiredService<ScimGroupService>();
        var bytes = await ScimRequestReader.ReadBytesAsync(http, options, http.RequestAborted);
        var input = ScimJson.DeserializeGroup(bytes);
        var created = await groups.CreateAsync(http.GetTenantContext(), input, ScimResourceLocation.GetBaseUri(http, options), http.RequestAborted);
        await ScimHttpResults.Group(ProjectGroup(http, created), StatusCodes.Status201Created, created.Meta?.Version, created.Meta?.Location).ExecuteAsync(http);
    }

    private static async Task GetAsync(HttpContext http, ScimKitOptions options)
    {
        var groups = http.RequestServices.GetRequiredService<ScimGroupService>();
        var id = GetRouteId(http);
        var group = await groups.GetAsync(http.GetTenantContext(), id, ScimResourceLocation.GetBaseUri(http, options), http.RequestAborted);
        if (ScimPreconditions.IsNotModified(http.Request, group.Meta?.Version))
        {
            await ScimHttpResults.NotModified(group.Meta!.Version!).ExecuteAsync(http);
            return;
        }

        await ScimHttpResults.Group(ProjectGroup(http, group), StatusCodes.Status200OK, group.Meta?.Version).ExecuteAsync(http);
    }

    private static async Task ReplaceAsync(HttpContext http, ScimKitOptions options)
    {
        var groups = http.RequestServices.GetRequiredService<ScimGroupService>();
        var id = GetRouteId(http);
        var bytes = await ScimRequestReader.ReadBytesAsync(http, options, http.RequestAborted);
        var input = ScimJson.DeserializeGroup(bytes);
        var replaced = await groups.ReplaceAsync(
            http.GetTenantContext(),
            id,
            input,
            ScimPreconditions.FromIfMatch(http.Request),
            ScimResourceLocation.GetBaseUri(http, options),
            http.RequestAborted);
        await ScimHttpResults.Group(ProjectGroup(http, replaced), StatusCodes.Status200OK, replaced.Meta?.Version).ExecuteAsync(http);
    }

    private static async Task PatchAsync(HttpContext http, ScimKitOptions options)
    {
        var groups = http.RequestServices.GetRequiredService<ScimGroupService>();
        var id = GetRouteId(http);
        var bytes = await ScimRequestReader.ReadBytesAsync(http, options, http.RequestAborted);
        var patch = ScimJson.DeserializePatchRequest(bytes);
        http.GetTelemetryScope()?.SetPatchOperationCount(patch.Operations?.Count ?? 0);
        var patched = await groups.PatchAsync(
            http.GetTenantContext(),
            id,
            patch,
            ScimPreconditions.FromIfMatch(http.Request),
            ScimResourceLocation.GetBaseUri(http, options),
            http.RequestAborted);
        await ScimHttpResults.Group(ProjectGroup(http, patched), StatusCodes.Status200OK, patched.Meta?.Version).ExecuteAsync(http);
    }

    private static ScimGroup ProjectGroup(HttpContext http, ScimGroup group)
    {
        var selection = ScimQueryParameters.ParseProjection(http.Request.Query);
        return ScimAttributeProjection.Apply(
            group,
            selection.Attributes.Count > 0 ? selection.Attributes : null,
            selection.ExcludedAttributes.Count > 0 ? selection.ExcludedAttributes : null);
    }

    private static async Task DeleteAsync(HttpContext http, ScimKitOptions options)
    {
        var groups = http.RequestServices.GetRequiredService<ScimGroupService>();
        var id = GetRouteId(http);
        await groups.DeleteAsync(http.GetTenantContext(), id, ScimPreconditions.FromIfMatch(http.Request), http.RequestAborted);
        await ScimHttpResults.NoContent().ExecuteAsync(http);
    }

    private static string GetRouteId(HttpContext http) =>
        http.Request.RouteValues.TryGetValue("id", out var value) && value is string id && id.Length > 0
            ? id
            : throw new ScimNotFoundException();
}
