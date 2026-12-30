using System.Text.Json;
using ScimKit.Testing;
using Xunit;

namespace ScimKit.Tests.Http;

public abstract class HttpTestBase : IAsyncLifetime
{
    protected ScimTestServer Server { get; private set; } = null!;
    protected ScimTestClient Client { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        Server = await CreateServerAsync();
        Client = Server.CreateClient();
    }

    public async Task DisposeAsync()
    {
        await Server.DisposeAsync();
    }

    protected virtual Task<ScimTestServer> CreateServerAsync() => ScimTestServer.CreateAsync();

    protected static JsonElement Json(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    protected static ScimPatchOperation Op(string op, string? path = null, string? json = null)
    {
        var operation = new ScimPatchOperation { Op = op, Path = path };
        if (json is not null)
        {
            operation.Value = Json(json);
        }

        return operation;
    }
}
