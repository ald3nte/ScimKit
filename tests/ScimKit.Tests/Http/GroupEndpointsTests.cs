using ScimKit;
using ScimKit.Testing;
using Xunit;

namespace ScimKit.Tests.Http;

public sealed class GroupEndpointsTests : HttpTestBase
{
    private static async Task<ScimUser> CreateUserAsync(ScimTestClient client, string userName, string? displayName = null) =>
        (await client.CreateUserAsync(new ScimUser { UserName = userName, DisplayName = displayName ?? userName })).Resource!;

    [Fact]
    public async Task Create_ValidatesRequiredDisplayName_SchemaAndUniqueness()
    {
        var missingName = await Client.CreateGroupRawAsync("""{"schemas":["urn:ietf:params:scim:schemas:core:2.0:Group"]}""");
        Assert.Equal(400, missingName.StatusCode);
        Assert.Equal(ScimErrorTypes.InvalidValue, missingName.Error?.ScimType);

        var wrongSchema = await Client.CreateGroupRawAsync("""{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"displayName":"X"}""");
        Assert.Equal(400, wrongSchema.StatusCode);
        Assert.Equal(ScimErrorTypes.InvalidValue, wrongSchema.Error?.ScimType);

        var missingSchemas = await Client.CreateGroupRawAsync("""{"displayName":"No Schema"}""");
        Assert.Equal(400, missingSchemas.StatusCode);
        Assert.Equal(ScimErrorTypes.InvalidValue, missingSchemas.Error?.ScimType);

        var tooLong = await Client.CreateGroupAsync(new ScimGroup { DisplayName = new string('g', 300) });
        Assert.Equal(400, tooLong.StatusCode);
        Assert.Equal(ScimErrorTypes.InvalidValue, tooLong.Error?.ScimType);

        var created = await Client.CreateGroupAsync(new ScimGroup { DisplayName = "Admins" });
        Assert.Equal(201, created.StatusCode);
        Assert.Equal("Admins", created.Resource!.DisplayName);
        Assert.Equal("Group", created.Resource.Meta!.ResourceType);
        Assert.Equal($"http://localhost/scim/v2/Groups/{created.Resource.Id}", created.Resource.Meta.Location);
        Assert.Equal(created.ETag, created.Resource.Meta.Version);
        Assert.Equal(created.Resource.Meta.Location, created.Location);

        var duplicate = await Client.CreateGroupAsync(new ScimGroup { DisplayName = "ADMINS" });
        Assert.Equal(409, duplicate.StatusCode);
        Assert.Equal(ScimErrorTypes.Uniqueness, duplicate.Error?.ScimType);
        Assert.DoesNotContain("admins", duplicate.Error?.Detail ?? string.Empty, StringComparison.OrdinalIgnoreCase);

        var otherTenant = await Server.CreateClient(ScimTestServer.OtherTenantId).CreateGroupAsync(new ScimGroup { DisplayName = "Admins" });
        Assert.Equal(201, otherTenant.StatusCode);
    }

    [Fact]
    public async Task Members_AreHydratedValidatedDeduplicatedAndProtectedFromCrossTenantOrSelf()
    {
        var user = await CreateUserAsync(Client, "member@example.com", "Member User");
        var nested = (await Client.CreateGroupAsync(new ScimGroup { DisplayName = "Nested Group" })).Resource!;

        var created = await Client.CreateGroupAsync(new ScimGroup
        {
            DisplayName = "Parent Group",
            Members =
            [
                new ScimMemberReference { Value = user.Id, Type = "user", Display = "Spoofed", Ref = "https://evil.example/x" },
                new ScimMemberReference { Value = user.Id!, Type = "User" },
                new ScimMemberReference { Value = nested.Id, Type = "Group" },
            ],
        });
        Assert.Equal(201, created.StatusCode);
        var group = created.Resource!;
        Assert.Equal(2, group.Members!.Count);
        var userMember = group.Members[0];
        Assert.Equal(user.Id, userMember.Value);
        Assert.Equal("User", userMember.Type);
        Assert.Equal("Member User", userMember.Display);
        Assert.Equal($"http://localhost/scim/v2/Users/{user.Id}", userMember.Ref);
        var groupMember = group.Members[1];
        Assert.Equal("Group", groupMember.Type);
        Assert.Equal("Nested Group", groupMember.Display);
        Assert.Equal($"http://localhost/scim/v2/Groups/{nested.Id}", groupMember.Ref);

        var get = await Client.GetGroupAsync(group.Id!);
        Assert.Equal(2, get.Resource!.Members!.Count);
        Assert.Equal($"http://localhost/scim/v2/Users/{user.Id}", get.Resource.Members[0].Ref);

        var projected = await Client.GetGroupAsync(group.Id!, "?attributes=displayName,members.value");
        using (var doc = System.Text.Json.JsonDocument.Parse(projected.RawBody!))
        {
            Assert.Equal(["schemas", "id", "displayName", "members"], doc.RootElement.EnumerateObject().Select(p => p.Name).ToArray());
            Assert.True(doc.RootElement.GetProperty("members")[0].TryGetProperty("value", out _));
            Assert.False(doc.RootElement.GetProperty("members")[0].TryGetProperty("display", out _));
        }

        var unknown = await Client.CreateGroupAsync(new ScimGroup
        {
            DisplayName = "Bad Member Group",
            Members = [new ScimMemberReference { Value = "does-not-exist", Type = "User" }],
        });
        Assert.Equal(400, unknown.StatusCode);
        Assert.Equal(ScimErrorTypes.InvalidValue, unknown.Error?.ScimType);
        Assert.DoesNotContain("does-not-exist", unknown.Error?.Detail ?? string.Empty, StringComparison.Ordinal);

        var badType = await Client.CreateGroupAsync(new ScimGroup
        {
            DisplayName = "Bad Type Group",
            Members = [new ScimMemberReference { Value = user.Id, Type = "Robot" }],
        });
        Assert.Equal(400, badType.StatusCode);
        Assert.Equal(ScimErrorTypes.InvalidValue, badType.Error?.ScimType);

        var crossTenantGroup = await Server.CreateClient(ScimTestServer.OtherTenantId).CreateGroupAsync(new ScimGroup
        {
            DisplayName = "Cross Tenant Group",
            Members = [new ScimMemberReference { Value = user.Id, Type = "User" }],
        });
        Assert.Equal(400, crossTenantGroup.StatusCode);
        Assert.Equal(ScimErrorTypes.InvalidValue, crossTenantGroup.Error?.ScimType);

        var self = await Client.PatchGroupAsync(group.Id!, [Op("add", "members", $"[{{\"value\":\"{group.Id}\",\"type\":\"Group\"}}]")]);
        Assert.Equal(400, self.StatusCode);
        Assert.Equal(ScimErrorTypes.InvalidValue, self.Error?.ScimType);

        var putSelf = await Client.ReplaceGroupAsync(group.Id!, new ScimGroup
        {
            DisplayName = "Parent Group",
            Members = [new ScimMemberReference { Value = group.Id, Type = "Group" }],
        });
        Assert.Equal(400, putSelf.StatusCode);
        Assert.Equal(ScimErrorTypes.InvalidValue, putSelf.Error?.ScimType);
    }

    [Fact]
    public async Task Patch_SupportsEntraAndOktaMemberOperations()
    {
        var u1 = await CreateUserAsync(Client, "g1@example.com", "User One");
        var u2 = await CreateUserAsync(Client, "g2@example.com", "User Two");
        var created = (await Client.CreateGroupAsync(new ScimGroup { DisplayName = "Patch Group" })).Resource!;
        var id = created.Id!;

        var add = await Client.PatchGroupAsync(id, [Op("Add", "Members", $"[{{\"value\":\"{u1.Id}\",\"type\":\"User\"}}]")]);
        Assert.Equal(200, add.StatusCode);
        Assert.Equal(u1.Id, Assert.Single(add.Resource!.Members!).Value);
        var etag = add.ETag!;

        var addString = await Client.PatchGroupAsync(id, [Op("add", "members", $"[\"{u2.Id}\"]")], etag);
        Assert.Equal(200, addString.StatusCode);
        Assert.Equal(2, addString.Resource!.Members!.Count);
        Assert.Equal("User", addString.Resource.Members[1].Type);
        Assert.Equal("User Two", addString.Resource.Members[1].Display);
        etag = addString.ETag!;

        var duplicate = await Client.PatchGroupAsync(id, [Op("add", "members", $"[{{\"value\":\"{u1.Id}\",\"type\":\"User\"}}]")], etag);
        Assert.Equal(200, duplicate.StatusCode);
        Assert.Equal(etag, duplicate.ETag);
        Assert.Equal(2, duplicate.Resource!.Members!.Count);

        var removeMissing = await Client.PatchGroupAsync(id, [Op("Remove", "members[value eq \"missing\"]")], etag);
        Assert.Equal(200, removeMissing.StatusCode);
        Assert.Equal(etag, removeMissing.ETag);
        Assert.Equal(2, removeMissing.Resource!.Members!.Count);

        var removeOne = await Client.PatchGroupAsync(id, [Op("remove", $"members[value eq \"{u1.Id}\"]")], etag);
        Assert.Equal(200, removeOne.StatusCode);
        Assert.Equal(u2.Id, Assert.Single(removeOne.Resource!.Members!).Value);
        etag = removeOne.ETag!;

        var replace = await Client.PatchGroupAsync(id, [Op("replace", "members", $"[{{\"value\":\"{u1.Id}\",\"type\":\"User\",\"display\":\"ignored\"}}]")], etag);
        Assert.Equal(200, replace.StatusCode);
        var member = Assert.Single(replace.Resource!.Members!);
        Assert.Equal(u1.Id, member.Value);
        Assert.Equal("User One", member.Display);
        etag = replace.ETag!;

        var clear = await Client.PatchGroupAsync(id, [Op("replace", "members", "[]")], etag);
        Assert.Equal(200, clear.StatusCode);
        Assert.Null(clear.Resource!.Members);

        var stale = await Client.PatchGroupAsync(id, [Op("replace", "members", "[]")], "W/\"stale\"");
        Assert.Equal(412, stale.StatusCode);
        Assert.Equal(ScimErrorTypes.InvalidVers, stale.Error?.ScimType);
    }

    [Fact]
    public async Task UserGet_IncludesGroupsMembership_AndDeleteGroupUpdatesReferences()
    {
        var user = await CreateUserAsync(Client, "groups@example.com", "Groups User");
        var group = (await Client.CreateGroupAsync(new ScimGroup { DisplayName = "Membership Group", Members = [new ScimMemberReference { Value = user.Id, Type = "User" }] })).Resource!;
        var nestedParent = (await Client.CreateGroupAsync(new ScimGroup { DisplayName = "Nested Parent", Members = [new ScimMemberReference { Value = group.Id, Type = "Group" }] })).Resource!;

        var withGroups = await Client.GetUserAsync(user.Id!);
        var membership = Assert.Single(withGroups.Resource!.Groups!);
        Assert.Equal(group.Id, membership.Value);
        Assert.Equal("Membership Group", membership.Display);
        Assert.Equal("direct", membership.Type);
        Assert.Equal($"http://localhost/scim/v2/Groups/{group.Id}", membership.Ref);

        var parentBefore = await Client.GetGroupAsync(nestedParent.Id!);
        var deleted = await Client.DeleteGroupAsync(group.Id!);
        Assert.Equal(204, deleted.StatusCode);

        var userAfter = await Client.GetUserAsync(user.Id!);
        Assert.Null(userAfter.Resource!.Groups);

        var parentAfter = await Client.GetGroupAsync(nestedParent.Id!);
        Assert.Null(parentAfter.Resource!.Members);
        Assert.NotEqual(parentBefore.ETag, parentAfter.ETag);

        Assert.Equal(404, (await Client.GetGroupAsync(group.Id!)).StatusCode);
        Assert.Equal(404, (await Client.DeleteGroupAsync(group.Id!)).StatusCode);
    }

    [Fact]
    public async Task Put_ReplacesGroupAndRejectsStaleIfMatchOrInvalidBody()
    {
        var user = await CreateUserAsync(Client, "putg@example.com", "Put Group User");
        var created = (await Client.CreateGroupAsync(new ScimGroup { DisplayName = "Put Group", Members = [new ScimMemberReference { Value = user.Id, Type = "User" }] })).Resource!;
        var createdTime = created.Meta!.Created;

        var replaced = await Client.ReplaceGroupAsync(created.Id!, new ScimGroup { DisplayName = "Renamed Group" }, ifMatch: created.Meta.Version);
        Assert.Equal(200, replaced.StatusCode);
        Assert.Equal("Renamed Group", replaced.Resource!.DisplayName);
        Assert.Null(replaced.Resource.Members);
        Assert.Equal(createdTime, replaced.Resource.Meta!.Created);
        Assert.NotEqual(created.Meta.Version, replaced.Resource.Meta.Version);

        var stale = await Client.ReplaceGroupAsync(created.Id!, new ScimGroup { DisplayName = "X" }, ifMatch: created.Meta.Version);
        Assert.Equal(412, stale.StatusCode);
        Assert.Equal(ScimErrorTypes.InvalidVers, stale.Error?.ScimType);

        var missing = await Client.ReplaceGroupAsync("missing", new ScimGroup { DisplayName = "X" });
        Assert.Equal(404, missing.StatusCode);

        var invalid = await Client.ReplaceGroupAsync(created.Id!, new ScimGroup { DisplayName = "  " });
        Assert.Equal(400, invalid.StatusCode);
        Assert.Equal(ScimErrorTypes.InvalidValue, invalid.Error?.ScimType);
    }

    [Fact]
    public async Task ListGroups_SupportsFilterSortPagingProjection()
    {
        var user = await CreateUserAsync(Client, "listg@example.com", "List Group User");
        await Client.CreateGroupAsync(new ScimGroup { DisplayName = "Alpha", Members = [new ScimMemberReference { Value = user.Id, Type = "User" }] });
        await Client.CreateGroupAsync(new ScimGroup { DisplayName = "Beta" });
        await Client.CreateGroupAsync(new ScimGroup { DisplayName = "Alpine" });

        var filtered = await Client.ListGroupsAsync(ScimTestClient.BuildQuery(filter: "displayName sw \"Al\"", sortBy: "displayName", sortOrder: "descending"));
        Assert.Equal(200, filtered.StatusCode);
        Assert.Equal(2, filtered.Resource!.TotalResults);
        Assert.Equal(["Alpine", "Alpha"], filtered.Resource.Resources!.Select(g => g.DisplayName));

        var memberFilter = await Client.ListGroupsAsync(ScimTestClient.BuildQuery(filter: $"members[value eq \"{user.Id}\" and type eq \"User\"]"));
        Assert.Equal("Alpha", Assert.Single(memberFilter.Resource!.Resources!).DisplayName);

        var projected = await Client.ListGroupsAsync(ScimTestClient.BuildQuery(filter: "displayName eq \"Alpha\"", attributes: "displayName,members.value"));
        using var doc = System.Text.Json.JsonDocument.Parse(projected.RawBody!);
        var resource = doc.RootElement.GetProperty("Resources")[0];
        Assert.Equal(["schemas", "id", "displayName", "members"], resource.EnumerateObject().Select(p => p.Name).ToArray());
        Assert.True(resource.GetProperty("members")[0].TryGetProperty("value", out _));
        Assert.False(resource.GetProperty("members")[0].TryGetProperty("display", out _));

        var unsupportedSort = await Client.ListGroupsAsync("?sortBy=userName");
        Assert.Equal(400, unsupportedSort.StatusCode);
        Assert.Equal(ScimErrorTypes.InvalidValue, unsupportedSort.Error?.ScimType);

        var badFilter = await Client.ListGroupsAsync(ScimTestClient.BuildQuery(filter: "members.value eq"));
        Assert.Equal(400, badFilter.StatusCode);
        Assert.Equal(ScimErrorTypes.InvalidFilter, badFilter.Error?.ScimType);
    }
}
