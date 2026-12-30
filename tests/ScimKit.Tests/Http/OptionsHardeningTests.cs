using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using ScimKit.AspNetCore;
using ScimKit.Testing;
using Xunit;

namespace ScimKit.Tests.Http;

public sealed class OptionsHardeningTests
{
    [Fact]
    public async Task AddTenant_TrimsTokensAndUsesNormalizedValueForUniqueness()
    {
        var options = new ScimKitOptions();
        options.AddTenant("trimmed", "  token-trim-1234567890  ");

        var validator = new ConfiguredTenantTokenValidator(Options.Create(options));
        Assert.Equal("trimmed", (await validator.ValidateAsync("token-trim-1234567890"))!.Id);
        Assert.Null(await validator.ValidateAsync("  token-trim-1234567890  "));

        var duplicate = Assert.Throws<ArgumentException>(() => options.AddTenant("duplicate", " token-trim-1234567890 "));
        Assert.Equal("tokens", duplicate.ParamName);
    }

    [Fact]
    public void MapScimKit_WithPattern_DoesNotMutateSharedOptionsBasePath()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Services.AddScimKit(options => options.AddTenant("tenant", "token-map-1234567890"));
        builder.Services.AddScimKitInMemoryStores();

        using var app = builder.Build();
        var options = app.Services.GetRequiredService<ScimKitOptions>();
        var before = options.BasePath;

        app.MapScimKit("/custom/scim");

        Assert.Equal(before, options.BasePath);
        Assert.Equal("/scim/v2", options.BasePath);
    }
}
