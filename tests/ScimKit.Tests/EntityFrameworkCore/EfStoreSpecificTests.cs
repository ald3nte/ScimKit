using Microsoft.EntityFrameworkCore;
using ScimKit;
using ScimKit.EntityFrameworkCore;
using ScimKit.Filter;
using Xunit;

namespace ScimKit.Tests.EntityFrameworkCore;

public sealed class EfStoreSpecificTests
{
    private static readonly ScimTenantContext Tenant = new("ef-tenant");

    private static ScimUser User(string userName) => new()
    {
        UserName = userName,
        DisplayName = "Display " + userName,
        ExternalId = "ext-" + userName,
        Active = true,
        EnterpriseUser = new ScimEnterpriseUser { Department = "Platform" },
    };

    private static ScimGroup Group(string displayName, params string[] memberIds) => new()
    {
        DisplayName = displayName,
        Members = memberIds.Select(id => new ScimMemberReference { Value = id, Type = "User", Display = "Display " + id }).ToList(),
    };

    [Fact]
    public async Task UnsupportedFilterPaths_ThrowInvalidFilter_WithoutEchoingValues()
    {
        await using var database = new SqliteScimTestDatabase();
        var store = new ScimEfCoreUserStore<ScimDbContext>(database.CreateContext(), database.Time);
        await store.CreateAsync(Tenant, User("alice@example.com"));

        var filters = new[]
        {
            "emails.value eq \"secret@example.com\"",
            "name.familyName eq \"SecretFamily\"",
            "urn:ietf:params:scim:schemas:extension:enterprise:2.0:User:department eq \"SecretDept\"",
            "emails[type eq \"work\" and value ew \"secret@example.com\"]",
        };

        foreach (var filter in filters)
        {
            var exception = await Assert.ThrowsAsync<ScimInvalidFilterException>(() =>
                store.QueryAsync(Tenant, new ScimQuery { Filter = ScimFilterParser.Parse(filter) }));
            Assert.Contains("not supported by the EF Core store", exception.Detail, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("secret@example.com", exception.Detail, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("SecretFamily", exception.Detail, StringComparison.Ordinal);
            Assert.DoesNotContain("SecretDept", exception.Detail, StringComparison.Ordinal);
        }

        var groupStore = new ScimEfCoreGroupStore<ScimDbContext>(database.CreateContext(), database.Time);
        var groupException = await Assert.ThrowsAsync<ScimInvalidFilterException>(() =>
            groupStore.QueryAsync(Tenant, new ScimQuery { Filter = ScimFilterParser.Parse("members.value eq \"secret-member\"") }));
        Assert.Contains("members", groupException.Detail, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("secret-member", groupException.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task GroupReplace_WithRemovals_UsesExecuteDelete_AndNeverLoadsTrackedMembershipCollection()
    {
        await using var database = new SqliteScimTestDatabase();
        var u1 = await new ScimEfCoreUserStore<ScimDbContext>(database.CreateContext(), database.Time).CreateAsync(Tenant, User("u1@example.com"));
        var u2 = await new ScimEfCoreUserStore<ScimDbContext>(database.CreateContext(), database.Time).CreateAsync(Tenant, User("u2@example.com"));
        var u3 = await new ScimEfCoreUserStore<ScimDbContext>(database.CreateContext(), database.Time).CreateAsync(Tenant, User("u3@example.com"));
        var group = await new ScimEfCoreGroupStore<ScimDbContext>(database.CreateContext(), database.Time).CreateAsync(Tenant, Group("Large Group", u1.Id!, u2.Id!, u3.Id!));

        var sql = new List<string>();
        await using var context = database.CreateContext(sql.Add);
        var store = new ScimEfCoreGroupStore<ScimDbContext>(context, database.Time);
        var replaced = await store.ReplaceAsync(Tenant, group.Id!, Group("Large Group Renamed", u2.Id!), ScimVersionPrecondition.None);

        Assert.Equal("Large Group Renamed", replaced.DisplayName);
        Assert.Equal(u2.Id, Assert.Single(replaced.Members!).Value);
        Assert.Empty(context.ChangeTracker.Entries<ScimGroupMemberEntity>());

        var commandLines = sql.SelectMany(static entry => entry.Split('\n')).ToList();
        var sqlText = string.Join("\n", commandLines);
        Assert.Contains("DELETE FROM \"ScimGroupMembers\"", sqlText, StringComparison.Ordinal);
        var memberSelects = sql.Where(static entry => entry.Contains("SELECT", StringComparison.OrdinalIgnoreCase) && entry.Contains("FROM \"ScimGroupMembers\"", StringComparison.Ordinal)).ToList();
        Assert.NotEmpty(memberSelects);
        Assert.All(memberSelects, static select => Assert.Contains("MemberId", select, StringComparison.Ordinal));
        Assert.Contains(memberSelects, static select =>
            select.Contains("MemberType", StringComparison.Ordinal) && select.Contains("\"Display\"", StringComparison.Ordinal));
        Assert.DoesNotContain(sql, static entry => entry.Contains("UPDATE \"ScimGroupMembers\"", StringComparison.Ordinal));

        // Empty replacement uses a single set-based delete and does not need to read current member ids.
        sql.Clear();
        await using var context2 = database.CreateContext(sql.Add);
        var store2 = new ScimEfCoreGroupStore<ScimDbContext>(context2, database.Time);
        var cleared = await store2.ReplaceAsync(Tenant, group.Id!, Group("Large Group Empty"), ScimVersionPrecondition.None);
        Assert.Null(cleared.Members);
        var commandLines2 = sql.SelectMany(static entry => entry.Split('\n')).ToList();
        var sqlText2 = string.Join("\n", commandLines2);
        Assert.Contains("DELETE FROM \"ScimGroupMembers\"", sqlText2, StringComparison.Ordinal);
        var unexpected = sql.Where(static entry => entry.Contains("SELECT", StringComparison.OrdinalIgnoreCase) && entry.Contains("FROM \"ScimGroupMembers\"", StringComparison.Ordinal)).ToList();
        Assert.True(unexpected.Count == 0, "Unexpected SELECT from ScimGroupMembers:\n" + string.Join("\n=====\n", unexpected));
    }

    [Fact]
    public async Task GroupReplace_TransactionRollsBackMembershipDeletes_WhenGroupUpdateFails()
    {
        await using var database = new SqliteScimTestDatabase();
        var users = new ScimEfCoreUserStore<ScimDbContext>(database.CreateContext(), database.Time);
        var u1 = await users.CreateAsync(Tenant, User("rb1@example.com"));
        var u2 = await users.CreateAsync(Tenant, User("rb2@example.com"));
        var group = await new ScimEfCoreGroupStore<ScimDbContext>(database.CreateContext(), database.Time).CreateAsync(Tenant, Group("Rollback Group", u1.Id!, u2.Id!));

        await using (var setup = database.CreateContext())
        {
            await setup.Database.ExecuteSqlRawAsync(
                "CREATE TRIGGER fail_group_update BEFORE UPDATE ON \"ScimGroups\" WHEN NEW.\"DisplayName\" = 'boom' BEGIN SELECT RAISE(ABORT, 'boom'); END;");
        }

        await using var failingContext = database.CreateContext();
        var failingStore = new ScimEfCoreGroupStore<ScimDbContext>(failingContext, database.Time);
        await Assert.ThrowsAsync<DbUpdateException>(() =>
            failingStore.ReplaceAsync(Tenant, group.Id!, Group("boom", u1.Id!), ScimVersionPrecondition.None));

        await using var verifyContext = database.CreateContext();
        var verifyStore = new ScimEfCoreGroupStore<ScimDbContext>(verifyContext, database.Time);
        var unchanged = await verifyStore.GetAsync(Tenant, group.Id!);
        Assert.Equal("Rollback Group", unchanged!.DisplayName);
        Assert.Equal(2, unchanged.Members!.Count);
        Assert.Equal(group.Meta!.Version, unchanged.Meta!.Version);
    }

    [Fact]
    public async Task AtomicDeleteUser_RollsBackResourceAndMemberships_WhenGroupUpdateFails()
    {
        await using var database = new SqliteScimTestDatabase();
        var user = await new ScimEfCoreUserStore<ScimDbContext>(database.CreateContext(), database.Time).CreateAsync(Tenant, User("atomic-rb@example.com"));
        var group = await new ScimEfCoreGroupStore<ScimDbContext>(database.CreateContext(), database.Time).CreateAsync(Tenant, Group("Atomic Rollback Group", user.Id!));

        await using (var setup = database.CreateContext())
        {
            await setup.Database.ExecuteSqlRawAsync(
                "CREATE TRIGGER fail_group_update_atomic BEFORE UPDATE ON \"ScimGroups\" BEGIN SELECT RAISE(ABORT, 'boom'); END;");
        }

        await using (var failingContext = database.CreateContext())
        {
            var atomic = new ScimEfCoreUserStore<ScimDbContext>(failingContext, database.Time);
            await Assert.ThrowsAsync<DbUpdateException>(() =>
                atomic.DeleteUserWithMembershipsAsync(Tenant, user.Id!, ScimVersionPrecondition.None));
        }

        await using var verify = database.CreateContext();
        var userAfter = await new ScimEfCoreUserStore<ScimDbContext>(verify, database.Time).GetAsync(Tenant, user.Id!);
        Assert.NotNull(userAfter);
        var groupAfter = await new ScimEfCoreGroupStore<ScimDbContext>(verify, database.Time).GetAsync(Tenant, group.Id!);
        Assert.Equal(user.Id, Assert.Single(groupAfter!.Members!).Value);
        Assert.Equal(group.Meta!.Version, groupAfter.Meta!.Version);
    }

    [Fact]
    public async Task TransactionalGroupOperations_UseConfiguredExecutionStrategy()
    {
        await using var database = new SqliteScimTestDatabase();
        var options = new DbContextOptionsBuilder<ScimDbContext>()
            .UseSqlite(database.ConnectionString)
            .ReplaceService<Microsoft.EntityFrameworkCore.Storage.IExecutionStrategyFactory, CountingExecutionStrategyFactory>()
            .Options;

        async Task<ScimGroup> WithStoreAsync(Func<ScimEfCoreGroupStore<ScimDbContext>, Task<ScimGroup>> operation)
        {
            await using var context = new ScimDbContext(options);
            return await operation(new ScimEfCoreGroupStore<ScimDbContext>(context, database.Time));
        }

        async Task WithStoreVoidAsync(Func<ScimEfCoreGroupStore<ScimDbContext>, Task> operation)
        {
            await using var context = new ScimDbContext(options);
            await operation(new ScimEfCoreGroupStore<ScimDbContext>(context, database.Time));
        }

        async Task<bool> WithStoreBoolAsync(Func<ScimEfCoreGroupStore<ScimDbContext>, Task<bool>> operation)
        {
            await using var context = new ScimDbContext(options);
            return await operation(new ScimEfCoreGroupStore<ScimDbContext>(context, database.Time));
        }

        var group = await WithStoreAsync(store => store.CreateAsync(Tenant, Group("Strategy Group")));
        Assert.True(CountingExecutionStrategyFactory.Current.Calls > 0);
        CountingExecutionStrategyFactory.Current.Reset();

        await WithStoreAsync(store => store.ReplaceAsync(Tenant, group.Id!, Group("Strategy Group Renamed"), ScimVersionPrecondition.None));
        Assert.True(CountingExecutionStrategyFactory.Current.Calls > 0);
        CountingExecutionStrategyFactory.Current.Reset();

        var user = await new ScimEfCoreUserStore<ScimDbContext>(database.CreateContext(), database.Time).CreateAsync(Tenant, User("strategy-user@example.com"));
        await WithStoreAsync(store => store.ReplaceAsync(Tenant, group.Id!, Group("Strategy Group With Member", user.Id!), ScimVersionPrecondition.None));
        CountingExecutionStrategyFactory.Current.Reset();

        await WithStoreVoidAsync(store => store.RemoveMemberFromAllGroupsAsync(Tenant, user.Id!));
        Assert.True(CountingExecutionStrategyFactory.Current.Calls > 0);
        CountingExecutionStrategyFactory.Current.Reset();

        Assert.True(await WithStoreBoolAsync(store => store.DeleteGroupWithMembershipsAsync(Tenant, group.Id!, ScimVersionPrecondition.None)));
        Assert.True(CountingExecutionStrategyFactory.Current.Calls > 0);
    }

    [Fact]
    public async Task StalePrecondition_OnSecondWriter_Fails_AndFirstWriterWins()
    {
        await using var database = new SqliteScimTestDatabase();
        var u1 = await new ScimEfCoreUserStore<ScimDbContext>(database.CreateContext(), database.Time).CreateAsync(Tenant, User("race1@example.com"));
        var u2 = await new ScimEfCoreUserStore<ScimDbContext>(database.CreateContext(), database.Time).CreateAsync(Tenant, User("race2@example.com"));
        var group = await new ScimEfCoreGroupStore<ScimDbContext>(database.CreateContext(), database.Time).CreateAsync(Tenant, Group("Race Group", u1.Id!));
        var originalVersion = group.Meta!.Version!;

        var first = new ScimEfCoreGroupStore<ScimDbContext>(database.CreateContext(), database.Time);
        var second = new ScimEfCoreGroupStore<ScimDbContext>(database.CreateContext(), database.Time);
        var firstResult = await first.ReplaceAsync(Tenant, group.Id!, Group("Race Group", u2.Id!), ScimVersionPrecondition.ForVersion(originalVersion));
        await Assert.ThrowsAsync<ScimVersionMismatchException>(() =>
            second.ReplaceAsync(Tenant, group.Id!, Group("Race Group", u1.Id!), ScimVersionPrecondition.ForVersion(originalVersion)));

        var final = await new ScimEfCoreGroupStore<ScimDbContext>(database.CreateContext(), database.Time).GetAsync(Tenant, group.Id!);
        Assert.Equal(u2.Id, Assert.Single(final!.Members!).Value);
        Assert.Equal(firstResult.Meta!.Version, final.Meta!.Version);
    }

    [Fact]
    public async Task UserReplace_ConcurrencyTokenProtectsAgainstStaleTrackedEntity()
    {
        await using var database = new SqliteScimTestDatabase();
        var created = await new ScimEfCoreUserStore<ScimDbContext>(database.CreateContext(), database.Time).CreateAsync(Tenant, User("concurrent@example.com"));

        await using var staleContext = database.CreateContext();
        var staleEntity = await staleContext.ScimUsers.SingleAsync(user => user.Id == created.Id);
        staleEntity.DisplayName = "Stale write";

        var currentStore = new ScimEfCoreUserStore<ScimDbContext>(database.CreateContext(), database.Time);
        await currentStore.ReplaceAsync(Tenant, created.Id!, User("concurrent@example.com"), ScimVersionPrecondition.ForVersion(created.Meta!.Version!));

        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => staleContext.SaveChangesAsync());
        var final = await currentStore.GetAsync(Tenant, created.Id!);
        Assert.Equal("Display concurrent@example.com", final!.DisplayName);
    }

    [Fact]
    public async Task FilterTranslator_EscapesLikeWildcards_AndHandlesCaseInsensitivePatterns()
    {
        await using var database = new SqliteScimTestDatabase();
        var store = new ScimEfCoreUserStore<ScimDbContext>(database.CreateContext(), database.Time);
        await store.CreateAsync(Tenant, User("odd%_user@example.com"));
        await store.CreateAsync(Tenant, User("plainuser@example.com"));

        var literal = ScimFilterParser.Parse("userName co \"%_\"");
        var result = await store.QueryAsync(Tenant, new ScimQuery { Filter = literal });
        Assert.Equal("odd%_user@example.com", Assert.Single(result.Items).UserName);

        var patternOnly = await store.QueryAsync(Tenant, new ScimQuery { Filter = ScimFilterParser.Parse("userName co \"%\"" ) });
        Assert.Equal("odd%_user@example.com", Assert.Single(patternOnly.Items).UserName);

        var underscoreOnly = await store.QueryAsync(Tenant, new ScimQuery { Filter = ScimFilterParser.Parse("userName co \"_\"" ) });
        Assert.Equal("odd%_user@example.com", Assert.Single(underscoreOnly.Items).UserName);

        var caseInsensitive = await store.QueryAsync(Tenant, new ScimQuery { Filter = ScimFilterParser.Parse("userName co \"PLAINUSER\"" ) });
        Assert.Equal("plainuser@example.com", Assert.Single(caseInsensitive.Items).UserName);

        var escaped = await store.QueryAsync(Tenant, new ScimQuery { Filter = ScimFilterParser.Parse("userName co \"ODD%_\"" ) });
        Assert.Equal("odd%_user@example.com", Assert.Single(escaped.Items).UserName);
    }

    [Fact]
    public async Task UserQuery_FiltersByDisplayNameAndExternalId_WithNullSemantics()
    {
        await using var database = new SqliteScimTestDatabase();
        var store = new ScimEfCoreUserStore<ScimDbContext>(database.CreateContext(), database.Time);
        await store.CreateAsync(Tenant, new ScimUser { UserName = "a@example.com", DisplayName = "Alice Smith", ExternalId = "ext-a" });
        await store.CreateAsync(Tenant, new ScimUser { UserName = "b@example.com", DisplayName = null, ExternalId = null });

        var byDisplay = await store.QueryAsync(Tenant, new ScimQuery { Filter = ScimFilterParser.Parse("displayName co \"smith\"" ) });
        Assert.Equal("a@example.com", Assert.Single(byDisplay.Items).UserName);

        var displayNull = await store.QueryAsync(Tenant, new ScimQuery { Filter = ScimFilterParser.Parse("displayName eq null" ) });
        Assert.Equal("b@example.com", Assert.Single(displayNull.Items).UserName);

        var displayPresent = await store.QueryAsync(Tenant, new ScimQuery { Filter = ScimFilterParser.Parse("displayName pr" ) });
        Assert.Equal("a@example.com", Assert.Single(displayPresent.Items).UserName);

        var notExternalA = await store.QueryAsync(Tenant, new ScimQuery { Filter = ScimFilterParser.Parse("not (externalId eq \"ext-a\")" ) });
        Assert.Equal("b@example.com", Assert.Single(notExternalA.Items).UserName);
    }
}
