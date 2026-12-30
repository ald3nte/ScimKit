using System.Collections;

namespace ScimKit.Filter;

/// <summary>
/// Case-insensitive attribute view of a SCIM resource or complex value, used by the filter evaluator.
/// Values are scalars (string, bool, numbers, DateTimeOffset), nested bags or lists of bags/scalars.
/// </summary>
public sealed class ScimAttributeBag
{
    private readonly Dictionary<string, object?> _attributes = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ScimAttributeBag> _extensions = new(StringComparer.OrdinalIgnoreCase);

    public ScimAttributeBag Set(string name, object? value)
    {
        if (value is not null)
        {
            _attributes[name] = value;
        }

        return this;
    }

    public ScimAttributeBag SetExtension(string schemaUri, ScimAttributeBag extension)
    {
        _extensions[schemaUri] = extension;
        return this;
    }

    internal bool HasValues => _attributes.Count > 0;

    internal bool TryGet(string name, out object? value) => _attributes.TryGetValue(name, out value);

    internal bool TryGetExtension(string schemaUri, out ScimAttributeBag? extension)
    {
        if (_extensions.TryGetValue(schemaUri, out var found))
        {
            extension = found;
            return true;
        }

        extension = null;
        return false;
    }

    public static ScimAttributeBag FromUser(ScimUser user)
    {
        ArgumentNullException.ThrowIfNull(user);
        var bag = new ScimAttributeBag();
        bag.Set("schemas", user.Schemas?.Cast<object?>().ToList());
        bag.Set("id", user.Id);
        bag.Set("externalId", user.ExternalId);
        bag.Set("userName", user.UserName);
        bag.Set("displayName", user.DisplayName);
        bag.Set("nickName", user.NickName);
        bag.Set("profileUrl", user.ProfileUrl);
        bag.Set("title", user.Title);
        bag.Set("userType", user.UserType);
        bag.Set("preferredLanguage", user.PreferredLanguage);
        bag.Set("locale", user.Locale);
        bag.Set("timeZone", user.TimeZone);
        bag.Set("active", user.Active);

        if (user.Name is not null)
        {
            bag.Set("name", new ScimAttributeBag()
                .Set("formatted", user.Name.Formatted)
                .Set("familyName", user.Name.FamilyName)
                .Set("givenName", user.Name.GivenName)
                .Set("middleName", user.Name.MiddleName)
                .Set("honorificPrefix", user.Name.HonorificPrefix)
                .Set("honorificSuffix", user.Name.HonorificSuffix));
        }

        bag.Set("emails", ToBags(user.Emails));
        bag.Set("phoneNumbers", ToBags(user.PhoneNumbers));
        bag.Set("ims", ToBags(user.Ims));
        bag.Set("photos", ToBags(user.Photos));
        bag.Set("entitlements", ToBags(user.Entitlements));
        bag.Set("roles", ToBags(user.Roles));
        bag.Set("x509Certificates", ToBags(user.X509Certificates));
        bag.Set("addresses", ToAddressBags(user.Addresses));
        bag.Set("groups", ToMemberBags(user.Groups));

        if (user.Meta is not null)
        {
            bag.Set("meta", MetaBag(user.Meta));
        }

        if (user.EnterpriseUser is not null)
        {
            var extension = new ScimAttributeBag()
                .Set("employeeNumber", user.EnterpriseUser.EmployeeNumber)
                .Set("costCenter", user.EnterpriseUser.CostCenter)
                .Set("organization", user.EnterpriseUser.Organization)
                .Set("division", user.EnterpriseUser.Division)
                .Set("department", user.EnterpriseUser.Department);
            if (user.EnterpriseUser.Manager is not null)
            {
                extension.Set("manager", new ScimAttributeBag()
                    .Set("value", user.EnterpriseUser.Manager.Value)
                    .Set("$ref", user.EnterpriseUser.Manager.Ref)
                    .Set("displayName", user.EnterpriseUser.Manager.DisplayName));
            }

            bag.SetExtension(ScimSchemas.EnterpriseUser, extension);
        }

        return bag;
    }

    public static ScimAttributeBag FromGroup(ScimGroup group)
    {
        ArgumentNullException.ThrowIfNull(group);
        var bag = new ScimAttributeBag();
        bag.Set("schemas", group.Schemas?.Cast<object?>().ToList());
        bag.Set("id", group.Id);
        bag.Set("externalId", group.ExternalId);
        bag.Set("displayName", group.DisplayName);
        bag.Set("members", ToMemberBags(group.Members));
        if (group.Meta is not null)
        {
            bag.Set("meta", MetaBag(group.Meta));
        }

        return bag;
    }

    public static ScimAttributeBag FromMultiValue(ScimMultiValue value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return new ScimAttributeBag()
            .Set("value", value.Value)
            .Set("display", value.Display)
            .Set("type", value.Type)
            .Set("primary", value.Primary ?? false)
            .Set("$ref", value.Ref);
    }

    public static ScimAttributeBag FromAddress(ScimAddress address)
    {
        ArgumentNullException.ThrowIfNull(address);
        return new ScimAttributeBag()
            .Set("formatted", address.Formatted)
            .Set("streetAddress", address.StreetAddress)
            .Set("locality", address.Locality)
            .Set("region", address.Region)
            .Set("postalCode", address.PostalCode)
            .Set("country", address.Country)
            .Set("type", address.Type)
            .Set("primary", address.Primary ?? false);
    }

    public static ScimAttributeBag FromMemberReference(ScimMemberReference member)
    {
        ArgumentNullException.ThrowIfNull(member);
        return new ScimAttributeBag()
            .Set("value", member.Value)
            .Set("$ref", member.Ref)
            .Set("display", member.Display)
            .Set("type", member.Type);
    }

    private static ScimAttributeBag MetaBag(ScimMeta meta) => new ScimAttributeBag()
        .Set("resourceType", meta.ResourceType)
        .Set("created", meta.Created)
        .Set("lastModified", meta.LastModified)
        .Set("location", meta.Location)
        .Set("version", meta.Version);

    private static List<object?>? ToBags(List<ScimMultiValue>? values) =>
        values?.Select(static value => (object?)FromMultiValue(value)).ToList();

    private static List<object?>? ToAddressBags(List<ScimAddress>? values) =>
        values?.Select(static value => (object?)FromAddress(value)).ToList();

    private static List<object?>? ToMemberBags(List<ScimMemberReference>? values) =>
        values?.Select(static value => (object?)FromMemberReference(value)).ToList();

    internal static bool IsList(object? value) => value is IList;
}
