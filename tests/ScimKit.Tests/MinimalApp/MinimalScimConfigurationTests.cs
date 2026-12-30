using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using ScimKit.AspNetCore;
using ScimKit.EntityFrameworkCore;
using ScimKit.MinimalApp;
using Xunit;

namespace ScimKit.Tests.MinimalApp;

public sealed class MinimalScimConfigurationTests
{
    private const string ValidToken = "0123456789abcdef-valid-token";
    private const string DemoToken = "demo-entra-token-change-me-0001";

    private static IConfiguration BuildConfiguration(params (string Key, string? Value)[] values)
    {
        var data = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in values)
        {
            if (value is not null)
            {
                data[key] = value;
            }
        }

        return new ConfigurationBuilder().AddInMemoryCollection(data).Build();
    }

    private static MinimalScimOptions CreateOptions(
        string token = ValidToken,
        string id = "entra-local",
        string provider = "EntraId",
        string basePath = "/scim/v2",
        string databasePath = "data/scimkit-minimal.db",
        bool trustForwardedHeaders = false)
    {
        return new MinimalScimOptions
        {
            BasePath = basePath,
            DatabasePath = databasePath,
            TrustForwardedHeaders = trustForwardedHeaders,
            Tenants =
            [
                new MinimalScimTenant
                {
                    Id = id,
                    Provider = provider,
                    Tokens = [token],
                },
            ],
        };
    }

    private static IConfiguration LoopbackConfiguration(string urls = "http://127.0.0.1:5080") =>
        BuildConfiguration(("urls", urls));

    [Theory]
    [InlineData("EntraId", ScimPatchDialect.EntraId)]
    [InlineData("entraId", ScimPatchDialect.EntraId)]
    [InlineData("  EntraId  ", ScimPatchDialect.EntraId)]
    [InlineData("Okta", ScimPatchDialect.Okta)]
    [InlineData("OKTA", ScimPatchDialect.Okta)]
    [InlineData(" Okta ", ScimPatchDialect.Okta)]
    [InlineData("GoogleWorkspace", ScimPatchDialect.Auto)]
    [InlineData("googleworkspace", ScimPatchDialect.Auto)]
    [InlineData("Google", ScimPatchDialect.Auto)]
    [InlineData("generic", ScimPatchDialect.Auto)]
    [InlineData("  Generic  ", ScimPatchDialect.Auto)]
    public void TryMapProvider_MapsKnownProvidersAndAliases(string provider, ScimPatchDialect expected)
    {
        Assert.True(MinimalScimConfiguration.TryMapProvider(provider, out var dialect));
        Assert.Equal(expected, dialect);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Unknown")]
    [InlineData("Entra")]
    public void TryMapProvider_RejectsUnknownProviders(string? provider)
    {
        Assert.False(MinimalScimConfiguration.TryMapProvider(provider, out var dialect));
        Assert.Equal(ScimPatchDialect.Auto, dialect);
    }

    [Fact]
    public void Validate_AcceptsNonDemoTokenWithNoUrlConfiguration()
    {
        var options = CreateOptions();
        Assert.Null(MinimalScimConfiguration.Validate(options, BuildConfiguration(), out var demoTenantIds));
        Assert.Empty(demoTenantIds);
    }

    [Fact]
    public void Validate_RejectsNullAndEmptyTenants()
    {
        var nullTenants = CreateOptions();
        nullTenants.Tenants = null!;
        Assert.NotNull(MinimalScimConfiguration.Validate(nullTenants, BuildConfiguration(), out _));

        var emptyTenants = CreateOptions();
        emptyTenants.Tenants = [];
        Assert.NotNull(MinimalScimConfiguration.Validate(emptyTenants, BuildConfiguration(), out _));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("/")]
    [InlineData("///")]
    public void Validate_RejectsEmptyBasePath(string basePath)
    {
        var options = CreateOptions(basePath: basePath);
        var error = MinimalScimConfiguration.Validate(options, BuildConfiguration(), out _);
        Assert.Equal("BasePath must not be empty.", error);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Validate_RejectsEmptyDatabasePath(string databasePath)
    {
        var options = CreateOptions(databasePath: databasePath);
        var error = MinimalScimConfiguration.Validate(options, BuildConfiguration(), out _);
        Assert.Equal("DatabasePath must not be empty.", error);
    }

    [Fact]
    public void Validate_RejectsNullTenantEntry()
    {
        var options = CreateOptions();
        options.Tenants.Add(null!);
        Assert.NotNull(MinimalScimConfiguration.Validate(options, BuildConfiguration(), out _));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Validate_RejectsEmptyTenantId(string tenantId)
    {
        var options = CreateOptions(id: tenantId);
        var error = MinimalScimConfiguration.Validate(options, BuildConfiguration(), out _);
        Assert.Contains("non-empty Id", error);
    }

    [Fact]
    public void Validate_RejectsTooLongTenantId()
    {
        var options = CreateOptions(id: new string('a', 129));
        var error = MinimalScimConfiguration.Validate(options, BuildConfiguration(), out _);
        Assert.Contains("exceeds 128", error);
    }

    [Fact]
    public void Validate_RejectsDuplicateTenantIdsIncludingAfterTrim()
    {
        var options = CreateOptions();
        options.Tenants.Add(new MinimalScimTenant
        {
            Id = " entra-local ",
            Provider = "Okta",
            Tokens = ["another-valid-token-0001"],
        });

        var error = MinimalScimConfiguration.Validate(options, BuildConfiguration(), out _);
        Assert.Contains("Duplicate tenant Id", error);
    }

    [Fact]
    public void Validate_RejectsUnknownProvider()
    {
        var options = CreateOptions(provider: "Unknown");
        var error = MinimalScimConfiguration.Validate(options, BuildConfiguration(), out _);
        Assert.Contains("unrecognized Provider", error);
    }

    [Fact]
    public void Validate_RejectsMissingTokenList()
    {
        var options = CreateOptions();
        options.Tenants[0].Tokens = [];
        Assert.NotNull(MinimalScimConfiguration.Validate(options, BuildConfiguration(), out _));

        options.Tenants[0].Tokens = null!;
        Assert.NotNull(MinimalScimConfiguration.Validate(options, BuildConfiguration(), out _));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("short")]
    [InlineData("0123456789abcde")]
    [InlineData("               a")]
    public void Validate_RejectsEmptyWhitespaceOrShortTokens(string token)
    {
        var options = CreateOptions(token: token);
        var error = MinimalScimConfiguration.Validate(options, BuildConfiguration(), out _);
        Assert.Contains("shorter than 16", error);
    }

    [Fact]
    public void Validate_RejectsDuplicateTokensAcrossTenantsAndAfterTrim()
    {
        var options = CreateOptions(token: ValidToken);
        options.Tenants.Add(new MinimalScimTenant
        {
            Id = "okta-local",
            Provider = "Okta",
            Tokens = ["  " + ValidToken + "  "],
        });

        var error = MinimalScimConfiguration.Validate(options, BuildConfiguration(), out _);
        Assert.Contains("more than one tenant", error);
    }

    [Fact]
    public void Validate_TrimsStoredTenantIdAndTokens()
    {
        var options = new MinimalScimOptions
        {
            BasePath = "/scim/v2",
            DatabasePath = "data/scimkit-minimal.db",
            TrustForwardedHeaders = false,
            Tenants =
            [
                new MinimalScimTenant
                {
                    Id = "  entra-local  ",
                    Provider = " EntraId ",
                    Tokens = ["  " + ValidToken + "  "],
                },
            ],
        };

        Assert.Null(MinimalScimConfiguration.Validate(options, BuildConfiguration(), out var demoTenantIds));
        Assert.Empty(demoTenantIds);
        Assert.Equal("entra-local", options.Tenants[0].Id);
        Assert.Equal(ValidToken, Assert.Single(options.Tenants[0].Tokens));
    }

    [Fact]
    public void Validate_DetectsPaddedDemoTokenAndReportsTrimmedTenantId()
    {
        var options = CreateOptions(token: "  " + DemoToken + "  ", id: "  entra-local  ");
        var error = MinimalScimConfiguration.Validate(options, BuildConfiguration(), out var demoTenantIds);
        Assert.NotNull(error);
        Assert.Equal("entra-local", Assert.Single(demoTenantIds));
    }

    [Fact]
    public void Validate_DemoTokenGuard_AllowsShippedLoopbackConfiguration()
    {
        var options = new MinimalScimOptions
        {
            BasePath = "/scim/v2",
            DatabasePath = "data/scimkit-minimal.db",
            TrustForwardedHeaders = false,
            Tenants =
            [
                new MinimalScimTenant { Id = "entra-local", Provider = "EntraId", Tokens = ["demo-entra-token-change-me-0001"] },
                new MinimalScimTenant { Id = "okta-local", Provider = "Okta", Tokens = ["demo-okta-token-change-me-0002"] },
                new MinimalScimTenant { Id = "google-local", Provider = "GoogleWorkspace", Tokens = ["demo-google-token-change-me-0003"] },
            ],
        };

        var configuration = BuildConfiguration(("Urls", "http://127.0.0.1:5080"));
        Assert.Null(MinimalScimConfiguration.Validate(options, configuration, out var demoTenantIds));
        Assert.Equal(["entra-local", "okta-local", "google-local"], demoTenantIds);
    }

    [Theory]
    [InlineData("http://localhost:5080", true)]
    [InlineData("http://LOCALHOST:5080", true)]
    [InlineData("https://localhost", true)]
    [InlineData("http://127.0.0.1:5080", true)]
    [InlineData("http://[::1]:5080", true)]
    [InlineData("http://[::1]", true)]
    [InlineData("http://localhost:5080/", true)]
    [InlineData("http://localhost:5080;http://127.0.0.1:5081;https://[::1]:5082", true)]
    [InlineData("http://user:pass@localhost:5080", true)]
    [InlineData("http://0.0.0.0:5080", false)]
    [InlineData("http://+:5080", false)]
    [InlineData("http://*:5080", false)]
    [InlineData("http://192.168.1.10:5080", false)]
    [InlineData("https://example.com", false)]
    [InlineData("http://localhost:5080;http://0.0.0.0:5081", false)]
    [InlineData("http://localhost:5080;http://+:5081", false)]
    [InlineData("http://localhost:5080;", false)]
    [InlineData(";http://localhost:5080", false)]
    [InlineData("http://localhost:5080;;http://127.0.0.1:5081", false)]
    [InlineData("localhost:5080", false)]
    [InlineData("http://", false)]
    [InlineData("http://localhost@0.0.0.0:5080", false)]
    public void Validate_DemoTokenGuard_EvaluatesLoopbackUrls(string urls, bool expectedValid)
    {
        var options = CreateOptions(token: DemoToken);
        var error = MinimalScimConfiguration.Validate(options, LoopbackConfiguration(urls), out var demoTenantIds);
        if (expectedValid)
        {
            Assert.Null(error);
            Assert.Equal(["entra-local"], demoTenantIds);
        }
        else
        {
            Assert.NotNull(error);
            Assert.Contains("demo", error);
        }
    }

    [Fact]
    public void Validate_DemoTokenGuard_AcceptsAspNetCoreUrlsLoopback()
    {
        var options = CreateOptions(token: DemoToken);
        var configuration = BuildConfiguration(("ASPNETCORE_URLS", "http://[::1]:5080"));
        Assert.Null(MinimalScimConfiguration.Validate(options, configuration, out _));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(";")]
    [InlineData(" ; ")]
    public void Validate_DemoTokenGuard_RejectsMissingExplicitUrl(string? urls)
    {
        var options = CreateOptions(token: DemoToken);
        var configuration = BuildConfiguration(("urls", urls));
        var error = MinimalScimConfiguration.Validate(options, configuration, out _);
        Assert.NotNull(error);
        Assert.Contains("demo", error);
    }

    [Fact]
    public void Validate_DemoTokenGuard_RejectsTrustForwardedHeaders()
    {
        var options = CreateOptions(token: DemoToken, trustForwardedHeaders: true);
        var error = MinimalScimConfiguration.Validate(options, LoopbackConfiguration(), out _);
        Assert.NotNull(error);
        Assert.Contains("demo", error);
    }

    [Fact]
    public void Validate_DemoTokenGuard_RejectsAnyKestrelEndpointConfiguration()
    {
        var options = CreateOptions(token: DemoToken);

        var withLoopbackEndpoint = BuildConfiguration(
            ("urls", "http://127.0.0.1:5080"),
            ("Kestrel:Endpoints:Http:Url", "http://127.0.0.1:5080"));
        Assert.NotNull(MinimalScimConfiguration.Validate(options, withLoopbackEndpoint, out _));

        var withAnyBindEndpoint = BuildConfiguration(
            ("urls", "http://127.0.0.1:5080"),
            ("Kestrel:Endpoints:Http:Url", "http://0.0.0.0:5080"));
        Assert.NotNull(MinimalScimConfiguration.Validate(options, withAnyBindEndpoint, out _));

        var withEmptyEndpointValue = BuildConfiguration(
            ("urls", "http://127.0.0.1:5080"),
            ("Kestrel:Endpoints:Http:Url", " "));
        Assert.NotNull(MinimalScimConfiguration.Validate(options, withEmptyEndpointValue, out _));

        var withSectionValue = BuildConfiguration(
            ("urls", "http://127.0.0.1:5080"),
            ("Kestrel:Endpoints", "http://localhost:5080"));
        Assert.NotNull(MinimalScimConfiguration.Validate(options, withSectionValue, out _));
    }

    [Theory]
    [InlineData("HTTP_PORTS")]
    [InlineData("HTTPS_PORTS")]
    [InlineData("ASPNETCORE_HTTP_PORTS")]
    [InlineData("ASPNETCORE_HTTPS_PORTS")]
    public void Validate_DemoTokenGuard_RejectsPortEnvironmentSettings(string key)
    {
        var options = CreateOptions(token: DemoToken);
        var configuration = BuildConfiguration(
            ("urls", "http://127.0.0.1:5080"),
            (key, "5080"));
        var error = MinimalScimConfiguration.Validate(options, configuration, out _);
        Assert.NotNull(error);
        Assert.Contains("demo", error);
    }

    [Fact]
    public void Validate_DemoTokenGuard_AllowsWhitespacePortSettings()
    {
        var options = CreateOptions(token: DemoToken);
        var configuration = BuildConfiguration(
            ("urls", "http://127.0.0.1:5080"),
            ("HTTP_PORTS", "   "),
            ("ASPNETCORE_HTTPS_PORTS", "  "));
        Assert.Null(MinimalScimConfiguration.Validate(options, configuration, out _));
    }

    [Theory]
    [InlineData("DEMO-UPPERCASE-TOKEN-0001")]
    [InlineData("SOME-CHANGE-ME-TOKEN-0001")]
    public void Validate_DemoTokenGuard_DetectsDemoTokensCaseInsensitively(string token)
    {
        var options = CreateOptions(token: token);
        var error = MinimalScimConfiguration.Validate(options, BuildConfiguration(("urls", "http://0.0.0.0:5080")), out var demoTenantIds);
        Assert.NotNull(error);
        Assert.Equal(["entra-local"], demoTenantIds);
    }

    [Fact]
    public void Validate_NonDemoTokensAreExemptFromUrlGuards()
    {
        var options = CreateOptions(token: ValidToken, trustForwardedHeaders: true);
        var configuration = BuildConfiguration(
            ("urls", "http://0.0.0.0:5080"),
            ("Kestrel:Endpoints:Http:Url", "http://0.0.0.0:5080"),
            ("HTTP_PORTS", "5080"),
            ("ASPNETCORE_HTTPS_PORTS", "5443"));
        Assert.Null(MinimalScimConfiguration.Validate(options, configuration, out var demoTenantIds));
        Assert.Empty(demoTenantIds);
    }

    [Fact]
    public async Task ReadyAsync_Returns200WhenDatabaseIsReachable()
    {
        var tempDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "scimkit-minimal-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var databasePath = System.IO.Path.Combine(tempDir, "ready.db");
            var connectionString = new SqliteConnectionStringBuilder
            {
                DataSource = databasePath,
                ForeignKeys = true,
                Pooling = false,
                DefaultTimeout = 5,
            }.ToString();
            var dbOptions = new DbContextOptionsBuilder<ScimDbContext>()
                .UseSqlite(connectionString)
                .AddInterceptors(new SqliteBusyTimeoutInterceptor())
                .Options;

            await using var db = new ScimDbContext(dbOptions);
            await db.Database.EnsureCreatedAsync();

            var result = await MinimalScimEndpoints.ReadyAsync(db, CancellationToken.None);
            var (statusCode, body) = await ExecuteResultAsync(result);
            Assert.Equal(StatusCodes.Status200OK, statusCode);
            Assert.Equal("ready", body);
        }
        finally
        {
            DeleteDirectoryBestEffort(tempDir);
        }
    }

    [Fact]
    public async Task ReadyAsync_Returns503WhenDatabaseCannotBeOpened()
    {
        var tempDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "scimkit-minimal-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var missingDirectory = System.IO.Path.Combine(tempDir, "missing-directory");
            var databasePath = System.IO.Path.Combine(missingDirectory, "not-ready.db");
            var connectionString = new SqliteConnectionStringBuilder
            {
                DataSource = databasePath,
                Pooling = false,
            }.ToString();
            var dbOptions = new DbContextOptionsBuilder<ScimDbContext>()
                .UseSqlite(connectionString)
                .Options;

            await using var db = new ScimDbContext(dbOptions);
            var result = await MinimalScimEndpoints.ReadyAsync(db, CancellationToken.None);
            var (statusCode, body) = await ExecuteResultAsync(result);
            Assert.Equal(StatusCodes.Status503ServiceUnavailable, statusCode);
            Assert.Equal("not ready", body);
        }
        finally
        {
            DeleteDirectoryBestEffort(tempDir);
        }
    }

    [Fact]
    public async Task SqliteBusyTimeoutInterceptor_AppliesBusyTimeoutToOpenedConnection()
    {
        var tempDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "scimkit-minimal-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var databasePath = System.IO.Path.Combine(tempDir, "busy.db");
            var connectionString = new SqliteConnectionStringBuilder
            {
                DataSource = databasePath,
                Pooling = false,
                DefaultTimeout = 5,
            }.ToString();
            var dbOptions = new DbContextOptionsBuilder<ScimDbContext>()
                .UseSqlite(connectionString)
                .AddInterceptors(new SqliteBusyTimeoutInterceptor())
                .Options;

            await using var db = new ScimDbContext(dbOptions);
            await db.Database.OpenConnectionAsync();
            try
            {
                var connection = db.Database.GetDbConnection();
                await using var command = connection.CreateCommand();
                command.CommandText = "PRAGMA busy_timeout;";
                var value = await command.ExecuteScalarAsync();
                Assert.Equal(5000L, Convert.ToInt64(value));
            }
            finally
            {
                await db.Database.CloseConnectionAsync();
            }
        }
        finally
        {
            DeleteDirectoryBestEffort(tempDir);
        }
    }

    private static async Task<(int StatusCode, string Body)> ExecuteResultAsync(IResult result)
    {
        using var services = new ServiceCollection().AddLogging().BuildServiceProvider();
        var context = new DefaultHttpContext { RequestServices = services };
        var body = new MemoryStream();
        context.Response.Body = body;
        await result.ExecuteAsync(context);
        body.Position = 0;
        using var reader = new StreamReader(body, Encoding.UTF8);
        return (context.Response.StatusCode, await reader.ReadToEndAsync());
    }

    private static void DeleteDirectoryBestEffort(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
