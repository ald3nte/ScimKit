using ScimKit.Filter;

namespace ScimKit.Testing;

/// <summary>
/// Thread-safe, tenant-isolated in-memory implementation of both SCIM stores for tests and samples.
/// Resources are cloned at every boundary so callers cannot mutate stored state by reference.
/// </summary>
public sealed class InMemoryScimStore : IScimUserStore, IScimGroupStore, IScimAtomicStore
{
    private readonly object _gate = new();
    private readonly Dictionary<string, TenantData> _tenants = new(StringComparer.Ordinal);
    private readonly TimeProvider _timeProvider;

    public InMemoryScimStore(TimeProvider? timeProvider = null)
    {
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public Task<ScimUser?> GetAsync(ScimTenantContext tenant, string id, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        lock (_gate)
        {
            var data = GetTenant(tenant.TenantId, create: false);
            return Task.FromResult(data is not null && data.Users.TryGetValue(id, out var user) ? CloneUser(user) : null);
        }
    }

    public Task<ScimUser?> FindByUserNameAsync(ScimTenantContext tenant, string userName, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        lock (_gate)
        {
            var data = GetTenant(tenant.TenantId, create: false);
            if (data is null)
            {
                return Task.FromResult<ScimUser?>(null);
            }

            foreach (var user in data.Users.Values)
            {
                if (string.Equals(user.UserName, userName, StringComparison.OrdinalIgnoreCase))
                {
                    return Task.FromResult<ScimUser?>(CloneUser(user));
                }
            }

            return Task.FromResult<ScimUser?>(null);
        }
    }

    public Task<ScimPage<ScimUser>> QueryAsync(ScimTenantContext tenant, ScimQuery query, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(query);
        if (query.Count < 0)
        {
            throw new ScimInvalidValueException("Pagination 'count' must not be negative.");
        }

        lock (_gate)
        {
            var data = GetTenant(tenant.TenantId, create: false);
            var all = data is null ? new List<ScimUser>() : data.Users.Values.Select(CloneUser).ToList();
            var filtered = query.Filter is null
                ? all
                : all.Where(user => ScimFilterEvaluator.Matches(query.Filter, ScimAttributeBag.FromUser(user))).ToList();

            var sorted = SortUsers(filtered, query);
            return Task.FromResult(Page(sorted, query));
        }
    }

    public Task<ScimUser> CreateAsync(ScimTenantContext tenant, ScimUser user) =>
        CreateAsync(tenant, user, CancellationToken.None);

    public Task<ScimUser> CreateAsync(ScimTenantContext tenant, ScimUser user, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(user);
        lock (_gate)
        {
            var data = GetTenant(tenant.TenantId, create: true)!;
            EnsureUserNameUnique(data, user.UserName, exceptId: null);

            var now = _timeProvider.GetUtcNow();
            var stored = CloneUser(user);
            stored.Id = ScimId.New();
            stored.Groups = null;
            stored.Password = null;
            stored.Meta = new ScimMeta
            {
                ResourceType = "User",
                Created = now,
                LastModified = now,
                Version = ScimVersion.New(),
            };
            NormalizeUser(stored);
            data.Users[stored.Id] = stored;
            return Task.FromResult(CloneUser(stored));
        }
    }

    public Task<ScimUser> ReplaceAsync(ScimTenantContext tenant, string id, ScimUser replacement, ScimVersionPrecondition precondition) =>
        ReplaceAsync(tenant, id, replacement, precondition, CancellationToken.None);

    public Task<ScimUser> ReplaceAsync(ScimTenantContext tenant, string id, ScimUser replacement, ScimVersionPrecondition precondition, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(replacement);
        lock (_gate)
        {
            var data = GetTenant(tenant.TenantId, create: false);
            if (data is null || !data.Users.TryGetValue(id, out var existing))
            {
                throw new ScimNotFoundException("User not found.");
            }

            EnsurePrecondition(precondition, existing.Meta?.Version);
            EnsureUserNameUnique(data, replacement.UserName, exceptId: id);

            var now = _timeProvider.GetUtcNow();
            var stored = CloneUser(replacement);
            stored.Id = existing.Id;
            stored.Groups = null;
            stored.Password = null;
            stored.Meta = new ScimMeta
            {
                ResourceType = "User",
                Created = existing.Meta?.Created ?? now,
                LastModified = now,
                Version = ScimVersion.New(),
            };
            NormalizeUser(stored);
            data.Users[id] = stored;
            return Task.FromResult(CloneUser(stored));
        }
    }

    public Task<bool> DeleteAsync(ScimTenantContext tenant, string id, ScimVersionPrecondition precondition, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        lock (_gate)
        {
            var data = GetTenant(tenant.TenantId, create: false);
            if (data is null || !data.Users.TryGetValue(id, out var existing))
            {
                return Task.FromResult(false);
            }

            EnsurePrecondition(precondition, existing.Meta?.Version);
            data.Users.Remove(id);
            return Task.FromResult(true);
        }
    }

    Task<ScimGroup?> IScimGroupStore.GetAsync(ScimTenantContext tenant, string id, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        lock (_gate)
        {
            var data = GetTenant(tenant.TenantId, create: false);
            return Task.FromResult(data is not null && data.Groups.TryGetValue(id, out var group) ? CloneGroup(group) : null);
        }
    }

    public Task<ScimGroup?> FindByDisplayNameAsync(ScimTenantContext tenant, string displayName, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        lock (_gate)
        {
            var data = GetTenant(tenant.TenantId, create: false);
            if (data is null)
            {
                return Task.FromResult<ScimGroup?>(null);
            }

            foreach (var group in data.Groups.Values)
            {
                if (string.Equals(group.DisplayName, displayName, StringComparison.OrdinalIgnoreCase))
                {
                    return Task.FromResult<ScimGroup?>(CloneGroup(group));
                }
            }

            return Task.FromResult<ScimGroup?>(null);
        }
    }

    Task<ScimPage<ScimGroup>> IScimGroupStore.QueryAsync(ScimTenantContext tenant, ScimQuery query, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(query);
        if (query.Count < 0)
        {
            throw new ScimInvalidValueException("Pagination 'count' must not be negative.");
        }

        lock (_gate)
        {
            var data = GetTenant(tenant.TenantId, create: false);
            var all = data is null ? new List<ScimGroup>() : data.Groups.Values.Select(CloneGroup).ToList();
            var filtered = query.Filter is null
                ? all
                : all.Where(group => ScimFilterEvaluator.Matches(query.Filter, ScimAttributeBag.FromGroup(group))).ToList();

            return Task.FromResult(Page(SortGroups(filtered, query), query));
        }
    }

    public Task<ScimGroup> CreateAsync(ScimTenantContext tenant, ScimGroup group) =>
        CreateAsync(tenant, group, CancellationToken.None);

    public Task<ScimGroup> CreateAsync(ScimTenantContext tenant, ScimGroup group, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(group);
        lock (_gate)
        {
            var data = GetTenant(tenant.TenantId, create: true)!;
            EnsureDisplayNameUnique(data, group.DisplayName, exceptId: null);

            var now = _timeProvider.GetUtcNow();
            var stored = CloneGroup(group);
            stored.Id = ScimId.New();
            stored.Meta = new ScimMeta
            {
                ResourceType = "Group",
                Created = now,
                LastModified = now,
                Version = ScimVersion.New(),
            };
            stored.Schemas = [ScimSchemas.Group];
            if (stored.Members is { Count: 0 })
            {
                stored.Members = null;
            }

            data.Groups[stored.Id] = stored;
            return Task.FromResult(CloneGroup(stored));
        }
    }

    public Task<ScimGroup> ReplaceAsync(ScimTenantContext tenant, string id, ScimGroup replacement, ScimVersionPrecondition precondition) =>
        ReplaceAsync(tenant, id, replacement, precondition, CancellationToken.None);

    public Task<ScimGroup> ReplaceAsync(ScimTenantContext tenant, string id, ScimGroup replacement, ScimVersionPrecondition precondition, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(replacement);
        lock (_gate)
        {
            var data = GetTenant(tenant.TenantId, create: false);
            if (data is null || !data.Groups.TryGetValue(id, out var existing))
            {
                throw new ScimNotFoundException("Group not found.");
            }

            EnsurePrecondition(precondition, existing.Meta?.Version);
            EnsureDisplayNameUnique(data, replacement.DisplayName, exceptId: id);

            var now = _timeProvider.GetUtcNow();
            var stored = CloneGroup(replacement);
            stored.Id = existing.Id;
            stored.Meta = new ScimMeta
            {
                ResourceType = "Group",
                Created = existing.Meta?.Created ?? now,
                LastModified = now,
                Version = ScimVersion.New(),
            };
            stored.Schemas = [ScimSchemas.Group];
            if (stored.Members is { Count: 0 })
            {
                stored.Members = null;
            }

            data.Groups[id] = stored;
            return Task.FromResult(CloneGroup(stored));
        }
    }

    Task<bool> IScimGroupStore.DeleteAsync(ScimTenantContext tenant, string id, ScimVersionPrecondition precondition, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        lock (_gate)
        {
            var data = GetTenant(tenant.TenantId, create: false);
            if (data is null || !data.Groups.TryGetValue(id, out var existing))
            {
                return Task.FromResult(false);
            }

            EnsurePrecondition(precondition, existing.Meta?.Version);
            data.Groups.Remove(id);
            return Task.FromResult(true);
        }
    }

    public Task<IReadOnlyList<ScimMemberReference>> GetGroupsForMemberAsync(ScimTenantContext tenant, string memberId, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        lock (_gate)
        {
            var data = GetTenant(tenant.TenantId, create: false);
            if (data is null)
            {
                return Task.FromResult<IReadOnlyList<ScimMemberReference>>([]);
            }

            var result = new List<ScimMemberReference>();
            foreach (var group in data.Groups.Values)
            {
                if (group.Members is not null && group.Members.Any(member => string.Equals(member.Value, memberId, StringComparison.Ordinal)))
                {
                    result.Add(new ScimMemberReference
                    {
                        Value = group.Id,
                        Display = group.DisplayName,
                        Type = "direct",
                    });
                }
            }

            result.Sort(static (left, right) => string.CompareOrdinal(left.Value, right.Value));
            return Task.FromResult<IReadOnlyList<ScimMemberReference>>(result);
        }
    }

    public Task RemoveMemberFromAllGroupsAsync(ScimTenantContext tenant, string memberId, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        lock (_gate)
        {
            var data = GetTenant(tenant.TenantId, create: false);
            if (data is null)
            {
                return Task.CompletedTask;
            }

            var now = _timeProvider.GetUtcNow();
            foreach (var group in data.Groups.Values)
            {
                if (group.Members is null)
                {
                    continue;
                }

                var removed = group.Members.RemoveAll(member => string.Equals(member.Value, memberId, StringComparison.Ordinal));
                if (removed == 0)
                {
                    continue;
                }

                if (group.Members.Count == 0)
                {
                    group.Members = null;
                }

                group.Meta ??= new ScimMeta { ResourceType = "Group", Created = now };
                group.Meta.LastModified = now;
                group.Meta.Version = ScimVersion.New();
            }

            return Task.CompletedTask;
        }
    }

    public Task<bool> DeleteUserWithMembershipsAsync(ScimTenantContext tenant, string userId, ScimVersionPrecondition precondition, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        lock (_gate)
        {
            var data = GetTenant(tenant.TenantId, create: false);
            if (data is null || !data.Users.TryGetValue(userId, out var user))
            {
                return Task.FromResult(false);
            }

            EnsurePrecondition(precondition, user.Meta?.Version);
            data.Users.Remove(userId);
            RemoveMemberReferences(data, userId, _timeProvider.GetUtcNow());
            return Task.FromResult(true);
        }
    }

    public Task<bool> DeleteGroupWithMembershipsAsync(ScimTenantContext tenant, string groupId, ScimVersionPrecondition precondition, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        lock (_gate)
        {
            var data = GetTenant(tenant.TenantId, create: false);
            if (data is null || !data.Groups.TryGetValue(groupId, out var group))
            {
                return Task.FromResult(false);
            }

            EnsurePrecondition(precondition, group.Meta?.Version);
            data.Groups.Remove(groupId);
            RemoveMemberReferences(data, groupId, _timeProvider.GetUtcNow());
            return Task.FromResult(true);
        }
    }

    private static void RemoveMemberReferences(TenantData data, string memberId, DateTimeOffset now)
    {
        foreach (var group in data.Groups.Values)
        {
            if (group.Members is null)
            {
                continue;
            }

            var removed = group.Members.RemoveAll(member => string.Equals(member.Value, memberId, StringComparison.Ordinal));
            if (removed == 0)
            {
                continue;
            }

            if (group.Members.Count == 0)
            {
                group.Members = null;
            }

            group.Meta ??= new ScimMeta { ResourceType = "Group", Created = now };
            group.Meta.LastModified = now;
            group.Meta.Version = ScimVersion.New();
        }
    }

    private TenantData? GetTenant(string tenantId, bool create)
    {
        if (_tenants.TryGetValue(tenantId, out var data))
        {
            return data;
        }

        if (!create)
        {
            return null;
        }

        data = new TenantData();
        _tenants[tenantId] = data;
        return data;
    }

    private static void EnsurePrecondition(ScimVersionPrecondition precondition, string? currentVersion)
    {
        if (precondition is not null && !precondition.IsSatisfiedBy(currentVersion))
        {
            throw new ScimVersionMismatchException();
        }
    }

    private static void EnsureUserNameUnique(TenantData data, string userName, string? exceptId)
    {
        foreach (var existing in data.Users.Values)
        {
            if (!string.Equals(existing.Id, exceptId, StringComparison.Ordinal) && string.Equals(existing.UserName, userName, StringComparison.OrdinalIgnoreCase))
            {
                throw new ScimUniquenessException("A user with this userName already exists.");
            }
        }
    }

    private static void EnsureDisplayNameUnique(TenantData data, string displayName, string? exceptId)
    {
        foreach (var existing in data.Groups.Values)
        {
            if (!string.Equals(existing.Id, exceptId, StringComparison.Ordinal) && string.Equals(existing.DisplayName, displayName, StringComparison.OrdinalIgnoreCase))
            {
                throw new ScimUniquenessException("A group with this displayName already exists.");
            }
        }
    }

    private static ScimUser CloneUser(ScimUser user)
    {
        var clone = ScimJson.DeserializeUser(ScimJson.SerializeUser(user));
        clone.Groups = null;
        clone.Password = null;
        return clone;
    }

    private static ScimGroup CloneGroup(ScimGroup group) => ScimJson.DeserializeGroup(ScimJson.SerializeGroup(group));

    private static void NormalizeUser(ScimUser user)
    {
        if (user.EnterpriseUser is { IsEmpty: true })
        {
            user.EnterpriseUser = null;
        }

        user.Schemas = user.EnterpriseUser is null
            ? [ScimSchemas.User]
            : [ScimSchemas.User, ScimSchemas.EnterpriseUser];
    }

    private static ScimPage<T> Page<T>(List<T> sorted, ScimQuery query)
    {
        var startIndex = query.StartIndex < 1 ? 1 : query.StartIndex;
        var skip = startIndex - 1;
        IReadOnlyList<T> items = query.Count == 0 || skip >= sorted.Count
            ? []
            : sorted.Skip(skip).Take(query.Count).ToList();
        return new ScimPage<T>(items, sorted.Count, startIndex);
    }

    private static List<ScimUser> SortUsers(List<ScimUser> users, ScimQuery query)
    {
        var sortBy = query.SortBy?.Trim();
        if (string.IsNullOrEmpty(sortBy))
        {
            users.Sort(static (left, right) =>
            {
                var created = CompareNullable(left.Meta?.Created, right.Meta?.Created);
                return created != 0 ? created : string.CompareOrdinal(left.Id, right.Id);
            });
            return users;
        }

        Comparison<ScimUser> primary = sortBy.ToLowerInvariant() switch
        {
            "id" => static (left, right) => string.CompareOrdinal(left.Id, right.Id),
            "username" => static (left, right) => string.Compare(left.UserName, right.UserName, StringComparison.OrdinalIgnoreCase),
            "displayname" => static (left, right) => CompareNullableString(left.DisplayName, right.DisplayName),
            "externalid" => static (left, right) => CompareNullableString(left.ExternalId, right.ExternalId),
            "meta.created" => static (left, right) => CompareNullable(left.Meta?.Created, right.Meta?.Created),
            "meta.lastmodified" => static (left, right) => CompareNullable(left.Meta?.LastModified, right.Meta?.LastModified),
            _ => throw new ScimInvalidValueException("The requested sortBy attribute is not supported."),
        };

        var direction = query.SortDescending ? -1 : 1;
        users.Sort((left, right) =>
        {
            var result = primary(left, right) * direction;
            return result != 0 ? result : string.CompareOrdinal(left.Id, right.Id);
        });
        return users;
    }

    private static List<ScimGroup> SortGroups(List<ScimGroup> groups, ScimQuery query)
    {
        var sortBy = query.SortBy?.Trim();
        if (string.IsNullOrEmpty(sortBy))
        {
            groups.Sort(static (left, right) =>
            {
                var created = CompareNullable(left.Meta?.Created, right.Meta?.Created);
                return created != 0 ? created : string.CompareOrdinal(left.Id, right.Id);
            });
            return groups;
        }

        Comparison<ScimGroup> primary = sortBy.ToLowerInvariant() switch
        {
            "id" => static (left, right) => string.CompareOrdinal(left.Id, right.Id),
            "displayname" => static (left, right) => string.Compare(left.DisplayName, right.DisplayName, StringComparison.OrdinalIgnoreCase),
            "externalid" => static (left, right) => CompareNullableString(left.ExternalId, right.ExternalId),
            "meta.created" => static (left, right) => CompareNullable(left.Meta?.Created, right.Meta?.Created),
            "meta.lastmodified" => static (left, right) => CompareNullable(left.Meta?.LastModified, right.Meta?.LastModified),
            _ => throw new ScimInvalidValueException("The requested sortBy attribute is not supported."),
        };

        var direction = query.SortDescending ? -1 : 1;
        groups.Sort((left, right) =>
        {
            var result = primary(left, right) * direction;
            return result != 0 ? result : string.CompareOrdinal(left.Id, right.Id);
        });
        return groups;
    }

    private static int CompareNullableString(string? left, string? right)
    {
        if (left is null) return right is null ? 0 : -1;
        if (right is null) return 1;
        return string.Compare(left, right, StringComparison.OrdinalIgnoreCase);
    }

    private static int CompareNullable<T>(T? left, T? right)
        where T : struct, IComparable<T>
    {
        if (!left.HasValue) return right.HasValue ? -1 : 0;
        if (!right.HasValue) return 1;
        return left.Value.CompareTo(right.Value);
    }

    private sealed class TenantData
    {
        public Dictionary<string, ScimUser> Users { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, ScimGroup> Groups { get; } = new(StringComparer.Ordinal);
    }
}
