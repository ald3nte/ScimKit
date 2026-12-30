using System.Text.Json.Serialization;
using ScimKit.Json;

namespace ScimKit;

/// <summary>SCIM 2.0 User resource (RFC 7643 §4.1) including the enterprise extension.</summary>
[JsonConverter(typeof(ScimUserJsonConverter))]
public sealed class ScimUser
{
    public string? Id { get; set; }
    public string? ExternalId { get; set; }
    public string UserName { get; set; } = string.Empty;
    public ScimName? Name { get; set; }
    public string? DisplayName { get; set; }
    public string? NickName { get; set; }
    public string? ProfileUrl { get; set; }
    public string? Title { get; set; }
    public string? UserType { get; set; }
    public string? PreferredLanguage { get; set; }
    public string? Locale { get; set; }
    public string? TimeZone { get; set; }
    public bool Active { get; set; } = true;

    /// <summary>Used by attribute projection to omit <c>active</c> when it was not requested.</summary>
    internal bool OmitActive { get; set; }

    /// <summary>Write-only in RFC 7643. Parsed but never serialized, persisted or returned by ScimKit.</summary>
    public string? Password { get; set; }

    public List<ScimMultiValue>? Emails { get; set; }
    public List<ScimMultiValue>? PhoneNumbers { get; set; }
    public List<ScimMultiValue>? Ims { get; set; }
    public List<ScimMultiValue>? Photos { get; set; }
    public List<ScimAddress>? Addresses { get; set; }

    /// <summary>Read-only group memberships, populated by the server on single-resource reads.</summary>
    public List<ScimMemberReference>? Groups { get; set; }

    public List<ScimMultiValue>? Entitlements { get; set; }
    public List<ScimMultiValue>? Roles { get; set; }
    public List<ScimMultiValue>? X509Certificates { get; set; }

    /// <summary>Enterprise user extension (serialized under <see cref="ScimSchemas.EnterpriseUser"/>).</summary>
    public ScimEnterpriseUser? EnterpriseUser { get; set; }

    public ScimMeta? Meta { get; set; }

    public List<string> Schemas { get; set; } = [ScimSchemas.User];
}

/// <summary>SCIM 2.0 Group resource (RFC 7643 §4.2).</summary>
[JsonConverter(typeof(ScimGroupJsonConverter))]
public sealed class ScimGroup
{
    public string? Id { get; set; }
    public string? ExternalId { get; set; }
    public string DisplayName { get; set; } = string.Empty;
    public List<ScimMemberReference>? Members { get; set; }
    public ScimMeta? Meta { get; set; }
    public List<string> Schemas { get; set; } = [ScimSchemas.Group];
}

public sealed class ScimName
{
    public string? Formatted { get; set; }
    public string? FamilyName { get; set; }
    public string? GivenName { get; set; }
    public string? MiddleName { get; set; }
    public string? HonorificPrefix { get; set; }
    public string? HonorificSuffix { get; set; }
}

internal interface IScimPrimary
{
    bool? Primary { get; set; }
}

/// <summary>Generic multi-valued SCIM attribute (emails, phoneNumbers, ims, photos, entitlements, roles, x509Certificates).</summary>
public sealed class ScimMultiValue : IScimPrimary
{
    public string? Value { get; set; }
    public string? Display { get; set; }
    public string? Type { get; set; }
    public bool? Primary { get; set; }
    public string? Ref { get; set; }
}

public sealed class ScimAddress : IScimPrimary
{
    public string? Formatted { get; set; }
    public string? StreetAddress { get; set; }
    public string? Locality { get; set; }
    public string? Region { get; set; }
    public string? PostalCode { get; set; }
    public string? Country { get; set; }
    public string? Type { get; set; }
    public bool? Primary { get; set; }
}

/// <summary>Reference to a User or Group used by group members and user groups.</summary>
public sealed class ScimMemberReference
{
    public string? Value { get; set; }
    public string? Ref { get; set; }
    public string? Display { get; set; }
    public string? Type { get; set; }
}

public sealed class ScimEnterpriseUser
{
    public string? EmployeeNumber { get; set; }
    public string? CostCenter { get; set; }
    public string? Organization { get; set; }
    public string? Division { get; set; }
    public string? Department { get; set; }
    public ScimManager? Manager { get; set; }

    public bool IsEmpty =>
        EmployeeNumber is null && CostCenter is null && Organization is null && Division is null && Department is null && Manager is null;
}

public sealed class ScimManager
{
    public string? Value { get; set; }
    public string? Ref { get; set; }
    public string? DisplayName { get; set; }
}

public sealed class ScimMeta
{
    [JsonPropertyName("resourceType")]
    public string? ResourceType { get; set; }

    public DateTimeOffset? Created { get; set; }
    public DateTimeOffset? LastModified { get; set; }
    public string? Location { get; set; }
    public string? Version { get; set; }
}
