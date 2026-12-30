using Microsoft.Net.Http.Headers;

namespace ScimKit.AspNetCore;

/// <summary>Serialized SCIM HTTP result with status code, headers and pre-serialized UTF-8 JSON body.</summary>
public sealed class ScimResult : IResult
{
    public ScimResult(byte[] body, int statusCode, string? etag = null, string? location = null, bool hasBody = true)
    {
        Body = body;
        StatusCode = statusCode;
        ETag = etag;
        Location = location;
        HasBody = hasBody;
    }

    public byte[] Body { get; }

    public int StatusCode { get; }

    public string? ETag { get; }

    public string? Location { get; }

    public bool HasBody { get; }

    public async Task ExecuteAsync(HttpContext httpContext)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        var response = httpContext.Response;
        response.StatusCode = StatusCode;
        if (ETag is not null)
        {
            response.Headers[HeaderNames.ETag] = ETag;
        }

        if (Location is not null)
        {
            response.Headers[HeaderNames.Location] = Location;
        }

        if (!HasBody)
        {
            return;
        }

        response.ContentType = ScimHttpResults.ContentType;
        response.ContentLength = Body.Length;
        await response.Body.WriteAsync(Body, httpContext.RequestAborted);
    }
}

public static class ScimHttpResults
{
    public const string ContentType = "application/scim+json; charset=utf-8";

    public static ScimResult Raw(byte[] body, int statusCode = StatusCodes.Status200OK, string? etag = null, string? location = null) =>
        new(body, statusCode, etag, location);

    public static ScimResult User(ScimUser user, int statusCode = StatusCodes.Status200OK, string? etag = null, string? location = null) =>
        new(ScimJson.SerializeUser(user), statusCode, etag, location);

    public static ScimResult Group(ScimGroup group, int statusCode = StatusCodes.Status200OK, string? etag = null, string? location = null) =>
        new(ScimJson.SerializeGroup(group), statusCode, etag, location);

    public static ScimResult UserList(ScimListResponse<ScimUser> list, int statusCode = StatusCodes.Status200OK) =>
        new(ScimJson.SerializeUserList(list), statusCode);

    public static ScimResult GroupList(ScimListResponse<ScimGroup> list, int statusCode = StatusCodes.Status200OK) =>
        new(ScimJson.SerializeGroupList(list), statusCode);

    public static ScimResult Error(ScimError error)
    {
        var status = int.TryParse(error.Status, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : StatusCodes.Status500InternalServerError;
        return new ScimResult(ScimJson.SerializeError(error), status);
    }

    public static ScimResult Error(ScimException exception) => Error(ScimError.FromException(exception));

    public static ScimResult NoContent() => new([], StatusCodes.Status204NoContent, hasBody: false);

    public static ScimResult NotModified(string etag) => new([], StatusCodes.Status304NotModified, etag, hasBody: false);
}
