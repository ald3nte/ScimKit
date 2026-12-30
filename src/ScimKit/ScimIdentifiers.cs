using System.Globalization;

namespace ScimKit;

/// <summary>Server-assigned opaque resource identifier generator.</summary>
public static class ScimId
{
    public static string New() => Guid.NewGuid().ToString("N");
}

/// <summary>Weak ETag version generator used for <c>meta.version</c>.</summary>
public static class ScimVersion
{
    public static string New() => "W/\"" + Guid.NewGuid().ToString("N") + "\"";
}

/// <summary>Helpers for formatting SCIM dateTime values (UTC, ISO-8601 with Z suffix).</summary>
public static class ScimDate
{
    public const string Format = "yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'";

    public static string ToJson(DateTimeOffset value) =>
        value.ToUniversalTime().ToString(Format, CultureInfo.InvariantCulture);

    public static bool TryParse(string? value, out DateTimeOffset result)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            result = default;
            return false;
        }

        return DateTimeOffset.TryParse(
            value,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
            out result);
    }
}
