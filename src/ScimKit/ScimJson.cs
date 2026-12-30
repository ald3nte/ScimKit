using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using ScimKit.Json;

namespace ScimKit;

/// <summary>Source-generated, reflection-free JSON entry points for SCIM payloads.</summary>
public static class ScimJson
{
    public static byte[] SerializeUser(ScimUser user) =>
        JsonSerializer.SerializeToUtf8Bytes(user, ScimJsonContext.Default.ScimUser);

    public static ScimUser DeserializeUser(ReadOnlySpan<byte> utf8Json) =>
        JsonSerializer.Deserialize(utf8Json, ScimJsonContext.Default.ScimUser)
        ?? throw new ScimInvalidSyntaxException("The SCIM User payload is empty.");

    public static ScimUser DeserializeUser(ReadOnlySpan<char> json) =>
        DeserializeUser(System.Text.Encoding.UTF8.GetBytes(json.ToString()));

    public static byte[] SerializeGroup(ScimGroup group) =>
        JsonSerializer.SerializeToUtf8Bytes(group, ScimJsonContext.Default.ScimGroup);

    public static ScimGroup DeserializeGroup(ReadOnlySpan<byte> utf8Json) =>
        JsonSerializer.Deserialize(utf8Json, ScimJsonContext.Default.ScimGroup)
        ?? throw new ScimInvalidSyntaxException("The SCIM Group payload is empty.");

    public static ScimGroup DeserializeGroup(ReadOnlySpan<char> json) =>
        DeserializeGroup(System.Text.Encoding.UTF8.GetBytes(json.ToString()));

    public static byte[] SerializePatchRequest(ScimPatchRequest request) =>
        JsonSerializer.SerializeToUtf8Bytes(request, ScimJsonContext.Default.ScimPatchRequest);

    public static ScimPatchRequest DeserializePatchRequest(ReadOnlySpan<byte> utf8Json) =>
        JsonSerializer.Deserialize(utf8Json, ScimJsonContext.Default.ScimPatchRequest)
        ?? throw new ScimInvalidSyntaxException("The SCIM PATCH payload is empty.");

    public static byte[] SerializeError(ScimError error) =>
        JsonSerializer.SerializeToUtf8Bytes(error, ScimJsonContext.Default.ScimError);

    public static ScimError DeserializeError(ReadOnlySpan<byte> utf8Json) =>
        JsonSerializer.Deserialize(utf8Json, ScimJsonContext.Default.ScimError)
        ?? throw new ScimInvalidSyntaxException("The SCIM error payload is empty.");

    public static byte[] SerializeUserList(ScimListResponse<ScimUser> list) =>
        JsonSerializer.SerializeToUtf8Bytes(list, ScimJsonContext.Default.ScimListResponseScimUser);

    public static ScimListResponse<ScimUser> DeserializeUserList(ReadOnlySpan<byte> utf8Json) =>
        JsonSerializer.Deserialize(utf8Json, ScimJsonContext.Default.ScimListResponseScimUser)
        ?? throw new ScimInvalidSyntaxException("The SCIM list payload is empty.");

    public static byte[] SerializeGroupList(ScimListResponse<ScimGroup> list) =>
        JsonSerializer.SerializeToUtf8Bytes(list, ScimJsonContext.Default.ScimListResponseScimGroup);

    public static ScimListResponse<ScimGroup> DeserializeGroupList(ReadOnlySpan<byte> utf8Json) =>
        JsonSerializer.Deserialize(utf8Json, ScimJsonContext.Default.ScimListResponseScimGroup)
        ?? throw new ScimInvalidSyntaxException("The SCIM list payload is empty.");

    public static byte[] SerializeWithTypeInfo<T>(T value, JsonTypeInfo<T> typeInfo) =>
        JsonSerializer.SerializeToUtf8Bytes(value, typeInfo);
}
