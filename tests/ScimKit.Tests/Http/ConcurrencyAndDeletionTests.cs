using Microsoft.Extensions.DependencyInjection;
using ScimKit;
using ScimKit.Filter;
using ScimKit.Testing;
using Xunit;

namespace ScimKit.Tests.Http;

public sealed class ConcurrencyAndDeletionTests
{
    [Fact]
    public async Task PutUser_WithoutIfMatch_DetectsConcurrentWriteAndReturns412()
    {
        RacingUserStore? racing = null;
        await using var server = await ScimTestServer.CreateAsync(configureServices: services =>
        {
            services.AddSingleton<IScimUserStore>(provider =>
            {
                racing = new RacingUserStore(provider.GetRequiredService<InMemoryScimStore>());
                return racing;
            });
        });
        var client = server.CreateClient();
        var created = await client.CreateUserAsync(new ScimUser { UserName = "race-put@example.com", DisplayName = "Original" });
        Assert.Equal(201, created.StatusCode);

        racing!.RaceOnNextGet = true;
        var put = await client.ReplaceUserAsync(created.Resource!.Id!, new ScimUser { UserName = "race-put@example.com", DisplayName = "Mine" });
        Assert.Equal(412, put.StatusCode);
        Assert.Equal(ScimErrorTypes.InvalidVers, put.Error?.ScimType);

        var loaded = await client.GetUserAsync(created.Resource.Id!);
        Assert.Equal("Concurrent Writer", loaded.Resource!.DisplayName);
    }

    [Fact]
    public async Task PutGroup_WithoutIfMatch_DetectsConcurrentWriteAndReturns412()
    {
        RacingGroupStore? racing = null;
        await using var server = await ScimTestServer.CreateAsync(configureServices: services =>
        {
            services.AddSingleton<IScimGroupStore>(provider =>
            {
                racing = new RacingGroupStore(provider.GetRequiredService<InMemoryScimStore>());
                return racing;
            });
        });
        var client = server.CreateClient();
        var created = await client.CreateGroupAsync(new ScimGroup { DisplayName = "Original Group" });
        Assert.Equal(201, created.StatusCode);

        racing!.RaceOnNextGet = true;
        var put = await client.ReplaceGroupAsync(created.Resource!.Id!, new ScimGroup { DisplayName = "Mine Group" });
        Assert.Equal(412, put.StatusCode);
        Assert.Equal(ScimErrorTypes.InvalidVers, put.Error?.ScimType);

        var loaded = await client.GetGroupAsync(created.Resource.Id!);
        Assert.Equal("Concurrent Group Writer", loaded.Resource!.DisplayName);
    }

    [Fact]
    public async Task RequireIfMatch_RejectsUnconditionalWrites()
    {
        await using var server = await ScimTestServer.CreateAsync(options => options.RequireIfMatch = true);
        var client = server.CreateClient();

        var user = await client.CreateUserAsync(new ScimUser { UserName = "require-if-match@example.com", DisplayName = "Before" });
        Assert.Equal(201, user.StatusCode);
        var userId = user.Resource!.Id!;
        var userEtag = user.ETag!;

        var putWithout = await client.ReplaceUserAsync(userId, new ScimUser { UserName = "require-if-match@example.com", DisplayName = "After" });
        Assert.Equal(412, putWithout.StatusCode);
        Assert.Equal(ScimErrorTypes.InvalidVers, putWithout.Error?.ScimType);

        var patchWithout = await client.PatchUserAsync(userId, [new ScimPatchOperation { Op = "replace", Path = "displayName", Value = Json("\"Patched\"") }]);
        Assert.Equal(412, patchWithout.StatusCode);

        var deleteWithout = await client.DeleteUserAsync(userId);
        Assert.Equal(412, deleteWithout.StatusCode);
        Assert.Equal(200, (await client.GetUserAsync(userId)).StatusCode);

        var putWith = await client.ReplaceUserAsync(userId, new ScimUser { UserName = "require-if-match@example.com", DisplayName = "After" }, ifMatch: userEtag);
        Assert.Equal(200, putWith.StatusCode);
        var deleteStale = await client.DeleteUserAsync(userId, ifMatch: userEtag);
        Assert.Equal(412, deleteStale.StatusCode);
        var deleteWith = await client.DeleteUserAsync(userId, ifMatch: putWith.ETag);
        Assert.Equal(204, deleteWith.StatusCode);

        var group = await client.CreateGroupAsync(new ScimGroup { DisplayName = "Require Group" });
        var groupPatchWithout = await client.PatchGroupAsync(group.Resource!.Id!, [new ScimPatchOperation { Op = "replace", Path = "displayName", Value = Json("\"Renamed\"") }]);
        Assert.Equal(412, groupPatchWithout.StatusCode);
        var groupDeleteWithout = await client.DeleteGroupAsync(group.Resource.Id!);
        Assert.Equal(412, groupDeleteWithout.StatusCode);
        var groupDeleteWith = await client.DeleteGroupAsync(group.Resource.Id!, ifMatch: group.ETag);
        Assert.Equal(204, groupDeleteWith.StatusCode);
    }

    [Fact]
    public async Task DeleteUser_WithMembership_UsesAtomicStorePath_NotSeparateCleanup()
    {
        FailingCleanupGroupStore? failing = null;
        await using var server = await ScimTestServer.CreateAsync(configureServices: services =>
        {
            services.AddSingleton<IScimGroupStore>(provider =>
            {
                failing = new FailingCleanupGroupStore(provider.GetRequiredService<InMemoryScimStore>());
                return failing;
            });
        });
        var client = server.CreateClient();
        var user = await client.CreateUserAsync(new ScimUser { UserName = "atomic@example.com", DisplayName = "Atomic" });
        var group = await client.CreateGroupAsync(new ScimGroup
        {
            DisplayName = "Atomic Group",
            Members = [new ScimMemberReference { Value = user.Resource!.Id, Type = "User" }],
        });
        Assert.Equal(201, group.StatusCode);
        failing!.FailCleanup = true;

        // The built-in InMemory user store implements IScimAtomicStore, so the service must not call the separate
        // group cleanup path (which would throw here via the wrapper).
        var delete = await client.DeleteUserAsync(user.Resource.Id!);
        Assert.Equal(204, delete.StatusCode);
        var loadedGroup = await client.GetGroupAsync(group.Resource!.Id!);
        Assert.Null(loadedGroup.Resource!.Members);
    }

    private static System.Text.Json.JsonElement Json(string json)
    {
        using var document = System.Text.Json.JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    private sealed class RacingUserStore : IScimUserStore
    {
        private readonly IScimUserStore _inner;

        public RacingUserStore(IScimUserStore inner) => _inner = inner;

        public bool RaceOnNextGet { get; set; }

        public async Task<ScimUser?> GetAsync(ScimTenantContext tenant, string id, CancellationToken ct = default)
        {
            var result = await _inner.GetAsync(tenant, id, ct);
            if (RaceOnNextGet && result is not null)
            {
                RaceOnNextGet = false;
                var concurrent = ScimJson.DeserializeUser(ScimJson.SerializeUser(result));
                concurrent.DisplayName = "Concurrent Writer";
                await _inner.ReplaceAsync(tenant, id, concurrent, ScimVersionPrecondition.None, ct);
            }

            return result;
        }

        public Task<ScimUser?> FindByUserNameAsync(ScimTenantContext tenant, string userName, CancellationToken ct = default) => _inner.FindByUserNameAsync(tenant, userName, ct);

        public Task<ScimPage<ScimUser>> QueryAsync(ScimTenantContext tenant, ScimQuery query, CancellationToken ct = default) => _inner.QueryAsync(tenant, query, ct);

        public Task<ScimUser> CreateAsync(ScimTenantContext tenant, ScimUser user, CancellationToken ct = default) => _inner.CreateAsync(tenant, user, ct);

        public Task<ScimUser> ReplaceAsync(ScimTenantContext tenant, string id, ScimUser replacement, ScimVersionPrecondition precondition, CancellationToken ct = default) => _inner.ReplaceAsync(tenant, id, replacement, precondition, ct);

        public Task<bool> DeleteAsync(ScimTenantContext tenant, string id, ScimVersionPrecondition precondition, CancellationToken ct = default) => _inner.DeleteAsync(tenant, id, precondition, ct);
    }

    private sealed class RacingGroupStore : IScimGroupStore
    {
        private readonly IScimGroupStore _inner;

        public RacingGroupStore(IScimGroupStore inner) => _inner = inner;

        public bool RaceOnNextGet { get; set; }

        public async Task<ScimGroup?> GetAsync(ScimTenantContext tenant, string id, CancellationToken ct = default)
        {
            var result = await _inner.GetAsync(tenant, id, ct);
            if (RaceOnNextGet && result is not null)
            {
                RaceOnNextGet = false;
                var concurrent = ScimJson.DeserializeGroup(ScimJson.SerializeGroup(result));
                concurrent.DisplayName = "Concurrent Group Writer";
                await _inner.ReplaceAsync(tenant, id, concurrent, ScimVersionPrecondition.None, ct);
            }

            return result;
        }

        public Task<ScimGroup?> FindByDisplayNameAsync(ScimTenantContext tenant, string displayName, CancellationToken ct = default) => _inner.FindByDisplayNameAsync(tenant, displayName, ct);

        public Task<ScimPage<ScimGroup>> QueryAsync(ScimTenantContext tenant, ScimQuery query, CancellationToken ct = default) => _inner.QueryAsync(tenant, query, ct);

        public Task<ScimGroup> CreateAsync(ScimTenantContext tenant, ScimGroup group, CancellationToken ct = default) => _inner.CreateAsync(tenant, group, ct);

        public Task<ScimGroup> ReplaceAsync(ScimTenantContext tenant, string id, ScimGroup replacement, ScimVersionPrecondition precondition, CancellationToken ct = default) => _inner.ReplaceAsync(tenant, id, replacement, precondition, ct);

        public Task<bool> DeleteAsync(ScimTenantContext tenant, string id, ScimVersionPrecondition precondition, CancellationToken ct = default) => _inner.DeleteAsync(tenant, id, precondition, ct);

        public Task<IReadOnlyList<ScimMemberReference>> GetGroupsForMemberAsync(ScimTenantContext tenant, string memberId, CancellationToken ct = default) => _inner.GetGroupsForMemberAsync(tenant, memberId, ct);

        public Task RemoveMemberFromAllGroupsAsync(ScimTenantContext tenant, string memberId, CancellationToken ct = default) => _inner.RemoveMemberFromAllGroupsAsync(tenant, memberId, ct);
    }

    private sealed class FailingCleanupGroupStore : IScimGroupStore
    {
        private readonly IScimGroupStore _inner;

        public FailingCleanupGroupStore(IScimGroupStore inner) => _inner = inner;

        public bool FailCleanup { get; set; }

        public Task<ScimGroup?> GetAsync(ScimTenantContext tenant, string id, CancellationToken ct = default) => _inner.GetAsync(tenant, id, ct);

        public Task<ScimGroup?> FindByDisplayNameAsync(ScimTenantContext tenant, string displayName, CancellationToken ct = default) => _inner.FindByDisplayNameAsync(tenant, displayName, ct);

        public Task<ScimPage<ScimGroup>> QueryAsync(ScimTenantContext tenant, ScimQuery query, CancellationToken ct = default) => _inner.QueryAsync(tenant, query, ct);

        public Task<ScimGroup> CreateAsync(ScimTenantContext tenant, ScimGroup group, CancellationToken ct = default) => _inner.CreateAsync(tenant, group, ct);

        public Task<ScimGroup> ReplaceAsync(ScimTenantContext tenant, string id, ScimGroup replacement, ScimVersionPrecondition precondition, CancellationToken ct = default) => _inner.ReplaceAsync(tenant, id, replacement, precondition, ct);

        public Task<bool> DeleteAsync(ScimTenantContext tenant, string id, ScimVersionPrecondition precondition, CancellationToken ct = default) => _inner.DeleteAsync(tenant, id, precondition, ct);

        public Task<IReadOnlyList<ScimMemberReference>> GetGroupsForMemberAsync(ScimTenantContext tenant, string memberId, CancellationToken ct = default) => _inner.GetGroupsForMemberAsync(tenant, memberId, ct);

        public Task RemoveMemberFromAllGroupsAsync(ScimTenantContext tenant, string memberId, CancellationToken ct = default) =>
            FailCleanup ? throw new ScimVersionMismatchException("Simulated cleanup failure.") : _inner.RemoveMemberFromAllGroupsAsync(tenant, memberId, ct);
    }
}