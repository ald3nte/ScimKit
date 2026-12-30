using ScimKit.Filter;

namespace ScimKit;

/// <summary>Tenant scope resolved from the authenticated request. Never taken from request payloads.</summary>
public sealed record ScimTenantContext
{
    public ScimTenantContext(string tenantId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        TenantId = tenantId;
    }

    public string TenantId { get; }
}

/// <summary>Optimistic concurrency precondition for <c>ReplaceAsync</c> / <c>DeleteAsync</c>.</summary>
public sealed record ScimVersionPrecondition
{
    public string? ExpectedVersion { get; init; }

    public bool Wildcard { get; init; }

    public bool IsSpecified { get; init; }

    public static ScimVersionPrecondition None { get; } = new();

    public static ScimVersionPrecondition Any { get; } = new() { Wildcard = true, IsSpecified = true };

    public static ScimVersionPrecondition ForVersion(string version) => new() { ExpectedVersion = version, IsSpecified = true };

    public bool IsSatisfiedBy(string? currentVersion) =>
        !IsSpecified || (Wildcard ? currentVersion is not null : ScimETag.Matches(ExpectedVersion, currentVersion));
}

/// <summary>Store-level query. Filtering/sorting support is store-specific; see the store implementations and README for supported attributes.</summary>
public sealed record ScimQuery
{
    public ScimFilterNode? Filter { get; init; }

    public int StartIndex { get; init; } = 1;

    public int Count { get; init; } = 100;

    public string? SortBy { get; init; }

    public bool SortDescending { get; init; }

    public IReadOnlyList<ScimAttributePath>? Attributes { get; init; }

    public IReadOnlyList<ScimAttributePath>? ExcludedAttributes { get; init; }
}

public sealed record ScimPage<T>(IReadOnlyList<T> Items, int TotalResults, int StartIndex);

/// <summary>
/// Optional store capability: deletes a resource and updates all affected group memberships in one atomic unit.
/// Implemented by the built-in InMemory and EF Core stores; custom stores should implement it to avoid a
/// post-delete cleanup failure leaving the resource deleted with stale memberships.
/// </summary>
public interface IScimAtomicStore
{
    Task<bool> DeleteUserWithMembershipsAsync(ScimTenantContext tenant, string userId, ScimVersionPrecondition precondition, CancellationToken ct = default);

    Task<bool> DeleteGroupWithMembershipsAsync(ScimTenantContext tenant, string groupId, ScimVersionPrecondition precondition, CancellationToken ct = default);
}

public interface IScimUserStore
{
    Task<ScimUser?> GetAsync(ScimTenantContext tenant, string id, CancellationToken ct = default);

    Task<ScimUser?> FindByUserNameAsync(ScimTenantContext tenant, string userName, CancellationToken ct = default);

    Task<ScimPage<ScimUser>> QueryAsync(ScimTenantContext tenant, ScimQuery query, CancellationToken ct = default);

    Task<ScimUser> CreateAsync(ScimTenantContext tenant, ScimUser user, CancellationToken ct = default);

    Task<ScimUser> ReplaceAsync(ScimTenantContext tenant, string id, ScimUser replacement, ScimVersionPrecondition precondition, CancellationToken ct = default);

    Task<bool> DeleteAsync(ScimTenantContext tenant, string id, ScimVersionPrecondition precondition, CancellationToken ct = default);
}

public interface IScimGroupStore
{
    Task<ScimGroup?> GetAsync(ScimTenantContext tenant, string id, CancellationToken ct = default);

    Task<ScimGroup?> FindByDisplayNameAsync(ScimTenantContext tenant, string displayName, CancellationToken ct = default);

    Task<ScimPage<ScimGroup>> QueryAsync(ScimTenantContext tenant, ScimQuery query, CancellationToken ct = default);

    Task<ScimGroup> CreateAsync(ScimTenantContext tenant, ScimGroup group, CancellationToken ct = default);

    Task<ScimGroup> ReplaceAsync(ScimTenantContext tenant, string id, ScimGroup replacement, ScimVersionPrecondition precondition, CancellationToken ct = default);

    Task<bool> DeleteAsync(ScimTenantContext tenant, string id, ScimVersionPrecondition precondition, CancellationToken ct = default);

    Task<IReadOnlyList<ScimMemberReference>> GetGroupsForMemberAsync(ScimTenantContext tenant, string memberId, CancellationToken ct = default);

    Task RemoveMemberFromAllGroupsAsync(ScimTenantContext tenant, string memberId, CancellationToken ct = default);
}
