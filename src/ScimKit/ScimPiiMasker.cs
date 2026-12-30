namespace ScimKit;

/// <summary>Helpers for masking personally identifiable information in application logs and telemetry.</summary>
public static class ScimPiiMasker
{
    private const string Mask = "***";

    public static string MaskEmail(string? email)
    {
        if (string.IsNullOrWhiteSpace(email))
        {
            return Mask;
        }

        var value = email.Trim();
        var at = value.IndexOf('@');
        if (at <= 0)
        {
            return MaskValue(value);
        }

        var local = value[..at];
        var domain = value[at..];
        return char.ToLowerInvariant(local[0]) + Mask + domain;
    }

    public static string MaskUserName(string? userName)
    {
        if (string.IsNullOrWhiteSpace(userName))
        {
            return Mask;
        }

        var value = userName.Trim();
        var at = value.IndexOf('@');
        return at > 0 ? MaskEmail(value) : MaskValue(value);
    }

    public static string MaskName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return Mask;
        }

        var value = name.Trim();
        return char.ToUpperInvariant(value[0]) + Mask;
    }

    public static string MaskValue(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return Mask;
        }

        var trimmed = value.Trim();
        return trimmed.Length < 2 ? Mask : trimmed[0] + Mask;
    }
}
