using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using ScimKit.EntityFrameworkCore;
using ScimKit.Tests.TestSupport;

namespace ScimKit.Tests.EntityFrameworkCore;

internal sealed class SqliteScimTestDatabase : IAsyncDisposable
{
    private readonly string _connectionString;
    private readonly SqliteConnection _keepAlive;

    public SqliteScimTestDatabase()
    {
        _connectionString = $"Data Source=file:scim-{Guid.NewGuid():N}?mode=memory&cache=shared";
        _keepAlive = new SqliteConnection(_connectionString);
        _keepAlive.Open();
        using var context = CreateContext();
        context.Database.EnsureCreated();
    }

    public ManualTimeProvider Time { get; } = new(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));

    public string ConnectionString => _connectionString;

    public ScimDbContext CreateContext(Action<string>? log = null)
    {
        var builder = new DbContextOptionsBuilder<ScimDbContext>().UseSqlite(_connectionString);
        if (log is not null)
        {
            builder.LogTo(log);
        }

        return new ScimDbContext(builder.Options);
    }

    public async ValueTask DisposeAsync()
    {
        await _keepAlive.DisposeAsync();
        SqliteConnection.ClearAllPools();
    }
}
