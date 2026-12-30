using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Storage;
using ScimKit;
using ScimKit.EntityFrameworkCore;
using Xunit;

namespace ScimKit.Tests.EntityFrameworkCore;

public sealed class EfRetryStrategyTests
{
    private static readonly ScimTenantContext Tenant = new("retry-tenant");

    private static ScimUser User(string name) => new() { UserName = name, DisplayName = "Display " + name, Active = true };

    private static ScimGroup Group(string name, params string[] memberIds) => new()
    {
        DisplayName = name,
        Members = memberIds.Select(id => new ScimMemberReference { Value = id, Type = "User", Display = "Display " + id }).ToList(),
    };

    private static DbContextOptions<ScimDbContext> RetryOptions(SqliteScimTestDatabase database, FailOnceCommitInterceptor interceptor) =>
        new DbContextOptionsBuilder<ScimDbContext>()
            .UseSqlite(database.ConnectionString)
            .AddInterceptors(interceptor)
            .ReplaceService<IExecutionStrategyFactory, RetryingOnceExecutionStrategyFactory>()
            .Options;

    [Fact]
    public async Task TransientCommitFailure_IsRetriedForGroupCreateReplaceRemoveAndAtomicDeletes()
    {
        await using var database = new SqliteScimTestDatabase();
        var interceptor = new FailOnceCommitInterceptor();
        var options = RetryOptions(database, interceptor);

        var user1 = await new ScimEfCoreUserStore<ScimDbContext>(database.CreateContext(), database.Time).CreateAsync(Tenant, User("retry1@example.com"));
        var user2 = await new ScimEfCoreUserStore<ScimDbContext>(database.CreateContext(), database.Time).CreateAsync(Tenant, User("retry2@example.com"));

        // Group create (with members) — retry must not fail with duplicate tracked member keys.
        ScimGroup group;
        await using (var context = new ScimDbContext(options))
        {
            interceptor.FailNext();
            var store = new ScimEfCoreGroupStore<ScimDbContext>(context, database.Time);
            group = await store.CreateAsync(Tenant, Group("Retry Group", user1.Id!, user2.Id!));
            Assert.True(RetryingOnceExecutionStrategyFactory.Current.Attempts >= 2, $"Expected a retry, got {RetryingOnceExecutionStrategyFactory.Current.Attempts} attempt(s).");
        }

        Assert.Equal(2, group.Members!.Count);
        await using (var verify = database.CreateContext())
        {
            var loaded = await new ScimEfCoreGroupStore<ScimDbContext>(verify, database.Time).GetAsync(Tenant, group.Id!);
            Assert.Equal(2, loaded!.Members!.Count);
            Assert.Equal(group.Meta!.Version, loaded.Meta!.Version);
        }

        // Group replace — retry must reload the old version instead of reusing the post-save tracked version (spurious 412).
        var originalVersion = group.Meta!.Version!;
        ScimGroup replaced;
        await using (var context = new ScimDbContext(options))
        {
            interceptor.FailNext();
            var store = new ScimEfCoreGroupStore<ScimDbContext>(context, database.Time);
            replaced = await store.ReplaceAsync(
                Tenant,
                group.Id!,
                Group("Retry Group Renamed", user2.Id!),
                ScimVersionPrecondition.ForVersion(originalVersion));
            Assert.True(RetryingOnceExecutionStrategyFactory.Current.Attempts >= 2);
        }

        Assert.Equal("Retry Group Renamed", replaced.DisplayName);
        Assert.Equal(user2.Id, Assert.Single(replaced.Members!).Value);
        Assert.NotEqual(originalVersion, replaced.Meta!.Version);
        await using (var verify = database.CreateContext())
        {
            var loaded = await new ScimEfCoreGroupStore<ScimDbContext>(verify, database.Time).GetAsync(Tenant, group.Id!);
            Assert.Equal("Retry Group Renamed", loaded!.DisplayName);
            Assert.Equal(user2.Id, Assert.Single(loaded.Members!).Value);
            Assert.Equal(replaced.Meta.Version, loaded.Meta!.Version);
        }

        // RemoveMemberFromAllGroups — retry after transient commit failure.
        await using (var context = new ScimDbContext(options))
        {
            interceptor.FailNext();
            var store = new ScimEfCoreGroupStore<ScimDbContext>(context, database.Time);
            await store.RemoveMemberFromAllGroupsAsync(Tenant, user2.Id!);
            Assert.True(RetryingOnceExecutionStrategyFactory.Current.Attempts >= 2);
        }

        await using (var verify = database.CreateContext())
        {
            var store = new ScimEfCoreGroupStore<ScimDbContext>(verify, database.Time);
            Assert.Empty(await store.GetGroupsForMemberAsync(Tenant, user2.Id!));
            Assert.Null((await store.GetAsync(Tenant, group.Id!))!.Members);
        }

        // Re-add membership using a normal context, then atomic user delete with a transient commit failure.
        await using (var setup = database.CreateContext())
        {
            await new ScimEfCoreGroupStore<ScimDbContext>(setup, database.Time).ReplaceAsync(
                Tenant, group.Id!, Group("Retry Group Renamed", user1.Id!), ScimVersionPrecondition.None);
        }

        await using (var context = new ScimDbContext(options))
        {
            interceptor.FailNext();
            var atomic = new ScimEfCoreUserStore<ScimDbContext>(context, database.Time);
            Assert.True(await atomic.DeleteUserWithMembershipsAsync(Tenant, user1.Id!, ScimVersionPrecondition.None));
            Assert.True(RetryingOnceExecutionStrategyFactory.Current.Attempts >= 2);
        }

        await using (var verify = database.CreateContext())
        {
            Assert.Null(await new ScimEfCoreUserStore<ScimDbContext>(verify, database.Time).GetAsync(Tenant, user1.Id!));
            Assert.Null((await new ScimEfCoreGroupStore<ScimDbContext>(verify, database.Time).GetAsync(Tenant, group.Id!))!.Members);
        }

        // Atomic group delete with nested parent reference and transient commit failure.
        ScimGroup child;
        ScimGroup parent;
        await using (var setup = database.CreateContext())
        {
            var store = new ScimEfCoreGroupStore<ScimDbContext>(setup, database.Time);
            child = await store.CreateAsync(Tenant, Group("Retry Child"));
            parent = await store.CreateAsync(Tenant, Group("Retry Parent", child.Id!));
            // Store-level helper to create a nested membership requires type Group and a valid value; use direct replace with a group member reference.
            parent = await store.ReplaceAsync(Tenant, parent.Id!, new ScimGroup
            {
                DisplayName = "Retry Parent",
                Members = [new ScimMemberReference { Value = child.Id, Type = "Group", Display = "Retry Child" }],
            }, ScimVersionPrecondition.None);
        }

        await using (var context = new ScimDbContext(options))
        {
            interceptor.FailNext();
            var atomic = new ScimEfCoreGroupStore<ScimDbContext>(context, database.Time);
            Assert.True(await atomic.DeleteGroupWithMembershipsAsync(Tenant, child.Id!, ScimVersionPrecondition.None));
            Assert.True(RetryingOnceExecutionStrategyFactory.Current.Attempts >= 2);
        }

        await using (var verify = database.CreateContext())
        {
            var store = new ScimEfCoreGroupStore<ScimDbContext>(verify, database.Time);
            Assert.Null(await store.GetAsync(Tenant, child.Id!));
            Assert.Null((await store.GetAsync(Tenant, parent.Id!))!.Members);
        }
    }
}

internal sealed class RetryingOnceExecutionStrategy : IExecutionStrategy
{
    private int _attempts;

    public int Attempts => Volatile.Read(ref _attempts);

    public bool RetriesOnFailure => true;

    public TResult Execute<TState, TResult>(
        TState state,
        Func<DbContext, TState, TResult> operation,
        Func<DbContext, TState, ExecutionResult<TResult>>? verifySucceeded)
    {
        for (var attempt = 0; ; attempt++)
        {
            Interlocked.Increment(ref _attempts);
            try
            {
                return operation(null!, state);
            }
            catch when (attempt == 0)
            {
                // retry once
            }
        }
    }

    public async Task<TResult> ExecuteAsync<TState, TResult>(
        TState state,
        Func<DbContext, TState, CancellationToken, Task<TResult>> operation,
        Func<DbContext, TState, CancellationToken, Task<ExecutionResult<TResult>>>? verifySucceeded,
        CancellationToken cancellationToken = default)
    {
        for (var attempt = 0; ; attempt++)
        {
            Interlocked.Increment(ref _attempts);
            try
            {
                return await operation(null!, state, cancellationToken);
            }
            catch when (attempt == 0)
            {
                // retry once
            }
        }
    }
}

internal sealed class RetryingOnceExecutionStrategyFactory : IExecutionStrategyFactory
{
    public static RetryingOnceExecutionStrategy Current { get; private set; } = new();

    public IExecutionStrategy Create()
    {
        Current = new RetryingOnceExecutionStrategy();
        return Current;
    }
}

internal sealed class FailOnceCommitInterceptor : DbTransactionInterceptor
{
    private int _failNext;

    public void FailNext() => Interlocked.Exchange(ref _failNext, 1);

    public override ValueTask<InterceptionResult> TransactionCommittingAsync(
        DbTransaction transaction,
        TransactionEventData eventData,
        InterceptionResult result,
        CancellationToken cancellationToken = default)
    {
        if (Interlocked.Exchange(ref _failNext, 0) == 1)
        {
            throw new InvalidOperationException("Simulated transient commit failure.");
        }

        return ValueTask.FromResult(result);
    }
}
