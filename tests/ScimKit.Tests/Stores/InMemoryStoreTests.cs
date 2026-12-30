using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using ScimKit;
using ScimKit.Filter;
using ScimKit.Projection;
using ScimKit.Testing;
using ScimKit.Tests.TestSupport;
using Xunit;

namespace ScimKit.Tests.Stores;

public sealed class InMemoryStoreTests
{
    private static readonly ScimTenantContext TenantA = new("tenant-a");
    private static readonly ScimTenantContext TenantB = new("tenant-b");
    private readonly ManualTimeProvider _time = new(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
    private readonly InMemoryScimStore _store;
    private IScimGroupStore Groups => _store;

    public InMemoryStoreTests()
    {
        _store = new InMemoryScimStore(_time);
    }

    private static ScimUser NewUser(string userName = "alice@example.com", bool active = true) => new()
    {
        Id = "client-supplied-id",
        UserName = userName,
        DisplayName = "Alice Adams",
        ExternalId = "ext-1",
        Active = active,
        Emails = [new ScimMultiValue { Value = userName, Type = "work", Primary = true }],
        EnterpriseUser = new ScimEnterpriseUser { Department = "Platform" },
        Meta = new ScimMeta { ResourceType = "hacked", Version = "W/\"client\"", Created = new DateTimeOffset(1999, 1, 1, 0, 0, 0, TimeSpan.Zero) },
        Password = "secret",
        Groups = [new ScimMemberReference { Value = "fake-group" }],
    };

    private static ScimGroup NewGroup(string displayName = "Admins", params string[] memberIds) => new()
    {
        Id = "client-group-id",
        DisplayName = displayName,
        Members = memberIds.Length == 0 ? null : memberIds.Select(id => new ScimMemberReference { Value = id, Type = "User" }).ToList(),
    };

    [Fact]
    public void AddScimKitInMemoryStores_ResolvesSameSingletonForBothInterfaces()
    {
        var services = new ServiceCollection();
        services.AddScimKitInMemoryStores();
        using var provider = services.BuildServiceProvider();

        var users = provider.GetRequiredService<IScimUserStore>();
        var groups = provider.GetRequiredService<IScimGroupStore>();
        Assert.Same(users, groups);
        Assert.Same(users, provider.GetRequiredService<IScimUserStore>());
    }

    [Fact]
    public async Task Create_AssignsServerFields_IgnoresClientIdMetaAndNeverStoresPasswordOrGroups()
    {
        var created = await _store.CreateAsync(TenantA, NewUser());

        Assert.Matches("^[0-9a-f]{32}$", created.Id!);
        Assert.NotEqual("client-supplied-id", created.Id!);
        Assert.Equal(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero), created.Meta!.Created);
        Assert.Equal(created.Meta.Created, created.Meta.LastModified);
        Assert.Equal("User", created.Meta.ResourceType);
        Assert.Matches("^W/\"[0-9a-f]{32}\"$", created.Meta.Version);
        Assert.Null(created.Password);
        Assert.Null(created.Groups);
        Assert.Equal([ScimSchemas.User, ScimSchemas.EnterpriseUser], created.Schemas);

        var loaded = await _store.GetAsync(TenantA, created.Id!);
        Assert.NotNull(loaded);
        Assert.Null(loaded!.Password);
        Assert.Null(loaded.Groups);
    }

    [Fact]
    public async Task Create_ReturnsClones_SoCallerMutationDoesNotAffectStore()
    {
        var input = NewUser();
        var created = await _store.CreateAsync(TenantA, input);
        input.UserName = "mutated@example.com";
        input.Name = new ScimName { GivenName = "Mutated" };
        created.Emails![0].Value = "mutated@example.com";
        created.Name = new ScimName { GivenName = "Changed" };

        var loaded = await _store.GetAsync(TenantA, created.Id!);
        Assert.Equal("alice@example.com", loaded!.UserName);
        Assert.Equal("alice@example.com", loaded.Emails![0].Value);
        Assert.Null(loaded.Name);
    }

    [Fact]
    public async Task TenantsAreIsolated_ForAllOperations()
    {
        var a = await _store.CreateAsync(TenantA, NewUser("shared@example.com"));
        var b = await _store.CreateAsync(TenantB, NewUser("SHARED@example.com"));

        Assert.NotEqual(a.Id!, b.Id!);
        Assert.Null(await _store.GetAsync(TenantB, a.Id!));
        Assert.Null(await _store.GetAsync(TenantA, b.Id!));
        Assert.Equal(b.Id!, (await _store.FindByUserNameAsync(TenantB, "shared@example.com"))!.Id);
        Assert.Equal(a.Id!, (await _store.FindByUserNameAsync(TenantA, "shared@example.com"))!.Id);

        var pageA = await _store.QueryAsync(TenantA, new ScimQuery());
        Assert.Single(pageA.Items);
        Assert.Equal(a.Id!, pageA.Items[0].Id);

        await Assert.ThrowsAsync<ScimNotFoundException>(() => _store.ReplaceAsync(TenantB, a.Id!, NewUser("other@example.com"), ScimVersionPrecondition.None));
        Assert.False(await _store.DeleteAsync(TenantB, a.Id!, ScimVersionPrecondition.None));
        Assert.NotNull(await _store.GetAsync(TenantA, a.Id!));

        var group = await _store.CreateAsync(TenantA, NewGroup("Admins", a.Id!));
        Assert.Null(await Groups.GetAsync(TenantB, group.Id!));
        Assert.Empty(await Groups.GetGroupsForMemberAsync(TenantB, a.Id!));
        Assert.Single(await Groups.GetGroupsForMemberAsync(TenantA, a.Id!));
        Assert.False(await Groups.DeleteAsync(TenantB, group.Id!, ScimVersionPrecondition.None));
        Assert.NotNull(await Groups.GetAsync(TenantA, group.Id!));
    }

    [Fact]
    public async Task Uniqueness_IsCaseInsensitivePerTenant_ForUsersAndGroups()
    {
        var user = await _store.CreateAsync(TenantA, NewUser("alice@example.com"));
        var ex = await Assert.ThrowsAsync<ScimUniquenessException>(() => _store.CreateAsync(TenantA, NewUser("ALICE@example.com")));
        Assert.DoesNotContain("alice", ex.Detail, StringComparison.OrdinalIgnoreCase);

        var other = await _store.CreateAsync(TenantA, NewUser("bob@example.com"));
        await Assert.ThrowsAsync<ScimUniquenessException>(() => _store.ReplaceAsync(TenantA, other.Id!, NewUser("Alice@Example.com"), ScimVersionPrecondition.None));
        var same = await _store.ReplaceAsync(TenantA, user.Id!, NewUser("ALICE@example.com"), ScimVersionPrecondition.None);
        Assert.Equal("ALICE@example.com", same.UserName);

        var group = await _store.CreateAsync(TenantA, NewGroup("Admins"));
        await Assert.ThrowsAsync<ScimUniquenessException>(() => _store.CreateAsync(TenantA, NewGroup("ADMINS")));
        var otherGroup = await _store.CreateAsync(TenantA, NewGroup("Ops"));
        await Assert.ThrowsAsync<ScimUniquenessException>(() => _store.ReplaceAsync(TenantA, otherGroup.Id!, NewGroup("admins"), ScimVersionPrecondition.None));
        var sameGroup = await _store.ReplaceAsync(TenantA, group.Id!, NewGroup("ADMINS"), ScimVersionPrecondition.None);
        Assert.Equal("ADMINS", sameGroup.DisplayName);
    }

    [Fact]
    public async Task Replace_ChecksPrecondition_PreservesCreated_ChangesVersionAndLastModified()
    {
        var created = await _store.CreateAsync(TenantA, NewUser());
        _time.Advance(TimeSpan.FromMinutes(5));

        await Assert.ThrowsAsync<ScimVersionMismatchException>(() =>
            _store.ReplaceAsync(TenantA, created.Id!, NewUser(), ScimVersionPrecondition.ForVersion("W/\"stale\"")));

        var replaced = await _store.ReplaceAsync(TenantA, created.Id!, NewUser("alice2@example.com"), ScimVersionPrecondition.ForVersion(created.Meta!.Version!));
        Assert.Equal(created.Id!, replaced.Id!);
        Assert.Equal(created.Meta.Created, replaced.Meta!.Created);
        Assert.NotEqual(created.Meta.Version, replaced.Meta.Version);
        Assert.Equal(new DateTimeOffset(2026, 1, 1, 0, 5, 0, TimeSpan.Zero), replaced.Meta.LastModified);

        var wildcard = await _store.ReplaceAsync(TenantA, created.Id!, NewUser("alice3@example.com"), ScimVersionPrecondition.Any);
        Assert.NotEqual(replaced.Meta.Version, wildcard.Meta!.Version);
        Assert.Equal("alice3@example.com", wildcard.UserName);
    }

    [Fact]
    public async Task Replace_MissingResource_ThrowsNotFound_AndDeleteHandlesPreconditions()
    {
        await Assert.ThrowsAsync<ScimNotFoundException>(() => _store.ReplaceAsync(TenantA, "missing", NewUser(), ScimVersionPrecondition.None));

        var created = await _store.CreateAsync(TenantA, NewUser());
        await Assert.ThrowsAsync<ScimVersionMismatchException>(() => _store.DeleteAsync(TenantA, created.Id!, ScimVersionPrecondition.ForVersion("W/\"stale\"")));
        Assert.True(await _store.DeleteAsync(TenantA, created.Id!, ScimVersionPrecondition.ForVersion(created.Meta!.Version!)));
        Assert.False(await _store.DeleteAsync(TenantA, created.Id!, ScimVersionPrecondition.None));
    }

    [Fact]
    public async Task Query_SupportsFiltersSortingPagingAndReturnsTotals()
    {
        var u1 = await _store.CreateAsync(TenantA, NewUser("alice@example.com", active: true));
        _time.Advance(TimeSpan.FromSeconds(1));
        var u2 = await _store.CreateAsync(TenantA, NewUser("bob@example.com", active: false));
        _time.Advance(TimeSpan.FromSeconds(1));
        var u3 = await _store.CreateAsync(TenantA, NewUser("alex@example.com", active: true));
        _time.Advance(TimeSpan.FromSeconds(1));
        var u4 = await _store.CreateAsync(TenantA, NewUser("carol@example.com", active: true));

        var filtered = await _store.QueryAsync(TenantA, new ScimQuery
        {
            Filter = ScimFilterParser.Parse("active eq true and userName sw \"al\""),
            SortBy = "userName",
            SortDescending = true,
        });
        Assert.Equal(2, filtered.TotalResults);
        Assert.Equal(["alice@example.com", "alex@example.com"], filtered.Items.Select(u => u.UserName));

        var page = await _store.QueryAsync(TenantA, new ScimQuery { StartIndex = 2, Count = 2, SortBy = "userName" });
        Assert.Equal(4, page.TotalResults);
        Assert.Equal(2, page.Items.Count);
        Assert.Equal(["alice@example.com", "bob@example.com"], page.Items.Select(u => u.UserName));

        var zero = await _store.QueryAsync(TenantA, new ScimQuery { Count = 0 });
        Assert.Empty(zero.Items);
        Assert.Equal(4, zero.TotalResults);

        var normalizedStart = await _store.QueryAsync(TenantA, new ScimQuery { StartIndex = -5, Count = 1, SortBy = "userName" });
        Assert.Equal(1, normalizedStart.StartIndex);
        Assert.Equal("alex@example.com", normalizedStart.Items[0].UserName);

        var beyond = await _store.QueryAsync(TenantA, new ScimQuery { StartIndex = 99, Count = 10 });
        Assert.Empty(beyond.Items);
        Assert.Equal(4, beyond.TotalResults);

        var byDate = await _store.QueryAsync(TenantA, new ScimQuery { SortBy = "meta.created", SortDescending = true });
        Assert.Equal([u4.Id!, u3.Id!, u2.Id!, u1.Id!], byDate.Items.Select(u => u.Id));

        await Assert.ThrowsAsync<ScimInvalidValueException>(() => _store.QueryAsync(TenantA, new ScimQuery { SortBy = "emails.value" }));
        await Assert.ThrowsAsync<ScimInvalidValueException>(() => _store.QueryAsync(TenantA, new ScimQuery { Count = -1 }));
    }

    [Fact]
    public async Task Query_FilterEvaluatesAllUserAndGroupAttributes()
    {
        var user = await _store.CreateAsync(TenantA, NewUser("alice@example.com"));
        var group = await _store.CreateAsync(TenantA, NewGroup("Admins", user.Id!));

        var users = await _store.QueryAsync(TenantA, new ScimQuery { Filter = ScimFilterParser.Parse("emails[type eq \"work\" and value ew \"@example.com\"]") });
        Assert.Equal(user.Id!, Assert.Single(users.Items).Id);

        var ext = await _store.QueryAsync(TenantA, new ScimQuery { Filter = ScimFilterParser.Parse("urn:ietf:params:scim:schemas:extension:enterprise:2.0:User:department eq \"Platform\"") });
        Assert.Single(ext.Items);

        var groups = await Groups.QueryAsync(TenantA, new ScimQuery { Filter = ScimFilterParser.Parse("members[value eq \"" + user.Id! + "\" and type eq \"User\"]") });
        Assert.Equal(group.Id!, Assert.Single(groups.Items).Id);

        var noGroups = await Groups.QueryAsync(TenantA, new ScimQuery { Filter = ScimFilterParser.Parse("members[value eq \"missing\"]") });
        Assert.Empty(noGroups.Items);
    }

    [Fact]
    public async Task GroupMemberships_GetGroupsForMember_AndRemoveFromAllGroups_BumpsVersions()
    {
        var user1 = await _store.CreateAsync(TenantA, NewUser("u1@example.com"));
        var user2 = await _store.CreateAsync(TenantA, NewUser("u2@example.com"));
        var g1 = await _store.CreateAsync(TenantA, NewGroup("G1", user1.Id!, user2.Id!));
        _time.Advance(TimeSpan.FromSeconds(1));
        var g2 = await _store.CreateAsync(TenantA, NewGroup("G2", user1.Id!));

        var memberships = await Groups.GetGroupsForMemberAsync(TenantA, user1.Id!);
        Assert.Equal(["G1", "G2"], memberships.Select(m => m.Display).OrderBy(x => x));
        Assert.All(memberships, m => Assert.Equal("direct", m.Type));
        Assert.All(memberships, m => Assert.Null(m.Ref));

        _time.Advance(TimeSpan.FromSeconds(10));
        await Groups.RemoveMemberFromAllGroupsAsync(TenantA, user1.Id!);

        Assert.Empty(await Groups.GetGroupsForMemberAsync(TenantA, user1.Id!));
        var loadedG1 = await Groups.GetAsync(TenantA, g1.Id!);
        Assert.Equal(user2.Id!, Assert.Single(loadedG1!.Members!).Value);
        Assert.NotEqual(g1.Meta!.Version, loadedG1.Meta!.Version);
        Assert.Equal(_time.GetUtcNow(), loadedG1.Meta.LastModified);

        var loadedG2 = await Groups.GetAsync(TenantA, g2.Id!);
        Assert.Null(loadedG2!.Members);
        Assert.NotEqual(g2.Meta!.Version, loadedG2.Meta!.Version);
    }

    [Fact]
    public async Task GroupReplace_DeduplicatesNothingButStoresNewMembersAndKeepsCreated()
    {
        var created = await _store.CreateAsync(TenantA, NewGroup("G1", "u-1"));
        _time.Advance(TimeSpan.FromMinutes(1));
        var replaced = await _store.ReplaceAsync(TenantA, created.Id!, NewGroup("G1-renamed", "u-2", "u-3"), ScimVersionPrecondition.ForVersion(created.Meta!.Version!));

        Assert.Equal("G1-renamed", replaced.DisplayName);
        Assert.Equal(["u-2", "u-3"], replaced.Members!.Select(m => m.Value));
        Assert.Equal(created.Meta.Created, replaced.Meta!.Created);
        Assert.NotEqual(created.Meta.Version, replaced.Meta.Version);
        Assert.Equal([ScimSchemas.Group], replaced.Schemas);
    }

    [Fact]
    public async Task ConcurrentCreates_AreThreadSafe()
    {
        var tasks = Enumerable.Range(0, 50).Select(i => Task.Run(() => _store.CreateAsync(TenantA, NewUser($"user{i}@example.com")))).ToArray();
        await Task.WhenAll(tasks);

        var page = await _store.QueryAsync(TenantA, new ScimQuery { Count = 100 });
        Assert.Equal(50, page.TotalResults);
        Assert.Equal(50, page.Items.Select(u => u.Id).Distinct().Count());
    }
}
