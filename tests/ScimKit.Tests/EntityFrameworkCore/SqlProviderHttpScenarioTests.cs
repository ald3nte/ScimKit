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

public sealed class SqlProviderHttpScenarioTests
{
    [SkippableTheory]
    [InlineData("sqlserver")]
    [InlineData("postgres")]
    public async Task EntraIdUserAndGroupLifecycle_PassesOnSqlProvider(string providerName)
    {
        var provider = ParseProvider(providerName);
        var database = new SqlProviderTestDatabase(provider);
        Skip.IfNot(database.IsConfigured, $"Test connection string for {database.ProviderName} not configured");
        await database.ResetAsync();
        await using var host = await SqlHttpHost.CreateAsync(provider, database, reset: false);
        var client = host.CreateClient();
        Assert.True((await ScimScenarioRunner.RunEntraIdUserLifecycleAsync(client)).Passed);
        Assert.True((await ScimScenarioRunner.RunEntraIdGroupMembershipAsync(client)).Passed);
    }

    [SkippableTheory]
    [InlineData("sqlserver")]
    [InlineData("postgres")]
    public async Task OktaLifecycleAndTenantIsolation_PassOnSqlProvider(string providerName)
    {
        var provider = ParseProvider(providerName);
        var database = new SqlProviderTestDatabase(provider);
        Skip.IfNot(database.IsConfigured, $"Test connection string for {database.ProviderName} not configured");
        await database.ResetAsync();
        await using var host = await SqlHttpHost.CreateAsync(provider, database, reset: false);
        Assert.True((await ScimScenarioRunner.RunOktaUserLifecycleAsync(host.CreateClient())).Passed);
        Assert.True((await ScimScenarioRunner.RunOktaGroupLifecycleAsync(host.CreateClient())).Passed);
        Assert.True((await ScimScenarioRunner.RunTenantIsolationAsync(
            host.CreateClient(ScimTestServer.DefaultTenantId),
            host.CreateClient(ScimTestServer.OtherTenantId))).Passed);
    }

    private static SqlTestProvider ParseProvider(string value) =>
        value == "sqlserver" ? SqlTestProvider.SqlServer : SqlTestProvider.PostgreSql;

    private sealed class SqlHttpHost : IAsyncDisposable
    {
        private readonly WebApplication _app;

        private SqlHttpHost(WebApplication app) => _app = app;

        public static async Task<SqlHttpHost> CreateAsync(SqlTestProvider provider, SqlProviderTestDatabase database, bool reset)
        {
            if (reset)
            {
                await database.ResetAsync();
            }

            var builder = WebApplication.CreateBuilder();
            builder.WebHost.UseTestServer();
            builder.Logging.ClearProviders();
            builder.Services.AddDbContext<ScimDbContext>(options =>
            {
                if (provider == SqlTestProvider.SqlServer)
                {
                    options.UseSqlServer(Environment.GetEnvironmentVariable("SCIMKIT_TEST_SQLSERVER"));
                }
                else
                {
                    options.UseNpgsql(Environment.GetEnvironmentVariable("SCIMKIT_TEST_POSTGRES"));
                }
            });
            builder.Services.AddScimKit(options =>
            {
                options.AddTenant(ScimTestServer.DefaultTenantId, ScimTestServer.DefaultToken);
                options.AddTenant(ScimTestServer.OtherTenantId, ScimTestServer.OtherToken);
            });
            builder.Services.AddScimKitEntityFrameworkCore<ScimDbContext>();
            var app = builder.Build();
            app.MapScimKit();
            await app.StartAsync();
            return new SqlHttpHost(app);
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
        }
    }
}
