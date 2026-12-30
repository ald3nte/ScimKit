using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using ScimKit;
using ScimKit.AspNetCore;
using ScimKit.Filter;
using ScimKit.Testing;
using Xunit;

namespace ScimKit.Tests.Http;

public sealed class AuthAndLimitsTests
{
    [Fact]
    public async Task Authentication_ReturnsScim401_ForMissingInvalidOrNonBearerCredentials()
    {
        await using var server = await ScimTestServer.CreateAsync();
        using var anonymous = server.CreateAnonymousClient();

        using var missing = await anonymous.GetAsync("/scim/v2/Users");
        Assert.Equal(HttpStatusCode.Unauthorized, missing.StatusCode);
        Assert.Contains("Bearer", missing.Headers.WwwAuthenticate.ToString(), StringComparison.OrdinalIgnoreCase);
        Assert.StartsWith("application/scim+json", missing.Content.Headers.ContentType?.ToString());
        var missingError = ScimJson.DeserializeError(await missing.Content.ReadAsByteArrayAsync());
        Assert.Equal("401", missingError.Status);
        Assert.Null(missingError.ScimType);

        using var invalidRequest = new HttpRequestMessage(HttpMethod.Get, "/scim/v2/Users");
        invalidRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "wrong-token");
        using var invalid = await anonymous.SendAsync(invalidRequest);
        Assert.Equal(HttpStatusCode.Unauthorized, invalid.StatusCode);

        using var basicRequest = new HttpRequestMessage(HttpMethod.Get, "/scim/v2/Users");
        basicRequest.Headers.Authorization = new AuthenticationHeaderValue("Basic", "dXNlcjpwYXNz");
        using var basic = await anonymous.SendAsync(basicRequest);
        Assert.Equal(HttpStatusCode.Unauthorized, basic.StatusCode);

        using var emptyBearerRequest = new HttpRequestMessage(HttpMethod.Get, "/scim/v2/Users");
        emptyBearerRequest.Headers.TryAddWithoutValidation("Authorization", "Bearer ");
        using var emptyBearer = await anonymous.SendAsync(emptyBearerRequest);
        Assert.Equal(HttpStatusCode.Unauthorized, emptyBearer.StatusCode);

        using var valid = await anonymous.SendAsync(new HttpRequestMessage(HttpMethod.Get, "/scim/v2/Users")
        {
            Headers = { Authorization = new AuthenticationHeaderValue("Bearer", ScimTestServer.DefaultToken) },
        });
        Assert.Equal(HttpStatusCode.OK, valid.StatusCode);
    }

    [Fact]
    public async Task CustomTokenValidatorFailure_IsMappedToScim401_NotUnhandled500()
    {
        await using var server = await ScimTestServer.CreateAsync(configureServices: services =>
        {
            services.RemoveAll<IScimTenantTokenValidator>();
            services.AddSingleton<IScimTenantTokenValidator>(new ThrowingTokenValidator());
        });
        var client = server.CreateClient();
        var response = await client.ListUsersAsync();
        Assert.Equal(401, response.StatusCode);
        Assert.Equal("401", response.Error?.Status);
        Assert.StartsWith("application/scim+json", response.ContentType);

        using var anonymous = server.CreateAnonymousClient();
        var raw = await anonymous.SendAsync(new HttpRequestMessage(HttpMethod.Get, "/scim/v2/Users")
        {
            Headers = { Authorization = new AuthenticationHeaderValue("Bearer", ScimTestServer.DefaultToken) },
        });
        Assert.Equal(HttpStatusCode.Unauthorized, raw.StatusCode);
        Assert.Contains("Bearer", raw.Headers.WwwAuthenticate.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    private sealed class ThrowingTokenValidator : IScimTenantTokenValidator
    {
        public ValueTask<ScimTenant?> ValidateAsync(string token, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("secret-store unavailable");
    }

    [Fact]
    public async Task TokenRotation_AllowsMultipleActiveTokensForSameTenant()
    {
        await using var server = await ScimTestServer.CreateAsync(options =>
            options.AddTenant("rotate", "rotate-token-one-12345", "rotate-token-two-12345"));
        var first = server.CreateClient("rotate", "rotate-token-one-12345");
        var second = server.CreateClient("rotate", "rotate-token-two-12345");

        var created = await first.CreateUserAsync(new ScimUser { UserName = "rotate@example.com" });
        Assert.Equal(201, created.StatusCode);
        var listed = await second.ListUsersAsync();
        Assert.Equal(1, listed.Resource!.TotalResults);
        Assert.Equal("rotate@example.com", listed.Resource.Resources![0].UserName);

        var otherTenant = server.CreateClient(ScimTestServer.OtherTenantId);
        Assert.Equal(404, (await otherTenant.GetUserAsync(created.Resource!.Id!)).StatusCode);
    }

    [Fact]
    public void ScimKitOptions_AddTenantOverload_StoresPatchDialectAndValidates()
    {
        var options = new ScimKitOptions();
        options.AddTenant("g", ScimPatchDialect.Okta, "token-g-0123456789");
        options.AddTenant("a", "token-a-0123456789");

        Assert.Equal(2, options.Tenants.Count);
        var google = Assert.Single(options.Tenants, tenant => tenant.Id == "g");
        Assert.Equal(ScimPatchDialect.Okta, google.PatchDialect);
        Assert.Equal(["token-g-0123456789"], google.Tokens);
        var legacy = Assert.Single(options.Tenants, tenant => tenant.Id == "a");
        Assert.Equal(ScimPatchDialect.Auto, legacy.PatchDialect);

        var duplicateTenant = Assert.Throws<ArgumentException>(() => options.AddTenant("g", ScimPatchDialect.EntraId, "token-g-0123456789"));
        Assert.Equal("tenantId", duplicateTenant.ParamName);
        Assert.Contains("already configured", duplicateTenant.Message, StringComparison.Ordinal);

        var duplicateToken = Assert.Throws<ArgumentException>(() => options.AddTenant("b", ScimPatchDialect.EntraId, "token-g-0123456789"));
        Assert.Equal("tokens", duplicateToken.ParamName);
        Assert.Contains("more than one tenant", duplicateToken.Message, StringComparison.Ordinal);

        var noTokens = Assert.Throws<ArgumentException>(() => options.AddTenant("no-tokens", ScimPatchDialect.EntraId));
        Assert.Equal("tokens", noTokens.ParamName);
        Assert.Contains("At least one bearer token", noTokens.Message, StringComparison.Ordinal);

        var emptyToken = Assert.Throws<ArgumentException>(() => options.AddTenant("empty-token", ScimPatchDialect.EntraId, ""));
        Assert.Equal("tokens", emptyToken.ParamName);
        Assert.Contains("must not be empty", emptyToken.Message, StringComparison.Ordinal);

        var whitespaceToken = Assert.Throws<ArgumentException>(() => options.AddTenant("blank-token", ScimPatchDialect.EntraId, " "));
        Assert.Equal("tokens", whitespaceToken.ParamName);
        Assert.Contains("must not be empty", whitespaceToken.Message, StringComparison.Ordinal);

        var emptyTenant = Assert.Throws<ArgumentException>(() => options.AddTenant("", ScimPatchDialect.EntraId, "token-e-0123456789"));
        Assert.Equal("tenantId", emptyTenant.ParamName);

        var whitespaceTenant = Assert.Throws<ArgumentException>(() => options.AddTenant(" ", ScimPatchDialect.EntraId, "token-f-0123456789"));
        Assert.Equal("tenantId", whitespaceTenant.ParamName);

        var longTenant = Assert.Throws<ArgumentException>(() => options.AddTenant(new string('x', 129), ScimPatchDialect.EntraId, "token-h-0123456789"));
        Assert.Equal("tenantId", longTenant.ParamName);
        Assert.Contains("128", longTenant.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ScimKitOptions_ValidateTenantsTokensAndLimits()
    {
        var options = new ScimKitOptions();
        options.AddTenant("a", "token-a-1234567890");

        var duplicateTenant = Assert.Throws<ArgumentException>(() => options.AddTenant("a", "token-b-1234567890"));
        Assert.Equal("tenantId", duplicateTenant.ParamName);
        Assert.Contains("already configured", duplicateTenant.Message, StringComparison.Ordinal);

        var duplicateToken = Assert.Throws<ArgumentException>(() => options.AddTenant("b", "token-a-1234567890"));
        Assert.Equal("tokens", duplicateToken.ParamName);
        Assert.Contains("more than one tenant", duplicateToken.Message, StringComparison.Ordinal);

        var noTokens = Assert.Throws<ArgumentException>(() => options.AddTenant("no-tokens"));
        Assert.Equal("tokens", noTokens.ParamName);
        Assert.Contains("At least one bearer token", noTokens.Message, StringComparison.Ordinal);

        var whitespaceToken = Assert.Throws<ArgumentException>(() => options.AddTenant("blank-token", " "));
        Assert.Equal("tokens", whitespaceToken.ParamName);
        Assert.Contains("must not be empty", whitespaceToken.Message, StringComparison.Ordinal);

        var whitespaceTenant = Assert.Throws<ArgumentException>(() => options.AddTenant(" ", "token-c-1234567890"));
        Assert.Equal("tenantId", whitespaceTenant.ParamName);
        Assert.Throws<ArgumentOutOfRangeException>(() => options.MaxRequestBodyBytes = 0);
        Assert.Throws<ArgumentOutOfRangeException>(() => options.MaxJsonDepth = 0);
        Assert.Throws<ArgumentOutOfRangeException>(() => options.MaxPageSize = 0);
        Assert.Throws<ArgumentOutOfRangeException>(() => options.MaxPatchOperations = 0);

        options.BasePath = "custom/scim/";
        Assert.Equal("/custom/scim", options.BasePath);
        options.BasePath = "/";
        Assert.Equal(string.Empty, options.BasePath);
    }

    [Fact]
    public async Task AddScimKit_DoesNotOverrideDefaultAuthenticationSchemeOrPolicy()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAuthentication(options =>
        {
            options.DefaultAuthenticateScheme = "ExistingScheme";
            options.DefaultChallengeScheme = "ExistingScheme";
        });
        services.AddScimKit(options => options.AddTenant("tenant", "token-1234567890"));
        await using var provider = services.BuildServiceProvider();

        var authenticationOptions = provider.GetRequiredService<IOptions<AuthenticationOptions>>().Value;
        Assert.Equal("ExistingScheme", authenticationOptions.DefaultAuthenticateScheme);
        Assert.Equal("ExistingScheme", authenticationOptions.DefaultChallengeScheme);

        var schemeProvider = provider.GetRequiredService<IAuthenticationSchemeProvider>();
        Assert.NotNull(await schemeProvider.GetSchemeAsync(ScimAuthenticationDefaults.AuthenticationScheme));

        var policyProvider = provider.GetRequiredService<IAuthorizationPolicyProvider>();
        Assert.NotNull(await policyProvider.GetPolicyAsync(ScimAuthenticationDefaults.PolicyName));
    }

    [Fact]
    public async Task ConfiguredTenantTokenValidator_ValidatesHashesAndRotation()
    {
        var options = new ScimKitOptions();
        options.AddTenant("t1", "short", "a-very-long-token-value-1234567890");
        options.AddTenant("t2", "other-token-value-1234567890");
        var validator = new ConfiguredTenantTokenValidator(Microsoft.Extensions.Options.Options.Create(options));

        Assert.Equal("t1", (await validator.ValidateAsync("short"))!.Id);
        Assert.Equal("t1", (await validator.ValidateAsync("a-very-long-token-value-1234567890"))!.Id);
        Assert.Equal("t2", (await validator.ValidateAsync("other-token-value-1234567890"))!.Id);
        Assert.Null(await validator.ValidateAsync("wrong"));
        Assert.Null(await validator.ValidateAsync(""));
        Assert.Null(await validator.ValidateAsync("SHORT"));
    }

    [Fact]
    public async Task CustomBasePath_IsUsedByRoutingAndMetaLocations()
    {
        await using var server = await ScimTestServer.CreateAsync(basePath: "/api/scim");
        var client = server.CreateClient();
        var created = await client.CreateUserAsync(new ScimUser { UserName = "base@example.com" });
        Assert.Equal(201, created.StatusCode);
        Assert.Equal($"http://localhost/api/scim/Users/{created.Resource!.Id}", created.Location);
        Assert.Equal(created.Location, created.Resource.Meta!.Location);

        using var config = await client.SendRawAsync(HttpMethod.Get, "/ServiceProviderConfig");
        Assert.Equal(200, (int)config.StatusCode);
        var root = JsonDocument.Parse(await config.Content.ReadAsByteArrayAsync()).RootElement;
        Assert.Equal("http://localhost/api/scim/ServiceProviderConfig", root.GetProperty("meta").GetProperty("location").GetString());

        using var raw = server.CreateAnonymousClient();
        raw.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", ScimTestServer.DefaultToken);
        using var oldPath = await raw.GetAsync("/Users");
        Assert.Equal(404, (int)oldPath.StatusCode);
    }

    [Fact]
    public async Task RequestBodyLimit_Returns413_ForContentLengthAndStreaming()
    {
        await using var server = await ScimTestServer.CreateAsync(options => options.MaxRequestBodyBytes = 512);
        var client = server.CreateClient();

        var small = await client.CreateUserRawAsync("""{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"small@example.com"}""");
        Assert.Equal(201, small.StatusCode);

        var padding = new string('x', 600);
        var tooBigBody = $$"""{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"big@example.com","unknown":"{{padding}}"}""";
        var tooBig = await client.CreateUserRawAsync(tooBigBody);
        Assert.Equal(413, tooBig.StatusCode);
        Assert.Equal("413", tooBig.Error?.Status);
        Assert.StartsWith("application/scim+json", tooBig.ContentType);

        // Streaming body without Content-Length goes through the same counting reader.
        var bytes = Encoding.UTF8.GetBytes(tooBigBody);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/scim/v2/Users") { Content = new StreamingContent(bytes) };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/scim+json");
        using var rawClient = server.CreateAnonymousClient();
        rawClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", ScimTestServer.DefaultToken);
        using var response = await rawClient.SendAsync(request);
        Assert.Equal(413, (int)response.StatusCode);
        var error = ScimJson.DeserializeError(await response.Content.ReadAsByteArrayAsync());
        Assert.Equal("413", error.Status);
    }

    [Fact]
    public async Task JsonDepthLimit_AndPatchOperationLimit_AreEnforced()
    {
        await using var server = await ScimTestServer.CreateAsync(options =>
        {
            options.MaxJsonDepth = 4;
            options.MaxPatchOperations = 2;
        });
        var client = server.CreateClient();

        var deep = await client.CreateUserRawAsync("""{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"deep@example.com","a":{"b":{"c":{"d":{"e":1}}}}}""");
        Assert.Equal(400, deep.StatusCode);
        Assert.Equal(ScimErrorTypes.InvalidSyntax, deep.Error?.ScimType);

        var user = await client.CreateUserAsync(new ScimUser { UserName = "ops@example.com" });
        Assert.Equal(201, user.StatusCode);
        var ops = new[]
        {
            new ScimPatchOperation { Op = "replace", Path = "title", Value = JsonDocument.Parse("\"A\"").RootElement.Clone() },
            new ScimPatchOperation { Op = "replace", Path = "nickName", Value = JsonDocument.Parse("\"B\"").RootElement.Clone() },
            new ScimPatchOperation { Op = "replace", Path = "displayName", Value = JsonDocument.Parse("\"C\"").RootElement.Clone() },
        };
        var tooMany = await client.PatchUserAsync(user.Resource!.Id!, ops);
        Assert.Equal(400, tooMany.StatusCode);
        Assert.Equal(ScimErrorTypes.InvalidValue, tooMany.Error?.ScimType);

        var two = await client.PatchUserAsync(user.Resource.Id!, ops.Take(2));
        Assert.Equal(200, two.StatusCode);
        Assert.Equal("A", two.Resource!.Title);
        Assert.Equal("B", two.Resource.NickName);
    }

    [Fact]
    public async Task FilterLengthAndDepthLimits_AndCaseInsensitiveQueryParameters_AreApplied()
    {
        await using var server = await ScimTestServer.CreateAsync(options =>
        {
            options.FilterLimits = new ScimFilterLimits { MaxLength = 80, MaxDepth = 2, MaxNodes = 10, MaxTokens = 20 };
        });
        var client = server.CreateClient();
        await client.CreateUserAsync(new ScimUser { UserName = "alice@example.com" });

        var tooLong = await client.ListUsersAsync(ScimTestClient.BuildQuery(filter: "userName eq \"" + new string('a', 100) + "\""));
        Assert.Equal(400, tooLong.StatusCode);
        Assert.Equal(ScimErrorTypes.InvalidFilter, tooLong.Error?.ScimType);
        Assert.DoesNotContain("aaaa", tooLong.Error?.Detail ?? string.Empty);

        var tooDeep = await client.ListUsersAsync(ScimTestClient.BuildQuery(filter: "(((userName eq \"alice@example.com\")))"));
        Assert.Equal(400, tooDeep.StatusCode);
        Assert.Equal(ScimErrorTypes.InvalidFilter, tooDeep.Error?.ScimType);

        using var upperCase = await client.SendRawAsync(HttpMethod.Get, "/Users?FILTER=" + Uri.EscapeDataString("userName eq \"alice@example.com\"") + "&COUNT=1");
        Assert.Equal(200, (int)upperCase.StatusCode);
        var list = ScimJson.DeserializeUserList(await upperCase.Content.ReadAsByteArrayAsync());
        Assert.Single(list.Resources!);
    }

    private sealed class StreamingContent : HttpContent
    {
        private readonly byte[] _bytes;

        public StreamingContent(byte[] bytes)
        {
            _bytes = bytes;
        }

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) => stream.WriteAsync(_bytes, 0, _bytes.Length);

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }
    }
}
