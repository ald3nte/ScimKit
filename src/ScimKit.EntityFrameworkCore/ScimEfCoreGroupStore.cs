using Microsoft.EntityFrameworkCore;

namespace ScimKit.EntityFrameworkCore;

public sealed class ScimEfCoreGroupStore<TContext> : IScimGroupStore, IScimAtomicStore
    where TContext : ScimDbContext
{
    private readonly TContext _db;
    private readonly TimeProvider _timeProvider;

    public ScimEfCoreGroupStore(TContext db, TimeProvider? timeProvider = null)
    {
        _db = db ?? throw new ArgumentNullException(nameof(db));
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async Task<ScimGroup?> GetAsync(ScimTenantContext tenant, string id, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(tenant);
        var entity = await _db.ScimGroups.AsNoTracking()
            .FirstOrDefaultAsync(group => group.TenantId == tenant.TenantId && group.Id == id, ct);
        if (entity is null)
        {
            return null;
        }

        var members = await LoadMembersAsync(tenant.TenantId, id, ct);
        return ScimEfHelpers.ReadGroup(entity, members);
    }

    public async Task<ScimGroup?> FindByDisplayNameAsync(ScimTenantContext tenant, string displayName, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(tenant);
        var normalized = ScimEfHelpers.Normalize(displayName);
        var entity = await _db.ScimGroups.AsNoTracking()
            .FirstOrDefaultAsync(group => group.TenantId == tenant.TenantId && group.DisplayNameNormalized == normalized, ct);
        if (entity is null)
        {
            return null;
        }

        var members = await LoadMembersAsync(tenant.TenantId, entity.Id, ct);
        return ScimEfHelpers.ReadGroup(entity, members);
    }

    public async Task<ScimPage<ScimGroup>> QueryAsync(ScimTenantContext tenant, ScimQuery query, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(tenant);
        ArgumentNullException.ThrowIfNull(query);
        if (query.Count < 0)
        {
            throw new ScimInvalidValueException("Pagination 'count' must not be negative.");
        }

        var filtered = _db.ScimGroups.AsNoTracking().Where(group => group.TenantId == tenant.TenantId);
        if (query.Filter is not null)
        {
            filtered = filtered.Where(ScimEfFilterTranslator.TranslateGroup(query.Filter));
        }

        // Validate sortBy eagerly: an unsupported sort must return 400 even when the result is empty or count=0.
        var ordered = Sort(filtered, query);
        var total = await ordered.CountAsync(ct);
        var startIndex = ScimEfHelpers.NormalizeStartIndex(query.StartIndex);
        var skip = startIndex - 1;
        List<ScimGroupEntity> entities;
        if (query.Count == 0 || skip >= total)
        {
            entities = [];
        }
        else
        {
            entities = await ordered.Skip(skip).Take(query.Count).ToListAsync(ct);
        }

        var items = new List<ScimGroup>(entities.Count);
        if (entities.Count > 0)
        {
            var ids = entities.Select(static entity => entity.Id).ToList();
            var memberRows = await _db.ScimGroupMembers.AsNoTracking()
                .Where(member => member.TenantId == tenant.TenantId && ids.Contains(member.GroupId))
                .OrderBy(member => member.MemberId)
                .ToListAsync(ct);
            var lookup = memberRows.GroupBy(static member => member.GroupId, StringComparer.Ordinal)
                .ToDictionary(static grouping => grouping.Key, static grouping => (IReadOnlyList<ScimMemberReference>)grouping.Select(ScimEfHelpers.ToMember).ToList(), StringComparer.Ordinal);
            foreach (var entity in entities)
            {
                lookup.TryGetValue(entity.Id, out var members);
                items.Add(ScimEfHelpers.ReadGroup(entity, members));
            }
        }

        return new ScimPage<ScimGroup>(items, total, startIndex);
    }

    public async Task<ScimGroup> CreateAsync(ScimTenantContext tenant, ScimGroup group, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(tenant);
        ArgumentNullException.ThrowIfNull(group);
        var now = _timeProvider.GetUtcNow();
        var entity = new ScimGroupEntity
        {
            TenantId = tenant.TenantId,
            Id = ScimId.New(),
            DisplayName = group.DisplayName,
            DisplayNameNormalized = ScimEfHelpers.Normalize(group.DisplayName),
            ExternalId = group.ExternalId,
            ExternalIdNormalized = ScimEfHelpers.NormalizeNullable(group.ExternalId),
            CreatedUtc = ScimEfHelpers.ToUtc(now),
            LastModifiedUtc = ScimEfHelpers.ToUtc(now),
            Version = ScimVersion.New(),
            DataJson = ScimEfHelpers.SerializeGroupData(group),
        };
        var members = DistinctMembers(group.Members);

        try
        {
            await InTransactionAsync(async () =>
            {
                _db.ScimGroups.Add(entity);
                await _db.SaveChangesAsync(ct);
                if (members.Count > 0)
                {
                    _db.ScimGroupMembers.AddRange(members.Select(member => new ScimGroupMemberEntity
                    {
                        TenantId = tenant.TenantId,
                        GroupId = entity.Id,
                        MemberId = member.Value!,
                        MemberType = NormalizeMemberType(member.Type),
                        Display = member.Display,
                    }));
                    await _db.SaveChangesAsync(ct);
                }

                return true;
            }, ct);
        }
        catch (DbUpdateException exception) when (ScimEfHelpers.IsUniqueViolation(exception))
        {
            throw new ScimUniquenessException("A group with this displayName already exists.", exception);
        }

        return ScimEfHelpers.ReadGroup(entity, members);
    }

    public async Task<ScimGroup> ReplaceAsync(ScimTenantContext tenant, string id, ScimGroup replacement, ScimVersionPrecondition precondition, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(tenant);
        ArgumentNullException.ThrowIfNull(replacement);
        var members = DistinctMembers(replacement.Members);
        var normalized = ScimEfHelpers.Normalize(replacement.DisplayName);
        ScimGroupEntity? entity = null;

        try
        {
            await InTransactionAsync(async () =>
            {
                entity = await _db.ScimGroups.FirstOrDefaultAsync(group => group.TenantId == tenant.TenantId && group.Id == id, ct)
                    ?? throw new ScimNotFoundException("Group not found.");
                ScimEfHelpers.EnsurePrecondition(precondition, entity.Version);

                var duplicate = await _db.ScimGroups.AsNoTracking().AnyAsync(
                    group => group.TenantId == tenant.TenantId && group.DisplayNameNormalized == normalized && group.Id != id,
                    ct);
                if (duplicate)
                {
                    throw new ScimUniquenessException("A group with this displayName already exists.");
                }

                if (members.Count == 0)
                {
                    // Set-based clear of all memberships; no membership entities are loaded or tracked.
                    await _db.ScimGroupMembers
                        .Where(member => member.TenantId == tenant.TenantId && member.GroupId == id)
                        .ExecuteDeleteAsync(ct);
                }
                else
                {
                    // Project only MemberId/MemberType/Display with no tracking; the collection is never attached to the change tracker.
                    var current = await _db.ScimGroupMembers.AsNoTracking()
                        .Where(member => member.TenantId == tenant.TenantId && member.GroupId == id)
                        .Select(member => new { member.MemberId, member.MemberType, member.Display })
                        .ToListAsync(ct);
                    var currentById = current.ToDictionary(static member => member.MemberId, StringComparer.Ordinal);
                    var incomingById = members.ToDictionary(static member => member.Value!, StringComparer.Ordinal);

                    var removed = currentById.Keys.Where(memberId => !incomingById.ContainsKey(memberId)).ToList();
                    if (removed.Count > 0)
                    {
                        await _db.ScimGroupMembers
                            .Where(member => member.TenantId == tenant.TenantId && member.GroupId == id && removed.Contains(member.MemberId))
                            .ExecuteDeleteAsync(ct);
                    }

                    var toAdd = new List<ScimMemberReference>();
                    foreach (var member in members)
                    {
                        var memberType = NormalizeMemberType(member.Type);
                        if (currentById.TryGetValue(member.Value!, out var existing))
                        {
                            // Retained members: persist display/type changes (e.g. after a user was renamed) with a set-based update.
                            if (!string.Equals(existing.MemberType, memberType, StringComparison.Ordinal)
                                || !string.Equals(existing.Display, member.Display, StringComparison.Ordinal))
                            {
                                var newDisplay = member.Display;
                                await _db.ScimGroupMembers
                                    .Where(row => row.TenantId == tenant.TenantId && row.GroupId == id && row.MemberId == member.Value)
                                    .ExecuteUpdateAsync(
                                        setters => setters
                                            .SetProperty(row => row.MemberType, memberType)
                                            .SetProperty(row => row.Display, newDisplay),
                                        ct);
                            }
                        }
                        else
                        {
                            toAdd.Add(member);
                        }
                    }

                    if (toAdd.Count > 0)
                    {
                        _db.ScimGroupMembers.AddRange(toAdd.Select(member => new ScimGroupMemberEntity
                        {
                            TenantId = tenant.TenantId,
                            GroupId = id,
                            MemberId = member.Value!,
                            MemberType = NormalizeMemberType(member.Type),
                            Display = member.Display,
                        }));
                    }
                }

                entity.DisplayName = replacement.DisplayName;
                entity.DisplayNameNormalized = normalized;
                entity.ExternalId = replacement.ExternalId;
                entity.ExternalIdNormalized = ScimEfHelpers.NormalizeNullable(replacement.ExternalId);
                entity.LastModifiedUtc = ScimEfHelpers.ToUtc(_timeProvider.GetUtcNow());
                entity.Version = ScimVersion.New();
                entity.DataJson = ScimEfHelpers.SerializeGroupData(replacement);
                await _db.SaveChangesAsync(ct);
                return true;
            }, ct);
        }
        catch (DbUpdateConcurrencyException exception)
        {
            throw new ScimVersionMismatchException(exception);
        }
        catch (DbUpdateException exception) when (ScimEfHelpers.IsUniqueViolation(exception))
        {
            throw new ScimUniquenessException("A group with this displayName already exists.", exception);
        }

        return ScimEfHelpers.ReadGroup(entity!, members);
    }

    public async Task<bool> DeleteAsync(ScimTenantContext tenant, string id, ScimVersionPrecondition precondition, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(tenant);
        var entity = await _db.ScimGroups.FirstOrDefaultAsync(group => group.TenantId == tenant.TenantId && group.Id == id, ct);
        if (entity is null)
        {
            return false;
        }

        ScimEfHelpers.EnsurePrecondition(precondition, entity.Version);
        _db.ScimGroups.Remove(entity);
        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException exception)
        {
            throw new ScimVersionMismatchException(exception);
        }

        return true;
    }

    public async Task<IReadOnlyList<ScimMemberReference>> GetGroupsForMemberAsync(ScimTenantContext tenant, string memberId, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(tenant);
        var rows = await (
            from membership in _db.ScimGroupMembers.AsNoTracking()
            join groupEntity in _db.ScimGroups.AsNoTracking()
                on new { membership.TenantId, GroupId = membership.GroupId } equals new { groupEntity.TenantId, GroupId = groupEntity.Id }
            where membership.TenantId == tenant.TenantId && membership.MemberId == memberId
            orderby groupEntity.Id
            select new { groupEntity.Id, groupEntity.DisplayName }).ToListAsync(ct);
        return rows.Select(static row => new ScimMemberReference
        {
            Value = row.Id,
            Display = row.DisplayName,
            Type = "direct",
        }).ToList();
    }

    public async Task RemoveMemberFromAllGroupsAsync(ScimTenantContext tenant, string memberId, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(tenant);
        try
        {
            await InTransactionAsync(async () =>
            {
                var groupIds = await _db.ScimGroupMembers.AsNoTracking()
                    .Where(member => member.TenantId == tenant.TenantId && member.MemberId == memberId)
                    .Select(member => member.GroupId)
                    .Distinct()
                    .ToListAsync(ct);
                if (groupIds.Count == 0)
                {
                    return true;
                }

                var groups = await _db.ScimGroups
                    .Where(group => group.TenantId == tenant.TenantId && groupIds.Contains(group.Id))
                    .ToListAsync(ct);
                var now = ScimEfHelpers.ToUtc(_timeProvider.GetUtcNow());
                foreach (var group in groups)
                {
                    group.LastModifiedUtc = now;
                    group.Version = ScimVersion.New();
                }

                await _db.ScimGroupMembers
                    .Where(member => member.TenantId == tenant.TenantId && member.MemberId == memberId)
                    .ExecuteDeleteAsync(ct);
                await _db.SaveChangesAsync(ct);
                return true;
            }, ct);
        }
        catch (DbUpdateConcurrencyException exception)
        {
            throw new ScimVersionMismatchException(exception);
        }
    }

    public Task<bool> DeleteUserWithMembershipsAsync(ScimTenantContext tenant, string userId, ScimVersionPrecondition precondition, CancellationToken ct = default) =>
        ScimEfAtomicOperations.DeleteUserAsync(_db, _timeProvider, tenant, userId, precondition, ct);

    public Task<bool> DeleteGroupWithMembershipsAsync(ScimTenantContext tenant, string groupId, ScimVersionPrecondition precondition, CancellationToken ct = default) =>
        ScimEfAtomicOperations.DeleteGroupAsync(_db, _timeProvider, tenant, groupId, precondition, ct);

    private async Task<T> InTransactionAsync<T>(Func<Task<T>> operation, CancellationToken ct)
    {
        var strategy = _db.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            // A retrying strategy re-runs this delegate after a transient failure; reset tracker state so the
            // retry reloads entities and does not reuse post-save versions or duplicate added entities.
            _db.ChangeTracker.Clear();
            await using var transaction = await _db.Database.BeginTransactionAsync(ct);
            var result = await operation();
            await transaction.CommitAsync(ct);
            return result;
        });
    }

    private async Task<IReadOnlyList<ScimMemberReference>> LoadMembersAsync(string tenantId, string groupId, CancellationToken ct)
    {
        var rows = await _db.ScimGroupMembers.AsNoTracking()
            .Where(member => member.TenantId == tenantId && member.GroupId == groupId)
            .OrderBy(member => member.MemberId)
            .ToListAsync(ct);
        return rows.Select(ScimEfHelpers.ToMember).ToList();
    }

    private static List<ScimMemberReference> DistinctMembers(List<ScimMemberReference>? members)
    {
        if (members is null || members.Count == 0)
        {
            return [];
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        var result = new List<ScimMemberReference>(members.Count);
        foreach (var member in members)
        {
            if (!string.IsNullOrEmpty(member.Value) && seen.Add(member.Value))
            {
                result.Add(ScimEfHelpers.CloneMember(member));
            }
        }

        return result;
    }

    private static string NormalizeMemberType(string? type) =>
        string.Equals(type, "Group", StringComparison.OrdinalIgnoreCase) ? "Group" : "User";

    private IQueryable<ScimGroupEntity> Sort(IQueryable<ScimGroupEntity> query, ScimQuery sort)
    {
        var collation = ScimEfHelpers.BinaryCollation(_db);
        var sortBy = sort.SortBy?.Trim();
        var descending = sort.SortDescending;
        if (string.IsNullOrEmpty(sortBy))
        {
            return descending
                ? query.OrderByDescending(group => group.CreatedUtc).ThenBy(group => group.Id)
                : query.OrderBy(group => group.CreatedUtc).ThenBy(group => group.Id);
        }

        return sortBy.ToLowerInvariant() switch
        {
            "id" => descending ? query.OrderByDescending(group => group.Id) : query.OrderBy(group => group.Id),
            "displayname" => descending
                ? query.OrderByDescending(group => EF.Functions.Collate(group.DisplayNameNormalized, collation)).ThenBy(group => group.Id)
                : query.OrderBy(group => EF.Functions.Collate(group.DisplayNameNormalized, collation)).ThenBy(group => group.Id),
            "externalid" => descending
                ? query.OrderBy(group => group.ExternalIdNormalized == null ? 1 : 0).ThenByDescending(group => EF.Functions.Collate(group.ExternalIdNormalized!, collation)).ThenBy(group => group.Id)
                : query.OrderBy(group => group.ExternalIdNormalized == null ? 0 : 1).ThenBy(group => EF.Functions.Collate(group.ExternalIdNormalized!, collation)).ThenBy(group => group.Id),
            "meta.created" => descending
                ? query.OrderByDescending(group => group.CreatedUtc).ThenBy(group => group.Id)
                : query.OrderBy(group => group.CreatedUtc).ThenBy(group => group.Id),
            "meta.lastmodified" => descending
                ? query.OrderByDescending(group => group.LastModifiedUtc).ThenBy(group => group.Id)
                : query.OrderBy(group => group.LastModifiedUtc).ThenBy(group => group.Id),
            _ => throw new ScimInvalidValueException("The requested sortBy attribute is not supported."),
        };
    }
}
