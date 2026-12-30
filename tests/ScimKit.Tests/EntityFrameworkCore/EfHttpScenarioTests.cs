using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ScimKit.AspNetCore;
using ScimKit.EntityFrameworkCore;
using ScimKit.Testing;
using Xunit;

namespace ScimKit.Tests.EntityFrameworkCore;

public sealed class EfHttpScenarioTests
{
    [Fact]
    public async Task EntraIdUserLifecycle_PassesOnEfCoreSqlite()
    {
        await using var host = await EfHttpHost.CreateAsync();
        var result = await ScimScenarioRunner.RunEntraIdUserLifecycleAsync(host.CreateClient());
        Assert.True(result.Passed, result.ToString());
    }

    [Fact]
    public async Task EntraIdGroupMembership_PassesOnEfCoreSqlite()
    {
        await using var host = await EfHttpHost.CreateAsync();
        var result = await ScimScenarioRunner.RunEntraIdGroupMembershipAsync(host.CreateClient());
        Assert.True(result.Passed, result.ToString());
    }

    [Fact]
    public async Task OktaUserLifecycle_PassesOnEfCoreSqlite()
    {
        await using var host = await EfHttpHost.CreateAsync();
        var result = await ScimScenarioRunner.RunOktaUserLifecycleAsync(host.CreateClient());
        Assert.True(result.Passed, result.ToString());
    }

    [Fact]
    public async Task OktaGroupLifecycle_PassesOnEfCoreSqlite()
    {
        await using var host = await EfHttpHost.CreateAsync();
        var result = await ScimScenarioRunner.RunOktaGroupLifecycleAsync(host.CreateClient());
        Assert.True(result.Passed, result.ToString());
    }

    [Fact]
    public async Task TenantIsolation_PassesOnEfCoreSqlite()
    {
        await using var host = await EfHttpHost.CreateAsync();
        var result = await ScimScenarioRunner.RunTenantIsolationAsync(host.CreateClient("test-tenant"), host.CreateClient("other-tenant"));
        Assert.True(result.Passed, result.ToString());
    }

    [Fact]
    public async Task RenamedMember_GroupPatch_PersistsDisplay_AndRepeatedPatchIsNoOp()
    {
        await using var host = await EfHttpHost.CreateAsync();
        var client = host.CreateClient();
        var user = await client.CreateUserAsync(new ScimKit.ScimUser { UserName = "renamed-member@example.com", DisplayName = "Original Display" });
        var group = await client.CreateGroupAsync(new ScimKit.ScimGroup
        {
            DisplayName = "Renamed Member Group",
            Members = [new ScimKit.ScimMemberReference { Value = user.Resource!.Id, Type = "User" }],
        });
        Assert.Equal(201, group.StatusCode);

        var renamed = await client.ReplaceUserAsync(user.Resource.Id!, new ScimKit.ScimUser { UserName = "renamed-member@example.com", DisplayName = "New Display" });
        Assert.Equal(200, renamed.StatusCode);

        var valueJson = System.Text.Json.JsonDocument.Parse($"[{{\"value\":\"{user.Resource.Id}\",\"type\":\"User\"}}]").RootElement.Clone();
        var firstPatch = await client.PatchGroupAsync(group.Resource!.Id!, [new ScimKit.ScimPatchOperation { Op = "replace", Path = "members", Value = valueJson }]);
        Assert.Equal(200, firstPatch.StatusCode);
        Assert.Equal("New Display", Assert.Single(firstPatch.Resource!.Members!).Display);
        Assert.NotEqual(group.ETag, firstPatch.ETag);

        var get = await client.GetGroupAsync(group.Resource.Id!);
        Assert.Equal("New Display", Assert.Single(get.Resource!.Members!).Display);
        Assert.Equal(firstPatch.ETag, get.ETag);

        var secondPatch = await client.PatchGroupAsync(group.Resource.Id!, [new ScimKit.ScimPatchOperation { Op = "replace", Path = "members", Value = valueJson }]);
        Assert.Equal(200, secondPatch.StatusCode);
        Assert.Equal(firstPatch.ETag, secondPatch.ETag);
        Assert.Equal(firstPatch.Resource!.Meta!.LastModified, secondPatch.Resource!.Meta!.LastModified);

        var invalidSort = await client.ListUsersAsync("?sortBy=emails.value&count=0");
        Assert.Equal(400, invalidSort.StatusCode);
        Assert.Equal(ScimKit.ScimErrorTypes.InvalidValue, invalidSort.Error?.ScimType);
        var invalidSortEmpty = await client.ListUsersAsync(ScimTestClient.BuildQuery(filter: "userName eq \"nobody@example.com\"", sortBy: "bogus"));
        Assert.Equal(400, invalidSortEmpty.StatusCode);
        Assert.Equal(ScimKit.ScimErrorTypes.InvalidValue, invalidSortEmpty.Error?.ScimType);
    }

    private sealed class EfHttpHost : IAsyncDisposable
    {
        private readonly WebApplication _app;

        private EfHttpHost(SqliteScimTestDatabase database, WebApplication app)
        {
            Database = database;
            _app = app;
        }

        public SqliteScimTestDatabase Database { get; }

        public static async Task<EfHttpHost> CreateAsync()
        {
            var database = new SqliteScimTestDatabase();
            var builder = WebApplication.CreateBuilder();
            builder.WebHost.UseTestServer();
            builder.Logging.ClearProviders();
            builder.Services.AddDbContext<ScimDbContext>(options => options.UseSqlite(database.ConnectionString));
            builder.Services.AddScimKit(options =>
            {
                options.AddTenant(ScimTestServer.DefaultTenantId, ScimTestServer.DefaultToken);
                options.AddTenant(ScimTestServer.OtherTenantId, ScimTestServer.OtherToken);
            });
            builder.Services.AddScimKitEntityFrameworkCore<ScimDbContext>();
            var app = builder.Build();
            app.MapScimKit();
            await app.StartAsync();
            return new EfHttpHost(database, app);
        }

        public ScimTestClient CreateClient(string tenantId = ScimTestServer.DefaultTenantId)
        {
            var token = tenantId == ScimTestServer.OtherTenantId ? ScimTestServer.OtherToken : ScimTestServer.DefaultToken;
            return new ScimTestClient(_app.GetTestClient(), tenantId, token, "/scim/v2");
        }

        public async ValueTask DisposeAsync()
        {
            await _app.StopAsync();
            await _app.DisposeAsync();
            await Database.DisposeAsync();
        }
    }
}
