using ScimKit.Filter;
using ScimKit.Path;

namespace ScimKit.Patch;

/// <summary>Parses RFC 7644 PATCH <c>path</c> values: attrPath, valuePath with optional subAttr, and schema-only extension URNs.</summary>
public static class ScimPatchPathParser
{
    public const int MaxPathLength = 512;

    public static ScimPatchPath Parse(string? path, ScimFilterLimits? limits = null)
    {
        limits ??= ScimFilterLimits.Default;
        if (string.IsNullOrWhiteSpace(path))
        {
            throw Invalid("PATCH path must not be empty.");
        }

        if (path.Length > MaxPathLength)
        {
            throw new ScimInvalidValueException($"PATCH path exceeds the maximum length of {MaxPathLength} characters.");
        }

        var input = path.AsSpan().Trim();
        var position = 0;
        while (position < input.Length && ScimPathSyntax.IsPathChar(input[position]))
        {
            position++;
        }

        if (position == 0)
        {
            throw Invalid("Invalid PATCH path.");
        }

        if (!ScimPathSyntax.TryParsePath(input[..position], allowSchemaOnly: true, out var schema, out var attribute, out var subAttribute))
        {
            throw Invalid("Invalid PATCH path.");
        }

        ScimFilterNode? valueFilter = null;
        if (position < input.Length && input[position] == '[')
        {
            if (attribute is null || subAttribute is not null)
            {
                throw Invalid("Invalid PATCH path.");
            }

            var close = FindMatchingBracket(input, position);
            if (close < 0)
            {
                throw Invalid("Unterminated value filter in PATCH path.");
            }

            var inner = input[(position + 1)..close];
            try
            {
                valueFilter = ScimFilterParser.Parse(inner, limits);
            }
            catch (ScimInvalidFilterException)
            {
                throw Invalid("Invalid value filter in PATCH path.");
            }

            position = close + 1;
            if (position < input.Length && input[position] == '.')
            {
                position++;
                var subStart = position;
                while (position < input.Length && (char.IsAsciiLetterOrDigit(input[position]) || input[position] is '-' or '_' or '$'))
                {
                    position++;
                }

                var subSpan = input[subStart..position];
                if (!ScimPathSyntax.IsAttributeName(subSpan))
                {
                    throw Invalid("Invalid sub-attribute in PATCH path.");
                }

                subAttribute = subSpan.ToString();
            }
        }

        if (position != input.Length)
        {
            throw Invalid("Invalid PATCH path.");
        }

        return new ScimPatchPath(schema, attribute, subAttribute, valueFilter);
    }

    private static int FindMatchingBracket(ReadOnlySpan<char> input, int openIndex)
    {
        var depth = 0;
        var inQuotes = false;
        for (var i = openIndex; i < input.Length; i++)
        {
            var c = input[i];
            if (inQuotes)
            {
                if (c == '\\')
                {
                    i++;
                    continue;
                }

                if (c == '"')
                {
                    inQuotes = false;
                }

                continue;
            }

            if (c == '"')
            {
                inQuotes = true;
            }
            else if (c == '[')
            {
                depth++;
            }
            else if (c == ']')
            {
                depth--;
                if (depth == 0)
                {
                    return i;
                }

                if (depth < 0)
                {
                    return -1;
                }
            }
        }

        return -1;
    }

    private static ScimInvalidPathException Invalid(string detail) => new(detail);
}
