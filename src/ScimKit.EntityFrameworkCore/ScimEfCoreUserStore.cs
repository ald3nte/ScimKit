using Microsoft.EntityFrameworkCore;

namespace ScimKit.EntityFrameworkCore;

public sealed class ScimEfCoreUserStore<TContext> : IScimUserStore, IScimAtomicStore
    where TContext : ScimDbContext
{
    private readonly TContext _db;
    private readonly TimeProvider _timeProvider;

    public ScimEfCoreUserStore(TContext db, TimeProvider? timeProvider = null)
    {
        _db = db ?? throw new ArgumentNullException(nameof(db));
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async Task<ScimUser?> GetAsync(ScimTenantContext tenant, string id, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(tenant);
        var entity = await _db.ScimUsers.AsNoTracking()
            .FirstOrDefaultAsync(user => user.TenantId == tenant.TenantId && user.Id == id, ct);
        return entity is null ? null : ScimEfHelpers.ReadUser(entity);
    }

    public async Task<ScimUser?> FindByUserNameAsync(ScimTenantContext tenant, string userName, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(tenant);
        var normalized = ScimEfHelpers.Normalize(userName);
        var entity = await _db.ScimUsers.AsNoTracking()
            .FirstOrDefaultAsync(user => user.TenantId == tenant.TenantId && user.UserNameNormalized == normalized, ct);
        return entity is null ? null : ScimEfHelpers.ReadUser(entity);
    }

    public async Task<ScimPage<ScimUser>> QueryAsync(ScimTenantContext tenant, ScimQuery query, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(tenant);
        ArgumentNullException.ThrowIfNull(query);
        if (query.Count < 0)
        {
            throw new ScimInvalidValueException("Pagination 'count' must not be negative.");
        }

        var filtered = _db.ScimUsers.AsNoTracking().Where(user => user.TenantId == tenant.TenantId);
        if (query.Filter is not null)
        {
            filtered = filtered.Where(ScimEfFilterTranslator.TranslateUser(query.Filter));
        }

        // Validate sortBy eagerly: an unsupported sort must return 400 even when the result is empty or count=0.
        var ordered = Sort(filtered, query);
        var total = await ordered.CountAsync(ct);
        var startIndex = ScimEfHelpers.NormalizeStartIndex(query.StartIndex);
        var skip = startIndex - 1;
        List<ScimUserEntity> entities;
        if (query.Count == 0 || skip >= total)
        {
            entities = [];
        }
        else
        {
            entities = await ordered.Skip(skip).Take(query.Count).ToListAsync(ct);
        }

        var items = entities.Select(ScimEfHelpers.ReadUser).ToList();
        return new ScimPage<ScimUser>(items, total, startIndex);
    }

    public async Task<ScimUser> CreateAsync(ScimTenantContext tenant, ScimUser user, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(tenant);
        ArgumentNullException.ThrowIfNull(user);
        var now = _timeProvider.GetUtcNow();
        var entity = new ScimUserEntity
        {
            TenantId = tenant.TenantId,
            Id = ScimId.New(),
            UserName = user.UserName,
            UserNameNormalized = ScimEfHelpers.Normalize(user.UserName),
            ExternalId = user.ExternalId,
            ExternalIdNormalized = ScimEfHelpers.NormalizeNullable(user.ExternalId),
            DisplayName = user.DisplayName,
            DisplayNameNormalized = ScimEfHelpers.NormalizeNullable(user.DisplayName),
            Active = user.Active,
            CreatedUtc = ScimEfHelpers.ToUtc(now),
            LastModifiedUtc = ScimEfHelpers.ToUtc(now),
            Version = ScimVersion.New(),
            DataJson = ScimEfHelpers.SerializeUserData(user),
        };
        _db.ScimUsers.Add(entity);
        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException exception) when (ScimEfHelpers.IsUniqueViolation(exception))
        {
            _db.Entry(entity).State = EntityState.Detached;
            throw new ScimUniquenessException("A user with this userName already exists.", exception);
        }

        return ScimEfHelpers.ReadUser(entity);
    }

    public async Task<ScimUser> ReplaceAsync(ScimTenantContext tenant, string id, ScimUser replacement, ScimVersionPrecondition precondition, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(tenant);
        ArgumentNullException.ThrowIfNull(replacement);
        var entity = await _db.ScimUsers.FirstOrDefaultAsync(user => user.TenantId == tenant.TenantId && user.Id == id, ct)
            ?? throw new ScimNotFoundException("User not found.");
        ScimEfHelpers.EnsurePrecondition(precondition, entity.Version);

        var normalized = ScimEfHelpers.Normalize(replacement.UserName);
        var duplicate = await _db.ScimUsers.AsNoTracking().AnyAsync(
            user => user.TenantId == tenant.TenantId && user.UserNameNormalized == normalized && user.Id != id,
            ct);
        if (duplicate)
        {
            throw new ScimUniquenessException("A user with this userName already exists.");
        }

        entity.UserName = replacement.UserName;
        entity.UserNameNormalized = normalized;
        entity.ExternalId = replacement.ExternalId;
        entity.ExternalIdNormalized = ScimEfHelpers.NormalizeNullable(replacement.ExternalId);
        entity.DisplayName = replacement.DisplayName;
        entity.DisplayNameNormalized = ScimEfHelpers.NormalizeNullable(replacement.DisplayName);
        entity.Active = replacement.Active;
        entity.LastModifiedUtc = ScimEfHelpers.ToUtc(_timeProvider.GetUtcNow());
        entity.Version = ScimVersion.New();
        entity.DataJson = ScimEfHelpers.SerializeUserData(replacement);

        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException exception)
        {
            throw new ScimVersionMismatchException(exception);
        }
        catch (DbUpdateException exception) when (ScimEfHelpers.IsUniqueViolation(exception))
        {
            throw new ScimUniquenessException("A user with this userName already exists.", exception);
        }

        return ScimEfHelpers.ReadUser(entity);
    }

    public async Task<bool> DeleteAsync(ScimTenantContext tenant, string id, ScimVersionPrecondition precondition, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(tenant);
        var entity = await _db.ScimUsers.FirstOrDefaultAsync(user => user.TenantId == tenant.TenantId && user.Id == id, ct);
        if (entity is null)
        {
            return false;
        }

        ScimEfHelpers.EnsurePrecondition(precondition, entity.Version);
        _db.ScimUsers.Remove(entity);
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

    public Task<bool> DeleteUserWithMembershipsAsync(ScimTenantContext tenant, string userId, ScimVersionPrecondition precondition, CancellationToken ct = default) =>
        ScimEfAtomicOperations.DeleteUserAsync(_db, _timeProvider, tenant, userId, precondition, ct);

    public Task<bool> DeleteGroupWithMembershipsAsync(ScimTenantContext tenant, string groupId, ScimVersionPrecondition precondition, CancellationToken ct = default) =>
        ScimEfAtomicOperations.DeleteGroupAsync(_db, _timeProvider, tenant, groupId, precondition, ct);

    private IQueryable<ScimUserEntity> Sort(IQueryable<ScimUserEntity> query, ScimQuery sort)
    {
        var collation = ScimEfHelpers.BinaryCollation(_db);
        var sortBy = sort.SortBy?.Trim();
        var descending = sort.SortDescending;
        if (string.IsNullOrEmpty(sortBy))
        {
            return descending
                ? query.OrderByDescending(user => user.CreatedUtc).ThenBy(user => user.Id)
                : query.OrderBy(user => user.CreatedUtc).ThenBy(user => user.Id);
        }

        return sortBy.ToLowerInvariant() switch
        {
            "id" => descending ? query.OrderByDescending(user => user.Id) : query.OrderBy(user => user.Id),
            "username" => descending
                ? query.OrderByDescending(user => EF.Functions.Collate(user.UserNameNormalized, collation)).ThenBy(user => user.Id)
                : query.OrderBy(user => EF.Functions.Collate(user.UserNameNormalized, collation)).ThenBy(user => user.Id),
            "displayname" => descending
                ? query.OrderBy(user => user.DisplayNameNormalized == null ? 1 : 0).ThenByDescending(user => EF.Functions.Collate(user.DisplayNameNormalized!, collation)).ThenBy(user => user.Id)
                : query.OrderBy(user => user.DisplayNameNormalized == null ? 0 : 1).ThenBy(user => EF.Functions.Collate(user.DisplayNameNormalized!, collation)).ThenBy(user => user.Id),
            "externalid" => descending
                ? query.OrderBy(user => user.ExternalIdNormalized == null ? 1 : 0).ThenByDescending(user => EF.Functions.Collate(user.ExternalIdNormalized!, collation)).ThenBy(user => user.Id)
                : query.OrderBy(user => user.ExternalIdNormalized == null ? 0 : 1).ThenBy(user => EF.Functions.Collate(user.ExternalIdNormalized!, collation)).ThenBy(user => user.Id),
            "meta.created" => descending
                ? query.OrderByDescending(user => user.CreatedUtc).ThenBy(user => user.Id)
                : query.OrderBy(user => user.CreatedUtc).ThenBy(user => user.Id),
            "meta.lastmodified" => descending
                ? query.OrderByDescending(user => user.LastModifiedUtc).ThenBy(user => user.Id)
                : query.OrderBy(user => user.LastModifiedUtc).ThenBy(user => user.Id),
            _ => throw new ScimInvalidValueException("The requested sortBy attribute is not supported."),
        };
    }
}
