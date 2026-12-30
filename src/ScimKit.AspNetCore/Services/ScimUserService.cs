using ScimKit.Patch;
using ScimKit.Projection;
using Microsoft.Extensions.Options;

namespace ScimKit.AspNetCore;

public sealed class ScimUserService
{
    private readonly IScimUserStore _users;
    private readonly IScimGroupStore _groups;
    private readonly ScimKitOptions _options;

    public ScimUserService(IScimUserStore users, IScimGroupStore groups, IOptions<ScimKitOptions> options)
    {
        _users = users;
        _groups = groups;
        _options = options.Value;
    }

    public async Task<ScimUser> CreateAsync(ScimTenantContext tenant, ScimUser input, string baseUri, CancellationToken ct = default)
    {
        var user = ScimResourceNormalizer.PrepareUserForWrite(input);
        var duplicate = await _users.FindByUserNameAsync(tenant, user.UserName, ct);
        if (duplicate is not null)
        {
            throw new ScimUniquenessException("A user with this userName already exists.");
        }

        var created = await _users.CreateAsync(tenant, user, ct);
        return DecorateUser(created, baseUri);
    }

    public async Task<ScimUser> GetAsync(ScimTenantContext tenant, string id, string baseUri, CancellationToken ct = default)
    {
        var user = await _users.GetAsync(tenant, id, ct) ?? throw new ScimNotFoundException("User not found.");
        var memberships = await _groups.GetGroupsForMemberAsync(tenant, id, ct);
        return DecorateUser(user, baseUri, memberships);
    }

    public async Task<ScimListResponse<ScimUser>> ListAsync(ScimTenantContext tenant, ParsedScimQuery query, string baseUri, CancellationToken ct = default)
    {
        var page = await _users.QueryAsync(tenant, query.ToStoreQuery(), ct);
        var resources = new List<ScimUser>(page.Items.Count);
        foreach (var user in page.Items)
        {
            var decorated = DecorateUser(user, baseUri);
            resources.Add(ScimAttributeProjection.Apply(
                decorated,
                query.Attributes.Count > 0 ? query.Attributes : null,
                query.ExcludedAttributes.Count > 0 ? query.ExcludedAttributes : null));
        }

        return new ScimListResponse<ScimUser>
        {
            TotalResults = page.TotalResults,
            StartIndex = page.StartIndex,
            ItemsPerPage = resources.Count,
            Resources = resources,
        };
    }

    public async Task<ScimUser> ReplaceAsync(ScimTenantContext tenant, string id, ScimUser input, ScimVersionPrecondition precondition, string baseUri, CancellationToken ct = default)
    {
        EnsurePreconditionSpecified(precondition);
        var user = ScimResourceNormalizer.PrepareUserForWrite(input);
        var existing = await _users.GetAsync(tenant, id, ct) ?? throw new ScimNotFoundException("User not found.");
        var duplicate = await _users.FindByUserNameAsync(tenant, user.UserName, ct);
        if (duplicate is not null && !string.Equals(duplicate.Id, id, StringComparison.Ordinal))
        {
            throw new ScimUniquenessException("A user with this userName already exists.");
        }

        var effectivePrecondition = precondition.IsSpecified ? precondition : ScimVersionPrecondition.ForVersion(existing.Meta!.Version!);
        var replaced = await _users.ReplaceAsync(tenant, id, user, effectivePrecondition, ct);
        var memberships = await _groups.GetGroupsForMemberAsync(tenant, id, ct);
        return DecorateUser(replaced, baseUri, memberships);
    }

    public async Task<ScimUser> PatchAsync(ScimTenantContext tenant, string id, ScimPatchRequest patch, ScimVersionPrecondition precondition, string baseUri, CancellationToken ct = default)
    {
        ScimResourceNormalizer.ValidatePatchRequest(patch, _options.MaxPatchOperations);
        EnsurePreconditionSpecified(precondition);
        var existing = await _users.GetAsync(tenant, id, ct) ?? throw new ScimNotFoundException("User not found.");
        EnsurePreconditionSatisfied(precondition, existing.Meta?.Version);

        var patched = ScimPatchEngine.Apply(existing, patch.Operations, _options.FilterLimits);
        patched.Id = existing.Id;
        patched.Meta = existing.Meta;
        patched.Groups = null;
        patched.Password = null;
        if (string.IsNullOrWhiteSpace(patched.UserName))
        {
            throw new ScimInvalidValueException("Attribute 'userName' is required.");
        }

        ScimResourceNormalizer.ValidateUserLengths(patched);
        ScimResourceNormalizer.ValidatePrimaryCounts(patched);
        if (patched.EnterpriseUser is { IsEmpty: true })
        {
            patched.EnterpriseUser = null;
        }

        patched.Schemas = patched.EnterpriseUser is null
            ? [ScimSchemas.User]
            : [ScimSchemas.User, ScimSchemas.EnterpriseUser];

        var duplicate = await _users.FindByUserNameAsync(tenant, patched.UserName, ct);
        if (duplicate is not null && !string.Equals(duplicate.Id, id, StringComparison.Ordinal))
        {
            throw new ScimUniquenessException("A user with this userName already exists.");
        }

        var effectivePrecondition = precondition.IsSpecified ? precondition : ScimVersionPrecondition.ForVersion(existing.Meta!.Version!);
        ScimUser result;
        if (ScimResourceComparer.ContentEquals(existing, patched))
        {
            result = existing;
        }
        else
        {
            result = await _users.ReplaceAsync(tenant, id, patched, effectivePrecondition, ct);
        }

        var memberships = await _groups.GetGroupsForMemberAsync(tenant, id, ct);
        return DecorateUser(result, baseUri, memberships);
    }

    public async Task DeleteAsync(ScimTenantContext tenant, string id, ScimVersionPrecondition precondition, CancellationToken ct = default)
    {
        EnsurePreconditionSpecified(precondition);
        bool deleted;
        if (_users is IScimAtomicStore atomic)
        {
            deleted = await atomic.DeleteUserWithMembershipsAsync(tenant, id, precondition, ct);
        }
        else
        {
            deleted = await _users.DeleteAsync(tenant, id, precondition, ct);
            if (deleted)
            {
                await _groups.RemoveMemberFromAllGroupsAsync(tenant, id, ct);
            }
        }

        if (!deleted)
        {
            throw new ScimNotFoundException("User not found.");
        }
    }

    private void EnsurePreconditionSpecified(ScimVersionPrecondition precondition)
    {
        if (_options.RequireIfMatch && !precondition.IsSpecified)
        {
            throw new ScimVersionMismatchException("If-Match header is required for modifying operations.");
        }
    }

    private static void EnsurePreconditionSatisfied(ScimVersionPrecondition precondition, string? currentVersion)
    {
        if (precondition.IsSpecified && precondition.Wildcard == false && !ScimETag.Matches(precondition.ExpectedVersion, currentVersion))
        {
            throw new ScimVersionMismatchException();
        }

        if (precondition.IsSpecified && precondition.Wildcard && currentVersion is null)
        {
            throw new ScimVersionMismatchException();
        }
    }

    private static ScimUser DecorateUser(ScimUser user, string baseUri, IReadOnlyList<ScimMemberReference>? memberships = null)
    {
        user.Meta ??= new ScimMeta();
        user.Meta.ResourceType = "User";
        var id = user.Id ?? string.Empty;
        user.Meta.Location = $"{baseUri}/Users/{Uri.EscapeDataString(id)}";
        if (memberships is not null)
        {
            var groups = new List<ScimMemberReference>(memberships.Count);
            foreach (var membership in memberships)
            {
                var value = membership.Value ?? string.Empty;
                groups.Add(new ScimMemberReference
                {
                    Value = value,
                    Type = membership.Type ?? "direct",
                    Display = membership.Display,
                    Ref = $"{baseUri}/Groups/{Uri.EscapeDataString(value)}",
                });
            }

            user.Groups = groups.Count == 0 ? null : groups;
        }

        return user;
    }
}
