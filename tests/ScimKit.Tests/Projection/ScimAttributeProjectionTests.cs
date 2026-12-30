using System.Text;
using System.Text.Json;
using ScimKit;
using ScimKit.Filter;
using ScimKit.Projection;
using Xunit;

namespace ScimKit.Tests.Projection;

public sealed class ScimAttributeProjectionTests
{
    private static IReadOnlyList<ScimAttributePath> Paths(string tokens) =>
        ScimAttributeProjectionPathParser.ParseList([tokens]);

    private static ScimUser User() => new()
    {
        Id = "u-1",
        ExternalId = "ext-1",
        UserName = "alice@example.com",
        DisplayName = "Alice Adams",
        Title = "Engineer",
        Active = true,
        Name = new ScimName { GivenName = "Alice", FamilyName = "Adams", Formatted = "Alice Adams" },
        Emails = [new ScimMultiValue { Value = "alice@work.example", Type = "work", Primary = true }, new ScimMultiValue { Value = "alice@home.example", Type = "home" }],
        Addresses = [new ScimAddress { StreetAddress = "1 Main", Type = "work", Primary = true }],
        Groups = [new ScimMemberReference { Value = "g-1", Display = "Admins", Type = "direct" }],
        EnterpriseUser = new ScimEnterpriseUser { Department = "Platform", EmployeeNumber = "E-1", Manager = new ScimManager { Value = "m-1", DisplayName = "Bob" } },
        Meta = new ScimMeta { ResourceType = "User", Created = new DateTimeOffset(2026, 1, 2, 0, 0, 0, TimeSpan.Zero), LastModified = new DateTimeOffset(2026, 1, 3, 0, 0, 0, TimeSpan.Zero), Location = "https://example.com/scim/v2/Users/u-1", Version = "W/\"v1\"" },
        Password = "secret",
    };

    private static ScimGroup Group() => new()
    {
        Id = "g-1",
        DisplayName = "Admins",
        ExternalId = "ext-g",
        Members = [new ScimMemberReference { Value = "u-1", Display = "Alice", Type = "User", Ref = "https://example.com/Users/u-1" }],
        Meta = new ScimMeta { ResourceType = "Group", Version = "W/\"g1\"" },
    };

    private static JsonElement Json(ScimUser user) => JsonDocument.Parse(ScimJson.SerializeUser(user)).RootElement.Clone();

    private static JsonElement Json(ScimGroup group) => JsonDocument.Parse(ScimJson.SerializeGroup(group)).RootElement.Clone();

    [Fact]
    public void AttributesUserName_ReturnsMinimumSetOnly()
    {
        var source = User();
        var projected = ScimAttributeProjection.Apply(source, Paths("userName"), null);
        var json = Json(projected);

        var names = json.EnumerateObject().Select(p => p.Name).ToArray();
        Assert.Equal(["schemas", "id", "userName"], names);
        Assert.Equal("alice@example.com", json.GetProperty("userName").GetString());
        Assert.Equal("u-1", json.GetProperty("id").GetString());
        Assert.Equal("secret", source.Password); // input untouched
        Assert.Equal("Alice Adams", source.DisplayName);
    }

    [Fact]
    public void AttributesSubAttributes_ProjectComplexAndMultiValuedSubAttributes()
    {
        var projected = ScimAttributeProjection.Apply(User(), Paths("name.givenName,emails.value,meta.created,addresses.streetAddress"), null);
        var json = Json(projected);

        Assert.Equal("Alice", json.GetProperty("name").GetProperty("givenName").GetString());
        Assert.False(json.GetProperty("name").TryGetProperty("familyName", out _));
        Assert.Equal(2, json.GetProperty("emails").GetArrayLength());
        Assert.True(json.GetProperty("emails")[0].TryGetProperty("value", out _));
        Assert.False(json.GetProperty("emails")[0].TryGetProperty("type", out _));
        Assert.True(json.GetProperty("meta").TryGetProperty("created", out _));
        Assert.False(json.GetProperty("meta").TryGetProperty("version", out _));
        Assert.True(json.GetProperty("addresses")[0].TryGetProperty("streetAddress", out _));
        Assert.False(json.GetProperty("addresses")[0].TryGetProperty("type", out _));
        Assert.False(json.TryGetProperty("active", out _));
        Assert.False(json.TryGetProperty("displayName", out _));
    }

    [Fact]
    public void Attributes_MultipleSubAttributesOfSameList_MergeIntoOneItem()
    {
        var projected = ScimAttributeProjection.Apply(User(), Paths("emails.value,emails.type"), null);
        var json = Json(projected);
        var email = json.GetProperty("emails")[0];
        Assert.Equal("alice@work.example", email.GetProperty("value").GetString());
        Assert.Equal("work", email.GetProperty("type").GetString());
        Assert.False(email.TryGetProperty("primary", out _));
    }

    [Fact]
    public void Attributes_EnterpriseWholeAndPartial()
    {
        var whole = Json(ScimAttributeProjection.Apply(User(), Paths("urn:ietf:params:scim:schemas:extension:enterprise:2.0:User"), null));
        Assert.Equal("Platform", whole.GetProperty(ScimSchemas.EnterpriseUser).GetProperty("department").GetString());
        Assert.Equal("E-1", whole.GetProperty(ScimSchemas.EnterpriseUser).GetProperty("employeeNumber").GetString());
        Assert.Equal(ScimSchemas.EnterpriseUser, whole.GetProperty("schemas")[1].GetString());

        var partial = Json(ScimAttributeProjection.Apply(User(), Paths("urn:ietf:params:scim:schemas:extension:enterprise:2.0:User:department"), null));
        Assert.Equal("Platform", partial.GetProperty(ScimSchemas.EnterpriseUser).GetProperty("department").GetString());
        Assert.False(partial.GetProperty(ScimSchemas.EnterpriseUser).TryGetProperty("employeeNumber", out _));
        Assert.False(partial.GetProperty(ScimSchemas.EnterpriseUser).TryGetProperty("manager", out _));

        var manager = Json(ScimAttributeProjection.Apply(User(), Paths("urn:ietf:params:scim:schemas:extension:enterprise:2.0:User:manager.displayName"), null));
        Assert.Equal("Bob", manager.GetProperty(ScimSchemas.EnterpriseUser).GetProperty("manager").GetProperty("displayName").GetString());
        Assert.False(manager.GetProperty(ScimSchemas.EnterpriseUser).GetProperty("manager").TryGetProperty("value", out _));
    }

    [Fact]
    public void ExcludedAttributes_RemoveWholeAttributesAndSubAttributes()
    {
        var excluded = Json(ScimAttributeProjection.Apply(User(), null, Paths("emails,meta,password,id,schemas")));
        Assert.False(excluded.TryGetProperty("emails", out _));
        Assert.False(excluded.TryGetProperty("meta", out _));
        Assert.True(excluded.TryGetProperty("id", out _));
        Assert.True(excluded.TryGetProperty("schemas", out _));
        Assert.True(excluded.TryGetProperty("userName", out _));
        Assert.True(excluded.TryGetProperty("active", out _));
        Assert.False(excluded.TryGetProperty("password", out _));

        var partial = Json(ScimAttributeProjection.Apply(User(), null, Paths("name.givenName,emails.type,meta.version")));
        Assert.False(partial.GetProperty("name").TryGetProperty("givenName", out _));
        Assert.Equal("Adams", partial.GetProperty("name").GetProperty("familyName").GetString());
        Assert.False(partial.GetProperty("emails")[0].TryGetProperty("type", out _));
        Assert.Equal("alice@work.example", partial.GetProperty("emails")[0].GetProperty("value").GetString());
        Assert.False(partial.GetProperty("meta").TryGetProperty("version", out _));
        Assert.True(partial.GetProperty("meta").TryGetProperty("created", out _));
    }

    [Fact]
    public void ExcludedAttributes_EnterpriseWholeRemovesExtensionAndSchema()
    {
        var excluded = Json(ScimAttributeProjection.Apply(User(), null, Paths("urn:ietf:params:scim:schemas:extension:enterprise:2.0:User")));
        Assert.False(excluded.TryGetProperty(ScimSchemas.EnterpriseUser, out _));
        Assert.Single(excluded.GetProperty("schemas").EnumerateArray());
    }

    [Fact]
    public void AttributesTakePrecedenceOverExcludedAttributes()
    {
        var projected = Json(ScimAttributeProjection.Apply(User(), Paths("displayName"), Paths("displayName")));
        Assert.Equal("Alice Adams", projected.GetProperty("displayName").GetString());
        Assert.False(projected.TryGetProperty("userName", out _));
    }

    [Fact]
    public void UnknownAndMalformedProjectionPaths_AreIgnored()
    {
        var projected = Json(ScimAttributeProjection.Apply(User(), Paths("unknown, emails[bad, not a path"), null));
        Assert.Equal("u-1", projected.GetProperty("id").GetString());
        Assert.False(projected.TryGetProperty("userName", out _));

        var excluded = Json(ScimAttributeProjection.Apply(User(), null, Paths("unknown,not a path")));
        Assert.Equal("alice@example.com", excluded.GetProperty("userName").GetString());
    }

    [Fact]
    public void Projection_DoesNotMutateSourceResource()
    {
        var source = User();
        _ = ScimAttributeProjection.Apply(source, null, Paths("emails,name.givenName,meta"));
        Assert.Equal("Alice", source.Name!.GivenName);
        Assert.Equal(2, source.Emails!.Count);
        Assert.NotNull(source.Meta);
    }

    [Fact]
    public void GroupProjection_AndExclusion()
    {
        var projected = Json(ScimAttributeProjection.Apply(Group(), Paths("displayName,members.value"), null));
        Assert.Equal(["schemas", "id", "displayName", "members"], projected.EnumerateObject().Select(p => p.Name).ToArray());
        Assert.Equal("Admins", projected.GetProperty("displayName").GetString());
        Assert.True(projected.GetProperty("members")[0].TryGetProperty("value", out _));
        Assert.False(projected.GetProperty("members")[0].TryGetProperty("display", out _));

        var excluded = Json(ScimAttributeProjection.Apply(Group(), null, Paths("members,meta")));
        Assert.False(excluded.TryGetProperty("members", out _));
        Assert.False(excluded.TryGetProperty("meta", out _));
        Assert.Equal("ext-g", excluded.GetProperty("externalId").GetString());
    }

    [Fact]
    public void ProjectionPathParser_ParsesCommaSeparatedTokens()
    {
        var paths = ScimAttributeProjectionPathParser.ParseList(["name.givenName, emails.value", "urn:ietf:params:scim:schemas:extension:enterprise:2.0:User", "urn:example:custom:User:attr"]);
        Assert.Equal(4, paths.Count);
        Assert.Equal("givenName", paths[0].SubAttribute);
        Assert.Equal("emails", paths[1].Attribute);
        Assert.True(paths[2].IsSchemaOnly);
        Assert.Equal("urn:example:custom:User", paths[3].SchemaUri);
        Assert.Equal("attr", paths[3].Attribute);
    }
}
