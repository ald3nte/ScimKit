using Microsoft.EntityFrameworkCore;
using ScimKit.EntityFrameworkCore;
using ScimKit.Tests.TestSupport;

namespace ScimKit.Tests.EntityFrameworkCore;

internal enum SqlTestProvider
{
    SqlServer,
    PostgreSql
}

internal sealed class SqlProviderTestDatabase
{
    private readonly string? _connectionString;

    public SqlProviderTestDatabase(SqlTestProvider provider)
    {
        Provider = provider;
        _connectionString = provider switch
        {
            SqlTestProvider.SqlServer => Environment.GetEnvironmentVariable("SCIMKIT_TEST_SQLSERVER"),
            SqlTestProvider.PostgreSql => Environment.GetEnvironmentVariable("SCIMKIT_TEST_POSTGRES"),
            _ => null
        };
    }

    public SqlTestProvider Provider { get; }

    public bool IsConfigured => !string.IsNullOrWhiteSpace(_connectionString);

    public string ProviderName => Provider == SqlTestProvider.SqlServer ? "SQL Server" : "PostgreSQL";

    public ManualTimeProvider Time { get; } = new(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));

    public ScimDbContext CreateContext(Action<string>? log = null)
    {
        if (!IsConfigured)
        {
            throw new InvalidOperationException($"Test connection string for {ProviderName} is not configured.");
        }

        var builder = new DbContextOptionsBuilder<ScimDbContext>();
        if (Provider == SqlTestProvider.SqlServer)
        {
            builder.UseSqlServer(_connectionString);
        }
        else
        {
            builder.UseNpgsql(_connectionString);
        }

        if (log is not null)
        {
            builder.LogTo(log);
        }

        return new ScimDbContext(builder.Options);
    }

    public async Task ResetAsync()
    {
        if (!IsConfigured)
        {
            return;
        }

        await using var context = CreateContext();
        await context.Database.EnsureCreatedAsync();
        if (Provider == SqlTestProvider.SqlServer)
        {
            await context.Database.ExecuteSqlRawAsync("DELETE FROM [ScimGroupMembers]; DELETE FROM [ScimGroups]; DELETE FROM [ScimUsers];");
        }
        else
        {
            await context.Database.ExecuteSqlRawAsync("TRUNCATE TABLE \"ScimGroupMembers\", \"ScimGroups\", \"ScimUsers\" CASCADE;");
        }
    }
}
