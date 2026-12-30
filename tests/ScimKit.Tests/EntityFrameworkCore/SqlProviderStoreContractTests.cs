using ScimKit;
using ScimKit.EntityFrameworkCore;
using ScimKit.Tests.Stores;
using Xunit;

namespace ScimKit.Tests.EntityFrameworkCore;

public sealed class SqlServerStoreContractTests : StoreContractTests
{
    private readonly SqlProviderTestDatabase _database = new(SqlTestProvider.SqlServer);

    public override async Task InitializeAsync()
    {
        Skip.IfNot(_database.IsConfigured, "SCIMKIT_TEST_SQLSERVER not configured");
        await _database.ResetAsync();
    }

    protected override IScimUserStore Users => new ScimEfCoreUserStore<ScimDbContext>(_database.CreateContext(), Time);

    protected override IScimGroupStore Groups => new ScimEfCoreGroupStore<ScimDbContext>(_database.CreateContext(), Time);
}

public sealed class PostgreSqlStoreContractTests : StoreContractTests
{
    private readonly SqlProviderTestDatabase _database = new(SqlTestProvider.PostgreSql);

    public override async Task InitializeAsync()
    {
        Skip.IfNot(_database.IsConfigured, "SCIMKIT_TEST_POSTGRES not configured");
        await _database.ResetAsync();
    }

    protected override IScimUserStore Users => new ScimEfCoreUserStore<ScimDbContext>(_database.CreateContext(), Time);

    protected override IScimGroupStore Groups => new ScimEfCoreGroupStore<ScimDbContext>(_database.CreateContext(), Time);
}
