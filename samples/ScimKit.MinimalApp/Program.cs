using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using ScimKit.AspNetCore;
using ScimKit.EntityFrameworkCore;
using ScimKit.MinimalApp;

var builder = WebApplication.CreateBuilder(args);

// Keep appsettings.Local.json as an optional local override, but re-add environment
// variables and command-line arguments so precedence stays:
// appsettings.json < appsettings.{env}.json < appsettings.Local.json < environment < command line.
// reloadOnChange is disabled so startup guards and host binding see the same snapshot.
builder.Configuration.AddJsonFile("appsettings.Local.json", optional: true, reloadOnChange: false);
builder.Configuration.AddEnvironmentVariables();
builder.Configuration.AddCommandLine(args);

MinimalScimOptions minimal;
try
{
    minimal = builder.Configuration.GetSection("Scim").Get<MinimalScimOptions>() ?? new MinimalScimOptions();
}
catch (Exception exception) when (exception is InvalidOperationException or FormatException)
{
    Console.Error.WriteLine("Configuration error: the Scim configuration section is invalid.");
    return 1;
}

var configError = MinimalScimConfiguration.Validate(minimal, builder.Configuration, out var demoTenantIds);
if (configError is not null)
{
    Console.Error.WriteLine("Configuration error: " + configError);
    return 1;
}

string databasePath;
try
{
    var configuredPath = minimal.DatabasePath.Trim();
    databasePath = Path.IsPathFullyQualified(configuredPath)
        ? Path.GetFullPath(configuredPath)
        : Path.GetFullPath(configuredPath, builder.Environment.ContentRootPath);
    var databaseDirectory = Path.GetDirectoryName(databasePath);
    if (!string.IsNullOrEmpty(databaseDirectory))
    {
        Directory.CreateDirectory(databaseDirectory);
    }
}
catch (Exception exception) when (exception is ArgumentException or IOException or NotSupportedException or UnauthorizedAccessException)
{
    Console.Error.WriteLine("Configuration error: DatabasePath is invalid or its directory cannot be created.");
    return 1;
}

var connectionString = new SqliteConnectionStringBuilder
{
    DataSource = databasePath,
    ForeignKeys = true,
    DefaultTimeout = 5,
}.ToString();

builder.Services.AddDbContext<ScimDbContext>(options =>
    options.UseSqlite(connectionString).AddInterceptors(new SqliteBusyTimeoutInterceptor()));

if (minimal.TrustForwardedHeaders)
{
    builder.Services.Configure<ForwardedHeadersOptions>(options =>
    {
        options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto | ForwardedHeaders.XForwardedHost;
        options.KnownIPNetworks.Clear();
        options.KnownProxies.Clear();
    });
}

builder.Services.AddScimKit(options =>
{
    options.BasePath = minimal.BasePath;
    foreach (var tenant in minimal.Tenants)
    {
        MinimalScimConfiguration.TryMapProvider(tenant.Provider, out var dialect);
        options.AddTenant(tenant.Id, dialect, tenant.Tokens.ToArray());
    }
});
builder.Services.AddScimKitEntityFrameworkCore<ScimDbContext>();

var app = builder.Build();

if (demoTenantIds.Count > 0)
{
    app.Logger.LogWarning(
        "Demo bearer tokens are in use for tenant(s) {TenantIds}; replace before exposing the app.",
        string.Join(", ", demoTenantIds));
}

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<ScimDbContext>();
    db.Database.EnsureCreated();
    db.Database.OpenConnection();
    try
    {
        var connection = db.Database.GetDbConnection();
        using var journalMode = connection.CreateCommand();
        journalMode.CommandText = "PRAGMA journal_mode=WAL;";
        journalMode.ExecuteNonQuery();
    }
    finally
    {
        db.Database.CloseConnection();
    }
}

if (minimal.TrustForwardedHeaders)
{
    app.UseForwardedHeaders();
}

var displayBasePath = "/" + minimal.BasePath.Trim().Trim('/');
if (displayBasePath == "/")
{
    displayBasePath = string.Empty;
}

app.MapGet("/", () => Results.Json(new
{
    name = "ScimKit.MinimalApp",
    basePath = displayBasePath,
    endpoints = new[]
    {
        "/",
        "/healthz",
        "/readyz",
        displayBasePath + "/Users",
        displayBasePath + "/Groups",
        displayBasePath + "/Schemas",
    },
}));

app.MapGet("/healthz", static () => Results.Text("ok"));

app.MapGet("/readyz", MinimalScimEndpoints.ReadyAsync);

app.MapScimKit();

app.Run();
return 0;
