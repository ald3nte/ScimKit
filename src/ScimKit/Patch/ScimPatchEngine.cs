using System.Text.Json;
using ScimKit.Filter;

namespace ScimKit.Patch;

/// <summary>
/// Applies RFC 7644 §3.5.2 PATCH operations to a deep clone of a SCIM User or Group.
/// The input resource is never mutated; failures leave the original untouched.
/// </summary>
public static class ScimPatchEngine
{
    public static ScimUser Apply(ScimUser user, IReadOnlyList<ScimPatchOperation> operations) =>
        Apply(user, operations, limits: null);

    public static ScimUser Apply(ScimUser user, IReadOnlyList<ScimPatchOperation> operations, ScimFilterLimits? limits)
    {
        ArgumentNullException.ThrowIfNull(user);
        ArgumentNullException.ThrowIfNull(operations);
        var result = ScimResourceCloner.Clone(user);
        foreach (var operation in operations)
        {
            ArgumentNullException.ThrowIfNull(operation);
            ApplyUserOperation(result, operation, limits);
        }

        NormalizeUser(result);
        return result;
    }

    public static ScimGroup Apply(ScimGroup group, IReadOnlyList<ScimPatchOperation> operations) =>
        Apply(group, operations, limits: null);

    public static ScimGroup Apply(ScimGroup group, IReadOnlyList<ScimPatchOperation> operations, ScimFilterLimits? limits)
    {
        ArgumentNullException.ThrowIfNull(group);
        ArgumentNullException.ThrowIfNull(operations);
        var result = ScimResourceCloner.Clone(group);
        foreach (var operation in operations)
        {
            ArgumentNullException.ThrowIfNull(operation);
            ApplyGroupOperation(result, operation, limits);
        }

        result.Schemas = [ScimSchemas.Group];
        return result;
    }

    private static void ApplyUserOperation(ScimUser user, ScimPatchOperation operation, ScimFilterLimits? limits)
    {
        var (kind, value) = ValidateOperation(operation);
        if (operation.Path is null)
        {
            ApplyUserNoPath(user, kind, value);
            return;
        }

        var path = ScimPatchPathParser.Parse(operation.Path, limits);
        ApplyUserPath(user, kind, path, value);
    }

    private static void ApplyGroupOperation(ScimGroup group, ScimPatchOperation operation, ScimFilterLimits? limits)
    {
        var (kind, value) = ValidateOperation(operation);
        if (operation.Path is null)
        {
            ApplyGroupNoPath(group, kind, value);
            return;
        }

        var path = ScimPatchPathParser.Parse(operation.Path, limits);
        ApplyGroupPath(group, kind, path, value);
    }

    private static (ScimPatchOperationKind Kind, JsonElement Value) ValidateOperation(ScimPatchOperation operation)
    {
        var kind = ParseKind(operation.Op);
        if (kind == ScimPatchOperationKind.Remove)
        {
            if (string.IsNullOrWhiteSpace(operation.Path))
            {
                throw new ScimNoTargetException("PATCH remove operation requires a path.");
            }

            return (kind, default);
        }

        if (operation.Value is null || operation.Value.Value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
        {
            throw new ScimInvalidSyntaxException("PATCH 'add' and 'replace' operations require a value.");
        }

        return (kind, operation.Value.Value);
    }

    private static ScimPatchOperationKind ParseKind(string? op)
    {
        var value = op?.Trim();
        if (string.Equals(value, "add", StringComparison.OrdinalIgnoreCase)) return ScimPatchOperationKind.Add;
        if (string.Equals(value, "replace", StringComparison.OrdinalIgnoreCase)) return ScimPatchOperationKind.Replace;
        if (string.Equals(value, "remove", StringComparison.OrdinalIgnoreCase)) return ScimPatchOperationKind.Remove;
        throw new ScimInvalidSyntaxException("PATCH operation 'op' must be one of: add, replace, remove.");
    }

    private static void ApplyUserNoPath(ScimUser user, ScimPatchOperationKind kind, JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.Object)
        {
            throw new ScimInvalidValueException("PATCH value must be a JSON object when path is omitted.");
        }

        foreach (var property in value.EnumerateObject())
        {
            var name = property.Name;
            if (IsReadOnlyUserTopLevel(name))
            {
                throw new ScimMutabilityException($"Attribute '{name}' is read-only.");
            }

            if (string.Equals(name, ScimSchemas.EnterpriseUser, StringComparison.OrdinalIgnoreCase))
            {
                ApplyUserEnterpriseObject(user, kind, property.Value);
                continue;
            }

            if (name.Contains(':', StringComparison.Ordinal))
            {
                // Unknown schema extension: ignore for interoperability.
                continue;
            }

            ApplyUserCoreAttribute(user, name, null, null, kind, property.Value, fromNoPath: true);
        }
    }

    private static bool IsReadOnlyUserTopLevel(string name) =>
        name.Equals("id", StringComparison.OrdinalIgnoreCase)
        || name.Equals("meta", StringComparison.OrdinalIgnoreCase)
        || name.Equals("schemas", StringComparison.OrdinalIgnoreCase)
        || name.Equals("groups", StringComparison.OrdinalIgnoreCase);

    private static void ApplyUserPath(ScimUser user, ScimPatchOperationKind kind, ScimPatchPath path, JsonElement value)
    {
        if (path.SchemaUri is not null)
        {
            if (string.Equals(path.SchemaUri, ScimSchemas.EnterpriseUser, StringComparison.OrdinalIgnoreCase))
            {
                ApplyUserEnterprisePath(user, kind, path, value);
                return;
            }

            if (!string.Equals(path.SchemaUri, ScimSchemas.User, StringComparison.OrdinalIgnoreCase))
            {
                throw new ScimInvalidPathException("Unknown schema in PATCH path.");
            }
        }

        ApplyUserCoreAttribute(user, path.Attribute!, path.SubAttribute, path.ValueFilter, kind, value, fromNoPath: false);
    }

    private static void ApplyUserCoreAttribute(
        ScimUser user,
        string attribute,
        string? subAttribute,
        ScimFilterNode? valueFilter,
        ScimPatchOperationKind kind,
        JsonElement value,
        bool fromNoPath)
    {
        switch (attribute.ToLowerInvariant())
        {
            case "id":
            case "meta":
            case "schemas":
            case "groups":
                throw new ScimMutabilityException($"Attribute '{attribute}' is read-only.");

            case "password":
                return;

            case "username":
                EnsureSimple(subAttribute, valueFilter);
                if (kind == ScimPatchOperationKind.Remove)
                {
                    throw new ScimMutabilityException("Attribute 'userName' is required and cannot be removed.");
                }

                user.UserName = ScimPatchJson.ReadRequiredNonEmptyString(value, "userName");
                return;

            case "active":
                EnsureSimple(subAttribute, valueFilter);
                user.Active = kind == ScimPatchOperationKind.Remove ? true : ScimPatchJson.ReadBool(value, "active");
                return;

            case "displayname":
                ApplyOptionalString(subAttribute, valueFilter, kind, value, "displayName", static (u, v) => u.DisplayName = v, user);
                return;

            case "externalid":
                ApplyOptionalString(subAttribute, valueFilter, kind, value, "externalId", static (u, v) => u.ExternalId = v, user);
                return;

            case "nickname":
                ApplyOptionalString(subAttribute, valueFilter, kind, value, "nickName", static (u, v) => u.NickName = v, user);
                return;

            case "profileurl":
                ApplyOptionalString(subAttribute, valueFilter, kind, value, "profileUrl", static (u, v) => u.ProfileUrl = v, user);
                return;

            case "title":
                ApplyOptionalString(subAttribute, valueFilter, kind, value, "title", static (u, v) => u.Title = v, user);
                return;

            case "usertype":
                ApplyOptionalString(subAttribute, valueFilter, kind, value, "userType", static (u, v) => u.UserType = v, user);
                return;

            case "preferredlanguage":
                ApplyOptionalString(subAttribute, valueFilter, kind, value, "preferredLanguage", static (u, v) => u.PreferredLanguage = v, user);
                return;

            case "locale":
                ApplyOptionalString(subAttribute, valueFilter, kind, value, "locale", static (u, v) => u.Locale = v, user);
                return;

            case "timezone":
                ApplyOptionalString(subAttribute, valueFilter, kind, value, "timeZone", static (u, v) => u.TimeZone = v, user);
                return;

            case "name":
                if (valueFilter is not null)
                {
                    throw new ScimInvalidPathException("Value filters are only valid for multi-valued attributes.");
                }

                ApplyUserName(user, kind, subAttribute, value);
                return;

            case "emails":
                user.Emails = ScimPatchMultiValue.Apply(user.Emails, kind, subAttribute, valueFilter, value, ScimPatchAdapters.MultiValue);
                return;

            case "phonenumbers":
                user.PhoneNumbers = ScimPatchMultiValue.Apply(user.PhoneNumbers, kind, subAttribute, valueFilter, value, ScimPatchAdapters.MultiValue);
                return;

            case "ims":
                user.Ims = ScimPatchMultiValue.Apply(user.Ims, kind, subAttribute, valueFilter, value, ScimPatchAdapters.MultiValue);
                return;

            case "photos":
                user.Photos = ScimPatchMultiValue.Apply(user.Photos, kind, subAttribute, valueFilter, value, ScimPatchAdapters.MultiValue);
                return;

            case "entitlements":
                user.Entitlements = ScimPatchMultiValue.Apply(user.Entitlements, kind, subAttribute, valueFilter, value, ScimPatchAdapters.MultiValue);
                return;

            case "roles":
                user.Roles = ScimPatchMultiValue.Apply(user.Roles, kind, subAttribute, valueFilter, value, ScimPatchAdapters.MultiValue);
                return;

            case "x509certificates":
                user.X509Certificates = ScimPatchMultiValue.Apply(user.X509Certificates, kind, subAttribute, valueFilter, value, ScimPatchAdapters.MultiValue);
                return;

            case "addresses":
                user.Addresses = ScimPatchMultiValue.Apply(user.Addresses, kind, subAttribute, valueFilter, value, ScimPatchAdapters.Address);
                return;

            default:
                if (fromNoPath)
                {
                    return;
                }

                throw new ScimInvalidPathException("Unknown attribute in PATCH path.");
        }
    }

    private static void EnsureSimple(string? subAttribute, ScimFilterNode? valueFilter)
    {
        if (subAttribute is not null)
        {
            throw new ScimInvalidPathException("Simple attribute has no sub-attributes.");
        }

        if (valueFilter is not null)
        {
            throw new ScimInvalidPathException("Value filters are only valid for multi-valued attributes.");
        }
    }

    private static void ApplyOptionalString(
        string? subAttribute,
        ScimFilterNode? valueFilter,
        ScimPatchOperationKind kind,
        JsonElement value,
        string attributeName,
        Action<ScimUser, string?> setter,
        ScimUser user)
    {
        EnsureSimple(subAttribute, valueFilter);
        setter(user, kind == ScimPatchOperationKind.Remove ? null : ScimPatchJson.ReadNullableString(value, attributeName));
    }

    private static void ApplyUserName(ScimUser user, ScimPatchOperationKind kind, string? subAttribute, JsonElement value)
    {
        if (subAttribute is null)
        {
            if (kind == ScimPatchOperationKind.Remove)
            {
                user.Name = null;
                return;
            }

            if (value.ValueKind != JsonValueKind.Object)
            {
                throw new ScimInvalidValueException("Attribute 'name' must be a JSON object.");
            }

            var name = user.Name ?? new ScimName();
            foreach (var property in value.EnumerateObject())
            {
                var canonical = CanonicalNameSubAttribute(property.Name);
                if (canonical is null)
                {
                    continue;
                }

                SetNameSubAttribute(name, canonical, property.Value.ValueKind == JsonValueKind.Null ? null : ScimPatchJson.ReadNullableString(property.Value, property.Name));
            }

            user.Name = IsNameEmpty(name) ? null : name;
            return;
        }

        var target = CanonicalNameSubAttribute(subAttribute) ?? throw new ScimInvalidPathException("Unknown sub-attribute in PATCH path.");
        if (kind == ScimPatchOperationKind.Remove)
        {
            if (user.Name is null)
            {
                return;
            }

            SetNameSubAttribute(user.Name, target, null);
            if (IsNameEmpty(user.Name))
            {
                user.Name = null;
            }

            return;
        }

        var newValue = ScimPatchJson.ReadNullableString(value, target);
        if (user.Name is null)
        {
            if (newValue is null)
            {
                return;
            }

            user.Name = new ScimName();
        }

        SetNameSubAttribute(user.Name, target, newValue);
        if (IsNameEmpty(user.Name))
        {
            user.Name = null;
        }
    }

    private static string? CanonicalNameSubAttribute(string name) => name.ToLowerInvariant() switch
    {
        "formatted" => "formatted",
        "familyname" => "familyName",
        "givenname" => "givenName",
        "middlename" => "middleName",
        "honorificprefix" => "honorificPrefix",
        "honorificsuffix" => "honorificSuffix",
        _ => null,
    };

    private static void SetNameSubAttribute(ScimName name, string canonical, string? value)
    {
        switch (canonical)
        {
            case "formatted": name.Formatted = value; break;
            case "familyName": name.FamilyName = value; break;
            case "givenName": name.GivenName = value; break;
            case "middleName": name.MiddleName = value; break;
            case "honorificPrefix": name.HonorificPrefix = value; break;
            case "honorificSuffix": name.HonorificSuffix = value; break;
        }
    }

    private static bool IsNameEmpty(ScimName name) =>
        name.Formatted is null && name.FamilyName is null && name.GivenName is null && name.MiddleName is null && name.HonorificPrefix is null && name.HonorificSuffix is null;

    private static void ApplyUserEnterprisePath(ScimUser user, ScimPatchOperationKind kind, ScimPatchPath path, JsonElement value)
    {
        if (path.ValueFilter is not null)
        {
            throw new ScimInvalidPathException("Value filters are only valid for multi-valued attributes.");
        }

        if (path.IsSchemaOnly)
        {
            if (kind == ScimPatchOperationKind.Remove)
            {
                user.EnterpriseUser = null;
                return;
            }

            ApplyUserEnterpriseObject(user, kind, value);
            return;
        }

        ApplyUserEnterpriseAttribute(user, path.Attribute!, path.SubAttribute, kind, value, fromNoPath: false);
    }

    private static void ApplyUserEnterpriseObject(ScimUser user, ScimPatchOperationKind kind, JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.Object)
        {
            throw new ScimInvalidValueException("Enterprise extension value must be a JSON object.");
        }

        foreach (var property in value.EnumerateObject())
        {
            ApplyUserEnterpriseAttribute(user, property.Name, null, kind, property.Value, fromNoPath: true);
        }
    }

    private static void ApplyUserEnterpriseAttribute(
        ScimUser user,
        string attribute,
        string? subAttribute,
        ScimPatchOperationKind kind,
        JsonElement value,
        bool fromNoPath)
    {
        var name = attribute.ToLowerInvariant();
        if (name == "manager")
        {
            ApplyManager(user, kind, subAttribute, value);
            return;
        }

        if (subAttribute is not null)
        {
            throw new ScimInvalidPathException("Simple attribute has no sub-attributes.");
        }

        switch (name)
        {
            case "employeenumber":
            case "costcenter":
            case "organization":
            case "division":
            case "department":
                ApplyEnterpriseString(user, name, kind, value);
                return;

            default:
                if (fromNoPath)
                {
                    return;
                }

                throw new ScimInvalidPathException("Unknown enterprise extension attribute in PATCH path.");
        }
    }

    private static void ApplyEnterpriseString(ScimUser user, string name, ScimPatchOperationKind kind, JsonElement value)
    {
        var newValue = kind == ScimPatchOperationKind.Remove ? null : ScimPatchJson.ReadNullableString(value, name);
        if (newValue is null)
        {
            if (user.EnterpriseUser is null)
            {
                return;
            }

            SetEnterpriseString(user.EnterpriseUser, name, null);
            CleanupEnterprise(user);
            return;
        }

        var extension = user.EnterpriseUser ??= new ScimEnterpriseUser();
        SetEnterpriseString(extension, name, newValue);
    }

    private static void SetEnterpriseString(ScimEnterpriseUser extension, string name, string? value)
    {
        switch (name)
        {
            case "employeenumber": extension.EmployeeNumber = value; break;
            case "costcenter": extension.CostCenter = value; break;
            case "organization": extension.Organization = value; break;
            case "division": extension.Division = value; break;
            case "department": extension.Department = value; break;
        }
    }

    private static void ApplyManager(ScimUser user, ScimPatchOperationKind kind, string? subAttribute, JsonElement value)
    {
        if (subAttribute is null)
        {
            if (kind == ScimPatchOperationKind.Remove)
            {
                if (user.EnterpriseUser is not null)
                {
                    user.EnterpriseUser.Manager = null;
                    CleanupEnterprise(user);
                }

                return;
            }

            if (value.ValueKind != JsonValueKind.Object)
            {
                throw new ScimInvalidValueException("Attribute 'manager' must be a JSON object.");
            }

            var extension = user.EnterpriseUser ??= new ScimEnterpriseUser();
            var manager = extension.Manager ??= new ScimManager();
            foreach (var property in value.EnumerateObject())
            {
                var canonical = CanonicalManagerSubAttribute(property.Name);
                if (canonical is null)
                {
                    continue;
                }

                SetManagerSubAttribute(manager, canonical, property.Value.ValueKind == JsonValueKind.Null ? null : ScimPatchJson.ReadNullableString(property.Value, property.Name));
            }

            if (IsManagerEmpty(manager))
            {
                extension.Manager = null;
            }

            CleanupEnterprise(user);
            return;
        }

        var target = CanonicalManagerSubAttribute(subAttribute) ?? throw new ScimInvalidPathException("Unknown sub-attribute in PATCH path.");
        if (kind == ScimPatchOperationKind.Remove)
        {
            if (user.EnterpriseUser?.Manager is null)
            {
                return;
            }

            SetManagerSubAttribute(user.EnterpriseUser.Manager, target, null);
            if (IsManagerEmpty(user.EnterpriseUser.Manager))
            {
                user.EnterpriseUser.Manager = null;
            }

            CleanupEnterprise(user);
            return;
        }

        var newValue = ScimPatchJson.ReadNullableString(value, target);
        if (newValue is null)
        {
            if (user.EnterpriseUser?.Manager is null)
            {
                return;
            }

            SetManagerSubAttribute(user.EnterpriseUser.Manager, target, null);
            if (IsManagerEmpty(user.EnterpriseUser.Manager))
            {
                user.EnterpriseUser.Manager = null;
            }

            CleanupEnterprise(user);
            return;
        }

        var ext = user.EnterpriseUser ??= new ScimEnterpriseUser();
        var mgr = ext.Manager ??= new ScimManager();
        SetManagerSubAttribute(mgr, target, newValue);
    }

    private static string? CanonicalManagerSubAttribute(string name) => name.ToLowerInvariant() switch
    {
        "value" => "value",
        "$ref" or "ref" => "$ref",
        "displayname" or "display" => "displayName",
        _ => null,
    };

    private static void SetManagerSubAttribute(ScimManager manager, string canonical, string? value)
    {
        switch (canonical)
        {
            case "value": manager.Value = value; break;
            case "$ref": manager.Ref = value; break;
            case "displayName": manager.DisplayName = value; break;
        }
    }

    private static bool IsManagerEmpty(ScimManager manager) => manager.Value is null && manager.Ref is null && manager.DisplayName is null;

    private static void CleanupEnterprise(ScimUser user)
    {
        if (user.EnterpriseUser is { IsEmpty: true })
        {
            user.EnterpriseUser = null;
        }
    }

    private static void NormalizeUser(ScimUser user)
    {
        if (user.EnterpriseUser is { IsEmpty: true })
        {
            user.EnterpriseUser = null;
        }

        user.Schemas = user.EnterpriseUser is null
            ? [ScimSchemas.User]
            : [ScimSchemas.User, ScimSchemas.EnterpriseUser];
    }

    private static void ApplyGroupNoPath(ScimGroup group, ScimPatchOperationKind kind, JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.Object)
        {
            throw new ScimInvalidValueException("PATCH value must be a JSON object when path is omitted.");
        }

        foreach (var property in value.EnumerateObject())
        {
            var name = property.Name;
            if (name.Equals("id", StringComparison.OrdinalIgnoreCase)
                || name.Equals("meta", StringComparison.OrdinalIgnoreCase)
                || name.Equals("schemas", StringComparison.OrdinalIgnoreCase))
            {
                throw new ScimMutabilityException($"Attribute '{name}' is read-only.");
            }

            if (name.Contains(':', StringComparison.Ordinal))
            {
                continue;
            }

            ApplyGroupAttribute(group, name, null, null, kind, property.Value, fromNoPath: true);
        }
    }

    private static void ApplyGroupPath(ScimGroup group, ScimPatchOperationKind kind, ScimPatchPath path, JsonElement value)
    {
        if (path.SchemaUri is not null && !string.Equals(path.SchemaUri, ScimSchemas.Group, StringComparison.OrdinalIgnoreCase))
        {
            throw new ScimInvalidPathException("Unknown schema in PATCH path.");
        }

        ApplyGroupAttribute(group, path.Attribute!, path.SubAttribute, path.ValueFilter, kind, value, fromNoPath: false);
    }

    private static void ApplyGroupAttribute(
        ScimGroup group,
        string attribute,
        string? subAttribute,
        ScimFilterNode? valueFilter,
        ScimPatchOperationKind kind,
        JsonElement value,
        bool fromNoPath)
    {
        switch (attribute.ToLowerInvariant())
        {
            case "id":
            case "meta":
            case "schemas":
                throw new ScimMutabilityException($"Attribute '{attribute}' is read-only.");

            case "displayname":
                EnsureSimple(subAttribute, valueFilter);
                if (kind == ScimPatchOperationKind.Remove)
                {
                    throw new ScimMutabilityException("Attribute 'displayName' is required and cannot be removed.");
                }

                group.DisplayName = ScimPatchJson.ReadRequiredNonEmptyString(value, "displayName");
                return;

            case "externalid":
                EnsureSimple(subAttribute, valueFilter);
                group.ExternalId = kind == ScimPatchOperationKind.Remove ? null : ScimPatchJson.ReadNullableString(value, "externalId");
                return;

            case "members":
                group.Members = ScimPatchMultiValue.Apply(group.Members, kind, subAttribute, valueFilter, value, ScimPatchAdapters.Member);
                return;

            default:
                if (fromNoPath)
                {
                    return;
                }

                throw new ScimInvalidPathException("Unknown attribute in PATCH path.");
        }
    }
}
