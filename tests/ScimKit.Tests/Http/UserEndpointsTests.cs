using System.Net;
using System.Text;
using System.Text.Json;
using ScimKit;
using ScimKit.Testing;
using Xunit;

namespace ScimKit.Tests.Http;

public sealed class UserEndpointsTests : HttpTestBase
{
    [Fact]
    public async Task Create_Returns201_LocationEtagAndServerControlledFields()
    {
        var response = await Client.CreateUserRawAsync("""
        {
          "schemas": ["urn:ietf:params:scim:schemas:core:2.0:User"],
          "id": "client-id",
          "userName": "alice@example.com",
          "displayName": "Alice",
          "password": "top-secret-password",
          "groups": [{"value": "fake"}],
          "meta": {"resourceType": "Hacked", "version": "W/\"client\"", "created": "1999-01-01T00:00:00Z"},
          "unknownAttribute": "ignored"
        }
        """);

        Assert.Equal(201, response.StatusCode);
        Assert.StartsWith("application/scim+json", response.ContentType, StringComparison.OrdinalIgnoreCase);
        var user = response.Resource!;
        Assert.NotEqual("client-id", user.Id);
        Assert.Equal("alice@example.com", user.UserName);
        Assert.Equal("User", user.Meta!.ResourceType);
        Assert.Equal($"http://localhost/scim/v2/Users/{user.Id}", user.Meta.Location);
        Assert.Equal(response.ETag, user.Meta.Version);
        Assert.Equal(user.Meta.Location, response.Location);
        Assert.NotNull(user.Meta.Created);
        Assert.Equal(user.Meta.Created, user.Meta.LastModified);
        Assert.Null(user.Groups);
        Assert.Null(user.Password);
        Assert.DoesNotContain("top-secret-password", response.RawBody!, StringComparison.Ordinal);
        Assert.DoesNotContain("password", response.RawBody!, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("unknownAttribute", response.RawBody!, StringComparison.Ordinal);
        Assert.Equal("alice@example.com", await FirstUserNameAsync(Client));
    }

    [Fact]
    public async Task Create_ValidatesSchemaUserNameUniquenessAndSyntax()
    {
        var missingName = await Client.CreateUserRawAsync("""{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"]}""");
        Assert.Equal(400, missingName.StatusCode);
        Assert.Equal(ScimErrorTypes.InvalidValue, missingName.Error?.ScimType);

        var whitespaceName = await Client.CreateUserAsync(new ScimUser { UserName = "   ", DisplayName = "X" });
        Assert.Equal(400, whitespaceName.StatusCode);
        Assert.Equal(ScimErrorTypes.InvalidValue, whitespaceName.Error?.ScimType);

        var wrongSchema = await Client.CreateUserRawAsync("""{"schemas":["urn:example:wrong"],"userName":"x@example.com"}""");
        Assert.Equal(400, wrongSchema.StatusCode);
        Assert.Equal(ScimErrorTypes.InvalidValue, wrongSchema.Error?.ScimType);

        var missingSchemas = await Client.CreateUserRawAsync("""{"userName":"no-schema@example.com"}""");
        Assert.Equal(400, missingSchemas.StatusCode);
        Assert.Equal(ScimErrorTypes.InvalidValue, missingSchemas.Error?.ScimType);

        var tooLong = await Client.CreateUserAsync(new ScimUser { UserName = new string('a', 300) + "@example.com", DisplayName = "X" });
        Assert.Equal(400, tooLong.StatusCode);
        Assert.Equal(ScimErrorTypes.InvalidValue, tooLong.Error?.ScimType);

        var tooLongDisplay = await Client.CreateUserAsync(new ScimUser { UserName = "long-display@example.com", DisplayName = new string('d', 300) });
        Assert.Equal(400, tooLongDisplay.StatusCode);
        Assert.Equal(ScimErrorTypes.InvalidValue, tooLongDisplay.Error?.ScimType);

        var malformed = await Client.CreateUserRawAsync("""{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":""");
        Assert.Equal(400, malformed.StatusCode);
        Assert.Equal(ScimErrorTypes.InvalidSyntax, malformed.Error?.ScimType);

        var empty = await Client.CreateUserRawAsync("");
        Assert.Equal(400, empty.StatusCode);
        Assert.Equal(ScimErrorTypes.InvalidSyntax, empty.Error?.ScimType);

        var first = await Client.CreateUserAsync(new ScimUser { UserName = "Alice@Example.com" });
        Assert.Equal(201, first.StatusCode);
        var duplicate = await Client.CreateUserAsync(new ScimUser { UserName = "alice@example.com" });
        Assert.Equal(409, duplicate.StatusCode);
        Assert.Equal(ScimErrorTypes.Uniqueness, duplicate.Error?.ScimType);
        Assert.Equal("409", duplicate.Error?.Status);
        Assert.DoesNotContain("alice", duplicate.Error?.Detail ?? string.Empty, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Create_RejectsUnsupportedContentTypesAndEmptyContentType()
    {
        using var textPlain = await Client.SendRawAsync(HttpMethod.Post, "/Users", "{}", contentType: "text/plain");
        Assert.Equal(415, (int)textPlain.StatusCode);
        var error = ScimJson.DeserializeError(await textPlain.Content.ReadAsByteArrayAsync());
        Assert.Equal("415", error.Status);
        Assert.StartsWith("application/scim+json", textPlain.Content.Headers.ContentType?.ToString());

        using var noContentType = await Client.SendRawAsync(HttpMethod.Post, "/Users", "{}", contentType: null);
        Assert.Equal(415, (int)noContentType.StatusCode);

        var applicationJson = await Client.SendRawAsync(HttpMethod.Post, "/Users", """{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"json@example.com"}""", contentType: "application/json; charset=utf-8");
        Assert.Equal(201, (int)applicationJson.StatusCode);
    }

    [Fact]
    public async Task Get_ReturnsEtag_SupportsIfNoneMatch_AndHidesOtherTenants()
    {
        var created = await Client.CreateUserAsync(new ScimUser { UserName = "get@example.com", DisplayName = "Get User" });
        var user = created.Resource!;

        var get = await Client.GetUserAsync(user.Id!);
        Assert.Equal(200, get.StatusCode);
        Assert.Equal(created.ETag, get.ETag);
        Assert.Equal("Get User", get.Resource!.DisplayName);
        Assert.StartsWith("application/scim+json", get.ContentType);

        var notModified = await Client.GetUserAsync(user.Id!, ifNoneMatch: created.ETag);
        Assert.Equal(304, notModified.StatusCode);
        Assert.Equal(created.ETag, notModified.ETag);
        Assert.Equal(string.Empty, notModified.RawBody);

        var otherTenant = await Server.CreateClient(ScimTestServer.OtherTenantId).GetUserAsync(user.Id!);
        Assert.Equal(404, otherTenant.StatusCode);
        Assert.Null(otherTenant.Error?.ScimType);
        Assert.Equal("404", otherTenant.Error?.Status);
        Assert.StartsWith("application/scim+json", otherTenant.ContentType);
    }

    [Fact]
    public async Task Put_ReplacesResource_PreservesCreated_AndIgnoresReadOnlyInput()
    {
        var created = await Client.CreateUserAsync(new ScimUser
        {
            UserName = "put@example.com",
            DisplayName = "Before",
            Title = "Title",
            Emails = [new ScimMultiValue { Value = "put@example.com", Type = "work" }],
            EnterpriseUser = new ScimEnterpriseUser { Department = "Old" },
        });
        var user = created.Resource!;
        var createdTime = user.Meta!.Created;

        var replacement = new ScimUser
        {
            Id = "client-id-ignored",
            UserName = "put@example.com",
            DisplayName = "After",
            Active = false,
            Meta = new ScimMeta { ResourceType = "Hacked", Version = "W/\"client\"", Created = new DateTimeOffset(1999, 1, 1, 0, 0, 0, TimeSpan.Zero) },
        };
        var put = await Client.ReplaceUserAsync(user.Id!, replacement, ifMatch: created.ETag!);
        Assert.Equal(200, put.StatusCode);
        Assert.Equal(user.Id, put.Resource!.Id);
        Assert.Equal("After", put.Resource.DisplayName);
        Assert.False(put.Resource.Active);
        Assert.Null(put.Resource.Title);
        Assert.Null(put.Resource.Emails);
        Assert.Null(put.Resource.EnterpriseUser);
        Assert.Equal(createdTime, put.Resource.Meta!.Created);
        Assert.NotEqual(created.ETag, put.ETag);
        Assert.Equal("User", put.Resource.Meta.ResourceType);
        Assert.Equal(ScimSchemas.User, Assert.Single(put.Resource.Schemas));

        var stale = await Client.ReplaceUserAsync(user.Id!, replacement, ifMatch: created.ETag!);
        Assert.Equal(412, stale.StatusCode);
        Assert.Equal(ScimErrorTypes.InvalidVers, stale.Error?.ScimType);

        var wildcard = await Client.ReplaceUserAsync(user.Id!, replacement, ifMatch: "*");
        Assert.Equal(200, wildcard.StatusCode);
        Assert.NotEqual(put.ETag, wildcard.ETag);

        var listForm = await Client.ReplaceUserAsync(user.Id!, replacement, ifMatch: $"W/\"nope\", {wildcard.ETag}");
        Assert.Equal(200, listForm.StatusCode);

        var missing = await Client.ReplaceUserAsync("missing", replacement);
        Assert.Equal(404, missing.StatusCode);

        var duplicateName = await Client.CreateUserAsync(new ScimUser { UserName = "taken@example.com" });
        Assert.Equal(201, duplicateName.StatusCode);
        var conflict = await Client.ReplaceUserAsync(user.Id!, new ScimUser { UserName = "TAKEN@example.com" });
        Assert.Equal(409, conflict.StatusCode);
        Assert.Equal(ScimErrorTypes.Uniqueness, conflict.Error?.ScimType);
    }

    [Fact]
    public async Task Patch_UpdatesFields_TracksVersion_AndRejectsStaleIfMatch()
    {
        var created = await Client.CreateUserAsync(new ScimUser
        {
            UserName = "patch@example.com",
            DisplayName = "Before",
            Title = "Engineer",
            Emails = [new ScimMultiValue { Value = "patch@example.com", Type = "work", Primary = true }],
        });
        var user = created.Resource!;
        var etag = created.ETag!;

        var patched = await Client.PatchUserAsync(user.Id!,
        [
            Op("replace", "displayName", "\"After\""),
            Op("replace", "active", "\"False\""),
            Op("add", "emails", """[{"value":"second@example.com","type":"home"}]"""),
            Op("replace", "urn:ietf:params:scim:schemas:extension:enterprise:2.0:User:department", "\"Platform\""),
        ], etag);
        Assert.Equal(200, patched.StatusCode);
        Assert.Equal("After", patched.Resource!.DisplayName);
        Assert.False(patched.Resource.Active);
        Assert.Equal(2, patched.Resource.Emails!.Count);
        Assert.Equal("Platform", patched.Resource.EnterpriseUser?.Department);
        Assert.Contains(ScimSchemas.EnterpriseUser, patched.Resource.Schemas);
        Assert.NotEqual(etag, patched.ETag);
        Assert.Equal(created.Resource!.Meta!.Created, patched.Resource.Meta!.Created);

        var stale = await Client.PatchUserAsync(user.Id!, [Op("replace", "title", "\"X\"")], etag);
        Assert.Equal(412, stale.StatusCode);
        Assert.Equal(ScimErrorTypes.InvalidVers, stale.Error?.ScimType);

        var afterStale = await Client.GetUserAsync(user.Id!);
        Assert.Equal("After", afterStale.Resource!.DisplayName);
        Assert.NotEqual("X", afterStale.Resource.Title);

        var current = patched.ETag!;
        var noOp = await Client.PatchUserAsync(user.Id!, [Op("add", "emails", """[{"value":"second@example.com","type":"other"}]""")], current);
        Assert.Equal(200, noOp.StatusCode);
        Assert.Equal(current, noOp.ETag);
        Assert.Equal(patched.Resource.Meta.LastModified, noOp.Resource!.Meta!.LastModified);
        Assert.Equal("home", noOp.Resource.Emails!.Single(e => e.Value == "second@example.com").Type);
    }

    [Fact]
    public async Task Patch_ReturnsRfcErrorsForMalformedOrUnsupportedOperations()
    {
        var created = await Client.CreateUserAsync(new ScimUser { UserName = "errors@example.com", Title = "Engineer" });
        var id = created.Resource!.Id!;

        var invalidOp = await Client.PatchUserAsync(id, [Op("merge", "title", "\"X\"")]);
        Assert.Equal(400, invalidOp.StatusCode);
        Assert.Equal(ScimErrorTypes.InvalidSyntax, invalidOp.Error?.ScimType);

        var removeNoPath = await Client.PatchUserAsync(id, [Op("remove")]);
        Assert.Equal(400, removeNoPath.StatusCode);
        Assert.Equal(ScimErrorTypes.NoTarget, removeNoPath.Error?.ScimType);

        var readOnly = await Client.PatchUserAsync(id, [Op("replace", "id", "\"x\"")]);
        Assert.Equal(400, readOnly.StatusCode);
        Assert.Equal(ScimErrorTypes.Mutability, readOnly.Error?.ScimType);

        var unknownPath = await Client.PatchUserAsync(id, [Op("replace", "doesNotExist", "\"x\"")]);
        Assert.Equal(400, unknownPath.StatusCode);
        Assert.Equal(ScimErrorTypes.InvalidPath, unknownPath.Error?.ScimType);

        var noTarget = await Client.PatchUserAsync(id, [Op("replace", "emails[type eq \"work\"].value", "\"x@y\"")]);
        Assert.Equal(400, noTarget.StatusCode);
        Assert.Equal(ScimErrorTypes.NoTarget, noTarget.Error?.ScimType);

        var missingValue = await Client.PatchUserAsync(id, [Op("replace", "title")]);
        Assert.Equal(400, missingValue.StatusCode);
        Assert.Equal(ScimErrorTypes.InvalidSyntax, missingValue.Error?.ScimType);

        const string wrongSchema = """{"schemas":["urn:example:wrong"],"Operations":[{"op":"replace","path":"title","value":"x"}]}""";
        var wrongSchemaResponse = await Client.PatchUserRawAsync(id, wrongSchema);
        Assert.Equal(400, wrongSchemaResponse.StatusCode);
        Assert.Equal(ScimErrorTypes.InvalidValue, wrongSchemaResponse.Error?.ScimType);

        const string missingSchema = """{"Operations":[{"op":"replace","path":"title","value":"x"}]}""";
        var missingSchemaResponse = await Client.PatchUserRawAsync(id, missingSchema);
        Assert.Equal(400, missingSchemaResponse.StatusCode);
        Assert.Equal(ScimErrorTypes.InvalidValue, missingSchemaResponse.Error?.ScimType);

        const string noOperations = """{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[]}""";
        var noOpsResponse = await Client.PatchUserRawAsync(id, noOperations);
        Assert.Equal(400, noOpsResponse.StatusCode);
        Assert.Equal(ScimErrorTypes.InvalidSyntax, noOpsResponse.Error?.ScimType);

        var malformed = await Client.PatchUserRawAsync(id, """{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[""");
        Assert.Equal(400, malformed.StatusCode);
        Assert.Equal(ScimErrorTypes.InvalidSyntax, malformed.Error?.ScimType);

        var missing = await Client.PatchUserAsync("missing", [Op("replace", "title", "\"X\"")]);
        Assert.Equal(404, missing.StatusCode);
    }

    [Fact]
    public async Task Delete_RemovesUser_AndMemberships_WithNoContent()
    {
        var user = (await Client.CreateUserAsync(new ScimUser { UserName = "delete@example.com", DisplayName = "Delete Me" })).Resource!;
        var group = (await Client.CreateGroupAsync(new ScimGroup { DisplayName = "Delete Group", Members = [new ScimMemberReference { Value = user.Id, Type = "User" }] })).Resource!;
        var groupEtag = (await Client.GetGroupAsync(group.Id!)).ETag!;

        var stale = await Client.DeleteUserAsync(user.Id!, ifMatch: "W/\"stale\"");
        Assert.Equal(412, stale.StatusCode);
        Assert.Equal(ScimErrorTypes.InvalidVers, stale.Error?.ScimType);
        Assert.Equal(200, (await Client.GetUserAsync(user.Id!)).StatusCode);

        var deleted = await Client.DeleteUserAsync(user.Id!);
        Assert.Equal(204, deleted.StatusCode);
        Assert.Equal(string.Empty, deleted.RawBody);
        Assert.Equal(404, (await Client.GetUserAsync(user.Id!)).StatusCode);
        Assert.Equal(404, (await Client.DeleteUserAsync(user.Id!)).StatusCode);

        var groupAfter = await Client.GetGroupAsync(group.Id!);
        Assert.Null(groupAfter.Resource!.Members);
        Assert.NotEqual(groupEtag, groupAfter.ETag);
    }

    [Fact]
    public async Task List_SupportsFilterSortPagingProjectionAndRejectsBadQuery()
    {
        var users = new List<ScimUser>();
        foreach (var name in new[] { "alice@example.com", "Alex@example.com", "bob@example.com", "carol@example.com" })
        {
            var created = await Client.CreateUserAsync(new ScimUser
            {
                UserName = name,
                DisplayName = name.Split('@')[0],
                Active = !name.StartsWith("bob", StringComparison.Ordinal),
                Title = "Engineer",
                Emails = [new ScimMultiValue { Value = name, Type = "work", Primary = true }],
            });
            users.Add(created.Resource!);
        }

        var filtered = await Client.ListUsersAsync(ScimTestClient.BuildQuery(filter: "active eq true and userName sw \"al\"", sortBy: "userName", sortOrder: "descending"));
        Assert.Equal(200, filtered.StatusCode);
        Assert.Equal(2, filtered.Resource!.TotalResults);
        Assert.Equal(2, filtered.Resource.ItemsPerPage);
        Assert.Equal(1, filtered.Resource.StartIndex);
        Assert.Equal(["alice@example.com", "Alex@example.com"], filtered.Resource.Resources!.Select(u => u.UserName));
        Assert.All(filtered.Resource.Resources!, u => Assert.Contains(ScimSchemas.User, u.Schemas));

        var page = await Client.ListUsersAsync(ScimTestClient.BuildQuery(startIndex: 2, count: 2, sortBy: "userName", sortOrder: "ascending"));
        Assert.Equal(4, page.Resource!.TotalResults);
        Assert.Equal(2, page.Resource.StartIndex);
        Assert.Equal(2, page.Resource.ItemsPerPage);
        Assert.Equal(["alice@example.com", "bob@example.com"], page.Resource.Resources!.Select(u => u.UserName));

        var zero = await Client.ListUsersAsync(ScimTestClient.BuildQuery(count: 0));
        Assert.Equal(4, zero.Resource!.TotalResults);
        Assert.Equal(0, zero.Resource.ItemsPerPage);
        Assert.Empty(zero.Resource.Resources!);

        var negativeStart = await Client.ListUsersAsync(ScimTestClient.BuildQuery(startIndex: -5, count: 1, sortBy: "userName"));
        Assert.Equal(1, negativeStart.Resource!.StartIndex);
        Assert.Equal("Alex@example.com", negativeStart.Resource.Resources![0].UserName);

        var projected = await Client.ListUsersAsync(ScimTestClient.BuildQuery(filter: "userName eq \"alice@example.com\"", attributes: "userName,emails.value"));
        using var projectedJson = JsonDocument.Parse(projected.RawBody!);
        var resource = projectedJson.RootElement.GetProperty("Resources")[0];
        Assert.Equal(["schemas", "id", "userName", "emails"], resource.EnumerateObject().Select(p => p.Name).ToArray());
        Assert.False(resource.GetProperty("emails")[0].TryGetProperty("type", out _));

        var excluded = await Client.ListUsersAsync(ScimTestClient.BuildQuery(filter: "userName eq \"alice@example.com\"", excludedAttributes: "emails,meta"));
        using var excludedJson = JsonDocument.Parse(excluded.RawBody!);
        var excludedResource = excludedJson.RootElement.GetProperty("Resources")[0];
        Assert.False(excludedResource.TryGetProperty("emails", out _));
        Assert.False(excludedResource.TryGetProperty("meta", out _));
        Assert.True(excludedResource.TryGetProperty("title", out _));

        var badFilter = await Client.ListUsersAsync(ScimTestClient.BuildQuery(filter: "userName eq"));
        Assert.Equal(400, badFilter.StatusCode);
        Assert.Equal(ScimErrorTypes.InvalidFilter, badFilter.Error?.ScimType);

        var longFilter = await Client.ListUsersAsync(ScimTestClient.BuildQuery(filter: "userName eq \"" + new string('a', 5000) + "\""));
        Assert.Equal(400, longFilter.StatusCode);
        Assert.Equal(ScimErrorTypes.InvalidFilter, longFilter.Error?.ScimType);

        var badSort = await Client.ListUsersAsync(ScimTestClient.BuildQuery(sortBy: "emails.value"));
        Assert.Equal(400, badSort.StatusCode);
        Assert.Equal(ScimErrorTypes.InvalidValue, badSort.Error?.ScimType);

        var badCount = await Client.ListUsersAsync("?count=-1");
        Assert.Equal(400, badCount.StatusCode);
        Assert.Equal(ScimErrorTypes.InvalidValue, badCount.Error?.ScimType);

        var nonNumericCount = await Client.ListUsersAsync("?count=abc");
        Assert.Equal(400, nonNumericCount.StatusCode);
        Assert.Equal(ScimErrorTypes.InvalidValue, nonNumericCount.Error?.ScimType);

        var badSortOrder = await Client.ListUsersAsync("?sortBy=userName&sortOrder=sideways");
        Assert.Equal(400, badSortOrder.StatusCode);
        Assert.Equal(ScimErrorTypes.InvalidValue, badSortOrder.Error?.ScimType);
    }

    [Fact]
    public async Task SingleResourceOperations_HonorAttributesAndExcludedAttributes()
    {
        var created = await Client.CreateUserAsync(new ScimUser
        {
            UserName = "projection@example.com",
            DisplayName = "Projection User",
            Title = "Engineer",
            Emails = [new ScimMultiValue { Value = "projection@example.com", Type = "work" }],
        });
        var id = created.Resource!.Id!;

        var get = await Client.GetUserAsync(id, "?attributes=userName,title");
        Assert.Equal(200, get.StatusCode);
        Assert.Equal(created.ETag, get.ETag);
        using (var doc = JsonDocument.Parse(get.RawBody!))
        {
            Assert.Equal(["schemas", "id", "userName", "title"], doc.RootElement.EnumerateObject().Select(p => p.Name).ToArray());
            Assert.Equal("projection@example.com", doc.RootElement.GetProperty("userName").GetString());
            Assert.Equal("Engineer", doc.RootElement.GetProperty("title").GetString());
        }

        var excluded = await Client.GetUserAsync(id, "?excludedAttributes=emails,meta");
        using (var doc = JsonDocument.Parse(excluded.RawBody!))
        {
            Assert.False(doc.RootElement.TryGetProperty("emails", out _));
            Assert.False(doc.RootElement.TryGetProperty("meta", out _));
            Assert.Equal("Projection User", doc.RootElement.GetProperty("displayName").GetString());
        }

        var postBody = """{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"post-projection@example.com","displayName":"Post Projection","title":"T"}""";
        using var postResponse = await Client.SendRawAsync(HttpMethod.Post, "/Users?attributes=userName", postBody);
        Assert.Equal(201, (int)postResponse.StatusCode);
        Assert.NotNull(postResponse.Headers.Location);
        using (var doc = JsonDocument.Parse(await postResponse.Content.ReadAsByteArrayAsync()))
        {
            Assert.Equal(["schemas", "id", "userName"], doc.RootElement.EnumerateObject().Select(p => p.Name).ToArray());
        }

        var patchBody = """{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[{"op":"replace","path":"title","value":"Principal"}]}""";
        using var patchResponse = await Client.SendRawAsync(HttpMethod.Patch, $"/Users/{id}?excludedAttributes=meta,emails", patchBody);
        Assert.Equal(200, (int)patchResponse.StatusCode);
        Assert.NotNull(patchResponse.Headers.ETag);
        using (var doc = JsonDocument.Parse(await patchResponse.Content.ReadAsByteArrayAsync()))
        {
            Assert.Equal("Principal", doc.RootElement.GetProperty("title").GetString());
            Assert.False(doc.RootElement.TryGetProperty("meta", out _));
            Assert.False(doc.RootElement.TryGetProperty("emails", out _));
        }
    }

    [Fact]
    public async Task CountAboveMaxPageSize_IsClamped()
    {
        await using var server = await ScimTestServer.CreateAsync(options => options.MaxPageSize = 2);
        var client = server.CreateClient();
        for (var i = 0; i < 5; i++)
        {
            Assert.Equal(201, (await client.CreateUserAsync(new ScimUser { UserName = $"u{i}@example.com" })).StatusCode);
        }

        var response = await client.ListUsersAsync("?count=100");
        Assert.Equal(200, response.StatusCode);
        Assert.Equal(2, response.Resource!.ItemsPerPage);
        Assert.Equal(5, response.Resource.TotalResults);
        Assert.Equal(2, response.Resource.Resources!.Count);
    }

    private static async Task<string?> FirstUserNameAsync(ScimTestClient client)
    {
        var list = await client.ListUsersAsync();
        return list.Resource?.Resources?.FirstOrDefault()?.UserName;
    }
}
