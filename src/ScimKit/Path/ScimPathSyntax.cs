namespace ScimKit.Path;

/// <summary>Shared syntax helpers for SCIM attribute paths (filters and PATCH paths).</summary>
internal static class ScimPathSyntax
{
    private static readonly string[] KnownSchemas =
    [
        ScimSchemas.EnterpriseUser,
        ScimSchemas.User,
        ScimSchemas.Group,
    ];

    public static bool TryParsePath(
        ReadOnlySpan<char> token,
        bool allowSchemaOnly,
        out string? schemaUri,
        out string? attribute,
        out string? subAttribute)
    {
        schemaUri = null;
        attribute = null;
        subAttribute = null;
        if (token.IsEmpty)
        {
            return false;
        }

        var remainder = token;
        foreach (var known in KnownSchemas)
        {
            if (token.Equals(known, StringComparison.OrdinalIgnoreCase))
            {
                if (!allowSchemaOnly)
                {
                    return false;
                }

                schemaUri = known;
                return true;
            }

            if (token.Length > known.Length && token.StartsWith(known, StringComparison.OrdinalIgnoreCase) && token[known.Length] == ':')
            {
                schemaUri = known;
                remainder = token[(known.Length + 1)..];
                break;
            }
        }

        if (schemaUri is null)
        {
            var lastColon = token.LastIndexOf(':');
            if (lastColon >= 0)
            {
                var schemaSpan = token[..lastColon];
                if (!IsSchemaUrn(schemaSpan))
                {
                    return false;
                }

                schemaUri = schemaSpan.ToString();
                remainder = token[(lastColon + 1)..];
                if (remainder.IsEmpty)
                {
                    return false;
                }
            }
        }
        else if (remainder.IsEmpty)
        {
            return false;
        }

        var dot = remainder.IndexOf('.');
        if (dot >= 0)
        {
            var attrSpan = remainder[..dot];
            var subSpan = remainder[(dot + 1)..];
            if (!IsAttributeName(attrSpan) || !IsAttributeName(subSpan))
            {
                return false;
            }

            attribute = attrSpan.ToString();
            subAttribute = subSpan.ToString();
            return true;
        }

        if (!IsAttributeName(remainder))
        {
            return false;
        }

        attribute = remainder.ToString();
        return true;
    }

    public static bool IsPathChar(char c) =>
        char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '$' or ':' or '.';

    public static bool IsAttributeName(ReadOnlySpan<char> value)
    {
        if (value.IsEmpty || !char.IsAsciiLetter(value[0]))
        {
            return false;
        }

        for (var i = 1; i < value.Length; i++)
        {
            var c = value[i];
            if (!char.IsAsciiLetterOrDigit(c) && c is not '-' and not '_' and not '$')
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsSchemaUrn(ReadOnlySpan<char> value)
    {
        if (value.IsEmpty || !char.IsAsciiLetter(value[0]))
        {
            return false;
        }

        var hasColon = false;
        foreach (var c in value)
        {
            if (c == ':')
            {
                hasColon = true;
            }
            else if (!char.IsAsciiLetterOrDigit(c) && c is not '-' and not '_' and not '.' and not '$')
            {
                return false;
            }
        }

        return hasColon;
    }
}
