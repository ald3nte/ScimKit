using ScimKit.Filter;

namespace ScimKit.Projection;

/// <summary>
/// Applies RFC 7644 §3.4.2.5 <c>attributes</c> (inclusive) and <c>excludedAttributes</c> (exclusive) projection.
/// Always keeps <c>schemas</c> and <c>id</c>; never returns <c>password</c>; does not mutate the input resource.
/// </summary>
public static class ScimAttributeProjection
{
    public static ScimUser Apply(ScimUser user, IReadOnlyList<ScimAttributePath>? attributes, IReadOnlyList<ScimAttributePath>? excludedAttributes)
    {
        ArgumentNullException.ThrowIfNull(user);
        return attributes is { Count: > 0 }
            ? ProjectUser(user, attributes)
            : ExcludeUser(user, excludedAttributes ?? []);
    }

    public static ScimGroup Apply(ScimGroup group, IReadOnlyList<ScimAttributePath>? attributes, IReadOnlyList<ScimAttributePath>? excludedAttributes)
    {
        ArgumentNullException.ThrowIfNull(group);
        return attributes is { Count: > 0 }
            ? ProjectGroup(group, attributes)
            : ExcludeGroup(group, excludedAttributes ?? []);
    }

    private static ScimUser ProjectUser(ScimUser source, IReadOnlyList<ScimAttributePath> paths)
    {
        var simple = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var multi = new Dictionary<string, MultiSelection>(StringComparer.OrdinalIgnoreCase);
        var name = new AttributeSelection();
        var meta = new AttributeSelection();
        var groups = new MultiSelection();
        var ext = new EnterpriseSelection();
        var wantActive = false;

        foreach (var path in paths)
        {
            var schema = path.SchemaUri;
            if (schema is null || schema.Equals(ScimSchemas.User, StringComparison.OrdinalIgnoreCase))
            {
                if (path.IsSchemaOnly)
                {
                    return CloneForProjection(source);
                }

                SelectUserCore(path, simple, multi, name, meta, groups, ref wantActive);
            }
            else if (schema.Equals(ScimSchemas.EnterpriseUser, StringComparison.OrdinalIgnoreCase))
            {
                SelectEnterprise(path, ext);
            }
        }

        var result = new ScimUser
        {
            Id = source.Id,
            Active = source.Active,
            OmitActive = !wantActive,
        };

        if (simple.Contains("userName")) result.UserName = source.UserName;
        if (simple.Contains("externalId")) result.ExternalId = source.ExternalId;
        if (simple.Contains("displayName")) result.DisplayName = source.DisplayName;
        if (simple.Contains("nickName")) result.NickName = source.NickName;
        if (simple.Contains("profileUrl")) result.ProfileUrl = source.ProfileUrl;
        if (simple.Contains("title")) result.Title = source.Title;
        if (simple.Contains("userType")) result.UserType = source.UserType;
        if (simple.Contains("preferredLanguage")) result.PreferredLanguage = source.PreferredLanguage;
        if (simple.Contains("locale")) result.Locale = source.Locale;
        if (simple.Contains("timeZone")) result.TimeZone = source.TimeZone;

        result.Name = ProjectName(source.Name, name);
        result.Meta = ProjectMeta(source.Meta, meta);
        result.Emails = ProjectMulti(source.Emails, multi.GetValueOrDefault("emails"));
        result.PhoneNumbers = ProjectMulti(source.PhoneNumbers, multi.GetValueOrDefault("phoneNumbers"));
        result.Ims = ProjectMulti(source.Ims, multi.GetValueOrDefault("ims"));
        result.Photos = ProjectMulti(source.Photos, multi.GetValueOrDefault("photos"));
        result.Entitlements = ProjectMulti(source.Entitlements, multi.GetValueOrDefault("entitlements"));
        result.Roles = ProjectMulti(source.Roles, multi.GetValueOrDefault("roles"));
        result.X509Certificates = ProjectMulti(source.X509Certificates, multi.GetValueOrDefault("x509Certificates"));
        result.Addresses = ProjectAddresses(source.Addresses, multi.GetValueOrDefault("addresses"));
        result.Groups = ProjectMembers(source.Groups, groups);
        result.EnterpriseUser = ProjectEnterprise(source.EnterpriseUser, ext);
        result.Schemas = result.EnterpriseUser is null
            ? [ScimSchemas.User]
            : [ScimSchemas.User, ScimSchemas.EnterpriseUser];
        return result;
    }

    private static ScimUser CloneForProjection(ScimUser source)
    {
        var clone = ScimResourceCloner.Clone(source);
        clone.Password = null;
        clone.Schemas = clone.EnterpriseUser is null ? [ScimSchemas.User] : [ScimSchemas.User, ScimSchemas.EnterpriseUser];
        return clone;
    }

    private static void SelectUserCore(
        ScimAttributePath path,
        HashSet<string> simple,
        Dictionary<string, MultiSelection> multi,
        AttributeSelection name,
        AttributeSelection meta,
        MultiSelection groups,
        ref bool wantActive)
    {
        var attr = path.Attribute.ToLowerInvariant();
        var sub = path.SubAttribute?.ToLowerInvariant();
        switch (attr)
        {
            case "id":
            case "schemas":
            case "password":
                return;
            case "username": simple.Add("userName"); return;
            case "externalid": simple.Add("externalId"); return;
            case "displayname": simple.Add("displayName"); return;
            case "nickname": simple.Add("nickName"); return;
            case "profileurl": simple.Add("profileUrl"); return;
            case "title": simple.Add("title"); return;
            case "usertype": simple.Add("userType"); return;
            case "preferredlanguage": simple.Add("preferredLanguage"); return;
            case "locale": simple.Add("locale"); return;
            case "timezone": simple.Add("timeZone"); return;
            case "active": wantActive = true; return;
            case "name": SelectComplex(name, sub); return;
            case "meta": SelectComplex(meta, sub); return;
            case "groups": SelectMulti(groups, sub); return;
            case "emails":
            case "phonenumbers":
            case "ims":
            case "photos":
            case "entitlements":
            case "roles":
            case "x509certificates":
            case "addresses":
                SelectMulti(GetSelection(multi, attr), sub);
                return;
        }
    }

    private static void SelectEnterprise(ScimAttributePath path, EnterpriseSelection ext)
    {
        if (path.IsSchemaOnly)
        {
            ext.All = true;
            return;
        }

        var attr = path.Attribute.ToLowerInvariant();
        var sub = path.SubAttribute?.ToLowerInvariant();
        switch (attr)
        {
            case "employeenumber":
            case "costcenter":
            case "organization":
            case "division":
            case "department":
                ext.Fields.Add(attr);
                return;
            case "manager":
                if (sub is null) ext.ManagerAll = true; else ext.ManagerSubs.Add(sub);
                return;
        }
    }

    private static ScimGroup ProjectGroup(ScimGroup source, IReadOnlyList<ScimAttributePath> paths)
    {
        var includeDisplayName = false;
        var includeExternalId = false;
        var members = new MultiSelection();
        var meta = new AttributeSelection();

        foreach (var path in paths)
        {
            if (path.SchemaUri is not null && !path.SchemaUri.Equals(ScimSchemas.Group, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (path.IsSchemaOnly)
            {
                var clone = ScimResourceCloner.Clone(source);
                return clone;
            }

            switch (path.Attribute.ToLowerInvariant())
            {
                case "displayname": includeDisplayName = true; break;
                case "externalid": includeExternalId = true; break;
                case "members": SelectMulti(members, path.SubAttribute?.ToLowerInvariant()); break;
                case "meta": SelectComplex(meta, path.SubAttribute?.ToLowerInvariant()); break;
            }
        }

        var result = new ScimGroup
        {
            Id = source.Id,
            DisplayName = includeDisplayName ? source.DisplayName : string.Empty,
            ExternalId = includeExternalId ? source.ExternalId : null,
            Members = ProjectMembers(source.Members, members),
            Meta = ProjectMeta(source.Meta, meta),
            Schemas = [ScimSchemas.Group],
        };
        return result;
    }

    private static ScimUser ExcludeUser(ScimUser source, IReadOnlyList<ScimAttributePath> paths)
    {
        var result = ScimResourceCloner.Clone(source);
        result.Password = null;

        foreach (var path in paths)
        {
            if (path.SchemaUri is null || path.SchemaUri.Equals(ScimSchemas.User, StringComparison.OrdinalIgnoreCase))
            {
                if (path.IsSchemaOnly)
                {
                    continue;
                }

                ExcludeUserCore(result, path.Attribute.ToLowerInvariant(), path.SubAttribute?.ToLowerInvariant());
            }
            else if (path.SchemaUri.Equals(ScimSchemas.EnterpriseUser, StringComparison.OrdinalIgnoreCase))
            {
                if (path.IsSchemaOnly)
                {
                    result.EnterpriseUser = null;
                }
                else
                {
                    ExcludeEnterprise(result, path.Attribute.ToLowerInvariant(), path.SubAttribute?.ToLowerInvariant());
                }
            }
        }

        NormalizeUser(result);
        return result;
    }

    private static void ExcludeUserCore(ScimUser user, string attr, string? sub)
    {
        switch (attr)
        {
            case "id":
            case "schemas":
                return;
            case "username": user.UserName = string.Empty; return;
            case "externalid": user.ExternalId = null; return;
            case "displayname": user.DisplayName = null; return;
            case "nickname": user.NickName = null; return;
            case "profileurl": user.ProfileUrl = null; return;
            case "title": user.Title = null; return;
            case "usertype": user.UserType = null; return;
            case "preferredlanguage": user.PreferredLanguage = null; return;
            case "locale": user.Locale = null; return;
            case "timezone": user.TimeZone = null; return;
            case "active": user.OmitActive = true; return;
            case "name":
                if (sub is null) { user.Name = null; return; }
                if (user.Name is not null)
                {
                    ClearNameSub(user.Name, sub, null);
                    if (IsNameEmpty(user.Name)) user.Name = null;
                }

                return;
            case "meta":
                if (sub is null) { user.Meta = null; return; }
                ClearMetaSub(user.Meta, sub);
                return;
            case "emails": user.Emails = ExcludeMulti(user.Emails, sub); return;
            case "phonenumbers": user.PhoneNumbers = ExcludeMulti(user.PhoneNumbers, sub); return;
            case "ims": user.Ims = ExcludeMulti(user.Ims, sub); return;
            case "photos": user.Photos = ExcludeMulti(user.Photos, sub); return;
            case "entitlements": user.Entitlements = ExcludeMulti(user.Entitlements, sub); return;
            case "roles": user.Roles = ExcludeMulti(user.Roles, sub); return;
            case "x509certificates": user.X509Certificates = ExcludeMulti(user.X509Certificates, sub); return;
            case "groups": user.Groups = ExcludeMembers(user.Groups, sub); return;
            case "addresses": user.Addresses = ExcludeAddresses(user.Addresses, sub); return;
        }
    }

    private static void ExcludeEnterprise(ScimUser user, string attr, string? sub)
    {
        if (user.EnterpriseUser is null)
        {
            return;
        }

        var ext = user.EnterpriseUser;
        switch (attr)
        {
            case "employeenumber": ext.EmployeeNumber = null; return;
            case "costcenter": ext.CostCenter = null; return;
            case "organization": ext.Organization = null; return;
            case "division": ext.Division = null; return;
            case "department": ext.Department = null; return;
            case "manager":
                if (sub is null || ext.Manager is null)
                {
                    ext.Manager = null;
                    return;
                }

                ClearManagerSub(ext.Manager, sub);
                if (IsManagerEmpty(ext.Manager)) ext.Manager = null;
                return;
        }
    }

    private static ScimGroup ExcludeGroup(ScimGroup source, IReadOnlyList<ScimAttributePath> paths)
    {
        var result = ScimResourceCloner.Clone(source);
        foreach (var path in paths)
        {
            if (path.SchemaUri is not null && !path.SchemaUri.Equals(ScimSchemas.Group, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (path.IsSchemaOnly)
            {
                continue;
            }

            var sub = path.SubAttribute?.ToLowerInvariant();
            switch (path.Attribute.ToLowerInvariant())
            {
                case "displayname": result.DisplayName = string.Empty; break;
                case "externalid": result.ExternalId = null; break;
                case "members": result.Members = ExcludeMembers(result.Members, sub); break;
                case "meta":
                    if (sub is null) result.Meta = null; else ClearMetaSub(result.Meta, sub);
                    break;
            }
        }

        result.Schemas = [ScimSchemas.Group];
        return result;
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

    private static MultiSelection GetSelection(Dictionary<string, MultiSelection> selections, string key)
    {
        if (!selections.TryGetValue(key, out var selection))
        {
            selection = new MultiSelection();
            selections[key] = selection;
        }

        return selection;
    }

    private static void SelectComplex(AttributeSelection selection, string? sub)
    {
        if (sub is null) selection.All = true; else selection.SubAttributes.Add(sub);
    }

    private static void SelectMulti(MultiSelection selection, string? sub)
    {
        if (sub is null) selection.All = true; else selection.SubAttributes.Add(sub);
    }

    private static ScimName? ProjectName(ScimName? source, AttributeSelection selection)
    {
        if (source is null || (!selection.All && selection.SubAttributes.Count == 0))
        {
            return null;
        }

        if (selection.All)
        {
            return new ScimName
            {
                Formatted = source.Formatted,
                FamilyName = source.FamilyName,
                GivenName = source.GivenName,
                MiddleName = source.MiddleName,
                HonorificPrefix = source.HonorificPrefix,
                HonorificSuffix = source.HonorificSuffix,
            };
        }

        var name = new ScimName();
        foreach (var sub in selection.SubAttributes)
        {
            CopyNameSub(source, name, sub);
        }

        return IsNameEmpty(name) ? null : name;
    }

    private static ScimMeta? ProjectMeta(ScimMeta? source, AttributeSelection selection)
    {
        if (source is null || (!selection.All && selection.SubAttributes.Count == 0))
        {
            return null;
        }

        if (selection.All)
        {
            return new ScimMeta
            {
                ResourceType = source.ResourceType,
                Created = source.Created,
                LastModified = source.LastModified,
                Location = source.Location,
                Version = source.Version,
            };
        }

        var meta = new ScimMeta();
        foreach (var sub in selection.SubAttributes)
        {
            CopyMetaSub(source, meta, sub);
        }

        return meta.ResourceType is null && meta.Created is null && meta.LastModified is null && meta.Location is null && meta.Version is null ? null : meta;
    }

    private static List<ScimMultiValue>? ProjectMulti(List<ScimMultiValue>? source, MultiSelection? selection)
    {
        if (source is null || selection is null || (!selection.All && selection.SubAttributes.Count == 0))
        {
            return null;
        }

        if (selection.All)
        {
            return source.Select(static item => new ScimMultiValue
            {
                Value = item.Value,
                Display = item.Display,
                Type = item.Type,
                Primary = item.Primary,
                Ref = item.Ref,
            }).ToList();
        }

        return source.Select(item =>
        {
            var copy = new ScimMultiValue();
            foreach (var sub in selection.SubAttributes)
            {
                CopyMultiSub(item, copy, sub);
            }

            return copy;
        }).ToList();
    }

    private static List<ScimAddress>? ProjectAddresses(List<ScimAddress>? source, MultiSelection? selection)
    {
        if (source is null || selection is null || (!selection.All && selection.SubAttributes.Count == 0))
        {
            return null;
        }

        if (selection.All)
        {
            return source.Select(static item => new ScimAddress
            {
                Formatted = item.Formatted,
                StreetAddress = item.StreetAddress,
                Locality = item.Locality,
                Region = item.Region,
                PostalCode = item.PostalCode,
                Country = item.Country,
                Type = item.Type,
                Primary = item.Primary,
            }).ToList();
        }

        return source.Select(item =>
        {
            var copy = new ScimAddress();
            foreach (var sub in selection.SubAttributes)
            {
                CopyAddressSub(item, copy, sub);
            }

            return copy;
        }).ToList();
    }

    private static List<ScimMemberReference>? ProjectMembers(List<ScimMemberReference>? source, MultiSelection selection)
    {
        if (source is null || (!selection.All && selection.SubAttributes.Count == 0))
        {
            return null;
        }

        if (selection.All)
        {
            return source.Select(static item => new ScimMemberReference
            {
                Value = item.Value,
                Ref = item.Ref,
                Display = item.Display,
                Type = item.Type,
            }).ToList();
        }

        return source.Select(item =>
        {
            var copy = new ScimMemberReference();
            foreach (var sub in selection.SubAttributes)
            {
                CopyMemberSub(item, copy, sub);
            }

            return copy;
        }).ToList();
    }

    private static ScimEnterpriseUser? ProjectEnterprise(ScimEnterpriseUser? source, EnterpriseSelection selection)
    {
        if (source is null)
        {
            return null;
        }

        if (selection.All)
        {
            return new ScimEnterpriseUser
            {
                EmployeeNumber = source.EmployeeNumber,
                CostCenter = source.CostCenter,
                Organization = source.Organization,
                Division = source.Division,
                Department = source.Department,
                Manager = source.Manager is null ? null : new ScimManager
                {
                    Value = source.Manager.Value,
                    Ref = source.Manager.Ref,
                    DisplayName = source.Manager.DisplayName,
                },
            };
        }

        var ext = new ScimEnterpriseUser();
        foreach (var field in selection.Fields)
        {
            switch (field)
            {
                case "employeenumber": ext.EmployeeNumber = source.EmployeeNumber; break;
                case "costcenter": ext.CostCenter = source.CostCenter; break;
                case "organization": ext.Organization = source.Organization; break;
                case "division": ext.Division = source.Division; break;
                case "department": ext.Department = source.Department; break;
            }
        }

        if (source.Manager is not null && (selection.ManagerAll || selection.ManagerSubs.Count > 0))
        {
            var manager = new ScimManager();
            if (selection.ManagerAll)
            {
                manager.Value = source.Manager.Value;
                manager.Ref = source.Manager.Ref;
                manager.DisplayName = source.Manager.DisplayName;
            }
            else
            {
                foreach (var sub in selection.ManagerSubs)
                {
                    CopyManagerSub(source.Manager, manager, sub);
                }
            }

            if (!IsManagerEmpty(manager))
            {
                ext.Manager = manager;
            }
        }

        return ext.IsEmpty ? null : ext;
    }

    private static List<ScimMultiValue>? ExcludeMulti(List<ScimMultiValue>? source, string? sub)
    {
        if (source is null)
        {
            return null;
        }

        if (sub is null)
        {
            return null;
        }

        foreach (var item in source)
        {
            switch (sub)
            {
                case "value": item.Value = null; break;
                case "display": item.Display = null; break;
                case "type": item.Type = null; break;
                case "primary": item.Primary = null; break;
                case "$ref": item.Ref = null; break;
            }
        }

        return source;
    }

    private static List<ScimAddress>? ExcludeAddresses(List<ScimAddress>? source, string? sub)
    {
        if (source is null)
        {
            return null;
        }

        if (sub is null)
        {
            return null;
        }

        foreach (var item in source)
        {
            switch (sub)
            {
                case "formatted": item.Formatted = null; break;
                case "streetaddress": item.StreetAddress = null; break;
                case "locality": item.Locality = null; break;
                case "region": item.Region = null; break;
                case "postalcode": item.PostalCode = null; break;
                case "country": item.Country = null; break;
                case "type": item.Type = null; break;
                case "primary": item.Primary = null; break;
            }
        }

        return source;
    }

    private static List<ScimMemberReference>? ExcludeMembers(List<ScimMemberReference>? source, string? sub)
    {
        if (source is null)
        {
            return null;
        }

        if (sub is null)
        {
            return null;
        }

        foreach (var item in source)
        {
            switch (sub)
            {
                case "value": item.Value = null; break;
                case "display": item.Display = null; break;
                case "type": item.Type = null; break;
                case "$ref": item.Ref = null; break;
            }
        }

        return source;
    }

    private static void CopyNameSub(ScimName source, ScimName target, string sub)
    {
        switch (sub)
        {
            case "formatted": target.Formatted = source.Formatted; break;
            case "familyname": target.FamilyName = source.FamilyName; break;
            case "givenname": target.GivenName = source.GivenName; break;
            case "middlename": target.MiddleName = source.MiddleName; break;
            case "honorificprefix": target.HonorificPrefix = source.HonorificPrefix; break;
            case "honorificsuffix": target.HonorificSuffix = source.HonorificSuffix; break;
        }
    }

    private static void ClearNameSub(ScimName target, string sub, object? unused)
    {
        switch (sub)
        {
            case "formatted": target.Formatted = null; break;
            case "familyname": target.FamilyName = null; break;
            case "givenname": target.GivenName = null; break;
            case "middlename": target.MiddleName = null; break;
            case "honorificprefix": target.HonorificPrefix = null; break;
            case "honorificsuffix": target.HonorificSuffix = null; break;
        }
    }

    private static bool IsNameEmpty(ScimName name) =>
        name.Formatted is null && name.FamilyName is null && name.GivenName is null && name.MiddleName is null && name.HonorificPrefix is null && name.HonorificSuffix is null;

    private static void CopyMetaSub(ScimMeta source, ScimMeta target, string sub)
    {
        switch (sub)
        {
            case "resourcetype": target.ResourceType = source.ResourceType; break;
            case "created": target.Created = source.Created; break;
            case "lastmodified": target.LastModified = source.LastModified; break;
            case "location": target.Location = source.Location; break;
            case "version": target.Version = source.Version; break;
        }
    }

    private static void ClearMetaSub(ScimMeta? meta, string sub)
    {
        if (meta is null)
        {
            return;
        }

        switch (sub)
        {
            case "resourcetype": meta.ResourceType = null; break;
            case "created": meta.Created = null; break;
            case "lastmodified": meta.LastModified = null; break;
            case "location": meta.Location = null; break;
            case "version": meta.Version = null; break;
        }
    }

    private static void CopyMultiSub(ScimMultiValue source, ScimMultiValue target, string sub)
    {
        switch (sub)
        {
            case "value": target.Value = source.Value; break;
            case "display": target.Display = source.Display; break;
            case "type": target.Type = source.Type; break;
            case "primary": target.Primary = source.Primary; break;
            case "$ref": target.Ref = source.Ref; break;
        }
    }

    private static void CopyAddressSub(ScimAddress source, ScimAddress target, string sub)
    {
        switch (sub)
        {
            case "formatted": target.Formatted = source.Formatted; break;
            case "streetaddress": target.StreetAddress = source.StreetAddress; break;
            case "locality": target.Locality = source.Locality; break;
            case "region": target.Region = source.Region; break;
            case "postalcode": target.PostalCode = source.PostalCode; break;
            case "country": target.Country = source.Country; break;
            case "type": target.Type = source.Type; break;
            case "primary": target.Primary = source.Primary; break;
        }
    }

    private static void CopyMemberSub(ScimMemberReference source, ScimMemberReference target, string sub)
    {
        switch (sub)
        {
            case "value": target.Value = source.Value; break;
            case "display": target.Display = source.Display; break;
            case "type": target.Type = source.Type; break;
            case "$ref": target.Ref = source.Ref; break;
        }
    }

    private static void CopyManagerSub(ScimManager source, ScimManager target, string sub)
    {
        switch (sub)
        {
            case "value": target.Value = source.Value; break;
            case "$ref":
            case "ref": target.Ref = source.Ref; break;
            case "displayname":
            case "display": target.DisplayName = source.DisplayName; break;
        }
    }

    private static void ClearManagerSub(ScimManager manager, string sub)
    {
        switch (sub)
        {
            case "value": manager.Value = null; break;
            case "$ref":
            case "ref": manager.Ref = null; break;
            case "displayname":
            case "display": manager.DisplayName = null; break;
        }
    }

    private static bool IsManagerEmpty(ScimManager manager) => manager.Value is null && manager.Ref is null && manager.DisplayName is null;

    private sealed class MultiSelection
    {
        public bool All { get; set; }

        public HashSet<string> SubAttributes { get; } = new(StringComparer.OrdinalIgnoreCase);
    }

    private sealed class AttributeSelection
    {
        public bool All { get; set; }

        public HashSet<string> SubAttributes { get; } = new(StringComparer.OrdinalIgnoreCase);
    }

    private sealed class EnterpriseSelection
    {
        public bool All { get; set; }

        public HashSet<string> Fields { get; } = new(StringComparer.OrdinalIgnoreCase);

        public bool ManagerAll { get; set; }

        public HashSet<string> ManagerSubs { get; } = new(StringComparer.OrdinalIgnoreCase);
    }
}
