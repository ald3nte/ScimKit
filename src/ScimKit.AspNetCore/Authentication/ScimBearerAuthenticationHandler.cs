using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;
using Microsoft.Net.Http.Headers;

namespace ScimKit.AspNetCore;

/// <summary>Authentication scheme name and claim constants for ScimKit.</summary>
public static class ScimAuthenticationDefaults
{
    public const string AuthenticationScheme = "ScimBearer";
    public const string PolicyName = "ScimBearerPolicy";
    public const string TenantIdClaimType = "scim:tenant_id";
    public const string TenantItemKey = "ScimKit.Tenant";
}

public sealed class ScimAuthenticationOptions : AuthenticationSchemeOptions
{
}

/// <summary>Resolves a bearer token to a tenant. Register a custom implementation for dynamic secret sources.</summary>
public interface IScimTenantTokenValidator
{
    ValueTask<ScimTenant?> ValidateAsync(string token, CancellationToken cancellationToken = default);
}

/// <summary>
/// Validates configured tenant tokens using SHA-256 digests and fixed-time comparison over every configured token.
/// </summary>
public sealed class ConfiguredTenantTokenValidator : IScimTenantTokenValidator
{
    private readonly (ScimTenant Tenant, byte[] Hash)[] _entries;

    public ConfiguredTenantTokenValidator(IOptions<ScimKitOptions> options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var entries = new List<(ScimTenant, byte[])>();
        foreach (var tenant in options.Value.Tenants)
        {
            foreach (var token in tenant.Tokens)
            {
                entries.Add((tenant, SHA256.HashData(Encoding.UTF8.GetBytes(token))));
            }
        }

        _entries = entries.ToArray();
    }

    public ValueTask<ScimTenant?> ValidateAsync(string token, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrEmpty(token) || _entries.Length == 0)
        {
            return ValueTask.FromResult<ScimTenant?>(null);
        }

        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(token));
        ScimTenant? match = null;
        foreach (var entry in _entries)
        {
            if (CryptographicOperations.FixedTimeEquals(hash, entry.Hash))
            {
                match ??= entry.Tenant;
            }
        }

        return ValueTask.FromResult(match);
    }
}

/// <summary>Bearer authentication handler that writes RFC 7644 SCIM error bodies for 401/403 responses.</summary>
public sealed class ScimBearerAuthenticationHandler : AuthenticationHandler<ScimAuthenticationOptions>
{
    public ScimBearerAuthenticationHandler(
        IOptionsMonitor<ScimAuthenticationOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder)
        : base(options, logger, encoder)
    {
    }

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Headers.TryGetValue(HeaderNames.Authorization, out var values))
        {
            return AuthenticateResult.NoResult();
        }

        var header = values.ToString();
        const string prefix = "Bearer ";
        if (!header.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            return AuthenticateResult.Fail("Invalid Authorization header.");
        }

        var token = header[prefix.Length..].Trim();
        if (token.Length == 0)
        {
            return AuthenticateResult.Fail("Missing bearer token.");
        }

        var validator = Context.RequestServices.GetService<IScimTenantTokenValidator>();
        if (validator is null)
        {
            return AuthenticateResult.Fail("Tenant token validator is not configured.");
        }

        ScimTenant? tenant;
        try
        {
            tenant = await validator.ValidateAsync(token, Context.RequestAborted);
        }
        catch (OperationCanceledException) when (Context.RequestAborted.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            // Never surface validator/secret-store details or the bearer token; map to a normal 401 challenge.
            return AuthenticateResult.Fail("Token validation failed.");
        }

        if (tenant is null)
        {
            return AuthenticateResult.Fail("Invalid bearer token.");
        }

        Context.Items[ScimAuthenticationDefaults.TenantItemKey] = tenant;
        var claims = new[] { new Claim(ScimAuthenticationDefaults.TenantIdClaimType, tenant.Id) };
        var identity = new ClaimsIdentity(claims, Scheme.Name);
        var principal = new ClaimsPrincipal(identity);
        return AuthenticateResult.Success(new AuthenticationTicket(principal, Scheme.Name));
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        Response.StatusCode = StatusCodes.Status401Unauthorized;
        Response.Headers[HeaderNames.WWWAuthenticate] = "Bearer";
        return WriteErrorAsync(StatusCodes.Status401Unauthorized, "Authentication is required.");
    }

    protected override Task HandleForbiddenAsync(AuthenticationProperties properties)
    {
        Response.StatusCode = StatusCodes.Status403Forbidden;
        return WriteErrorAsync(StatusCodes.Status403Forbidden, "Access is denied.");
    }

    private Task WriteErrorAsync(int statusCode, string detail)
    {
        var error = ScimError.Create(statusCode, null, detail);
        var bytes = ScimJson.SerializeError(error);
        Response.ContentType = ScimHttpResults.ContentType;
        Response.ContentLength = bytes.Length;
        return Response.Body.WriteAsync(bytes, Context.RequestAborted).AsTask();
    }
}
