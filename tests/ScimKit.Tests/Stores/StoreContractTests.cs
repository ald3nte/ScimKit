using ScimKit;
using ScimKit.Filter;
using ScimKit.Testing;
using ScimKit.Tests.TestSupport;
using Xunit;

namespace ScimKit.Tests.Stores;

/// <summary>Shared behavioral contract run against both the in-memory store and the EF Core store (SQLite).</summary>
public abstract class StoreContractTests : IAsyncLifetime
{
    protected static readonly ScimTenantContext TenantA = new("tenant-a");
    protected static readonly ScimTenantContext TenantB = new("tenant-b");
    protected ManualTimeProvider Time { get; } = new(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));

    protected abstract IScimUserStore Users { get; }

    protected abstract IScimGroupStore Groups { get; }

    public virtual Task InitializeAsync() => Task.CompletedTask;

    public virtual Task DisposeAsync() => Task.CompletedTask;

    private static ScimUser NewUser(string userName, bool active = true, string? displayName = null, string? externalId = null, bool nullDisplayName = false) => new()
    {
        Id = "client-id",
        UserName = userName,
        DisplayName = nullDisplayName ? null : displayName ?? userName,
        ExternalId = externalId,
        Active = active,
        Name = new ScimName { GivenName = "Given", FamilyName = "Family" },
        Emails = [new ScimMultiValue { Value = userName, Type = "work", Primary = true }],
        EnterpriseUser = new ScimEnterpriseUser { Department = "Platform", EmployeeNumber = "E-1" },
        Meta = new ScimMeta { ResourceType = "hacked", Version = "W/\"client\"", Created = new DateTimeOffset(1999, 1, 1, 0, 0, 0, TimeSpan.Zero) },
        Password = "secret",
    };

    private static ScimGroup NewGroup(string displayName, params string[] memberIds) => new()
    {
        Id = "client-group-id",
        DisplayName = displayName,
        ExternalId = "group-ext-" + displayName,
        Members = memberIds.Length == 0 ? null : memberIds.Select(id => new ScimMemberReference { Value = id, Type = "User", Display = "Display " + id }).ToList(),
        Meta = new ScimMeta { ResourceType = "hacked", Version = "W/\"client\"" },
    };

    [SkippableFact]
    public async Task Crud_AssignsServerFields_AndIsolatesTenants()
    {
        var createdA = await Users.CreateAsync(TenantA, NewUser("shared@example.com", displayName: "Tenant A"));
        var createdB = await Users.CreateAsync(TenantB, NewUser("SHARED@example.com", displayName: "Tenant B"));

        Assert.Matches("^[0-9a-f]{32}$", createdA.Id);
        Assert.NotEqual("client-id", createdA.Id);
        Assert.NotEqual(createdA.Id, createdB.Id);
        Assert.Equal("User", createdA.Meta!.ResourceType);
        Assert.Equal(Time.GetUtcNow(), createdA.Meta.Created);
        Assert.Equal(createdA.Meta.Created, createdA.Meta.LastModified);
        Assert.Matches("^W/\"[0-9a-f]{32}\"$", createdA.Meta.Version);
        Assert.Null(createdA.Password);
        Assert.Null(createdA.Groups);
        Assert.Equal(["urn:ietf:params:scim:schemas:core:2.0:User", ScimSchemas.EnterpriseUser], createdA.Schemas);

        Assert.Null(await Users.GetAsync(TenantB, createdA.Id!));
        Assert.Null(await Users.GetAsync(TenantA, createdB.Id!));
        var loaded = await Users.GetAsync(TenantA, createdA.Id!);
        Assert.Equal("shared@example.com", loaded!.UserName);
        Assert.Equal("Given", loaded.Name!.GivenName);
        Assert.Equal("Platform", loaded.EnterpriseUser!.Department);
        Assert.Equal(createdA.Meta.Created, loaded.Meta!.Created);
        Assert.Equal("Platform", (await Users.FindByUserNameAsync(TenantA, "SHARED@EXAMPLE.COM"))!.EnterpriseUser!.Department);
        Assert.Equal(createdB.Id, (await Users.FindByUserNameAsync(TenantB, "shared@example.com"))!.Id);

        var pageA = await Users.QueryAsync(TenantA, new ScimQuery());
        Assert.Equal(1, pageA.TotalResults);
        Assert.Equal(createdA.Id, Assert.Single(pageA.Items).Id);

        await Assert.ThrowsAsync<ScimNotFoundException>(() => Users.ReplaceAsync(TenantB, createdA.Id!, NewUser("other@example.com"), ScimVersionPrecondition.None));
        Assert.False(await Users.DeleteAsync(TenantB, createdA.Id!, ScimVersionPrecondition.None));
        Assert.NotNull(await Users.GetAsync(TenantA, createdA.Id!));
    }

    [SkippableFact]
    public async Task Uniqueness_IsCaseInsensitivePerTenant()
    {
        var user = await Users.CreateAsync(TenantA, NewUser("alice@example.com"));
        var ex = await Assert.ThrowsAsync<ScimUniquenessException>(() => Users.CreateAsync(TenantA, NewUser("ALICE@example.com")));
        Assert.DoesNotContain("alice", ex.Detail, StringComparison.OrdinalIgnoreCase);

        var other = await Users.CreateAsync(TenantA, NewUser("bob@example.com"));
        await Assert.ThrowsAsync<ScimUniquenessException>(() => Users.ReplaceAsync(TenantA, other.Id!, NewUser("Alice@Example.com"), ScimVersionPrecondition.None));
        var same = await Users.ReplaceAsync(TenantA, user.Id!, NewUser("ALICE@example.com"), ScimVersionPrecondition.None);
        Assert.Equal("ALICE@example.com", same.UserName);

        var group = await Groups.CreateAsync(TenantA, NewGroup("Admins"));
        await Assert.ThrowsAsync<ScimUniquenessException>(() => Groups.CreateAsync(TenantA, NewGroup("ADMINS")));
        var otherGroup = await Groups.CreateAsync(TenantA, NewGroup("Ops"));
        await Assert.ThrowsAsync<ScimUniquenessException>(() => Groups.ReplaceAsync(TenantA, otherGroup.Id!, NewGroup("admins"), ScimVersionPrecondition.None));
        var sameGroup = await Groups.ReplaceAsync(TenantA, group.Id!, NewGroup("ADMINS"), ScimVersionPrecondition.None);
        Assert.Equal("ADMINS", sameGroup.DisplayName);

        // Same names in another tenant are allowed.
        Assert.NotNull(await Users.CreateAsync(TenantB, NewUser("alice@example.com")));
        Assert.NotNull(await Groups.CreateAsync(TenantB, NewGroup("Admins")));
    }

    [SkippableFact]
    public async Task Replace_AndDelete_EnforceVersions_PreserveCreated_AndPersistData()
    {
        var created = await Users.CreateAsync(TenantA, NewUser("version@example.com"));
        Time.Advance(TimeSpan.FromMinutes(5));

        await Assert.ThrowsAsync<ScimVersionMismatchException>(() =>
            Users.ReplaceAsync(TenantA, created.Id!, NewUser("version@example.com"), ScimVersionPrecondition.ForVersion("W/\"stale\"")));

        var replacement = NewUser("version2@example.com", active: false, displayName: "Version Two", externalId: "ext-2");
        replacement.EnterpriseUser = new ScimEnterpriseUser { Department = "Security" };
        replacement.Emails = [new ScimMultiValue { Value = "v2@example.com", Type = "home" }];
        var replaced = await Users.ReplaceAsync(TenantA, created.Id!, replacement, ScimVersionPrecondition.ForVersion(created.Meta!.Version!));

        Assert.Equal(created.Id, replaced.Id);
        Assert.Equal("version2@example.com", replaced.UserName);
        Assert.False(replaced.Active);
        Assert.Equal("Version Two", replaced.DisplayName);
        Assert.Equal("ext-2", replaced.ExternalId);
        Assert.Equal("Security", replaced.EnterpriseUser!.Department);
        Assert.Equal("home", Assert.Single(replaced.Emails!).Type);
        Assert.Equal(created.Meta.Created, replaced.Meta!.Created);
        Assert.Equal(Time.GetUtcNow(), replaced.Meta.LastModified);
        Assert.NotEqual(created.Meta.Version, replaced.Meta.Version);

        var loaded = await Users.GetAsync(TenantA, created.Id!);
        Assert.Equal("version2@example.com", loaded!.UserName);
        Assert.False(loaded.Active);
        Assert.Equal("Security", loaded.EnterpriseUser!.Department);
        Assert.Equal("v2@example.com", loaded.Emails![0].Value);

        var wildcard = await Users.ReplaceAsync(TenantA, created.Id!, replacement, ScimVersionPrecondition.Any);
        Assert.NotEqual(replaced.Meta.Version, wildcard.Meta!.Version);

        await Assert.ThrowsAsync<ScimVersionMismatchException>(() => Users.DeleteAsync(TenantA, created.Id!, ScimVersionPrecondition.ForVersion(created.Meta.Version!)));
        Assert.True(await Users.DeleteAsync(TenantA, created.Id!, ScimVersionPrecondition.ForVersion(wildcard.Meta.Version!)));
        Assert.False(await Users.DeleteAsync(TenantA, created.Id!, ScimVersionPrecondition.None));
        Assert.Null(await Users.GetAsync(TenantA, created.Id!));
    }

    [SkippableFact]
    public async Task GroupMemberships_AreDifferentiallyUpdated_AndTrackedPerTenant()
    {
        var u1 = await Users.CreateAsync(TenantA, NewUser("m1@example.com"));
        var u2 = await Users.CreateAsync(TenantA, NewUser("m2@example.com"));
        var u3 = await Users.CreateAsync(TenantA, NewUser("m3@example.com"));

        var group = await Groups.CreateAsync(TenantA, NewGroup("Members Group", u1.Id!, u2.Id!));
        Assert.Equal(2, group.Members!.Count);
        Assert.Equal("group-ext-Members Group", group.ExternalId);

        var groupsForU1 = await Groups.GetGroupsForMemberAsync(TenantA, u1.Id!);
        var reference = Assert.Single(groupsForU1);
        Assert.Equal(group.Id, reference.Value);
        Assert.Equal("Members Group", reference.Display);
        Assert.Equal("direct", reference.Type);
        Assert.Empty(await Groups.GetGroupsForMemberAsync(TenantB, u1.Id!));

        var replaced = await Groups.ReplaceAsync(TenantA, group.Id!, NewGroup("Members Group Renamed", u2.Id!, u3.Id!), ScimVersionPrecondition.ForVersion(group.Meta!.Version!));
        Assert.Equal("Members Group Renamed", replaced.DisplayName);
        Assert.Equal(new[] { u2.Id!, u3.Id! }.OrderBy(x => x, StringComparer.Ordinal), replaced.Members!.Select(m => m.Value).OrderBy(x => x, StringComparer.Ordinal));
        Assert.Equal(group.Meta.Created, replaced.Meta!.Created);
        Assert.NotEqual(group.Meta.Version, replaced.Meta.Version);

        var loaded = await Groups.GetAsync(TenantA, group.Id!);
        Assert.Equal(new[] { u2.Id!, u3.Id! }.OrderBy(x => x, StringComparer.Ordinal), loaded!.Members!.Select(m => m.Value).OrderBy(x => x, StringComparer.Ordinal));
        Assert.Empty(await Groups.GetGroupsForMemberAsync(TenantA, u1.Id!));

        var cleared = await Groups.ReplaceAsync(TenantA, group.Id!, NewGroup("Members Group Empty"), ScimVersionPrecondition.ForVersion(replaced.Meta.Version!));
        Assert.Null(cleared.Members);
        Assert.Null((await Groups.GetAsync(TenantA, group.Id!))!.Members);

        var restored = await Groups.ReplaceAsync(TenantA, group.Id!, NewGroup("Members Group Restored", u1.Id!), ScimVersionPrecondition.None);
        Assert.Equal(u1.Id, Assert.Single(restored.Members!).Value);
    }

    [SkippableFact]
    public async Task RemoveMemberFromAllGroups_RemovesMembershipsAndBumpsGroupVersions()
    {
        var u1 = await Users.CreateAsync(TenantA, NewUser("remove1@example.com"));
        var u2 = await Users.CreateAsync(TenantA, NewUser("remove2@example.com"));
        var g1 = await Groups.CreateAsync(TenantA, NewGroup("G1", u1.Id!, u2.Id!));
        Time.Advance(TimeSpan.FromSeconds(1));
        var g2 = await Groups.CreateAsync(TenantA, NewGroup("G2", u1.Id!));
        var otherTenant = await Groups.CreateAsync(TenantB, NewGroup("Other Tenant Group", u1.Id!));

        Assert.Equal(2, (await Groups.GetGroupsForMemberAsync(TenantA, u1.Id!)).Count);
        Time.Advance(TimeSpan.FromMinutes(1));
        await Groups.RemoveMemberFromAllGroupsAsync(TenantA, u1.Id!);

        Assert.Empty(await Groups.GetGroupsForMemberAsync(TenantA, u1.Id!));
        var g1After = await Groups.GetAsync(TenantA, g1.Id!);
        Assert.Equal(u2.Id, Assert.Single(g1After!.Members!).Value);
        Assert.NotEqual(g1.Meta!.Version, g1After.Meta!.Version);
        Assert.Equal(Time.GetUtcNow(), g1After.Meta.LastModified);

        var g2After = await Groups.GetAsync(TenantA, g2.Id!);
        Assert.Null(g2After!.Members);
        Assert.NotEqual(g2.Meta!.Version, g2After.Meta!.Version);

        Assert.Single(await Groups.GetGroupsForMemberAsync(TenantB, u1.Id!));
        Assert.NotNull(await Groups.GetAsync(TenantB, otherTenant.Id!));

        var deleted = await Groups.DeleteAsync(TenantA, g1.Id!, ScimVersionPrecondition.ForVersion(g1After.Meta.Version!));
        Assert.True(deleted);
        Assert.Null(await Groups.GetAsync(TenantA, g1.Id!));
        Assert.False(await Groups.DeleteAsync(TenantA, g1.Id!, ScimVersionPrecondition.None));
    }

    [SkippableFact]
    public async Task Query_SupportsSupportedFiltersSortingAndPaging()
    {
        var first = await Users.CreateAsync(TenantA, NewUser("alice@example.com", active: true, displayName: "Alice Smith", externalId: "ext-1"));
        Time.Advance(TimeSpan.FromMinutes(1));
        var second = await Users.CreateAsync(TenantA, NewUser("Alex@example.com", active: true, displayName: "Alex Smith", externalId: "ext-2"));
        Time.Advance(TimeSpan.FromMinutes(1));
        var third = await Users.CreateAsync(TenantA, NewUser("bob@example.com", active: false, displayName: "Bob Jones"));
        Time.Advance(TimeSpan.FromMinutes(1));
        var fourth = await Users.CreateAsync(TenantA, NewUser("carol@example.com", active: true, externalId: "ext-4", nullDisplayName: true));

        async Task<List<string>> FilterAsync(string filter) =>
            (await Users.QueryAsync(TenantA, new ScimQuery { Filter = ScimFilterParser.Parse(filter), Count = 100 }))
            .Items.Select(user => user.UserName).OrderBy(name => name, StringComparer.OrdinalIgnoreCase).ToList();

        Assert.Equal(["Alex@example.com", "alice@example.com"], await FilterAsync("userName sw \"al\""));
        Assert.Equal(["Alex@example.com", "alice@example.com"], await FilterAsync("userName sw \"AL\""));
        Assert.Equal(["alice@example.com"], await FilterAsync("userName eq \"ALICE@EXAMPLE.COM\""));
        Assert.Equal(["Alex@example.com", "alice@example.com"], await FilterAsync("userName co \"lic\" or userName co \"lex\""));
        Assert.Equal(["Alex@example.com", "alice@example.com"], await FilterAsync("userName ew \".com\" and displayName co \"smith\""));
        Assert.Equal(["Alex@example.com", "alice@example.com"], await FilterAsync("externalId eq \"ext-1\" or externalId eq \"ext-2\""));
        Assert.Equal(["Alex@example.com", "alice@example.com", "carol@example.com"], await FilterAsync("active eq true and not (userName sw \"bob\")"));
        Assert.Equal(["bob@example.com"], await FilterAsync("active eq false"));
        Assert.Equal(["Alex@example.com", "alice@example.com", "carol@example.com"], await FilterAsync("active ne false"));
        Assert.Equal(["Alex@example.com", "alice@example.com"], await FilterAsync("displayName pr and externalId pr"));
        Assert.Equal(["bob@example.com"], await FilterAsync("externalId eq null"));
        Assert.Equal(["Alex@example.com", "alice@example.com", "carol@example.com"], await FilterAsync("externalId ne null"));
        var neResult = await FilterAsync("externalId ne \"ext-1\"");
        Assert.Equal(["Alex@example.com", "carol@example.com"], neResult);
        Assert.DoesNotContain("bob@example.com", neResult); // null externalId does not satisfy ne
        Assert.Equal(["Alex@example.com", "bob@example.com", "carol@example.com"], await FilterAsync("not (externalId eq \"ext-1\")"));
        var afterFirst = first.Meta!.Created!.Value.AddSeconds(1);
        Assert.Equal(["Alex@example.com", "bob@example.com", "carol@example.com"], await FilterAsync($"meta.created gt \"{afterFirst:O}\""));
        Assert.Equal(["alice@example.com"], await FilterAsync("meta.created lt \"" + afterFirst.ToString("O") + "\""));
        Assert.Empty(await FilterAsync("displayName co \"100%_\""));
        Assert.Empty(await FilterAsync("displayName co \"%\""));

        var sortedDesc = await Users.QueryAsync(TenantA, new ScimQuery { SortBy = "userName", SortDescending = true });
        Assert.Equal(["carol@example.com", "bob@example.com", "alice@example.com", "Alex@example.com"], sortedDesc.Items.Select(u => u.UserName));

        var sortedAsc = await Users.QueryAsync(TenantA, new ScimQuery { SortBy = "userName", SortDescending = false, StartIndex = 2, Count = 2 });
        Assert.Equal(4, sortedAsc.TotalResults);
        Assert.Equal(2, sortedAsc.StartIndex);
        Assert.Equal(["alice@example.com", "bob@example.com"], sortedAsc.Items.Select(u => u.UserName));

        var zero = await Users.QueryAsync(TenantA, new ScimQuery { Count = 0 });
        Assert.Empty(zero.Items);
        Assert.Equal(4, zero.TotalResults);

        var byDisplayName = await Users.QueryAsync(TenantA, new ScimQuery { SortBy = "displayName", SortDescending = false });
        Assert.Equal([fourth.Id, second.Id, first.Id, third.Id], byDisplayName.Items.Select(u => u.Id));

        var byExternalIdDesc = await Users.QueryAsync(TenantA, new ScimQuery { SortBy = "externalId", SortDescending = true });
        Assert.Equal([fourth.Id, second.Id, first.Id, third.Id], byExternalIdDesc.Items.Select(u => u.Id));

        var byDateDesc = await Users.QueryAsync(TenantA, new ScimQuery { SortBy = "meta.created", SortDescending = true });
        Assert.Equal([fourth.Id, third.Id, second.Id, first.Id], byDateDesc.Items.Select(u => u.Id));

        var byLastModified = await Users.QueryAsync(TenantA, new ScimQuery { SortBy = "meta.lastModified" });
        Assert.Equal(4, byLastModified.Items.Count);

        await Assert.ThrowsAsync<ScimInvalidValueException>(() => Users.QueryAsync(TenantA, new ScimQuery { SortBy = "emails.value" }));
        await Assert.ThrowsAsync<ScimInvalidValueException>(() => Users.QueryAsync(TenantA, new ScimQuery { SortBy = "emails.value", Count = 0 }));
        await Assert.ThrowsAsync<ScimInvalidValueException>(() => Users.QueryAsync(TenantA, new ScimQuery { SortBy = "bogus", Filter = ScimFilterParser.Parse("userName eq \"missing@example.com\"") }));
        await Assert.ThrowsAsync<ScimInvalidValueException>(() => Groups.QueryAsync(TenantA, new ScimQuery { SortBy = "userName", Count = 0 }));
        await Assert.ThrowsAsync<ScimInvalidValueException>(() => Users.QueryAsync(TenantA, new ScimQuery { Count = -1 }));

        // Groups: shared supported filters/sort
        var ga = await Groups.CreateAsync(TenantA, NewGroup("Alpha Team"));
        var gb = await Groups.CreateAsync(TenantA, NewGroup("Beta Team"));
        var gc = await Groups.CreateAsync(TenantA, NewGroup("Gamma"));
        var groups = await Groups.QueryAsync(TenantA, new ScimQuery
        {
            Filter = ScimFilterParser.Parse("displayName co \"team\" and externalId pr"),
            SortBy = "displayName",
            SortDescending = true,
        });
        Assert.Equal([gb.Id, ga.Id], groups.Items.Select(g => g.Id));
        Assert.Empty((await Groups.QueryAsync(TenantA, new ScimQuery { Filter = ScimFilterParser.Parse("displayName eq \"missing\"") })).Items);
        Assert.Equal(3, (await Groups.QueryAsync(TenantA, new ScimQuery { SortBy = "meta.created" })).TotalResults);
        _ = gc;
    }

    [SkippableFact]
    public async Task Query_NonAsciiCaseInsensitive_ForDisplayNameAndExternalId()
    {
        var unicode = await Users.CreateAsync(TenantA, NewUser("unicode1@example.com", displayName: "Ünal Öztürk", externalId: "EXT-Ä"));
        var plain = await Users.CreateAsync(TenantA, NewUser("plain@example.com", displayName: "Other", externalId: "EXT-B"));

        async Task<List<string>> FilterAsync(string filter) =>
            (await Users.QueryAsync(TenantA, new ScimQuery { Filter = ScimFilterParser.Parse(filter), Count = 100 }))
            .Items.Select(user => user.UserName).OrderBy(name => name, StringComparer.Ordinal).ToList();

        Assert.Equal(["unicode1@example.com"], await FilterAsync("displayName eq \"ünal öztürk\""));
        Assert.Equal(["unicode1@example.com"], await FilterAsync("displayName sw \"Ü\""));
        Assert.Equal(["unicode1@example.com"], await FilterAsync("displayName co \"ÖZTÜRK\""));
        Assert.Equal(["plain@example.com"], await FilterAsync("displayName ne \"ünal öztürk\""));
        Assert.Equal(["unicode1@example.com"], await FilterAsync("externalId eq \"ext-ä\""));
        Assert.Equal(["unicode1@example.com"], await FilterAsync("externalId sw \"ext-ä\""));
        Assert.Equal(["unicode1@example.com"], await FilterAsync("externalId co \"Ä\""));
        Assert.Equal(["plain@example.com"], await FilterAsync("not (externalId eq \"ext-ä\")"));

        var sorted = await Users.QueryAsync(TenantA, new ScimQuery { SortBy = "displayName" });
        Assert.Equal([plain.Id, unicode.Id], sorted.Items.Select(user => user.Id));

        var sortedExternal = await Users.QueryAsync(TenantA, new ScimQuery { SortBy = "externalId", SortDescending = true });
        Assert.Equal([unicode.Id, plain.Id], sortedExternal.Items.Select(user => user.Id));
    }

    [SkippableFact]
    public async Task Query_EmptyStringExternalId_BehavesAsAbsent()
    {
        var empty = await Users.CreateAsync(TenantA, NewUser("empty-ext@example.com", externalId: ""));
        var missing = await Users.CreateAsync(TenantA, NewUser("missing-ext@example.com"));
        var present = await Users.CreateAsync(TenantA, NewUser("present-ext@example.com", externalId: "EXT-1"));

        async Task<List<string>> FilterAsync(string filter) =>
            (await Users.QueryAsync(TenantA, new ScimQuery { Filter = ScimFilterParser.Parse(filter), Count = 100 }))
            .Items.Select(user => user.UserName).OrderBy(name => name, StringComparer.Ordinal).ToList();

        Assert.Equal(["empty-ext@example.com", "missing-ext@example.com"], await FilterAsync("externalId eq null"));
        Assert.Equal(["present-ext@example.com"], await FilterAsync("externalId pr"));
        Assert.Equal(["present-ext@example.com"], await FilterAsync("externalId ne null"));
        Assert.Empty(await FilterAsync("externalId eq \"\""));
        Assert.Equal(["empty-ext@example.com", "missing-ext@example.com"], await FilterAsync("not (externalId pr)"));
        Assert.NotNull(empty.Id);
        Assert.NotNull(missing.Id);
        Assert.NotNull(present.Id);
    }

    [SkippableFact]
    public async Task GroupReplace_PersistsDisplayAndTypeChangesForRetainedMembers()
    {
        var user = await Users.CreateAsync(TenantA, NewUser("retained@example.com"));
        var group = await Groups.CreateAsync(TenantA, NewGroup("Retained Group", user.Id!));
        var replacement = NewGroup("Retained Group", user.Id!);
        replacement.Members![0].Display = "Renamed Display";
        replacement.Members[0].Type = "User";

        var replaced = await Groups.ReplaceAsync(TenantA, group.Id!, replacement, ScimVersionPrecondition.ForVersion(group.Meta!.Version!));
        Assert.Equal("Renamed Display", Assert.Single(replaced.Members!).Display);

        var loaded = await Groups.GetAsync(TenantA, group.Id!);
        var loadedMember = Assert.Single(loaded!.Members!);
        Assert.Equal("Renamed Display", loadedMember.Display);
        Assert.Equal("User", loadedMember.Type);
    }

    [SkippableFact]
    public async Task AtomicDelete_RemovesMembershipsAndParentReferences_WithPrecondition()
    {
        var users = Assert.IsAssignableFrom<IScimAtomicStore>(Users);
        var groups = Assert.IsAssignableFrom<IScimAtomicStore>(Groups);
        var u1 = await Users.CreateAsync(TenantA, NewUser("atomic-u1@example.com"));
        var u2 = await Users.CreateAsync(TenantA, NewUser("atomic-u2@example.com"));
        var g1 = await Groups.CreateAsync(TenantA, NewGroup("Atomic G1", u1.Id!, u2.Id!));
        var parent = await Groups.CreateAsync(TenantA, NewGroup("Atomic Parent", g1.Id!));

        await Assert.ThrowsAsync<ScimVersionMismatchException>(() => users.DeleteUserWithMembershipsAsync(TenantA, u1.Id!, ScimVersionPrecondition.ForVersion("W/\"stale\"")));
        Assert.NotNull(await Users.GetAsync(TenantA, u1.Id!));
        Assert.Equal(2, (await Groups.GetAsync(TenantA, g1.Id!))!.Members!.Count);

        Assert.True(await users.DeleteUserWithMembershipsAsync(TenantA, u1.Id!, ScimVersionPrecondition.None));
        Assert.Null(await Users.GetAsync(TenantA, u1.Id!));
        var g1After = await Groups.GetAsync(TenantA, g1.Id!);
        Assert.Equal(u2.Id, Assert.Single(g1After!.Members!).Value);
        Assert.NotEqual(g1.Meta!.Version, g1After.Meta!.Version);

        var parentEtag = parent.Meta!.Version;
        Assert.True(await groups.DeleteGroupWithMembershipsAsync(TenantA, g1.Id!, ScimVersionPrecondition.None));
        Assert.Null(await Groups.GetAsync(TenantA, g1.Id!));
        var parentAfter = await Groups.GetAsync(TenantA, parent.Id!);
        Assert.Null(parentAfter!.Members);
        Assert.NotEqual(parentEtag, parentAfter.Meta!.Version);

        Assert.False(await users.DeleteUserWithMembershipsAsync(TenantA, "missing", ScimVersionPrecondition.None));
        Assert.False(await groups.DeleteGroupWithMembershipsAsync(TenantA, "missing", ScimVersionPrecondition.None));
    }

    [SkippableFact]
    public async Task ReturnedAndInputObjects_AreIsolatedFromStoredState()
    {
        var input = NewUser("clone@example.com");
        var created = await Users.CreateAsync(TenantA, input);
        input.UserName = "mutated@example.com";
        input.Emails![0].Value = "mutated@example.com";
        input.EnterpriseUser!.Department = "Mutated";
        created.Emails![0].Value = "mutated@example.com";
        created.Name!.GivenName = "Mutated";

        var loaded = await Users.GetAsync(TenantA, created.Id!);
        Assert.Equal("clone@example.com", loaded!.Emails![0].Value);
        Assert.Equal("Given", loaded.Name!.GivenName);
        Assert.Equal("clone@example.com", loaded.UserName);

        var group = await Groups.CreateAsync(TenantA, NewGroup("Clone Group", created.Id!));
        group.Members![0].Display = "Mutated";
        var loadedGroup = await Groups.GetAsync(TenantA, group.Id!);
        Assert.Equal("Display " + created.Id, loadedGroup!.Members![0].Display);
    }
}
