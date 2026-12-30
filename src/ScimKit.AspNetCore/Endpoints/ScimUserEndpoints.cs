using ScimKit.Filter;
using ScimKit.Projection;

namespace ScimKit.AspNetCore;

internal static class ScimUserEndpoints
{
    public static void Map(RouteGroupBuilder group)
    {
        group.MapGet("/Users", (RequestDelegate)(http => ScimRequestExecutor.ExecuteAsync(http, "Users", ListAsync)));
        group.MapPost("/Users", (RequestDelegate)(http => ScimRequestExecutor.ExecuteAsync(http, "Users", CreateAsync)));
        group.MapGet("/Users/{id}", (RequestDelegate)(http => ScimRequestExecutor.ExecuteAsync(http, "Users", GetAsync)));
        group.MapPut("/Users/{id}", (RequestDelegate)(http => ScimRequestExecutor.ExecuteAsync(http, "Users", ReplaceAsync)));
        group.MapPatch("/Users/{id}", (RequestDelegate)(http => ScimRequestExecutor.ExecuteAsync(http, "Users", PatchAsync)));
        group.MapDelete("/Users/{id}", (RequestDelegate)(http => ScimRequestExecutor.ExecuteAsync(http, "Users", DeleteAsync)));
    }

    private static async Task ListAsync(HttpContext http, ScimKitOptions options)
    {
        var users = http.RequestServices.GetRequiredService<ScimUserService>();
        var parsed = ScimQueryParameters.Parse(http.Request.Query, options);
        http.GetTelemetryScope()?.SetFilterComplexity(ScimFilterMetrics.CountNodes(parsed.Filter));
        var list = await users.ListAsync(http.GetTenantContext(), parsed, ScimResourceLocation.GetBaseUri(http, options), http.RequestAborted);
        await ScimHttpResults.UserList(list).ExecuteAsync(http);
    }

    private static async Task CreateAsync(HttpContext http, ScimKitOptions options)
    {
        var users = http.RequestServices.GetRequiredService<ScimUserService>();
        var bytes = await ScimRequestReader.ReadBytesAsync(http, options, http.RequestAborted);
        var input = ScimJson.DeserializeUser(bytes);
        var created = await users.CreateAsync(http.GetTenantContext(), input, ScimResourceLocation.GetBaseUri(http, options), http.RequestAborted);
        var projected = ProjectUser(http, created);
        await ScimHttpResults.User(projected, StatusCodes.Status201Created, created.Meta?.Version, created.Meta?.Location).ExecuteAsync(http);
    }

    private static async Task GetAsync(HttpContext http, ScimKitOptions options)
    {
        var users = http.RequestServices.GetRequiredService<ScimUserService>();
        var id = GetRouteId(http);
        var user = await users.GetAsync(http.GetTenantContext(), id, ScimResourceLocation.GetBaseUri(http, options), http.RequestAborted);
        if (ScimPreconditions.IsNotModified(http.Request, user.Meta?.Version))
        {
            await ScimHttpResults.NotModified(user.Meta!.Version!).ExecuteAsync(http);
            return;
        }

        await ScimHttpResults.User(ProjectUser(http, user), StatusCodes.Status200OK, user.Meta?.Version).ExecuteAsync(http);
    }

    private static async Task ReplaceAsync(HttpContext http, ScimKitOptions options)
    {
        var users = http.RequestServices.GetRequiredService<ScimUserService>();
        var id = GetRouteId(http);
        var bytes = await ScimRequestReader.ReadBytesAsync(http, options, http.RequestAborted);
        var input = ScimJson.DeserializeUser(bytes);
        var replaced = await users.ReplaceAsync(
            http.GetTenantContext(),
            id,
            input,
            ScimPreconditions.FromIfMatch(http.Request),
            ScimResourceLocation.GetBaseUri(http, options),
            http.RequestAborted);
        await ScimHttpResults.User(ProjectUser(http, replaced), StatusCodes.Status200OK, replaced.Meta?.Version).ExecuteAsync(http);
    }

    private static async Task PatchAsync(HttpContext http, ScimKitOptions options)
    {
        var users = http.RequestServices.GetRequiredService<ScimUserService>();
        var id = GetRouteId(http);
        var bytes = await ScimRequestReader.ReadBytesAsync(http, options, http.RequestAborted);
        var patch = ScimJson.DeserializePatchRequest(bytes);
        http.GetTelemetryScope()?.SetPatchOperationCount(patch.Operations?.Count ?? 0);
        var patched = await users.PatchAsync(
            http.GetTenantContext(),
            id,
            patch,
            ScimPreconditions.FromIfMatch(http.Request),
            ScimResourceLocation.GetBaseUri(http, options),
            http.RequestAborted);
        await ScimHttpResults.User(ProjectUser(http, patched), StatusCodes.Status200OK, patched.Meta?.Version).ExecuteAsync(http);
    }

    private static ScimUser ProjectUser(HttpContext http, ScimUser user)
    {
        var selection = ScimQueryParameters.ParseProjection(http.Request.Query);
        return ScimAttributeProjection.Apply(
            user,
            selection.Attributes.Count > 0 ? selection.Attributes : null,
            selection.ExcludedAttributes.Count > 0 ? selection.ExcludedAttributes : null);
    }

    private static async Task DeleteAsync(HttpContext http, ScimKitOptions options)
    {
        var users = http.RequestServices.GetRequiredService<ScimUserService>();
        var id = GetRouteId(http);
        await users.DeleteAsync(http.GetTenantContext(), id, ScimPreconditions.FromIfMatch(http.Request), http.RequestAborted);
        await ScimHttpResults.NoContent().ExecuteAsync(http);
    }

    private static string GetRouteId(HttpContext http) =>
        http.Request.RouteValues.TryGetValue("id", out var value) && value is string id && id.Length > 0
            ? id
            : throw new ScimNotFoundException();
}
