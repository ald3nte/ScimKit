namespace ScimKit.EntityFrameworkCore;

public sealed class ScimUserEntity
{
    public string TenantId { get; set; } = string.Empty;

    public string Id { get; set; } = string.Empty;

    public string UserName { get; set; } = string.Empty;

    public string UserNameNormalized { get; set; } = string.Empty;

    public string? ExternalId { get; set; }

    public string? ExternalIdNormalized { get; set; }

    public string? DisplayName { get; set; }

    public string? DisplayNameNormalized { get; set; }

    public bool Active { get; set; }

    public DateTime CreatedUtc { get; set; }

    public DateTime LastModifiedUtc { get; set; }

    public string Version { get; set; } = string.Empty;

    public string DataJson { get; set; } = "{}";
}

public sealed class ScimGroupEntity
{
    public string TenantId { get; set; } = string.Empty;

    public string Id { get; set; } = string.Empty;

    public string DisplayName { get; set; } = string.Empty;

    public string DisplayNameNormalized { get; set; } = string.Empty;

    public string? ExternalId { get; set; }

    public string? ExternalIdNormalized { get; set; }

    public DateTime CreatedUtc { get; set; }

    public DateTime LastModifiedUtc { get; set; }

    public string Version { get; set; } = string.Empty;

    public string DataJson { get; set; } = "{}";
}

public sealed class ScimGroupMemberEntity
{
    public string TenantId { get; set; } = string.Empty;

    public string GroupId { get; set; } = string.Empty;

    public string MemberId { get; set; } = string.Empty;

    public string MemberType { get; set; } = "User";

    public string? Display { get; set; }
}
