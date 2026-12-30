using System.Text;
using System.Text.Json;
using ScimKit;
using ScimKit.Testing;
using Xunit;

namespace ScimKit.Tests.Http;

public sealed class DiscoveryEndpointsTests : HttpTestBase
{
    private async Task<JsonElement> GetJsonAsync(string path)
    {
        using var response = await Client.SendRawAsync(HttpMethod.Get, path);
        Assert.Equal(200, (int)response.StatusCode);
        Assert.StartsWith("application/scim+json", response.Content.Headers.ContentType?.ToString(), StringComparison.OrdinalIgnoreCase);
        return Json(Encoding.UTF8.GetString(await response.Content.ReadAsByteArrayAsync()));
    }

    [Fact]
    public async Task ServiceProviderConfig_AdvertisesSupportedFeatures()
    {
        var root = await GetJsonAsync("/ServiceProviderConfig");
        Assert.Equal(ScimSchemas.ServiceProviderConfig, root.GetProperty("schemas")[0].GetString());
        Assert.True(root.GetProperty("patch").GetProperty("supported").GetBoolean());
        Assert.False(root.GetProperty("bulk").GetProperty("supported").GetBoolean());
        Assert.Equal(0, root.GetProperty("bulk").GetProperty("maxOperations").GetInt32());
        Assert.True(root.GetProperty("filter").GetProperty("supported").GetBoolean());
        Assert.Equal(200, root.GetProperty("filter").GetProperty("maxResults").GetInt32());
        Assert.False(root.GetProperty("changePassword").GetProperty("supported").GetBoolean());
        Assert.True(root.GetProperty("etag").GetProperty("supported").GetBoolean());
        Assert.True(root.GetProperty("sort").GetProperty("supported").GetBoolean());
        var scheme = root.GetProperty("authenticationSchemes")[0];
        Assert.Equal("oauthbearer", scheme.GetProperty("type").GetString());
        Assert.True(scheme.GetProperty("primary").GetBoolean());
        Assert.Equal("ServiceProviderConfig", root.GetProperty("meta").GetProperty("resourceType").GetString());
        Assert.Equal("http://localhost/scim/v2/ServiceProviderConfig", root.GetProperty("meta").GetProperty("location").GetString());
    }

    [Fact]
    public async Task ServiceProviderConfig_UsesConfiguredMaxResults()
    {
        await using var server = await ScimTestServer.CreateAsync(options => options.MaxPageSize = 42);
        var client = server.CreateClient();
        using var response = await client.SendRawAsync(HttpMethod.Get, "/ServiceProviderConfig");
        var root = Json(Encoding.UTF8.GetString(await response.Content.ReadAsByteArrayAsync()));
        Assert.Equal(42, root.GetProperty("filter").GetProperty("maxResults").GetInt32());
    }

    [Fact]
    public async Task ResourceTypes_ListAndSingleResource()
    {
        var list = await GetJsonAsync("/ResourceTypes");
        Assert.Equal(ScimSchemas.ListResponse, list.GetProperty("schemas")[0].GetString());
        Assert.Equal(2, list.GetProperty("totalResults").GetInt32());
        Assert.Equal(2, list.GetProperty("itemsPerPage").GetInt32());
        var resources = list.GetProperty("Resources");
        Assert.Equal(["User", "Group"], resources.EnumerateArray().Select(r => r.GetProperty("id").GetString()));
        var user = resources[0];
        Assert.Equal("/Users", user.GetProperty("endpoint").GetString());
        Assert.Equal(ScimSchemas.User, user.GetProperty("schema").GetString());
        Assert.Equal(ScimSchemas.EnterpriseUser, user.GetProperty("schemaExtensions")[0].GetProperty("schema").GetString());
        Assert.Equal("ResourceType", user.GetProperty("meta").GetProperty("resourceType").GetString());
        Assert.Equal("http://localhost/scim/v2/ResourceTypes/User", user.GetProperty("meta").GetProperty("location").GetString());

        var single = await GetJsonAsync("/ResourceTypes/Group");
        Assert.Equal("Group", single.GetProperty("id").GetString());
        Assert.Equal("/Groups", single.GetProperty("endpoint").GetString());
        Assert.Equal(ScimSchemas.Group, single.GetProperty("schema").GetString());

        var missing = await Client.SendRawAsync(HttpMethod.Get, "/ResourceTypes/Unknown");
        Assert.Equal(404, (int)missing.StatusCode);
    }

    [Fact]
    public async Task Schemas_ListAndSingleSchema_ContainAttributes()
    {
        var list = await GetJsonAsync("/Schemas");
        Assert.Equal(3, list.GetProperty("totalResults").GetInt32());
        var ids = list.GetProperty("Resources").EnumerateArray().Select(r => r.GetProperty("id").GetString()).ToArray();
        Assert.Contains(ScimSchemas.User, ids);
        Assert.Contains(ScimSchemas.Group, ids);
        Assert.Contains(ScimSchemas.EnterpriseUser, ids);

        var userSchema = await GetJsonAsync("/Schemas/" + Uri.EscapeDataString(ScimSchemas.User));
        Assert.Equal(ScimSchemas.User, userSchema.GetProperty("id").GetString());
        Assert.Equal("User", userSchema.GetProperty("name").GetString());
        Assert.Equal(ScimSchemas.Schema, userSchema.GetProperty("schemas")[0].GetString());
        var attributes = userSchema.GetProperty("attributes").EnumerateArray().ToList();
        var userName = attributes.Single(a => a.GetProperty("name").GetString() == "userName");
        Assert.True(userName.GetProperty("required").GetBoolean());
        Assert.Equal("server", userName.GetProperty("uniqueness").GetString());
        var password = attributes.Single(a => a.GetProperty("name").GetString() == "password");
        Assert.Equal("never", password.GetProperty("returned").GetString());
        Assert.Equal("writeOnly", password.GetProperty("mutability").GetString());
        var emails = attributes.Single(a => a.GetProperty("name").GetString() == "emails");
        Assert.True(emails.GetProperty("multiValued").GetBoolean());
        Assert.Contains(emails.GetProperty("subAttributes").EnumerateArray(), a => a.GetProperty("name").GetString() == "value");
        Assert.Equal("http://localhost/scim/v2/Schemas/" + ScimSchemas.User, userSchema.GetProperty("meta").GetProperty("location").GetString());

        var groupSchema = await GetJsonAsync("/Schemas/" + Uri.EscapeDataString(ScimSchemas.Group));
        Assert.Contains(groupSchema.GetProperty("attributes").EnumerateArray(), a => a.GetProperty("name").GetString() == "members" && a.GetProperty("multiValued").GetBoolean());
        var groupDisplay = groupSchema.GetProperty("attributes").EnumerateArray().Single(a => a.GetProperty("name").GetString() == "displayName");
        Assert.True(groupDisplay.GetProperty("required").GetBoolean());

        var enterpriseSchema = await GetJsonAsync("/Schemas/" + Uri.EscapeDataString(ScimSchemas.EnterpriseUser));
        Assert.Contains(enterpriseSchema.GetProperty("attributes").EnumerateArray(), a => a.GetProperty("name").GetString() == "department");
        Assert.Contains(enterpriseSchema.GetProperty("attributes").EnumerateArray(), a => a.GetProperty("name").GetString() == "manager");

        var missing = await Client.SendRawAsync(HttpMethod.Get, "/Schemas/" + Uri.EscapeDataString("urn:example:unknown"));
        Assert.Equal(404, (int)missing.StatusCode);
        var error = ScimJson.DeserializeError(await missing.Content.ReadAsByteArrayAsync());
        Assert.Equal("404", error.Status);
    }

    [Fact]
    public async Task Bulk_Returns501_AndUnknownEndpointsReturnScim404()
    {
        foreach (var method in new[] { HttpMethod.Get, HttpMethod.Post })
        {
            using var bulk = await Client.SendRawAsync(method, "/Bulk", method == HttpMethod.Post ? "{}" : null);
            Assert.Equal(501, (int)bulk.StatusCode);
            Assert.StartsWith("application/scim+json", bulk.Content.Headers.ContentType?.ToString());
            var error = ScimJson.DeserializeError(await bulk.Content.ReadAsByteArrayAsync());
            Assert.Equal("501", error.Status);
            Assert.Null(error.ScimType);
            Assert.Contains("Bulk", error.Detail);
        }

        using var unknown = await Client.SendRawAsync(HttpMethod.Get, "/Unknown");
        Assert.Equal(404, (int)unknown.StatusCode);
        var unknownError = ScimJson.DeserializeError(await unknown.Content.ReadAsByteArrayAsync());
        Assert.Equal("404", unknownError.Status);

        using var wrongMethod = await Client.SendRawAsync(HttpMethod.Post, "/Users/some-id", "{}");
        Assert.Equal(404, (int)wrongMethod.StatusCode);
    }

    [Fact]
    public async Task DiscoveryAndBulk_RequireAuthentication_WithBearerChallenge()
    {
        using var anonymous = Server.CreateAnonymousClient();
        foreach (var path in new[] { "/scim/v2/ServiceProviderConfig", "/scim/v2/ResourceTypes", "/scim/v2/Schemas", "/scim/v2/Bulk", "/scim/v2/Unknown" })
        {
            using var response = await anonymous.GetAsync(path);
            Assert.Equal(401, (int)response.StatusCode);
            Assert.Contains("Bearer", response.Headers.WwwAuthenticate.ToString(), StringComparison.OrdinalIgnoreCase);
            Assert.StartsWith("application/scim+json", response.Content.Headers.ContentType?.ToString());
            var error = ScimJson.DeserializeError(await response.Content.ReadAsByteArrayAsync());
            Assert.Equal("401", error.Status);
        }
    }
}
