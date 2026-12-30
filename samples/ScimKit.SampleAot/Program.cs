using ScimKit.AspNetCore;
using ScimKit.Testing;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddScimKit(options =>
{
    options.AddTenant("demo", "demo-token-0123456789");
});

// In-memory store keeps the sample self-contained; production apps use AddScimKitEntityFrameworkCore<TContext>().
builder.Services.AddScimKitInMemoryStores();

var app = builder.Build();

app.MapGet("/healthz", static () => Results.Text("ok"));
app.MapScimKit();

app.Run();

public partial class Program;
