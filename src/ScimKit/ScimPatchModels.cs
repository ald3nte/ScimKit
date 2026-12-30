using System.Text.Json;
using System.Text.Json.Serialization;

namespace ScimKit;

/// <summary>RFC 7644 §3.5.2 PATCH request envelope.</summary>
public sealed class ScimPatchRequest
{
    [JsonPropertyName("schemas")]
    public List<string> Schemas { get; set; } = [];

    [JsonPropertyName("Operations")]
    public List<ScimPatchOperation> Operations { get; set; } = [];
}

/// <summary>Single PATCH operation. <see cref="Value"/> is omitted when null (e.g. remove).</summary>
public sealed class ScimPatchOperation
{
    [JsonPropertyName("op")]
    public string Op { get; set; } = string.Empty;

    [JsonPropertyName("path")]
    public string? Path { get; set; }

    [JsonPropertyName("value")]
    public JsonElement? Value { get; set; }
}
