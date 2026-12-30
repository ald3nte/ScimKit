using Microsoft.Extensions.Options;
using ScimKit.Patch;
using ScimKit.Projection;

namespace ScimKit.AspNetCore;

public sealed class ScimGroupService
{
    private readonly IScimUserStore _users;
    private readonly IScimGroupStore _groups;
    private readonly ScimKitOptions _options;

    public ScimGroupService(IScimUserStore users, IScimGroupStore groups, IOptions<ScimKitOptions> options)
    {
        _users = users;
        _groups = groups;
        _options = options.Value;
    }

    public async Task<ScimGroup> CreateAsync(ScimTenantContext tenant, ScimGroup input, string baseUri, CancellationToken ct = default)
    {
        var group = ScimResourceNormalizer.PrepareGroupForWrite(input);
        var duplicate = await _groups.FindByDisplayNameAsync(tenant, group.DisplayName, ct);
        if (duplicate is not null)
        {
            throw new ScimUniquenessException("A group with this displayName already exists.");
        }

        group.Members = await NormalizeMembersAsync(tenant, group.Members, selfId: null, baseUri, ct);
        var created = await _groups.CreateAsync(tenant, group, ct);
        return DecorateGroup(created, baseUri);
    }

    public async Task<ScimGroup> GetAsync(ScimTenantContext tenant, string id, string baseUri, CancellationToken ct = default)
    {
        var group = await _groups.GetAsync(tenant, id, ct) ?? throw new ScimNotFoundException("Group not found.");
        return DecorateGroup(group, baseUri);
    }

    public async Task<ScimListResponse<ScimGroup>> ListAsync(ScimTenantContext tenant, ParsedScimQuery query, string baseUri, CancellationToken ct = default)
    {
        var page = await _groups.QueryAsync(tenant, query.ToStoreQuery(), ct);
        var resources = new List<ScimGroup>(page.Items.Count);
        foreach (var group in page.Items)
        {
            var decorated = DecorateGroup(group, baseUri);
            resources.Add(ScimAttributeProjection.Apply(
                decorated,
                query.Attributes.Count > 0 ? query.Attributes : null,
                query.ExcludedAttributes.Count > 0 ? query.ExcludedAttributes : null));
        }

        return new ScimListResponse<ScimGroup>
        {
            TotalResults = page.TotalResults,
            StartIndex = page.StartIndex,
            ItemsPerPage = resources.Count,
            Resources = resources,
        };
    }

    public async Task<ScimGroup> ReplaceAsync(ScimTenantContext tenant, string id, ScimGroup input, ScimVersionPrecondition precondition, string baseUri, CancellationToken ct = default)
    {
        EnsurePreconditionSpecified(precondition);
        var group = ScimResourceNormalizer.PrepareGroupForWrite(input);
        var existing = await _groups.GetAsync(tenant, id, ct) ?? throw new ScimNotFoundException("Group not found.");
        var duplicate = await _groups.FindByDisplayNameAsync(tenant, group.DisplayName, ct);
        if (duplicate is not null && !string.Equals(duplicate.Id, id, StringComparison.Ordinal))
        {
            throw new ScimUniquenessException("A group with this displayName already exists.");
        }

        group.Members = await NormalizeMembersAsync(tenant, group.Members, id, baseUri, ct);
        var effectivePrecondition = precondition.IsSpecified ? precondition : ScimVersionPrecondition.ForVersion(existing.Meta!.Version!);
        var replaced = await _groups.ReplaceAsync(tenant, id, group, effectivePrecondition, ct);
        return DecorateGroup(replaced, baseUri);
    }

    public async Task<ScimGroup> PatchAsync(ScimTenantContext tenant, string id, ScimPatchRequest patch, ScimVersionPrecondition precondition, string baseUri, CancellationToken ct = default)
    {
        ScimResourceNormalizer.ValidatePatchRequest(patch, _options.MaxPatchOperations);
        EnsurePreconditionSpecified(precondition);
        var existing = await _groups.GetAsync(tenant, id, ct) ?? throw new ScimNotFoundException("Group not found.");
        HydrateMemberRefs(existing, baseUri);
        EnsurePreconditionSatisfied(precondition, existing.Meta?.Version);

        var patched = ScimPatchEngine.Apply(existing, patch.Operations, _options.FilterLimits);
        patched.Id = existing.Id;
        patched.Meta = existing.Meta;
        ScimResourceNormalizer.EnsureGroupDisplayName(patched.DisplayName);
        ScimResourceNormalizer.ValidateGroupLengths(patched);
        patched.Members = await NormalizeMembersAsync(tenant, patched.Members, id, baseUri, ct);
        patched.Schemas = [ScimSchemas.Group];

        var duplicate = await _groups.FindByDisplayNameAsync(tenant, patched.DisplayName, ct);
        if (duplicate is not null && !string.Equals(duplicate.Id, id, StringComparison.Ordinal))
        {
            throw new ScimUniquenessException("A group with this displayName already exists.");
        }

        var effectivePrecondition = precondition.IsSpecified ? precondition : ScimVersionPrecondition.ForVersion(existing.Meta!.Version!);
        ScimGroup result = ScimResourceComparer.ContentEquals(existing, patched)
            ? existing
            : await _groups.ReplaceAsync(tenant, id, patched, effectivePrecondition, ct);
        return DecorateGroup(result, baseUri);
    }

    public async Task DeleteAsync(ScimTenantContext tenant, string id, ScimVersionPrecondition precondition, CancellationToken ct = default)
    {
        EnsurePreconditionSpecified(precondition);
        bool deleted;
        if (_groups is IScimAtomicStore atomic)
        {
            deleted = await atomic.DeleteGroupWithMembershipsAsync(tenant, id, precondition, ct);
        }
        else
        {
            deleted = await _groups.DeleteAsync(tenant, id, precondition, ct);
            if (deleted)
            {
                await _groups.RemoveMemberFromAllGroupsAsync(tenant, id, ct);
            }
        }

        if (!deleted)
        {
            throw new ScimNotFoundException("Group not found.");
        }
    }

    private async Task<List<ScimMemberReference>?> NormalizeMembersAsync(
        ScimTenantContext tenant,
        List<ScimMemberReference>? members,
        string? selfId,
        string baseUri,
        CancellationToken ct)
    {
        if (members is null || members.Count == 0)
        {
            return null;
        }

        var result = new List<ScimMemberReference>(members.Count);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var member in members)
        {
            if (member is null)
            {
                throw new ScimInvalidValueException("Group members must not be null.");
            }

            var value = member.Value?.Trim();
            if (string.IsNullOrEmpty(value))
            {
                throw new ScimInvalidValueException("Each group member must have a non-empty 'value'.");
            }

            if (!seen.Add(value))
            {
                continue;
            }

            var requestedType = member.Type?.Trim();
            if (string.IsNullOrEmpty(requestedType))
            {
                var user = await _users.GetAsync(tenant, value, ct);
                if (user is not null)
                {
                    result.Add(new ScimMemberReference
                    {
                        Value = value,
                        Type = "User",
                        Display = user.DisplayName ?? user.UserName,
                        Ref = $"{baseUri}/Users/{Uri.EscapeDataString(value)}",
                    });
                    continue;
                }

                if (string.Equals(value, selfId, StringComparison.Ordinal))
                {
                    throw new ScimInvalidValueException("A group cannot be a member of itself.");
                }

                var nested = await _groups.GetAsync(tenant, value, ct) ?? throw new ScimInvalidValueException("One or more group members do not exist.");
                result.Add(new ScimMemberReference
                {
                    Value = value,
                    Type = "Group",
                    Display = nested.DisplayName,
                    Ref = $"{baseUri}/Groups/{Uri.EscapeDataString(value)}",
                });
                continue;
            }

            if (requestedType.Equals("User", StringComparison.OrdinalIgnoreCase))
            {
                var user = await _users.GetAsync(tenant, value, ct) ?? throw new ScimInvalidValueException("One or more group members do not exist.");
                result.Add(new ScimMemberReference
                {
                    Value = value,
                    Type = "User",
                    Display = user.DisplayName ?? user.UserName,
                    Ref = $"{baseUri}/Users/{Uri.EscapeDataString(value)}",
                });
            }
            else if (requestedType.Equals("Group", StringComparison.OrdinalIgnoreCase))
            {
                if (string.Equals(value, selfId, StringComparison.Ordinal))
                {
                    throw new ScimInvalidValueException("A group cannot be a member of itself.");
                }

                var nested = await _groups.GetAsync(tenant, value, ct) ?? throw new ScimInvalidValueException("One or more group members do not exist.");
                result.Add(new ScimMemberReference
                {
                    Value = value,
                    Type = "Group",
                    Display = nested.DisplayName,
                    Ref = $"{baseUri}/Groups/{Uri.EscapeDataString(value)}",
                });
            }
            else
            {
                throw new ScimInvalidValueException("Group member 'type' must be 'User' or 'Group'.");
            }
        }

        return result.Count == 0 ? null : result;
    }

    private static ScimGroup DecorateGroup(ScimGroup group, string baseUri)
    {
        group.Meta ??= new ScimMeta();
        group.Meta.ResourceType = "Group";
        var id = group.Id ?? string.Empty;
        group.Meta.Location = $"{baseUri}/Groups/{Uri.EscapeDataString(id)}";
        HydrateMemberRefs(group, baseUri);
        return group;
    }

    private static void HydrateMemberRefs(ScimGroup group, string baseUri)
    {
        if (group.Members is null)
        {
            return;
        }

        foreach (var member in group.Members)
        {
            if (member.Value is null)
            {
                continue;
            }

            var collection = string.Equals(member.Type, "Group", StringComparison.OrdinalIgnoreCase) ? "Groups" : "Users";
            member.Ref = $"{baseUri}/{collection}/{Uri.EscapeDataString(member.Value)}";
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
        if (precondition.IsSpecified && !precondition.Wildcard && !ScimETag.Matches(precondition.ExpectedVersion, currentVersion))
        {
            throw new ScimVersionMismatchException();
        }

        if (precondition.IsSpecified && precondition.Wildcard && currentVersion is null)
        {
            throw new ScimVersionMismatchException();
        }
    }
}
