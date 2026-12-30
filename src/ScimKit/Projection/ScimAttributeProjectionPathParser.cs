using ScimKit.Filter;
using ScimKit.Path;

namespace ScimKit.Projection;

/// <summary>Parses <c>attributes</c> / <c>excludedAttributes</c> tokens into attribute paths. Unknown or malformed tokens are ignored.</summary>
public static class ScimAttributeProjectionPathParser
{
    public static IReadOnlyList<ScimAttributePath> ParseList(IEnumerable<string>? values)
    {
        if (values is null)
        {
            return [];
        }

        var result = new List<ScimAttributePath>();
        foreach (var raw in values)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                continue;
            }

            foreach (var part in raw.Split(','))
            {
                var token = part.Trim();
                if (token.Length == 0)
                {
                    continue;
                }

                var path = ParseOne(token);
                if (path is not null)
                {
                    result.Add(path);
                }
            }
        }

        return result;
    }

    public static ScimAttributePath? ParseOne(string token)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return null;
        }

        var value = token.Trim();
        if (value.Equals(ScimSchemas.User, StringComparison.OrdinalIgnoreCase)) return ScimAttributePath.ForSchema(ScimSchemas.User);
        if (value.Equals(ScimSchemas.Group, StringComparison.OrdinalIgnoreCase)) return ScimAttributePath.ForSchema(ScimSchemas.Group);
        if (value.Equals(ScimSchemas.EnterpriseUser, StringComparison.OrdinalIgnoreCase)) return ScimAttributePath.ForSchema(ScimSchemas.EnterpriseUser);

        return ScimPathSyntax.TryParsePath(value, allowSchemaOnly: false, out var schema, out var attribute, out var subAttribute)
            ? new ScimAttributePath(schema, attribute!, subAttribute)
            : null;
    }
}
