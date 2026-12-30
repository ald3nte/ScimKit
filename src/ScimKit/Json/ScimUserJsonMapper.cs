using System.Text.Json;
using System.Text.Json.Serialization;

namespace ScimKit.Json;

internal static class ScimUserJsonMapper
{
    public static void Write(Utf8JsonWriter writer, ScimUser user)
    {
        writer.WriteStartObject();

        writer.WritePropertyName("schemas");
        writer.WriteStartArray();
        writer.WriteStringValue(ScimSchemas.User);
        var hasEnterprise = user.EnterpriseUser is { IsEmpty: false };
        if (hasEnterprise)
        {
            writer.WriteStringValue(ScimSchemas.EnterpriseUser);
        }

        writer.WriteEndArray();

        WriteString(writer, "id", user.Id);
        WriteString(writer, "externalId", user.ExternalId);
        if (!string.IsNullOrEmpty(user.UserName))
        {
            writer.WriteString("userName", user.UserName);
        }

        WriteName(writer, user.Name);
        WriteString(writer, "displayName", user.DisplayName);
        WriteString(writer, "nickName", user.NickName);
        WriteString(writer, "profileUrl", user.ProfileUrl);
        WriteString(writer, "title", user.Title);
        WriteString(writer, "userType", user.UserType);
        WriteString(writer, "preferredLanguage", user.PreferredLanguage);
        WriteString(writer, "locale", user.Locale);
        WriteString(writer, "timeZone", user.TimeZone);
        if (!user.OmitActive)
        {
            writer.WriteBoolean("active", user.Active);
        }

        WriteMultiValues(writer, "emails", user.Emails);
        WriteMultiValues(writer, "phoneNumbers", user.PhoneNumbers);
        WriteMultiValues(writer, "ims", user.Ims);
        WriteMultiValues(writer, "photos", user.Photos);
        WriteAddresses(writer, user.Addresses);
        WriteMemberReferences(writer, "groups", user.Groups);
        WriteMultiValues(writer, "entitlements", user.Entitlements);
        WriteMultiValues(writer, "roles", user.Roles);
        WriteMultiValues(writer, "x509Certificates", user.X509Certificates);

        if (hasEnterprise)
        {
            WriteEnterprise(writer, user.EnterpriseUser!);
        }

        WriteMeta(writer, user.Meta);

        writer.WriteEndObject();
    }

    public static void WriteMeta(Utf8JsonWriter writer, ScimMeta? meta)
    {
        if (meta is null)
        {
            return;
        }

        writer.WritePropertyName("meta");
        writer.WriteStartObject();
        WriteString(writer, "resourceType", meta.ResourceType);
        if (meta.Created.HasValue)
        {
            writer.WriteString("created", ScimDate.ToJson(meta.Created.Value));
        }

        if (meta.LastModified.HasValue)
        {
            writer.WriteString("lastModified", ScimDate.ToJson(meta.LastModified.Value));
        }

        WriteString(writer, "location", meta.Location);
        WriteString(writer, "version", meta.Version);
        writer.WriteEndObject();
    }

    public static ScimUser Read(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new JsonException("SCIM User resource must be a JSON object.");
        }

        var user = new ScimUser
        {
            Schemas = ScimJsonHelpers.ReadStringList(root, "schemas") ?? [],
            Id = ScimJsonHelpers.GetString(root, "id"),
            ExternalId = ScimJsonHelpers.GetString(root, "externalId"),
            UserName = ScimJsonHelpers.GetString(root, "userName") ?? string.Empty,
            DisplayName = ScimJsonHelpers.GetString(root, "displayName"),
            NickName = ScimJsonHelpers.GetString(root, "nickName"),
            ProfileUrl = ScimJsonHelpers.GetString(root, "profileUrl"),
            Title = ScimJsonHelpers.GetString(root, "title"),
            UserType = ScimJsonHelpers.GetString(root, "userType"),
            PreferredLanguage = ScimJsonHelpers.GetString(root, "preferredLanguage"),
            Locale = ScimJsonHelpers.GetString(root, "locale"),
            TimeZone = ScimJsonHelpers.GetString(root, "timeZone"),
            Active = ScimJsonHelpers.GetBool(root, "active") ?? true,
            Password = ScimJsonHelpers.GetString(root, "password"),
        };

        if (ScimJsonHelpers.TryGetProperty(root, "name", out var name) && name.ValueKind == JsonValueKind.Object)
        {
            user.Name = ReadName(name);
        }

        user.Emails = ReadMultiValues(root, "emails");
        user.PhoneNumbers = ReadMultiValues(root, "phoneNumbers");
        user.Ims = ReadMultiValues(root, "ims");
        user.Photos = ReadMultiValues(root, "photos");
        user.Addresses = ReadAddresses(root, "addresses");
        user.Groups = ReadMemberReferences(root, "groups");
        user.Entitlements = ReadMultiValues(root, "entitlements");
        user.Roles = ReadMultiValues(root, "roles");
        user.X509Certificates = ReadMultiValues(root, "x509Certificates");

        if (ScimJsonHelpers.TryGetProperty(root, ScimSchemas.EnterpriseUser, out var ext) && ext.ValueKind == JsonValueKind.Object)
        {
            user.EnterpriseUser = ReadEnterprise(ext);
        }

        if (ScimJsonHelpers.TryGetProperty(root, "meta", out var meta) && meta.ValueKind == JsonValueKind.Object)
        {
            user.Meta = ReadMeta(meta);
        }

        return user;
    }

    public static ScimMeta ReadMeta(JsonElement meta)
    {
        var result = new ScimMeta
        {
            ResourceType = ScimJsonHelpers.GetString(meta, "resourceType"),
            Location = ScimJsonHelpers.GetString(meta, "location"),
            Version = ScimJsonHelpers.GetString(meta, "version"),
        };

        if (ScimDate.TryParse(ScimJsonHelpers.GetString(meta, "created"), out var created))
        {
            result.Created = created;
        }

        if (ScimDate.TryParse(ScimJsonHelpers.GetString(meta, "lastModified"), out var lastModified))
        {
            result.LastModified = lastModified;
        }

        return result;
    }

    public static ScimName ReadName(JsonElement name) => new()
    {
        Formatted = ScimJsonHelpers.GetString(name, "formatted"),
        FamilyName = ScimJsonHelpers.GetString(name, "familyName"),
        GivenName = ScimJsonHelpers.GetString(name, "givenName"),
        MiddleName = ScimJsonHelpers.GetString(name, "middleName"),
        HonorificPrefix = ScimJsonHelpers.GetString(name, "honorificPrefix"),
        HonorificSuffix = ScimJsonHelpers.GetString(name, "honorificSuffix"),
    };

    public static List<ScimMultiValue>? ReadMultiValues(JsonElement root, string propertyName) =>
        ReadMultiValuesFrom(ScimJsonHelpers.TryGetProperty(root, propertyName, out var value) ? value : default);

    public static List<ScimMultiValue>? ReadMultiValuesFrom(JsonElement value)
    {
        if (value.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null)
        {
            return null;
        }

        var result = new List<ScimMultiValue>();
        foreach (var item in ScimJsonHelpers.EnumerateArrayOrSingle(value))
        {
            if (item.ValueKind == JsonValueKind.String)
            {
                result.Add(new ScimMultiValue { Value = item.GetString() });
                continue;
            }

            if (item.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            result.Add(new ScimMultiValue
            {
                Value = ScimJsonHelpers.GetString(item, "value"),
                Display = ScimJsonHelpers.GetString(item, "display"),
                Type = ScimJsonHelpers.GetString(item, "type"),
                Primary = ScimJsonHelpers.GetBool(item, "primary"),
                Ref = ScimJsonHelpers.GetString(item, "$ref") ?? ScimJsonHelpers.GetString(item, "ref"),
            });
        }

        return result;
    }

    public static List<ScimAddress>? ReadAddresses(JsonElement root, string propertyName)
    {
        if (!ScimJsonHelpers.TryGetProperty(root, propertyName, out var value) || value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
        {
            return null;
        }

        var result = new List<ScimAddress>();
        foreach (var item in ScimJsonHelpers.EnumerateArrayOrSingle(value))
        {
            if (item.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            result.Add(new ScimAddress
            {
                Formatted = ScimJsonHelpers.GetString(item, "formatted"),
                StreetAddress = ScimJsonHelpers.GetString(item, "streetAddress"),
                Locality = ScimJsonHelpers.GetString(item, "locality"),
                Region = ScimJsonHelpers.GetString(item, "region"),
                PostalCode = ScimJsonHelpers.GetString(item, "postalCode"),
                Country = ScimJsonHelpers.GetString(item, "country"),
                Type = ScimJsonHelpers.GetString(item, "type"),
                Primary = ScimJsonHelpers.GetBool(item, "primary"),
            });
        }

        return result;
    }

    public static List<ScimMemberReference>? ReadMemberReferences(JsonElement root, string propertyName)
    {
        if (!ScimJsonHelpers.TryGetProperty(root, propertyName, out var value) || value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
        {
            return null;
        }

        var result = new List<ScimMemberReference>();
        foreach (var item in ScimJsonHelpers.EnumerateArrayOrSingle(value))
        {
            var reference = ReadMemberReference(item);
            if (reference is not null)
            {
                result.Add(reference);
            }
        }

        return result;
    }

    public static ScimMemberReference? ReadMemberReference(JsonElement item)
    {
        if (item.ValueKind == JsonValueKind.String)
        {
            return new ScimMemberReference { Value = item.GetString() };
        }

        if (item.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        return new ScimMemberReference
        {
            Value = ScimJsonHelpers.GetString(item, "value"),
            Ref = ScimJsonHelpers.GetString(item, "$ref") ?? ScimJsonHelpers.GetString(item, "ref"),
            Display = ScimJsonHelpers.GetString(item, "display"),
            Type = ScimJsonHelpers.GetString(item, "type"),
        };
    }

    private static ScimEnterpriseUser ReadEnterprise(JsonElement ext) => new()
    {
        EmployeeNumber = ScimJsonHelpers.GetString(ext, "employeeNumber"),
        CostCenter = ScimJsonHelpers.GetString(ext, "costCenter"),
        Organization = ScimJsonHelpers.GetString(ext, "organization"),
        Division = ScimJsonHelpers.GetString(ext, "division"),
        Department = ScimJsonHelpers.GetString(ext, "department"),
        Manager = ScimJsonHelpers.TryGetProperty(ext, "manager", out var manager) && manager.ValueKind == JsonValueKind.Object
            ? new ScimManager
            {
                Value = ScimJsonHelpers.GetString(manager, "value"),
                Ref = ScimJsonHelpers.GetString(manager, "$ref") ?? ScimJsonHelpers.GetString(manager, "ref"),
                DisplayName = ScimJsonHelpers.GetString(manager, "displayName") ?? ScimJsonHelpers.GetString(manager, "display"),
            }
            : null,
    };

    private static void WriteString(Utf8JsonWriter writer, string name, string? value)
    {
        if (value is not null)
        {
            writer.WriteString(name, value);
        }
    }

    private static void WriteName(Utf8JsonWriter writer, ScimName? name)
    {
        if (name is null)
        {
            return;
        }

        if (name.Formatted is null && name.FamilyName is null && name.GivenName is null && name.MiddleName is null && name.HonorificPrefix is null && name.HonorificSuffix is null)
        {
            return;
        }

        writer.WritePropertyName("name");
        writer.WriteStartObject();
        WriteString(writer, "formatted", name.Formatted);
        WriteString(writer, "familyName", name.FamilyName);
        WriteString(writer, "givenName", name.GivenName);
        WriteString(writer, "middleName", name.MiddleName);
        WriteString(writer, "honorificPrefix", name.HonorificPrefix);
        WriteString(writer, "honorificSuffix", name.HonorificSuffix);
        writer.WriteEndObject();
    }

    private static void WriteMultiValues(Utf8JsonWriter writer, string name, List<ScimMultiValue>? values)
    {
        if (values is null || values.Count == 0)
        {
            return;
        }

        writer.WritePropertyName(name);
        writer.WriteStartArray();
        foreach (var value in values)
        {
            writer.WriteStartObject();
            WriteString(writer, "value", value.Value);
            WriteString(writer, "display", value.Display);
            WriteString(writer, "type", value.Type);
            if (value.Primary.HasValue)
            {
                writer.WriteBoolean("primary", value.Primary.Value);
            }

            WriteString(writer, "$ref", value.Ref);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
    }

    private static void WriteAddresses(Utf8JsonWriter writer, List<ScimAddress>? addresses)
    {
        if (addresses is null || addresses.Count == 0)
        {
            return;
        }

        writer.WritePropertyName("addresses");
        writer.WriteStartArray();
        foreach (var address in addresses)
        {
            writer.WriteStartObject();
            WriteString(writer, "formatted", address.Formatted);
            WriteString(writer, "streetAddress", address.StreetAddress);
            WriteString(writer, "locality", address.Locality);
            WriteString(writer, "region", address.Region);
            WriteString(writer, "postalCode", address.PostalCode);
            WriteString(writer, "country", address.Country);
            WriteString(writer, "type", address.Type);
            if (address.Primary.HasValue)
            {
                writer.WriteBoolean("primary", address.Primary.Value);
            }

            writer.WriteEndObject();
        }

        writer.WriteEndArray();
    }

    public static void WriteMemberReferences(Utf8JsonWriter writer, string name, List<ScimMemberReference>? members)
    {
        if (members is null || members.Count == 0)
        {
            return;
        }

        writer.WritePropertyName(name);
        writer.WriteStartArray();
        foreach (var member in members)
        {
            writer.WriteStartObject();
            WriteString(writer, "value", member.Value);
            WriteString(writer, "$ref", member.Ref);
            WriteString(writer, "display", member.Display);
            WriteString(writer, "type", member.Type);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
    }

    private static void WriteEnterprise(Utf8JsonWriter writer, ScimEnterpriseUser ext)
    {
        writer.WritePropertyName(ScimSchemas.EnterpriseUser);
        writer.WriteStartObject();
        WriteString(writer, "employeeNumber", ext.EmployeeNumber);
        WriteString(writer, "costCenter", ext.CostCenter);
        WriteString(writer, "organization", ext.Organization);
        WriteString(writer, "division", ext.Division);
        WriteString(writer, "department", ext.Department);
        if (ext.Manager is not null)
        {
            writer.WritePropertyName("manager");
            writer.WriteStartObject();
            WriteString(writer, "value", ext.Manager.Value);
            WriteString(writer, "$ref", ext.Manager.Ref);
            WriteString(writer, "displayName", ext.Manager.DisplayName);
            writer.WriteEndObject();
        }

        writer.WriteEndObject();
    }
}

/// <summary>Reflection-free JSON converter for <see cref="ScimUser"/>.</summary>
public sealed class ScimUserJsonConverter : JsonConverter<ScimUser>
{
    public override ScimUser Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using var document = JsonDocument.ParseValue(ref reader);
        return ScimUserJsonMapper.Read(document.RootElement);
    }

    public override void Write(Utf8JsonWriter writer, ScimUser value, JsonSerializerOptions options) =>
        ScimUserJsonMapper.Write(writer, value);
}
