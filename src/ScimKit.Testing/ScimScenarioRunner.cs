using System.Text.Json;
using ScimKit;

namespace ScimKit.Testing;

public sealed record ScenarioStepResult(string Name, bool Passed, int? StatusCode, string? Message);

public sealed class ScenarioResult
{
    public ScenarioResult(string name, IReadOnlyList<ScenarioStepResult> steps)
    {
        Name = name;
        Steps = steps;
    }

    public string Name { get; }

    public IReadOnlyList<ScenarioStepResult> Steps { get; }

    public bool Passed => Steps.Count > 0 && Steps.All(static step => step.Passed);

    public override string ToString() =>
        $"{Name}: {(Passed ? "PASS" : "FAIL")} ({Steps.Count(static step => step.Passed)}/{Steps.Count}){Environment.NewLine}" +
        string.Join(Environment.NewLine, Steps.Select(static step => $"  [{(step.Passed ? "PASS" : "FAIL")}] {step.Name} ({step.StatusCode?.ToString() ?? "n/a"}){((step.Message is null) ? string.Empty : ": " + step.Message)}"));
}

/// <summary>Ready-made provisioning scenarios modelled on Microsoft Entra ID, Okta, and Google Workspace admin/SCIM flows.</summary>
public static class ScimScenarioRunner
{
    public static async Task<ScenarioResult> RunEntraIdUserLifecycleAsync(ScimTestClient client, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(client);
        var steps = new List<ScenarioStepResult>();
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var userName = $"entra-{suffix}@example.com";
        string? userId = null;
        var etag = string.Empty;

        await StepAsync(steps, "create user", async () =>
        {
            var response = await client.CreateUserAsync(new ScimUser
            {
                UserName = userName,
                DisplayName = "Entra User",
                Active = true,
                Name = new ScimName { GivenName = "Entra", FamilyName = "User" },
                Emails = [new ScimMultiValue { Value = userName, Type = "work", Primary = true }],
                EnterpriseUser = new ScimEnterpriseUser { EmployeeNumber = "E-" + suffix },
            }, ct);
            userId = response.Resource?.Id;
            etag = response.ETag ?? string.Empty;
            return (response.StatusCode, response.StatusCode == 201 && userId is not null && response.Location is not null && response.ETag is not null, response.Error?.Detail);
        });

        await StepAsync(steps, "filter by userName", async () =>
        {
            var response = await client.ListUsersAsync(ScimTestClient.BuildQuery(filter: $"userName eq \"{userName}\""), ct);
            var match = response.Resource?.Resources?.SingleOrDefault();
            return (response.StatusCode, response.StatusCode == 200 && response.Resource?.TotalResults == 1 && match?.Id == userId, null);
        });

        await StepAsync(steps, "disable user via Replace active string bool", async () =>
        {
            var response = await client.PatchUserAsync(userId!, [Op("Replace", "active", "\"False\"")], etag, ct);
            var changed = response.StatusCode == 200 && response.Resource?.Active == false && !string.IsNullOrEmpty(response.ETag) && response.ETag != etag;
            if (changed)
            {
                etag = response.ETag!;
            }

            return (response.StatusCode, changed, response.Error?.Detail);
        });

        await StepAsync(steps, "update enterprise extension", async () =>
        {
            var response = await client.PatchUserAsync(userId!,
            [
                Op("Replace", "urn:ietf:params:scim:schemas:extension:enterprise:2.0:User:department", "\"Platform\""),
                Op("Replace", "title", "\"Engineer\""),
            ], etag, ct);
            var changed = response.StatusCode == 200 && response.Resource?.EnterpriseUser?.Department == "Platform" && response.Resource?.Title == "Engineer";
            if (changed)
            {
                etag = response.ETag!;
            }

            return (response.StatusCode, changed, response.Error?.Detail);
        });

        await StepAsync(steps, "if-match stale etag is rejected with 412 invalidVers", async () =>
        {
            var response = await client.PatchUserAsync(userId!, [Op("Replace", "title", "\"Other\"")], "W/\"stale\"", ct);
            return (response.StatusCode, response.StatusCode == 412 && response.Error?.ScimType == ScimErrorTypes.InvalidVers, response.Error?.Detail);
        });

        await StepAsync(steps, "get user reflects patches", async () =>
        {
            var response = await client.GetUserAsync(userId!, ct: ct);
            return (response.StatusCode, response.StatusCode == 200 && response.Resource?.Active == false && response.Resource?.Title == "Engineer" && response.Resource?.UserName == userName, null);
        });

        await StepAsync(steps, "delete user", async () =>
        {
            var response = await client.DeleteUserAsync(userId!, ct: ct);
            var get = await client.GetUserAsync(userId!, ct: ct);
            return (response.StatusCode, response.StatusCode == 204 && get.StatusCode == 404, response.Error?.Detail);
        });

        return new ScenarioResult(nameof(RunEntraIdUserLifecycleAsync), steps);
    }

    public static async Task<ScenarioResult> RunEntraIdGroupMembershipAsync(ScimTestClient client, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(client);
        var steps = new List<ScenarioStepResult>();
        var suffix = Guid.NewGuid().ToString("N")[..8];
        string? user1Id = null;
        string? user2Id = null;
        string? groupId = null;
        var groupEtag = string.Empty;

        await StepAsync(steps, "create two users", async () =>
        {
            var u1 = await client.CreateUserAsync(new ScimUser { UserName = $"entra-g1-{suffix}@example.com", DisplayName = "Group User 1" }, ct);
            var u2 = await client.CreateUserAsync(new ScimUser { UserName = $"entra-g2-{suffix}@example.com", DisplayName = "Group User 2" }, ct);
            user1Id = u1.Resource?.Id;
            user2Id = u2.Resource?.Id;
            return (u1.StatusCode, u1.StatusCode == 201 && u2.StatusCode == 201 && user1Id is not null && user2Id is not null, u1.Error?.Detail ?? u2.Error?.Detail);
        });

        await StepAsync(steps, "create group with member", async () =>
        {
            var response = await client.CreateGroupAsync(new ScimGroup
            {
                DisplayName = "Entra Group " + suffix,
                Members = [new ScimMemberReference { Value = user1Id, Type = "User" }],
            }, ct);
            groupId = response.Resource?.Id;
            groupEtag = response.ETag ?? string.Empty;
            var member = response.Resource?.Members?.SingleOrDefault();
            return (response.StatusCode, response.StatusCode == 201 && groupId is not null && member?.Value == user1Id && member?.Type == "User" && member?.Display == "Group User 1" && member?.Ref is not null, response.Error?.Detail);
        });

        await StepAsync(steps, "Add member with mixed-case op", async () =>
        {
            var response = await client.PatchGroupAsync(groupId!, [Op("Add", "Members", $"[{{\"value\":\"{user2Id}\",\"type\":\"User\"}}]")], groupEtag, ct);
            groupEtag = response.ETag ?? groupEtag;
            return (response.StatusCode, response.StatusCode == 200 && response.Resource?.Members?.Count == 2, response.Error?.Detail);
        });

        await StepAsync(steps, "Remove member by value filter", async () =>
        {
            var response = await client.PatchGroupAsync(groupId!, [Op("Remove", $"members[value eq \"{user1Id}\"]")], groupEtag, ct);
            groupEtag = response.ETag ?? groupEtag;
            return (response.StatusCode, response.StatusCode == 200 && response.Resource?.Members?.Count == 1 && response.Resource.Members[0].Value == user2Id, response.Error?.Detail);
        });

        await StepAsync(steps, "Remove missing member is idempotent", async () =>
        {
            var before = await client.GetGroupAsync(groupId!, ct: ct);
            var response = await client.PatchGroupAsync(groupId!, [Op("Remove", $"members[value eq \"{user1Id}\"]")], ct: ct);
            return (response.StatusCode, response.StatusCode == 200 && response.Resource?.Members?.Count == 1 && response.ETag == before.ETag, response.Error?.Detail);
        });

        await StepAsync(steps, "Replace members", async () =>
        {
            var response = await client.PatchGroupAsync(groupId!, [Op("Replace", "members", $"[{{\"value\":\"{user2Id}\",\"type\":\"User\"}}]")], ct: ct);
            return (response.StatusCode, response.StatusCode == 200 && response.Resource?.Members?.Count == 1 && response.Resource.Members[0].Value == user2Id, response.Error?.Detail);
        });

        await StepAsync(steps, "cleanup group and users", async () =>
        {
            var g = await client.DeleteGroupAsync(groupId!, ct: ct);
            var u1 = await client.DeleteUserAsync(user1Id!, ct: ct);
            var u2 = await client.DeleteUserAsync(user2Id!, ct: ct);
            return (g.StatusCode, g.StatusCode == 204 && u1.StatusCode == 204 && u2.StatusCode == 204, g.Error?.Detail);
        });

        return new ScenarioResult(nameof(RunEntraIdGroupMembershipAsync), steps);
    }

    public static async Task<ScenarioResult> RunOktaUserLifecycleAsync(ScimTestClient client, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(client);
        var steps = new List<ScenarioStepResult>();
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var userName = $"okta-{suffix}@example.com";
        var externalId = "okta-ext-" + suffix;
        string? userId = null;

        await StepAsync(steps, "create user with externalId", async () =>
        {
            var response = await client.CreateUserAsync(new ScimUser
            {
                UserName = userName,
                ExternalId = externalId,
                DisplayName = "Okta User",
                Active = true,
                Name = new ScimName { GivenName = "Okta", FamilyName = "User" },
                Emails = [new ScimMultiValue { Value = userName, Type = "work", Primary = true }],
                Title = "Engineer",
            }, ct);
            userId = response.Resource?.Id;
            return (response.StatusCode, response.StatusCode == 201 && userId is not null, response.Error?.Detail);
        });

        await StepAsync(steps, "filter by externalId and active", async () =>
        {
            var response = await client.ListUsersAsync(ScimTestClient.BuildQuery(filter: $"externalId eq \"{externalId}\" and active eq true"), ct);
            return (response.StatusCode, response.StatusCode == 200 && response.Resource?.TotalResults == 1 && response.Resource.Resources![0].Id == userId, null);
        });

        await StepAsync(steps, "deactivate and update profile with lowercase ops", async () =>
        {
            var response = await client.PatchUserAsync(userId!,
            [
                Op("replace", "active", "false"),
                Op("replace", "name.givenName", "\"Robert\""),
                Op("replace", "title", "\"Staff Engineer\""),
                Op("add", "emails", "[{\"value\":\"robert@example.com\",\"type\":\"home\"}]"),
            ], ct: ct);
            var user = response.Resource;
            return (response.StatusCode, response.StatusCode == 200 && user?.Active == false && user.Name?.GivenName == "Robert" && user.Title == "Staff Engineer" && user.Emails?.Count == 2, response.Error?.Detail);
        });

        await StepAsync(steps, "put replaces resource", async () =>
        {
            var replacement = new ScimUser
            {
                UserName = userName,
                ExternalId = externalId,
                DisplayName = "Okta User Updated",
                Active = false,
                Name = new ScimName { GivenName = "Robert", FamilyName = "User" },
                Emails = [new ScimMultiValue { Value = userName, Type = "work", Primary = true }],
            };
            var response = await client.ReplaceUserAsync(userId!, replacement, ct: ct);
            return (response.StatusCode, response.StatusCode == 200 && response.Resource?.DisplayName == "Okta User Updated" && response.Resource?.Title is null, response.Error?.Detail);
        });

        await StepAsync(steps, "delete user", async () =>
        {
            var response = await client.DeleteUserAsync(userId!, ct: ct);
            return (response.StatusCode, response.StatusCode == 204, response.Error?.Detail);
        });

        return new ScenarioResult(nameof(RunOktaUserLifecycleAsync), steps);
    }

    public static async Task<ScenarioResult> RunOktaGroupLifecycleAsync(ScimTestClient client, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(client);
        var steps = new List<ScenarioStepResult>();
        var suffix = Guid.NewGuid().ToString("N")[..8];
        string? user1Id = null;
        string? user2Id = null;
        string? groupId = null;

        await StepAsync(steps, "create users and empty group", async () =>
        {
            var u1 = await client.CreateUserAsync(new ScimUser { UserName = $"okta-g1-{suffix}@example.com", DisplayName = "Okta Group User 1" }, ct);
            var u2 = await client.CreateUserAsync(new ScimUser { UserName = $"okta-g2-{suffix}@example.com", DisplayName = "Okta Group User 2" }, ct);
            var group = await client.CreateGroupAsync(new ScimGroup { DisplayName = "Okta Group " + suffix }, ct);
            user1Id = u1.Resource?.Id;
            user2Id = u2.Resource?.Id;
            groupId = group.Resource?.Id;
            return (group.StatusCode, group.StatusCode == 201 && groupId is not null && u1.StatusCode == 201 && u2.StatusCode == 201, group.Error?.Detail);
        });

        await StepAsync(steps, "add members", async () =>
        {
            var response = await client.PatchGroupAsync(groupId!, [Op("add", "members", $"[{{\"value\":\"{user1Id}\",\"type\":\"User\"}},{{\"value\":\"{user2Id}\",\"type\":\"User\"}}]")], ct: ct);
            return (response.StatusCode, response.StatusCode == 200 && response.Resource?.Members?.Count == 2, response.Error?.Detail);
        });

        await StepAsync(steps, "replace members", async () =>
        {
            var response = await client.PatchGroupAsync(groupId!, [Op("replace", "members", $"[{{\"value\":\"{user2Id}\",\"type\":\"User\"}}]")], ct: ct);
            return (response.StatusCode, response.StatusCode == 200 && response.Resource?.Members?.Count == 1 && response.Resource.Members[0].Value == user2Id, response.Error?.Detail);
        });

        await StepAsync(steps, "remove last member", async () =>
        {
            var response = await client.PatchGroupAsync(groupId!, [Op("remove", $"members[value eq \"{user2Id}\"]")], ct: ct);
            return (response.StatusCode, response.StatusCode == 200 && (response.Resource?.Members is null || response.Resource.Members.Count == 0), response.Error?.Detail);
        });

        await StepAsync(steps, "cleanup", async () =>
        {
            var g = await client.DeleteGroupAsync(groupId!, ct: ct);
            var u1 = await client.DeleteUserAsync(user1Id!, ct: ct);
            var u2 = await client.DeleteUserAsync(user2Id!, ct: ct);
            return (g.StatusCode, g.StatusCode == 204 && u1.StatusCode == 204 && u2.StatusCode == 204, g.Error?.Detail);
        });

        return new ScenarioResult(nameof(RunOktaGroupLifecycleAsync), steps);
    }

    public static async Task<ScenarioResult> RunGoogleWorkspaceUserLifecycleAsync(ScimTestClient client, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(client);
        var steps = new List<ScenarioStepResult>();
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var userName = $"google-{suffix}@example.com";
        var createPayload = new ScimUser
        {
            UserName = userName,
            DisplayName = "Google User",
            Active = true,
            Name = new ScimName { GivenName = "Google", FamilyName = "User" },
            Emails = [new ScimMultiValue { Value = userName, Type = "work", Primary = true }],
        };
        string? userId = null;
        var etag = string.Empty;

        await StepAsync(steps, "schemas discovery", async () =>
        {
            using var response = await client.SendRawAsync(HttpMethod.Get, "/Schemas", ct: ct);
            var status = (int)response.StatusCode;
            if (status != 200)
            {
                return (status, false, "Expected 200 from /Schemas.");
            }

            var mediaType = response.Content.Headers.ContentType?.MediaType;
            if (!string.Equals(mediaType, "application/scim+json", StringComparison.OrdinalIgnoreCase))
            {
                return (status, false, $"Unexpected content type '{response.Content.Headers.ContentType}'.");
            }

            using var document = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(ct));
            if (!document.RootElement.TryGetProperty("Resources", out var resources) || resources.ValueKind != JsonValueKind.Array)
            {
                return (status, false, "/Schemas response is missing Resources.");
            }

            var ids = resources.EnumerateArray()
                .Where(static resource => resource.ValueKind == JsonValueKind.Object && resource.TryGetProperty("id", out _))
                .Select(static resource => resource.GetProperty("id").GetString())
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            var passed = ids.Contains(ScimSchemas.User) && ids.Contains(ScimSchemas.Group);
            return (status, passed, passed ? null : "Core User and Group schema ids were not discovered.");
        });

        await StepAsync(steps, "create user", async () =>
        {
            var response = await client.CreateUserAsync(createPayload, ct);
            userId = response.Resource?.Id;
            var passed = response.StatusCode == 201 &&
                         !string.IsNullOrEmpty(userId) &&
                         !string.IsNullOrEmpty(response.ETag) &&
                         !string.IsNullOrEmpty(response.Location);
            if (passed)
            {
                etag = response.ETag!;
            }

            return (response.StatusCode, passed, response.Error?.Detail);
        });

        await StepAsync(steps, "duplicate user is rejected with 409", async () =>
        {
            var response = await client.CreateUserAsync(new ScimUser
            {
                UserName = userName,
                DisplayName = "Google User Duplicate",
                Active = true,
            }, ct);
            var passed = response.StatusCode == 409 && response.Error?.ScimType == ScimErrorTypes.Uniqueness;
            return (response.StatusCode, passed, response.Error?.Detail);
        });

        await StepAsync(steps, "cleanup stale duplicate and retry create (Google retry flow)", async () =>
        {
            var list = await client.ListUsersAsync(ScimTestClient.BuildQuery(filter: $"userName eq \"{userName}\""), ct);
            var listed = list.Resource?.Resources?.SingleOrDefault();
            if (list.StatusCode != 200 || list.Resource?.TotalResults != 1 || string.IsNullOrEmpty(listed?.Id))
            {
                return (list.StatusCode, false, "Expected exactly one existing user for the filter.");
            }

            var staleId = listed.Id;
            var delete = await client.DeleteUserAsync(staleId, ct: ct);
            if (delete.StatusCode != 204)
            {
                return (delete.StatusCode, false, delete.Error?.Detail ?? "Failed to delete the duplicate user.");
            }

            var retry = await client.CreateUserAsync(createPayload, ct);
            var newId = retry.Resource?.Id;
            var passed = retry.StatusCode == 201 &&
                         !string.IsNullOrEmpty(newId) &&
                         newId != staleId &&
                         !string.IsNullOrEmpty(retry.ETag);
            if (passed)
            {
                userId = newId;
                etag = retry.ETag!;
            }

            return (retry.StatusCode, passed, retry.Error?.Detail);
        });

        await StepAsync(steps, "update via PATCH suspend", async () =>
        {
            var response = await client.PatchUserAsync(userId!,
            [
                Op("replace", "displayName", "\"Google User Suspended\""),
                Op("replace", "active", "false"),
            ], etag, ct);
            var passed = response.StatusCode == 200 &&
                         response.Resource?.Active == false &&
                         response.Resource?.DisplayName == "Google User Suspended" &&
                         !string.IsNullOrEmpty(response.ETag) &&
                         response.ETag != etag;
            if (passed)
            {
                etag = response.ETag!;
            }

            return (response.StatusCode, passed, response.Error?.Detail);
        });

        await StepAsync(steps, "GET confirms suspend", async () =>
        {
            var response = await client.GetUserAsync(userId!, ct: ct);
            var passed = response.StatusCode == 200 &&
                         response.Resource?.Active == false &&
                         response.Resource?.DisplayName == "Google User Suspended";
            return (response.StatusCode, passed, response.Error?.Detail);
        });

        await StepAsync(steps, "PUT fallback reactivates", async () =>
        {
            var replacement = new ScimUser
            {
                UserName = userName,
                DisplayName = "Google User Reactivated",
                Active = true,
                Name = new ScimName { GivenName = "Google", FamilyName = "User" },
                Emails = [new ScimMultiValue { Value = userName, Type = "work", Primary = true }],
            };
            var response = await client.ReplaceUserAsync(userId!, replacement, ct: ct);
            var passed = response.StatusCode == 200 &&
                         response.Resource?.Active == true &&
                         response.Resource?.DisplayName == "Google User Reactivated" &&
                         !string.IsNullOrEmpty(response.ETag) &&
                         response.ETag != etag;
            if (passed)
            {
                etag = response.ETag!;
            }

            return (response.StatusCode, passed, response.Error?.Detail);
        });

        await StepAsync(steps, "no automatic group sync", async () =>
        {
            var response = await client.GetUserAsync(userId!, ct: ct);
            var groups = response.Resource?.Groups;
            var passed = response.StatusCode == 200 && (groups is null || groups.Count == 0);
            return (response.StatusCode, passed, response.Error?.Detail);
        });

        await StepAsync(steps, "delete test user", async () =>
        {
            var delete = await client.DeleteUserAsync(userId!, ct: ct);
            var get = await client.GetUserAsync(userId!, ct: ct);
            var passed = delete.StatusCode == 204 && get.StatusCode == 404;
            return (delete.StatusCode, passed, delete.Error?.Detail);
        });

        return new ScenarioResult(nameof(RunGoogleWorkspaceUserLifecycleAsync), steps);
    }

    public static async Task<ScenarioResult> RunTenantIsolationAsync(ScimTestClient tenantA, ScimTestClient tenantB, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(tenantA);
        ArgumentNullException.ThrowIfNull(tenantB);
        var steps = new List<ScenarioStepResult>();
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var sharedName = $"shared-{suffix}@example.com";
        string? userAId = null;
        string? userBId = null;
        string? groupAId = null;

        await StepAsync(steps, "same userName allowed in two tenants", async () =>
        {
            var a = await tenantA.CreateUserAsync(new ScimUser { UserName = sharedName, DisplayName = "Tenant A User" }, ct);
            var b = await tenantB.CreateUserAsync(new ScimUser { UserName = sharedName, DisplayName = "Tenant B User" }, ct);
            userAId = a.Resource?.Id;
            userBId = b.Resource?.Id;
            return (a.StatusCode, a.StatusCode == 201 && b.StatusCode == 201 && userAId is not null && userBId is not null && userAId != userBId, a.Error?.Detail ?? b.Error?.Detail);
        });

        await StepAsync(steps, "foreign resource is 404 for get/replace/patch/delete", async () =>
        {
            var get = await tenantB.GetUserAsync(userAId!, ct: ct);
            var put = await tenantB.ReplaceUserAsync(userAId!, new ScimUser { UserName = "x-" + suffix + "@example.com" }, ct: ct);
            var patch = await tenantB.PatchUserAsync(userAId!, [Op("replace", "title", "\"Hacked\"")], ct: ct);
            var delete = await tenantB.DeleteUserAsync(userAId!, ct: ct);
            return (get.StatusCode, get.StatusCode == 404 && put.StatusCode == 404 && patch.StatusCode == 404 && delete.StatusCode == 404, $"get={get.StatusCode}, put={put.StatusCode}, patch={patch.StatusCode}, delete={delete.StatusCode}");
        });

        await StepAsync(steps, "filters never cross tenants", async () =>
        {
            var listA = await tenantA.ListUsersAsync(ScimTestClient.BuildQuery(filter: $"userName eq \"{sharedName}\""), ct);
            var listB = await tenantB.ListUsersAsync(ScimTestClient.BuildQuery(filter: $"userName eq \"{sharedName}\""), ct);
            return (listB.StatusCode, listA.Resource?.TotalResults == 1 && listB.Resource?.TotalResults == 1 && listA.Resource.Resources![0].Id == userAId && listB.Resource.Resources![0].Id == userBId, null);
        });

        await StepAsync(steps, "foreign member reference is rejected", async () =>
        {
            var groupA = await tenantA.CreateGroupAsync(new ScimGroup { DisplayName = "Tenant A Group " + suffix }, ct);
            groupAId = groupA.Resource?.Id;
            var crossGroup = await tenantB.CreateGroupAsync(new ScimGroup
            {
                DisplayName = "Tenant B Cross Group " + suffix,
                Members = [new ScimMemberReference { Value = userAId, Type = "User" }],
            }, ct);
            return (crossGroup.StatusCode, crossGroup.StatusCode == 400 && crossGroup.Error?.ScimType == ScimErrorTypes.InvalidValue, crossGroup.Error?.Detail);
        });

        await StepAsync(steps, "cleanup", async () =>
        {
            var g = await tenantA.DeleteGroupAsync(groupAId!, ct: ct);
            var a = await tenantA.DeleteUserAsync(userAId!, ct: ct);
            var b = await tenantB.DeleteUserAsync(userBId!, ct: ct);
            return (a.StatusCode, g.StatusCode == 204 && a.StatusCode == 204 && b.StatusCode == 204, null);
        });

        return new ScenarioResult(nameof(RunTenantIsolationAsync), steps);
    }

    private static async Task StepAsync(List<ScenarioStepResult> steps, string name, Func<Task<(int StatusCode, bool Passed, string? Message)>> action)
    {
        try
        {
            var (statusCode, passed, message) = await action();
            steps.Add(new ScenarioStepResult(name, passed, statusCode, passed ? null : message));
        }
        catch (Exception exception)
        {
            steps.Add(new ScenarioStepResult(name, false, null, exception.GetType().Name + ": " + exception.Message));
        }
    }

    private static ScimPatchOperation Op(string op, string? path = null, string? valueJson = null)
    {
        var operation = new ScimPatchOperation { Op = op, Path = path };
        if (valueJson is not null)
        {
            using var document = JsonDocument.Parse(valueJson);
            operation.Value = document.RootElement.Clone();
        }

        return operation;
    }
}
