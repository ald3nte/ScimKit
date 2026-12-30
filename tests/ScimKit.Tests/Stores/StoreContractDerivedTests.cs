using ScimKit;
using ScimKit.EntityFrameworkCore;
using ScimKit.Testing;
using ScimKit.Tests.EntityFrameworkCore;

namespace ScimKit.Tests.Stores;

public sealed class InMemoryStoreContractTests : StoreContractTests
{
    private readonly InMemoryScimStore _store;

    public InMemoryStoreContractTests()
    {
        _store = new InMemoryScimStore(Time);
    }

    protected override IScimUserStore Users => _store;

    protected override IScimGroupStore Groups => _store;
}

public sealed class EfStoreContractTests : StoreContractTests
{
    private readonly SqliteScimTestDatabase _database = new();

    protected override IScimUserStore Users => new ScimEfCoreUserStore<ScimDbContext>(_database.CreateContext(), Time);

    protected override IScimGroupStore Groups => new ScimEfCoreGroupStore<ScimDbContext>(_database.CreateContext(), Time);

    public override async Task DisposeAsync()
    {
        await _database.DisposeAsync();
    }
}
