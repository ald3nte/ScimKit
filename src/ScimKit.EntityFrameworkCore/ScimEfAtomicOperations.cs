using Microsoft.EntityFrameworkCore;

namespace ScimKit.EntityFrameworkCore;

/// <summary>Transactional resource deletion that also updates all group memberships in the same database transaction.</summary>
internal static class ScimEfAtomicOperations
{
    public static async Task<bool> DeleteUserAsync(
        ScimDbContext db,
        TimeProvider timeProvider,
        ScimTenantContext tenant,
        string userId,
        ScimVersionPrecondition precondition,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(tenant);
        var strategy = db.Database.CreateExecutionStrategy();
        try
        {
            return await strategy.ExecuteAsync(async () =>
            {
                // Reset tracked state on every attempt; a retry after a transient commit failure must reload from the database.
                db.ChangeTracker.Clear();
                await using var transaction = await db.Database.BeginTransactionAsync(ct);
                var user = await db.ScimUsers.FirstOrDefaultAsync(entity => entity.TenantId == tenant.TenantId && entity.Id == userId, ct);
                if (user is null)
                {
                    return false;
                }

                ScimEfHelpers.EnsurePrecondition(precondition, user.Version);
                var groupIds = await db.ScimGroupMembers.AsNoTracking()
                    .Where(member => member.TenantId == tenant.TenantId && member.MemberId == userId)
                    .Select(member => member.GroupId)
                    .Distinct()
                    .ToListAsync(ct);
                if (groupIds.Count > 0)
                {
                    var groups = await db.ScimGroups
                        .Where(group => group.TenantId == tenant.TenantId && groupIds.Contains(group.Id))
                        .ToListAsync(ct);
                    var now = ScimEfHelpers.ToUtc(timeProvider.GetUtcNow());
                    foreach (var group in groups)
                    {
                        group.LastModifiedUtc = now;
                        group.Version = ScimVersion.New();
                    }

                    await db.ScimGroupMembers
                        .Where(member => member.TenantId == tenant.TenantId && member.MemberId == userId)
                        .ExecuteDeleteAsync(ct);
                }

                db.ScimUsers.Remove(user);
                await db.SaveChangesAsync(ct);
                await transaction.CommitAsync(ct);
                return true;
            });
        }
        catch (DbUpdateConcurrencyException exception)
        {
            throw new ScimVersionMismatchException(exception);
        }
    }

    public static async Task<bool> DeleteGroupAsync(
        ScimDbContext db,
        TimeProvider timeProvider,
        ScimTenantContext tenant,
        string groupId,
        ScimVersionPrecondition precondition,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(tenant);
        var strategy = db.Database.CreateExecutionStrategy();
        try
        {
            return await strategy.ExecuteAsync(async () =>
            {
                db.ChangeTracker.Clear();
                await using var transaction = await db.Database.BeginTransactionAsync(ct);
                var group = await db.ScimGroups.FirstOrDefaultAsync(entity => entity.TenantId == tenant.TenantId && entity.Id == groupId, ct);
                if (group is null)
                {
                    return false;
                }

                ScimEfHelpers.EnsurePrecondition(precondition, group.Version);
                var parentGroupIds = await db.ScimGroupMembers.AsNoTracking()
                    .Where(member => member.TenantId == tenant.TenantId && member.MemberId == groupId)
                    .Select(member => member.GroupId)
                    .Distinct()
                    .ToListAsync(ct);
                if (parentGroupIds.Count > 0)
                {
                    var parents = await db.ScimGroups
                        .Where(parent => parent.TenantId == tenant.TenantId && parentGroupIds.Contains(parent.Id))
                        .ToListAsync(ct);
                    var now = ScimEfHelpers.ToUtc(timeProvider.GetUtcNow());
                    foreach (var parent in parents)
                    {
                        parent.LastModifiedUtc = now;
                        parent.Version = ScimVersion.New();
                    }

                    await db.ScimGroupMembers
                        .Where(member => member.TenantId == tenant.TenantId && member.MemberId == groupId)
                        .ExecuteDeleteAsync(ct);
                }

                db.ScimGroups.Remove(group);
                await db.SaveChangesAsync(ct);
                await transaction.CommitAsync(ct);
                return true;
            });
        }
        catch (DbUpdateConcurrencyException exception)
        {
            throw new ScimVersionMismatchException(exception);
        }
    }
}
