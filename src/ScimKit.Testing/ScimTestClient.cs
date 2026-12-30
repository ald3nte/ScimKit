using System.Net.Http.Headers;
using System.Text;
using ScimKit;

namespace ScimKit.Testing;

public sealed class ScimResponse<T>
{
    public required int StatusCode { get; init; }

    public T? Resource { get; init; }

    public ScimError? Error { get; init; }

    public string? ETag { get; init; }

    public string? Location { get; init; }

    public string? RawBody { get; init; }

    public string? ContentType { get; init; }

    public bool IsSuccessStatusCode => StatusCode is >= 200 and < 300;
}

/// <summary>Typed SCIM HTTP client used by tests and scenario harnesses. Never throws for 4xx/5xx responses.</summary>
public sealed class ScimTestClient
{
    private readonly HttpClient _http;

    public ScimTestClient(HttpClient httpClient, string tenantId, string token, string basePath = "/scim/v2")
    {
        ArgumentNullException.ThrowIfNull(httpClient);
        _http = httpClient;
        _http.BaseAddress ??= new Uri("http://localhost");
        TenantId = tenantId;
        Token = token;
        BasePath = string.IsNullOrEmpty(basePath) ? string.Empty : "/" + basePath.Trim('/');
        _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
    }

    public string TenantId { get; }

    public string Token { get; }

    public string BasePath { get; }

    public static string BuildQuery(
        string? filter = null,
        int? startIndex = null,
        int? count = null,
        string? sortBy = null,
        string? sortOrder = null,
        string? attributes = null,
        string? excludedAttributes = null)
    {
        var parts = new List<string>();
        Add(parts, "filter", filter);
        Add(parts, "startIndex", startIndex?.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Add(parts, "count", count?.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Add(parts, "sortBy", sortBy);
        Add(parts, "sortOrder", sortOrder);
        Add(parts, "attributes", attributes);
        Add(parts, "excludedAttributes", excludedAttributes);
        return parts.Count == 0 ? string.Empty : "?" + string.Join("&", parts);

        static void Add(List<string> parts, string name, string? value)
        {
            if (value is not null)
            {
                parts.Add($"{name}={Uri.EscapeDataString(value)}");
            }
        }
    }

    public Task<HttpResponseMessage> SendRawAsync(
        HttpMethod method,
        string relativePath,
        string? jsonBody = null,
        string? contentType = "application/scim+json",
        string? ifMatch = null,
        string? ifNoneMatch = null,
        string? bearerToken = null,
        string? accept = null,
        CancellationToken ct = default)
    {
        var request = new HttpRequestMessage(method, BuildPath(relativePath));
        if (jsonBody is not null)
        {
            if (contentType is null)
            {
                request.Content = new ByteArrayContent(Encoding.UTF8.GetBytes(jsonBody));
            }
            else
            {
                var content = new StringContent(jsonBody, Encoding.UTF8);
                if (MediaTypeHeaderValue.TryParse(contentType, out var parsed))
                {
                    content.Headers.ContentType = parsed;
                }
                else
                {
                    content.Headers.TryAddWithoutValidation("Content-Type", contentType);
                }

                request.Content = content;
            }
        }

        if (ifMatch is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        }

        if (ifNoneMatch is not null)
        {
            request.Headers.TryAddWithoutValidation("If-None-Match", ifNoneMatch);
        }

        if (bearerToken is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearerToken);
        }

        if (accept is not null)
        {
            request.Headers.TryAddWithoutValidation("Accept", accept);
        }

        return _http.SendAsync(request, ct);
    }

    public async Task<ScimResponse<ScimUser>> CreateUserAsync(ScimUser user, CancellationToken ct = default) =>
        await CreateUserRawAsync(Encoding.UTF8.GetString(ScimJson.SerializeUser(user)), ct);

    public Task<ScimResponse<ScimUser>> CreateUserRawAsync(string json, CancellationToken ct = default) =>
        SendUserAsync(HttpMethod.Post, "/Users", json, contentType: "application/scim+json", ct: ct);

    public Task<ScimResponse<ScimUser>> GetUserAsync(string id, string? query = null, string? ifNoneMatch = null, CancellationToken ct = default) =>
        SendUserAsync(HttpMethod.Get, $"/Users/{Uri.EscapeDataString(id)}{query}", null, ifNoneMatch: ifNoneMatch, ct: ct);

    public async Task<ScimResponse<ScimListResponse<ScimUser>>> ListUsersAsync(string? query = null, CancellationToken ct = default) =>
        await SendListAsync(HttpMethod.Get, $"/Users{query}", ScimJson.DeserializeUserList, ct);

    public Task<ScimResponse<ScimUser>> ReplaceUserAsync(string id, ScimUser user, string? ifMatch = null, CancellationToken ct = default) =>
        SendUserAsync(HttpMethod.Put, $"/Users/{Uri.EscapeDataString(id)}", Encoding.UTF8.GetString(ScimJson.SerializeUser(user)), ifMatch: ifMatch, ct: ct);

    public Task<ScimResponse<ScimUser>> PatchUserAsync(string id, IEnumerable<ScimPatchOperation> operations, string? ifMatch = null, CancellationToken ct = default)
    {
        var request = new ScimPatchRequest { Schemas = [ScimSchemas.PatchOp], Operations = operations.ToList() };
        return PatchUserRawAsync(id, Encoding.UTF8.GetString(ScimJson.SerializePatchRequest(request)), ifMatch, ct);
    }

    public Task<ScimResponse<ScimUser>> PatchUserRawAsync(string id, string json, string? ifMatch = null, CancellationToken ct = default) =>
        SendUserAsync(HttpMethod.Patch, $"/Users/{Uri.EscapeDataString(id)}", json, ifMatch: ifMatch, ct: ct);

    public async Task<ScimResponse<object>> DeleteUserAsync(string id, string? ifMatch = null, CancellationToken ct = default) =>
        await SendObjectAsync(HttpMethod.Delete, $"/Users/{Uri.EscapeDataString(id)}", null, ifMatch: ifMatch, ct: ct);

    public async Task<ScimResponse<ScimGroup>> CreateGroupAsync(ScimGroup group, CancellationToken ct = default) =>
        await CreateGroupRawAsync(Encoding.UTF8.GetString(ScimJson.SerializeGroup(group)), ct);

    public Task<ScimResponse<ScimGroup>> CreateGroupRawAsync(string json, CancellationToken ct = default) =>
        SendGroupAsync(HttpMethod.Post, "/Groups", json, ct: ct);

    public Task<ScimResponse<ScimGroup>> GetGroupAsync(string id, string? query = null, string? ifNoneMatch = null, CancellationToken ct = default) =>
        SendGroupAsync(HttpMethod.Get, $"/Groups/{Uri.EscapeDataString(id)}{query}", null, ifNoneMatch: ifNoneMatch, ct: ct);

    public async Task<ScimResponse<ScimListResponse<ScimGroup>>> ListGroupsAsync(string? query = null, CancellationToken ct = default) =>
        await SendListAsync(HttpMethod.Get, $"/Groups{query}", ScimJson.DeserializeGroupList, ct);

    public Task<ScimResponse<ScimGroup>> ReplaceGroupAsync(string id, ScimGroup group, string? ifMatch = null, CancellationToken ct = default) =>
        SendGroupAsync(HttpMethod.Put, $"/Groups/{Uri.EscapeDataString(id)}", Encoding.UTF8.GetString(ScimJson.SerializeGroup(group)), ifMatch: ifMatch, ct: ct);

    public Task<ScimResponse<ScimGroup>> PatchGroupAsync(string id, IEnumerable<ScimPatchOperation> operations, string? ifMatch = null, CancellationToken ct = default)
    {
        var request = new ScimPatchRequest { Schemas = [ScimSchemas.PatchOp], Operations = operations.ToList() };
        return PatchGroupRawAsync(id, Encoding.UTF8.GetString(ScimJson.SerializePatchRequest(request)), ifMatch, ct);
    }

    public Task<ScimResponse<ScimGroup>> PatchGroupRawAsync(string id, string json, string? ifMatch = null, CancellationToken ct = default) =>
        SendGroupAsync(HttpMethod.Patch, $"/Groups/{Uri.EscapeDataString(id)}", json, ifMatch: ifMatch, ct: ct);

    public async Task<ScimResponse<object>> DeleteGroupAsync(string id, string? ifMatch = null, CancellationToken ct = default) =>
        await SendObjectAsync(HttpMethod.Delete, $"/Groups/{Uri.EscapeDataString(id)}", null, ifMatch: ifMatch, ct: ct);

    private string BuildPath(string relativePath) => BasePath + (relativePath.StartsWith('/') ? relativePath : "/" + relativePath);

    private async Task<ScimResponse<ScimUser>> SendUserAsync(HttpMethod method, string path, string? body, string? contentType = "application/scim+json", string? ifMatch = null, string? ifNoneMatch = null, CancellationToken ct = default) =>
        await SendTypedAsync(method, path, body, contentType, ifMatch, ifNoneMatch, ScimJson.DeserializeUser, ct);

    private async Task<ScimResponse<ScimGroup>> SendGroupAsync(HttpMethod method, string path, string? body, string? contentType = "application/scim+json", string? ifMatch = null, string? ifNoneMatch = null, CancellationToken ct = default) =>
        await SendTypedAsync(method, path, body, contentType, ifMatch, ifNoneMatch, ScimJson.DeserializeGroup, ct);

    private async Task<ScimResponse<T>> SendTypedAsync<T>(HttpMethod method, string path, string? body, string? contentType, string? ifMatch, string? ifNoneMatch, Func<ReadOnlySpan<byte>, T> deserializer, CancellationToken ct)
    {
        using var response = await SendRawAsync(method, path, body, contentType, ifMatch, ifNoneMatch, ct: ct);
        var bytes = await response.Content.ReadAsByteArrayAsync(ct);
        var raw = Encoding.UTF8.GetString(bytes);
        T? resource = default;
        ScimError? error = null;
        if (response.IsSuccessStatusCode)
        {
            if (bytes.Length > 0)
            {
                try
                {
                    resource = deserializer(bytes);
                }
                catch (System.Text.Json.JsonException)
                {
                    resource = default;
                }
            }
        }
        else
        {
            error = TryReadError(bytes);
        }

        return new ScimResponse<T>
        {
            StatusCode = (int)response.StatusCode,
            Resource = resource,
            Error = error,
            ETag = response.Headers.ETag?.ToString(),
            Location = response.Headers.Location?.ToString(),
            RawBody = raw,
            ContentType = response.Content.Headers.ContentType?.ToString(),
        };
    }

    private async Task<ScimResponse<ScimListResponse<T>>> SendListAsync<T>(HttpMethod method, string path, Func<ReadOnlySpan<byte>, ScimListResponse<T>> deserializer, CancellationToken ct = default)
    {
        using var response = await SendRawAsync(method, path, null, ct: ct);
        var bytes = await response.Content.ReadAsByteArrayAsync(ct);
        ScimListResponse<T>? resource = null;
        ScimError? error = null;
        if (response.IsSuccessStatusCode)
        {
            resource = deserializer(bytes);
        }
        else
        {
            error = TryReadError(bytes);
        }

        return new ScimResponse<ScimListResponse<T>>
        {
            StatusCode = (int)response.StatusCode,
            Resource = resource,
            Error = error,
            RawBody = Encoding.UTF8.GetString(bytes),
            ContentType = response.Content.Headers.ContentType?.ToString(),
        };
    }

    private async Task<ScimResponse<object>> SendObjectAsync(HttpMethod method, string path, string? body, string? contentType = "application/scim+json", string? ifMatch = null, CancellationToken ct = default)
    {
        using var response = await SendRawAsync(method, path, body, contentType, ifMatch: ifMatch, ct: ct);
        var bytes = await response.Content.ReadAsByteArrayAsync(ct);
        return new ScimResponse<object>
        {
            StatusCode = (int)response.StatusCode,
            Error = response.IsSuccessStatusCode ? null : TryReadError(bytes),
            RawBody = Encoding.UTF8.GetString(bytes),
            ETag = response.Headers.ETag?.ToString(),
            Location = response.Headers.Location?.ToString(),
            ContentType = response.Content.Headers.ContentType?.ToString(),
        };
    }

    private static ScimError? TryReadError(byte[] bytes)
    {
        if (bytes.Length == 0)
        {
            return null;
        }

        try
        {
            return ScimJson.DeserializeError(bytes);
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }
    }
}
