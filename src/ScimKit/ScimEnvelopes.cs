using System.Text.Json;
using System.Text.Json.Serialization;

namespace ScimKit;

/// <summary>RFC 7644 §3.4.2 list response envelope.</summary>
public sealed class ScimListResponse<T>
{
    [JsonPropertyName("schemas")]
    public List<string> Schemas { get; set; } = [ScimSchemas.ListResponse];

    [JsonPropertyName("totalResults")]
    public int TotalResults { get; set; }

    [JsonPropertyName("startIndex")]
    public int StartIndex { get; set; } = 1;

    [JsonPropertyName("itemsPerPage")]
    public int ItemsPerPage { get; set; }

    [JsonPropertyName("Resources")]
    public List<T>? Resources { get; set; }
}

/// <summary>RFC 7644 §3.12 error response.</summary>
public sealed class ScimError
{
    [JsonPropertyName("schemas")]
    public List<string> Schemas { get; set; } = [ScimSchemas.Error];

    [JsonPropertyName("scimType")]
    public string? ScimType { get; set; }

    [JsonPropertyName("detail")]
    public string? Detail { get; set; }

    [JsonPropertyName("status")]
    public string Status { get; set; } = "500";

    public static ScimError FromException(ScimException exception) => new()
    {
        ScimType = exception.ScimType,
        Detail = exception.Detail,
        Status = exception.Status.ToString(System.Globalization.CultureInfo.InvariantCulture),
    };

    public static ScimError Create(int status, string? scimType, string? detail) => new()
    {
        ScimType = scimType,
        Detail = detail,
        Status = status.ToString(System.Globalization.CultureInfo.InvariantCulture),
    };
}
