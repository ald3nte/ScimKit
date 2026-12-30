using System.Text;
using System.Text.Json;
using ScimKit;
using Xunit;

namespace ScimKit.Tests.Core;

public sealed class ScimJsonTests
{
    private static string Utf8(byte[] bytes) => Encoding.UTF8.GetString(bytes);

    private static ScimUser FullUser() => new()
    {
        Id = "u-1",
        ExternalId = "ext-1",
        UserName = "alice@example.com",
        Name = new ScimName { Formatted = "Alice Adams", GivenName = "Alice", FamilyName = "Adams", MiddleName = "M", HonorificPrefix = "Dr.", HonorificSuffix = "Jr." },
        DisplayName = "Alice Adams",
        NickName = "Ali",
        ProfileUrl = "https://example.com/alice",
        Title = "Engineer",
        UserType = "Employee",
        PreferredLanguage = "en-US",
        Locale = "en-US",
        TimeZone = "Europe/Warsaw",
        Active = true,
        Password = "super-secret",
        Emails = [new ScimMultiValue { Value = "alice@example.com", Type = "work", Primary = true }],
        PhoneNumbers = [new ScimMultiValue { Value = "+48123", Type = "work" }],
        Ims = [new ScimMultiValue { Value = "alice-im", Type = "skype" }],
        Photos = [new ScimMultiValue { Value = "https://example.com/a.png", Type = "photo" }],
        Addresses = [new ScimAddress { StreetAddress = "1 Main St", Locality = "Warsaw", Region = "MZ", PostalCode = "00-001", Country = "PL", Type = "work", Primary = true }],
        Groups = [new ScimMemberReference { Value = "g-1", Ref = "https://example.com/scim/v2/Groups/g-1", Display = "Admins", Type = "direct" }],
        Entitlements = [new ScimMultiValue { Value = "ent-1", Display = "Entitlement" }],
        Roles = [new ScimMultiValue { Value = "admin", Display = "Administrator", Type = "work" }],
        X509Certificates = [new ScimMultiValue { Value = "MIIC...", Type = "x509" }],
        EnterpriseUser = new ScimEnterpriseUser { EmployeeNumber = "E-1", CostCenter = "CC-1", Organization = "Example", Division = "R&D", Department = "Platform", Manager = new ScimManager { Value = "u-2", DisplayName = "Bob", Ref = "https://example.com/scim/v2/Users/u-2" } },
        Meta = new ScimMeta { ResourceType = "User", Created = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero), LastModified = new DateTimeOffset(2026, 1, 3, 4, 5, 6, TimeSpan.Zero), Location = "https://example.com/scim/v2/Users/u-1", Version = "W/\"v1\"" },
    };

    [Fact]
    public void SerializeUser_WritesRfcShape_AndNeverWritesPasswordOrNulls()
    {
        var json = Utf8(ScimJson.SerializeUser(FullUser()));

        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        Assert.Equal(ScimSchemas.User, root.GetProperty("schemas")[0].GetString());
        Assert.Equal(ScimSchemas.EnterpriseUser, root.GetProperty("schemas")[1].GetString());
        Assert.Equal("u-1", root.GetProperty("id").GetString());
        Assert.Equal("alice@example.com", root.GetProperty("userName").GetString());
        Assert.True(root.GetProperty("active").GetBoolean());
        Assert.Equal("Adams", root.GetProperty("name").GetProperty("familyName").GetString());
        Assert.Equal("https://example.com/a.png", root.GetProperty("photos")[0].GetProperty("value").GetString());

        var ext = root.GetProperty(ScimSchemas.EnterpriseUser);
        Assert.Equal("E-1", ext.GetProperty("employeeNumber").GetString());
        Assert.Equal("Bob", ext.GetProperty("manager").GetProperty("displayName").GetString());
        Assert.Equal("u-2", ext.GetProperty("manager").GetProperty("value").GetString());

        Assert.False(root.TryGetProperty("password", out _));
        Assert.DoesNotContain("super-secret", json);
        Assert.DoesNotContain(":null", json);
        Assert.False(root.TryGetProperty("enterpriseUser", out _));
        Assert.Equal("https://example.com/scim/v2/Users/u-1", root.GetProperty("meta").GetProperty("location").GetString());
        Assert.Equal("W/\"v1\"", root.GetProperty("meta").GetProperty("version").GetString());
        Assert.Equal("2026-01-02T03:04:05.0000000Z", root.GetProperty("meta").GetProperty("created").GetString());
    }

    [Fact]
    public void DeserializeUser_IsCaseInsensitive_IgnoresUnknownAndReadsEnterpriseExtension()
    {
        const string json = """
        {
          "SCHEMAS": ["urn:ietf:params:scim:schemas:core:2.0:User", "urn:ietf:params:scim:schemas:extension:enterprise:2.0:User"],
          "ID": "u-9",
          "USERNAME": "bob@example.com",
          "Active": "False",
          "PASSWORD": "ignored-secret",
          "unknownAttribute": {"x": 1},
          "name": {"givenName": "Bob"},
          "emails": [{"value": "bob@example.com", "type": "work", "primary": true}],
          "urn:ietf:params:scim:schemas:extension:enterprise:2.0:User": {"department": "Ops", "manager": {"value": "m-1"}},
          "meta": {"resourceType": "User", "created": "2026-02-03T04:05:06Z"}
        }
        """;

        var user = ScimJson.DeserializeUser(Encoding.UTF8.GetBytes(json));

        Assert.Equal("u-9", user.Id);
        Assert.Equal("bob@example.com", user.UserName);
        Assert.False(user.Active);
        Assert.Equal("ignored-secret", user.Password);
        Assert.Equal("Bob", user.Name?.GivenName);
        Assert.Equal("Ops", user.EnterpriseUser?.Department);
        Assert.Equal("m-1", user.EnterpriseUser?.Manager?.Value);
        Assert.Equal(new DateTimeOffset(2026, 2, 3, 4, 5, 6, TimeSpan.Zero), user.Meta?.Created);
        Assert.Equal("work", user.Emails![0].Type);
        Assert.True(user.Emails[0].Primary);
        Assert.Equal(ScimSchemas.User, user.Schemas[0]);
        Assert.Equal(ScimSchemas.EnterpriseUser, user.Schemas[1]);
        Assert.DoesNotContain("ignored-secret", Utf8(ScimJson.SerializeUser(user)));
    }

    [Fact]
    public void User_RoundTrips_WithoutPassword()
    {
        var original = FullUser();
        var roundTripped = ScimJson.DeserializeUser(ScimJson.SerializeUser(original));

        Assert.Equal(original.Id, roundTripped.Id);
        Assert.Equal(original.UserName, roundTripped.UserName);
        Assert.Equal(original.Name!.GivenName, roundTripped.Name!.GivenName);
        Assert.Equal(original.Addresses![0].PostalCode, roundTripped.Addresses![0].PostalCode);
        Assert.Equal(original.Roles![0].Value, roundTripped.Roles![0].Value);
        Assert.Equal(original.EnterpriseUser!.Manager!.Ref, roundTripped.EnterpriseUser!.Manager!.Ref);
        Assert.Null(roundTripped.Password);
        Assert.Equal(original.Meta!.Created, roundTripped.Meta!.Created);
        Assert.Equal(original.Groups![0].Ref, roundTripped.Groups![0].Ref);
    }

    [Fact]
    public void SerializeUser_DefaultsToCoreSchemaAndOmitsEmptyEnterpriseExtension()
    {
        var user = new ScimUser { Id = "u-1", UserName = "a" };

        using var doc = JsonDocument.Parse(Utf8(ScimJson.SerializeUser(user)));
        var root = doc.RootElement;

        Assert.Single(root.GetProperty("schemas").EnumerateArray());
        Assert.Equal(ScimSchemas.User, root.GetProperty("schemas")[0].GetString());
        Assert.False(root.TryGetProperty(ScimSchemas.EnterpriseUser, out _));
        Assert.True(root.GetProperty("active").GetBoolean());
    }

    [Fact]
    public void Group_RoundTrips_WithMembersAndRef()
    {
        var group = new ScimGroup
        {
            Id = "g-1",
            DisplayName = "Admins",
            ExternalId = "ext-g",
            Members =
            [
                new ScimMemberReference { Value = "u-1", Type = "User", Display = "Alice", Ref = "https://example.com/scim/v2/Users/u-1" },
                new ScimMemberReference { Value = "g-2", Type = "Group", Display = "Nested" },
            ],
            Meta = new ScimMeta { ResourceType = "Group", Version = "W/\"gv1\"" },
        };

        var json = Utf8(ScimJson.SerializeGroup(group));
        using (var doc = JsonDocument.Parse(json))
        {
            var root = doc.RootElement;
            Assert.Equal("Admins", root.GetProperty("displayName").GetString());
            Assert.Equal("https://example.com/scim/v2/Users/u-1", root.GetProperty("members")[0].GetProperty("$ref").GetString());
            Assert.Equal("Group", root.GetProperty("members")[1].GetProperty("type").GetString());
        }

        var copy = ScimJson.DeserializeGroup(Encoding.UTF8.GetBytes(json));
        Assert.Equal("g-1", copy.Id);
        Assert.Equal(2, copy.Members!.Count);
        Assert.Equal("u-1", copy.Members[0].Value);
        Assert.Equal("https://example.com/scim/v2/Users/u-1", copy.Members[0].Ref);
        Assert.Equal("W/\"gv1\"", copy.Meta!.Version);
    }

    [Fact]
    public void Error_RoundTrips_WithStatusAsString()
    {
        var error = new ScimError { ScimType = ScimErrorTypes.Uniqueness, Detail = "User name already exists.", Status = "409" };
        var json = Utf8(ScimJson.SerializeError(error));
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        Assert.Equal(ScimSchemas.Error, root.GetProperty("schemas")[0].GetString());
        Assert.Equal("409", root.GetProperty("status").GetString());
        Assert.Equal("uniqueness", root.GetProperty("scimType").GetString());
        Assert.Equal("User name already exists.", root.GetProperty("detail").GetString());

        var copy = ScimJson.DeserializeError(Encoding.UTF8.GetBytes(json));
        Assert.Equal("409", copy.Status);
        Assert.Equal(ScimErrorTypes.Uniqueness, copy.ScimType);
    }

    [Fact]
    public void PatchRequest_DeserializesOperations_WithCaseInsensitiveNames_AndOmitsNulls()
    {
        const string json = """
        {
          "schemas": ["urn:ietf:params:scim:api:messages:2.0:PatchOp"],
          "Operations": [
            {"op": "replace", "path": "active", "value": false},
            {"op": "remove", "path": "members[value eq \"u-1\"]"}
          ]
        }
        """;
        var patch = ScimJson.DeserializePatchRequest(Encoding.UTF8.GetBytes(json));
        Assert.Equal(2, patch.Operations.Count);
        Assert.Equal("replace", patch.Operations[0].Op);
        Assert.Equal("active", patch.Operations[0].Path);
        Assert.False(patch.Operations[0].Value!.Value.GetBoolean());
        Assert.Null(patch.Operations[1].Value);

        var serialized = Utf8(ScimJson.SerializePatchRequest(new ScimPatchRequest
        {
            Schemas = [ScimSchemas.PatchOp],
            Operations = [new ScimPatchOperation { Op = "remove", Path = "title" }],
        }));
        Assert.Contains("\"Operations\"", serialized);
        Assert.Contains(ScimSchemas.PatchOp, serialized);
        Assert.DoesNotContain("\"value\"", serialized, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ListResponse_UsesRfcCapitalizedResources()
    {
        var list = new ScimListResponse<ScimUser>
        {
            TotalResults = 1,
            StartIndex = 1,
            ItemsPerPage = 1,
            Resources = [new ScimUser { Id = "u-1", UserName = "alice" }],
        };
        var json = Utf8(ScimJson.SerializeUserList(list));
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        Assert.Equal(ScimSchemas.ListResponse, root.GetProperty("schemas")[0].GetString());
        Assert.Equal(1, root.GetProperty("totalResults").GetInt32());
        Assert.Equal(1, root.GetProperty("startIndex").GetInt32());
        Assert.Equal(1, root.GetProperty("itemsPerPage").GetInt32());
        Assert.Equal("u-1", root.GetProperty("Resources")[0].GetProperty("id").GetString());

        var copy = ScimJson.DeserializeUserList(Encoding.UTF8.GetBytes(json));
        Assert.Single(copy.Resources!);
        Assert.Equal("alice", copy.Resources![0].UserName);
    }
}
