using ScimKit.Filter;

namespace ScimKit.AspNetCore;

/// <summary>Server options for ScimKit.AspNetCore.</summary>
public sealed class ScimKitOptions
{
    private readonly List<ScimTenant> _tenants = [];
    private readonly HashSet<string> _tenantIds = new(StringComparer.Ordinal);
    private readonly HashSet<string> _tokens = new(StringComparer.Ordinal);
    private int _maxRequestBodyBytes = 1_048_576;
    private int _maxJsonDepth = 64;
    private int _defaultPageSize = 100;
    private int _maxPageSize = 200;
    private int _maxPatchOperations = 100;
    private string _basePath = "/scim/v2";

    public string BasePath
    {
        get => _basePath;
        set
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(value);
            _basePath = "/" + value.Trim().Trim('/');
            if (_basePath == "/")
            {
                _basePath = string.Empty;
            }
        }
    }

    public int MaxRequestBodyBytes
    {
        get => _maxRequestBodyBytes;
        set
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, 1);
            _maxRequestBodyBytes = value;
        }
    }

    public int MaxJsonDepth
    {
        get => _maxJsonDepth;
        set
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, 1);
            _maxJsonDepth = value;
        }
    }

    public int DefaultPageSize
    {
        get => _defaultPageSize;
        set
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, 1);
            _defaultPageSize = value;
        }
    }

    public int MaxPageSize
    {
        get => _maxPageSize;
        set
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, 1);
            _maxPageSize = value;
        }
    }

    public int MaxPatchOperations
    {
        get => _maxPatchOperations;
        set
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, 1);
            _maxPatchOperations = value;
        }
    }

    public ScimFilterLimits FilterLimits { get; set; } = new();

    public bool RequireIfMatch { get; set; }

    public bool TelemetryEnabled { get; set; } = true;

    /// <summary>
    /// When true (default), AddScimKit adds a logging filter that suppresses Information-level
    /// Microsoft.AspNetCore.Hosting.Diagnostics request logs, which include raw query strings (and therefore SCIM filters).
    /// Set to false if the application handles query-string redaction itself.
    /// </summary>
    public bool ReduceHostingRequestLogging { get; set; } = true;

    /// <summary>
    /// Optional Commercial License certificate ID (for example <c>SCK-2026-0001</c>).
    /// Informational only in v1: the value is not validated or enforced at runtime.
    /// </summary>
    public string? LicenseId { get; set; }

    public IReadOnlyList<ScimTenant> Tenants => _tenants;

    /// <summary>
    /// Adds a tenant with one or more active bearer tokens (multiple tokens enable rotation),
    /// using <see cref="ScimPatchDialect.Auto"/> for PATCH handling.
    /// </summary>
    public ScimKitOptions AddTenant(string tenantId, params string[] tokens) =>
        AddTenant(tenantId, ScimPatchDialect.Auto, tokens);

    /// <summary>
    /// Adds a tenant with a specific PATCH dialect and one or more active bearer tokens
    /// (multiple tokens enable rotation).
    /// </summary>
    public ScimKitOptions AddTenant(string tenantId, ScimPatchDialect patchDialect, params string[] tokens)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        if (tenantId.Length > 128)
        {
            throw new ArgumentException("Tenant IDs must not exceed 128 characters.", nameof(tenantId));
        }

        ArgumentNullException.ThrowIfNull(tokens);
        if (tokens.Length == 0)
        {
            throw new ArgumentException("At least one bearer token is required for a tenant.", nameof(tokens));
        }

        if (!_tenantIds.Add(tenantId))
        {
            throw new ArgumentException($"Tenant '{tenantId}' is already configured.", nameof(tenantId));
        }

        var normalizedTokens = new string[tokens.Length];
        for (var index = 0; index < tokens.Length; index++)
        {
            var token = tokens[index]?.Trim();
            if (string.IsNullOrEmpty(token))
            {
                throw new ArgumentException("Tenant bearer tokens must not be empty.", nameof(tokens));
            }

            if (!_tokens.Add(token))
            {
                throw new ArgumentException("A bearer token cannot be assigned to more than one tenant.", nameof(tokens));
            }

            normalizedTokens[index] = token;
        }

        _tenants.Add(new ScimTenant(tenantId, normalizedTokens, patchDialect));
        return this;
    }
}

public enum ScimPatchDialect
{
    Auto = 0,
    Rfc7644 = 1,
    EntraId = 2,
    Okta = 3,
}

public sealed class ScimTenant
{
    public ScimTenant(string id, IReadOnlyList<string> tokens, ScimPatchDialect patchDialect = ScimPatchDialect.Auto)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentNullException.ThrowIfNull(tokens);
        if (tokens.Count == 0)
        {
            throw new ArgumentException("At least one bearer token is required.", nameof(tokens));
        }

        Id = id;
        Tokens = tokens;
        PatchDialect = patchDialect;
    }

    public string Id { get; }

    internal IReadOnlyList<string> Tokens { get; }

    public ScimPatchDialect PatchDialect { get; }
}
