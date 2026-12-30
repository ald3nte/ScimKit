using ScimKit;
using ScimKit.Testing;
using Xunit;

namespace ScimKit.Tests.Testing;

public sealed class ScenarioRunnerTests
{
    [Fact]
    public async Task EntraIdUserLifecycle_Passes()
    {
        await using var server = await ScimTestServer.CreateAsync();
        var result = await ScimScenarioRunner.RunEntraIdUserLifecycleAsync(server.CreateClient());
        Assert.True(result.Passed, result.ToString());
    }

    [Fact]
    public async Task EntraIdGroupMembership_Passes()
    {
        await using var server = await ScimTestServer.CreateAsync();
        var result = await ScimScenarioRunner.RunEntraIdGroupMembershipAsync(server.CreateClient());
        Assert.True(result.Passed, result.ToString());
    }

    [Fact]
    public async Task OktaUserLifecycle_Passes()
    {
        await using var server = await ScimTestServer.CreateAsync();
        var result = await ScimScenarioRunner.RunOktaUserLifecycleAsync(server.CreateClient());
        Assert.True(result.Passed, result.ToString());
    }

    [Fact]
    public async Task OktaGroupLifecycle_Passes()
    {
        await using var server = await ScimTestServer.CreateAsync();
        var result = await ScimScenarioRunner.RunOktaGroupLifecycleAsync(server.CreateClient());
        Assert.True(result.Passed, result.ToString());
    }

    [Fact]
    public async Task GoogleWorkspaceUserLifecycle_Passes()
    {
        await using var server = await ScimTestServer.CreateAsync();
        var result = await ScimScenarioRunner.RunGoogleWorkspaceUserLifecycleAsync(server.CreateClient());
        Assert.True(result.Passed, result.ToString());
    }

    [Fact]
    public async Task TenantIsolationScenario_Passes()
    {
        await using var server = await ScimTestServer.CreateAsync();
        var result = await ScimScenarioRunner.RunTenantIsolationAsync(server.CreateClient(), server.CreateClient(ScimTestServer.OtherTenantId));
        Assert.True(result.Passed, result.ToString());
    }
}
