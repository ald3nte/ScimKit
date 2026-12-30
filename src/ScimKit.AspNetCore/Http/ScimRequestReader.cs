using System.Net.Http.Headers;

namespace ScimKit.AspNetCore;

public static class ScimRequestReader
{
    private const string ScimMediaType = "application/scim+json";
    private const string JsonMediaType = "application/json";

    public static bool IsSupportedContentType(string? contentType)
    {
        if (string.IsNullOrWhiteSpace(contentType) || !MediaTypeHeaderValue.TryParse(contentType, out var parsed) || parsed.MediaType is null)
        {
            return false;
        }

        return parsed.MediaType.Equals(ScimMediaType, StringComparison.OrdinalIgnoreCase)
            || parsed.MediaType.Equals(JsonMediaType, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Reads the request body enforcing content type, size limit and non-empty body rules.</summary>
    public static async ValueTask<byte[]> ReadBytesAsync(HttpContext context, ScimKitOptions options, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(options);
        var request = context.Request;
        if (!IsSupportedContentType(request.ContentType))
        {
            throw new ScimUnsupportedMediaTypeException();
        }

        if (request.ContentLength is { } contentLength && contentLength > options.MaxRequestBodyBytes)
        {
            throw new ScimPayloadTooLargeException($"Request body exceeds the maximum size of {options.MaxRequestBodyBytes} bytes.");
        }

        using var buffer = new MemoryStream();
        var chunk = new byte[16 * 1024];
        while (true)
        {
            var read = await request.Body.ReadAsync(chunk.AsMemory(0, chunk.Length), cancellationToken);
            if (read == 0)
            {
                break;
            }

            if (buffer.Length + read > options.MaxRequestBodyBytes)
            {
                throw new ScimPayloadTooLargeException($"Request body exceeds the maximum size of {options.MaxRequestBodyBytes} bytes.");
            }

            buffer.Write(chunk, 0, read);
        }

        if (buffer.Length == 0)
        {
            throw new ScimInvalidSyntaxException("Request body must not be empty.");
        }

        var bytes = buffer.ToArray();
        try
        {
            using var _ = System.Text.Json.JsonDocument.Parse(bytes, new System.Text.Json.JsonDocumentOptions { MaxDepth = options.MaxJsonDepth });
        }
        catch (System.Text.Json.JsonException)
        {
            throw new ScimInvalidSyntaxException("Request body is not valid JSON or exceeds the maximum nesting depth.");
        }

        return bytes;
    }
}
