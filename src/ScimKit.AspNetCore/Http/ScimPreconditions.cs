namespace ScimKit.AspNetCore;

internal static class ScimPreconditions
{
    public static ScimVersionPrecondition FromIfMatch(HttpRequest request)
    {
        var header = request.Headers.IfMatch.ToString();
        if (string.IsNullOrWhiteSpace(header))
        {
            return ScimVersionPrecondition.None;
        }

        var trimmed = header.Trim();
        return trimmed == "*" ? ScimVersionPrecondition.Any : ScimVersionPrecondition.ForVersion(trimmed);
    }

    public static bool IsNotModified(HttpRequest request, string? currentVersion)
    {
        var header = request.Headers.IfNoneMatch.ToString();
        return !string.IsNullOrWhiteSpace(header) && ScimETag.Matches(header, currentVersion);
    }
}
