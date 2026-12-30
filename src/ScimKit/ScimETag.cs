using System.Text;

namespace ScimKit;

/// <summary>
/// SCIM ETag helpers. SCIM versions are weak ETags (W/"..."); in line with RFC 7644 examples
/// and common SCIM providers, If-Match comparison ignores the W/ prefix and quotes.
/// </summary>
public static class ScimETag
{
    public static string Normalize(string? tag)
    {
        if (string.IsNullOrWhiteSpace(tag))
        {
            return string.Empty;
        }

        var value = tag.Trim();
        if (value.StartsWith("W/", StringComparison.OrdinalIgnoreCase))
        {
            value = value[2..].TrimStart();
        }

        if (value.Length >= 2 && value[0] == '"' && value[^1] == '"')
        {
            value = value[1..^1];
        }

        return value;
    }

    /// <summary>Evaluates an If-Match / If-None-Match header against the current resource version. Missing or blank header returns false.</summary>
    public static bool Matches(string? header, string? currentVersion)
    {
        if (string.IsNullOrWhiteSpace(header) || string.IsNullOrWhiteSpace(currentVersion))
        {
            return false;
        }

        var expected = Normalize(currentVersion);
        if (expected.Length == 0)
        {
            return false;
        }

        foreach (var candidate in SplitTags(header))
        {
            var trimmed = candidate.Trim();
            if (trimmed.Length == 0)
            {
                continue;
            }

            if (trimmed == "*")
            {
                return true;
            }

            if (string.Equals(Normalize(trimmed), expected, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static IEnumerable<string> SplitTags(string header)
    {
        var start = 0;
        var inQuotes = false;
        for (var i = 0; i < header.Length; i++)
        {
            var c = header[i];
            if (c == '"')
            {
                inQuotes = !inQuotes;
            }
            else if (c == ',' && !inQuotes)
            {
                yield return header[start..i];
                start = i + 1;
            }
        }

        yield return header[start..];
    }
}
