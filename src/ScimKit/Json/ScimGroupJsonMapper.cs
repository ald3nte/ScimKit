using System.Text.Json;
using System.Text.Json.Serialization;

namespace ScimKit.Json;

internal static class ScimGroupJsonMapper
{
    public static void Write(Utf8JsonWriter writer, ScimGroup group)
    {
        writer.WriteStartObject();
        writer.WritePropertyName("schemas");
        writer.WriteStartArray();
        writer.WriteStringValue(ScimSchemas.Group);
        writer.WriteEndArray();

        WriteString(writer, "id", group.Id);
        WriteString(writer, "externalId", group.ExternalId);
        WriteString(writer, "displayName", string.IsNullOrEmpty(group.DisplayName) ? null : group.DisplayName);
        ScimUserJsonMapper.WriteMemberReferences(writer, "members", group.Members);
        ScimUserJsonMapper.WriteMeta(writer, group.Meta);
        writer.WriteEndObject();
    }

    public static ScimGroup Read(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new JsonException("SCIM Group resource must be a JSON object.");
        }

        var group = new ScimGroup
        {
            Schemas = ScimJsonHelpers.ReadStringList(root, "schemas") ?? [],
            Id = ScimJsonHelpers.GetString(root, "id"),
            ExternalId = ScimJsonHelpers.GetString(root, "externalId"),
            DisplayName = ScimJsonHelpers.GetString(root, "displayName") ?? string.Empty,
            Members = ScimUserJsonMapper.ReadMemberReferences(root, "members"),
        };

        if (ScimJsonHelpers.TryGetProperty(root, "meta", out var meta) && meta.ValueKind == JsonValueKind.Object)
        {
            group.Meta = ScimUserJsonMapper.ReadMeta(meta);
        }

        return group;
    }

    private static void WriteString(Utf8JsonWriter writer, string name, string? value)
    {
        if (value is not null)
        {
            writer.WriteString(name, value);
        }
    }
}

/// <summary>Reflection-free JSON converter for <see cref="ScimGroup"/>.</summary>
public sealed class ScimGroupJsonConverter : JsonConverter<ScimGroup>
{
    public override ScimGroup Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using var document = JsonDocument.ParseValue(ref reader);
        return ScimGroupJsonMapper.Read(document.RootElement);
    }

    public override void Write(Utf8JsonWriter writer, ScimGroup value, JsonSerializerOptions options) =>
        ScimGroupJsonMapper.Write(writer, value);
}
