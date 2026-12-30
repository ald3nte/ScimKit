using System.Text.Json;
using ScimKit.Json;

namespace ScimKit.Patch;

internal static class ScimPatchJson
{
    public static bool TryGetStringProperty(JsonElement obj, string name, out string? value)
    {
        value = null;
        if (!ScimJsonHelpers.TryGetProperty(obj, name, out var property))
        {
            return false;
        }

        value = ReadNullableString(property, name);
        return true;
    }

    public static string? ReadNullableString(JsonElement value, string attribute) => value.ValueKind switch
    {
        JsonValueKind.Null => null,
        JsonValueKind.String => value.GetString(),
        JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False => value.GetRawText(),
        _ => throw new ScimInvalidValueException($"Attribute '{attribute}' must be a string."),
    };

    public static string ReadRequiredNonEmptyString(JsonElement value, string attribute)
    {
        var text = ReadNullableString(value, attribute);
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new ScimInvalidValueException($"Attribute '{attribute}' must not be empty.");
        }

        return text;
    }

    public static bool ReadBool(JsonElement value, string attribute)
    {
        var result = ScimJsonHelpers.ReadBool(value);
        return result ?? throw new ScimInvalidValueException($"Attribute '{attribute}' must be a boolean.");
    }

    public static bool? ReadNullableBool(JsonElement value, string attribute) =>
        value.ValueKind == JsonValueKind.Null ? null : ReadBool(value, attribute);

    public static ScimMultiValue ReadMultiValue(JsonElement item)
    {
        if (item.ValueKind == JsonValueKind.String)
        {
            return new ScimMultiValue { Value = item.GetString() };
        }

        if (item.ValueKind != JsonValueKind.Object)
        {
            throw new ScimInvalidValueException("Each value of a multi-valued attribute must be a JSON object or string.");
        }

        var result = new ScimMultiValue();
        if (TryGetStringProperty(item, "value", out var value)) result.Value = value;
        if (TryGetStringProperty(item, "display", out var display)) result.Display = display;
        if (TryGetStringProperty(item, "type", out var type)) result.Type = type;
        if (TryGetStringProperty(item, "$ref", out var reference)) result.Ref = reference;
        if (ScimJsonHelpers.TryGetProperty(item, "primary", out var primary)) result.Primary = ReadNullableBool(primary, "primary");
        return result;
    }

    public static ScimAddress ReadAddress(JsonElement item)
    {
        if (item.ValueKind != JsonValueKind.Object)
        {
            throw new ScimInvalidValueException("Each address must be a JSON object.");
        }

        var result = new ScimAddress();
        if (TryGetStringProperty(item, "formatted", out var formatted)) result.Formatted = formatted;
        if (TryGetStringProperty(item, "streetAddress", out var street)) result.StreetAddress = street;
        if (TryGetStringProperty(item, "locality", out var locality)) result.Locality = locality;
        if (TryGetStringProperty(item, "region", out var region)) result.Region = region;
        if (TryGetStringProperty(item, "postalCode", out var postal)) result.PostalCode = postal;
        if (TryGetStringProperty(item, "country", out var country)) result.Country = country;
        if (TryGetStringProperty(item, "type", out var type)) result.Type = type;
        if (ScimJsonHelpers.TryGetProperty(item, "primary", out var primary)) result.Primary = ReadNullableBool(primary, "primary");
        return result;
    }

    public static ScimMemberReference ReadMember(JsonElement item)
    {
        if (item.ValueKind == JsonValueKind.String)
        {
            return new ScimMemberReference { Value = item.GetString() };
        }

        if (item.ValueKind != JsonValueKind.Object)
        {
            throw new ScimInvalidValueException("Each group member must be a JSON object or a string identifier.");
        }

        var result = new ScimMemberReference();
        if (TryGetStringProperty(item, "value", out var value)) result.Value = value;
        if (TryGetStringProperty(item, "display", out var display)) result.Display = display;
        if (TryGetStringProperty(item, "type", out var type)) result.Type = type;
        if (TryGetStringProperty(item, "$ref", out var reference)) result.Ref = reference;
        else if (TryGetStringProperty(item, "ref", out reference)) result.Ref = reference;
        return result;
    }

    public static List<JsonElement> ReadItems(JsonElement value, string attribute)
    {
        var result = new List<JsonElement>();
        switch (value.ValueKind)
        {
            case JsonValueKind.Array:
                foreach (var item in value.EnumerateArray())
                {
                    if (item.ValueKind == JsonValueKind.Null)
                    {
                        throw new ScimInvalidValueException($"Attribute '{attribute}' must not contain null values.");
                    }

                    result.Add(item);
                }

                return result;
            case JsonValueKind.Object:
            case JsonValueKind.String:
                result.Add(value);
                return result;
            default:
                throw new ScimInvalidValueException($"Attribute '{attribute}' must be an array, object or string.");
        }
    }
}
