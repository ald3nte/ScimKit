namespace ScimKit;

internal static class ScimResourceCloner
{
    public static ScimUser Clone(ScimUser user) => new()
    {
        Id = user.Id,
        ExternalId = user.ExternalId,
        UserName = user.UserName,
        Name = user.Name is null ? null : new ScimName
        {
            Formatted = user.Name.Formatted,
            FamilyName = user.Name.FamilyName,
            GivenName = user.Name.GivenName,
            MiddleName = user.Name.MiddleName,
            HonorificPrefix = user.Name.HonorificPrefix,
            HonorificSuffix = user.Name.HonorificSuffix,
        },
        DisplayName = user.DisplayName,
        NickName = user.NickName,
        ProfileUrl = user.ProfileUrl,
        Title = user.Title,
        UserType = user.UserType,
        PreferredLanguage = user.PreferredLanguage,
        Locale = user.Locale,
        TimeZone = user.TimeZone,
        Active = user.Active,
        OmitActive = user.OmitActive,
        Password = user.Password,
        Emails = CloneMultiValues(user.Emails),
        PhoneNumbers = CloneMultiValues(user.PhoneNumbers),
        Ims = CloneMultiValues(user.Ims),
        Photos = CloneMultiValues(user.Photos),
        Addresses = CloneAddresses(user.Addresses),
        Groups = CloneMembers(user.Groups),
        Entitlements = CloneMultiValues(user.Entitlements),
        Roles = CloneMultiValues(user.Roles),
        X509Certificates = CloneMultiValues(user.X509Certificates),
        EnterpriseUser = CloneEnterprise(user.EnterpriseUser),
        Meta = CloneMeta(user.Meta),
        Schemas = [.. user.Schemas],
    };

    public static ScimGroup Clone(ScimGroup group) => new()
    {
        Id = group.Id,
        ExternalId = group.ExternalId,
        DisplayName = group.DisplayName,
        Members = CloneMembers(group.Members),
        Meta = CloneMeta(group.Meta),
        Schemas = [.. group.Schemas],
    };

    private static List<ScimMultiValue>? CloneMultiValues(List<ScimMultiValue>? values) =>
        values?.Select(static value => new ScimMultiValue
        {
            Value = value.Value,
            Display = value.Display,
            Type = value.Type,
            Primary = value.Primary,
            Ref = value.Ref,
        }).ToList();

    private static List<ScimAddress>? CloneAddresses(List<ScimAddress>? values) =>
        values?.Select(static value => new ScimAddress
        {
            Formatted = value.Formatted,
            StreetAddress = value.StreetAddress,
            Locality = value.Locality,
            Region = value.Region,
            PostalCode = value.PostalCode,
            Country = value.Country,
            Type = value.Type,
            Primary = value.Primary,
        }).ToList();

    private static List<ScimMemberReference>? CloneMembers(List<ScimMemberReference>? values) =>
        values?.Select(static value => new ScimMemberReference
        {
            Value = value.Value,
            Ref = value.Ref,
            Display = value.Display,
            Type = value.Type,
        }).ToList();

    private static ScimEnterpriseUser? CloneEnterprise(ScimEnterpriseUser? value) =>
        value is null ? null : new ScimEnterpriseUser
        {
            EmployeeNumber = value.EmployeeNumber,
            CostCenter = value.CostCenter,
            Organization = value.Organization,
            Division = value.Division,
            Department = value.Department,
            Manager = value.Manager is null ? null : new ScimManager
            {
                Value = value.Manager.Value,
                Ref = value.Manager.Ref,
                DisplayName = value.Manager.DisplayName,
            },
        };

    private static ScimMeta? CloneMeta(ScimMeta? meta) =>
        meta is null ? null : new ScimMeta
        {
            ResourceType = meta.ResourceType,
            Created = meta.Created,
            LastModified = meta.LastModified,
            Location = meta.Location,
            Version = meta.Version,
        };
}

/// <summary>Compares resource content excluding server-managed <see cref="ScimMeta"/> and read-only groups.</summary>
public static class ScimResourceComparer
{
    public static bool ContentEquals(ScimUser? left, ScimUser? right)
    {
        if (ReferenceEquals(left, right))
        {
            return true;
        }

        if (left is null || right is null)
        {
            return false;
        }

        return Canonicalize(left, ScimJson.SerializeUser(left)).AsSpan().SequenceEqual(Canonicalize(right, ScimJson.SerializeUser(right)));
    }

    public static bool ContentEquals(ScimGroup? left, ScimGroup? right)
    {
        if (ReferenceEquals(left, right))
        {
            return true;
        }

        if (left is null || right is null)
        {
            return false;
        }

        return Canonicalize(left, ScimJson.SerializeGroup(left)).AsSpan().SequenceEqual(Canonicalize(right, ScimJson.SerializeGroup(right)));
    }

    private static byte[] Canonicalize(ScimUser user, byte[] serialized)
    {
        var copy = ScimJson.DeserializeUser(serialized);
        copy.Meta = null;
        copy.Groups = null;
        copy.Password = null;
        return ScimJson.SerializeUser(copy);
    }

    private static byte[] Canonicalize(ScimGroup group, byte[] serialized)
    {
        var copy = ScimJson.DeserializeGroup(serialized);
        copy.Meta = null;
        return ScimJson.SerializeGroup(copy);
    }
}
