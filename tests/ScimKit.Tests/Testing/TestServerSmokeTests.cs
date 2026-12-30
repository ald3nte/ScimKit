using ScimKit;
using ScimKit.Testing;
using Xunit;

namespace ScimKit.Tests.Testing;

public sealed class TestServerSmokeTests
{
    [Fact]
    public async Task Server_Starts_RequiresAuth_AndCreatesUser()
    {
        await using var server = await ScimTestServer.CreateAsync();
        using var anonymous = server.CreateAnonymousClient();
        using var unauth = await anonymous.GetAsync("/scim/v2/Users");
        Assert.Equal(System.Net.HttpStatusCode.Unauthorized, unauth.StatusCode);

        var client = server.CreateClient();
        var created = await client.CreateUserAsync(new ScimUser { UserName = "alice@example.com", DisplayName = "Alice" });
        Assert.Equal(201, created.StatusCode);
        Assert.Equal("alice@example.com", created.Resource?.UserName);
        Assert.NotNull(created.ETag);
        Assert.NotNull(created.Location);

        var loaded = await client.GetUserAsync(created.Resource!.Id!);
        Assert.Equal(200, loaded.StatusCode);
        Assert.Equal("alice@example.com", loaded.Resource?.UserName);
    }
}
