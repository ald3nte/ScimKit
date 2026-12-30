using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ScimKit;
using ScimKit.AspNetCore;
using ScimKit.Testing;
using Xunit;

namespace ScimKit.Tests.Http;

public sealed class TelemetryPiiTests
{
    private static readonly string[] SensitiveValues =
    [
        "alice@example.com",
        "alice",
        "Alice Secret",
        "super-secret-password",
        ScimTestServer.DefaultToken,
        "userName eq",
        "Secret Title",
        "Changed Secret Title",
    ];

    [Fact]
    public async Task LogsActivitiesAndMetrics_DoNotContainPiiTokensFiltersOrBodies()
    {
        var logProvider = new CapturingLoggerProvider();
        await using var server = await ScimTestServer.CreateAsync(configureServices: services =>
            services.AddSingleton<ILoggerProvider>(logProvider));

        var activities = new ConcurrentQueue<Activity>();
        using var activityListener = new ActivityListener
        {
            ShouldListenTo = static source => source.Name == ScimTelemetry.SourceName,
            Sample = static (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = activity => activities.Enqueue(activity),
        };
        ActivitySource.AddActivityListener(activityListener);

        var measurements = new ConcurrentQueue<(string Instrument, string Tags)>();
        using var meterListener = new MeterListener();
        meterListener.InstrumentPublished = (instrument, listener) =>
        {
            if (instrument.Meter.Name == ScimTelemetry.SourceName)
            {
                listener.EnableMeasurementEvents(instrument);
            }
        };
        meterListener.SetMeasurementEventCallback<long>((instrument, _, tags, _) => measurements.Enqueue((instrument.Name, FormatTags(tags))));
        meterListener.SetMeasurementEventCallback<double>((instrument, _, tags, _) => measurements.Enqueue((instrument.Name, FormatTags(tags))));
        meterListener.SetMeasurementEventCallback<int>((instrument, _, tags, _) => measurements.Enqueue((instrument.Name, FormatTags(tags))));
        meterListener.Start();

        var client = server.CreateClient();
        var created = await client.CreateUserAsync(new ScimUser
        {
            UserName = "alice@example.com",
            DisplayName = "Alice Secret",
            Title = "Secret Title",
            Password = "super-secret-password",
        });
        Assert.Equal(201, created.StatusCode);
        var userId = created.Resource!.Id!;

        var list = await client.ListUsersAsync(ScimTestClient.BuildQuery(filter: "userName eq \"alice@example.com\""));
        Assert.Equal(200, list.StatusCode);

        var patch = await client.PatchUserAsync(userId, [new ScimPatchOperation
        {
            Op = "replace",
            Path = "title",
            Value = System.Text.Json.JsonDocument.Parse("\"Changed Secret Title\"").RootElement.Clone(),
        }]);
        Assert.Equal(200, patch.StatusCode);

        // Library logs
        var libraryLogs = logProvider.Entries.Where(static entry => entry.Category.StartsWith("ScimKit", StringComparison.Ordinal)).ToList();
        Assert.NotEmpty(libraryLogs);
        var allLogText = string.Join('\n', logProvider.Entries.Select(static entry => $"{entry.Category}: {entry.Message}"));
        AssertNoSensitiveData(allLogText);
        Assert.Contains(ScimTelemetry.HashTenant(ScimTestServer.DefaultTenantId), allLogText, StringComparison.Ordinal);
        Assert.Contains(libraryLogs, entry => entry.Message.Contains("responded 201", StringComparison.Ordinal));

        // Activities
        Assert.True(activities.Count >= 3, $"Expected at least 3 activities, got {activities.Count}.");
        var allowedTags = new HashSet<string>(StringComparer.Ordinal)
        {
            "scim.operation",
            "scim.resource.type",
            "scim.tenant.hash",
            "http.response.status_code",
            "scim.filter.complexity",
            "scim.patch.operation_count",
        };
        foreach (var activity in activities)
        {
            AssertNoSensitiveData(activity.DisplayName ?? string.Empty);
            Assert.All(activity.TagObjects, tag => Assert.Contains(tag.Key, allowedTags));
            Assert.Equal(ScimTelemetry.HashTenant(ScimTestServer.DefaultTenantId), activity.GetTagItem("scim.tenant.hash")?.ToString());
            foreach (var tag in activity.TagObjects)
            {
                AssertNoSensitiveData(tag.Value?.ToString() ?? string.Empty);
            }
        }

        Assert.Contains(activities, activity => activity.GetTagItem("scim.operation") as string == "POST" && activity.GetTagItem("http.response.status_code") as int? == 201);
        Assert.Contains(activities, activity => activity.GetTagItem("scim.operation") as string == "PATCH" && activity.GetTagItem("http.response.status_code") as int? == 200);

        // Metrics
        var allowedInstruments = new HashSet<string>(StringComparer.Ordinal)
        {
            "scim.requests",
            "scim.request.duration",
            "scim.filter.complexity",
            "scim.patch.operations",
        };
        Assert.NotEmpty(measurements);
        foreach (var (instrument, tags) in measurements)
        {
            Assert.Contains(instrument, allowedInstruments);
            AssertNoSensitiveData(tags);
        }

        Assert.True(measurements.Count(static measurement => measurement.Instrument == "scim.requests") >= 3);
        Assert.Contains(measurements, static measurement => measurement.Instrument == "scim.filter.complexity");
        Assert.Contains(measurements, static measurement => measurement.Instrument == "scim.patch.operations");
        Assert.Contains(activities, static activity => activity.GetTagItem("scim.filter.complexity") is int);
        Assert.Contains(activities, static activity => activity.GetTagItem("scim.patch.operation_count") is int);
        Assert.Contains(measurements, static measurement =>
            measurement.Instrument == "scim.requests"
            && measurement.Tags.Contains("scim.tenant.hash=" + ScimTelemetry.HashTenant(ScimTestServer.DefaultTenantId), StringComparison.Ordinal));
        Assert.DoesNotContain(userId, allLogText, StringComparison.Ordinal);
        Assert.DoesNotContain(measurements, static measurement => measurement.Tags.Contains(ScimTestServer.DefaultTenantId, StringComparison.Ordinal));
    }

    [Fact]
    public async Task TelemetryCanBeDisabled()
    {
        await using var server = await ScimTestServer.CreateAsync(options => options.TelemetryEnabled = false);
        var activities = new ConcurrentQueue<Activity>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = static source => source.Name == ScimTelemetry.SourceName,
            Sample = static (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = activity => activities.Enqueue(activity),
        };
        ActivitySource.AddActivityListener(listener);

        var client = server.CreateClient();
        await client.ListUsersAsync();
        Assert.Empty(activities);
    }

    [Fact]
    public async Task UnhandledStoreException_ReturnsGeneric500_AndLogsNoExceptionMessage()
    {
        var logProvider = new CapturingLoggerProvider();
        await using var server = await ScimTestServer.CreateAsync(configureServices: services =>
        {
            services.AddSingleton<ILoggerProvider>(logProvider);
            services.AddSingleton<IScimUserStore>(new ThrowingUserStore());
        });
        var client = server.CreateClient();

        var response = await client.ListUsersAsync();
        Assert.Equal(500, response.StatusCode);
        Assert.Equal("500", response.Error?.Status);
        Assert.Equal("An internal error occurred.", response.Error?.Detail);
        AssertNoSensitiveData(response.RawBody ?? string.Empty);
        Assert.DoesNotContain("sensitive-db-error", response.RawBody ?? string.Empty, StringComparison.OrdinalIgnoreCase);

        var logs = string.Join('\n', logProvider.Entries.Select(static entry => entry.Message));
        Assert.DoesNotContain("sensitive-db-error", logs, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("alice@example.com", logs, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("InvalidOperationException", logs, StringComparison.Ordinal);
    }

    private static void AssertNoSensitiveData(string text)
    {
        foreach (var sensitive in SensitiveValues)
        {
            Assert.DoesNotContain(sensitive, text, StringComparison.OrdinalIgnoreCase);
        }
    }

    private static string FormatTags(ReadOnlySpan<KeyValuePair<string, object?>> tags)
    {
        var parts = new List<string>();
        foreach (var tag in tags)
        {
            parts.Add($"{tag.Key}={tag.Value}");
        }

        return string.Join(';', parts);
    }

    private sealed class CapturingLoggerProvider : ILoggerProvider
    {
        public ConcurrentQueue<(string Category, string Message, LogLevel Level)> Entries { get; } = new();

        public ILogger CreateLogger(string categoryName) => new CapturingLogger(categoryName, Entries);

        public void Dispose()
        {
        }

        private sealed class CapturingLogger : ILogger
        {
            private readonly string _category;
            private readonly ConcurrentQueue<(string Category, string Message, LogLevel Level)> _entries;

            public CapturingLogger(string category, ConcurrentQueue<(string Category, string Message, LogLevel Level)> entries)
            {
                _category = category;
                _entries = entries;
            }

            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Debug;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                if (IsEnabled(logLevel))
                {
                    _entries.Enqueue((_category, formatter(state, exception), logLevel));
                }
            }
        }
    }

    private sealed class ThrowingUserStore : IScimUserStore
    {
        public Task<ScimUser?> GetAsync(ScimTenantContext tenant, string id, CancellationToken ct = default) =>
            throw new InvalidOperationException("sensitive-db-error for alice@example.com");

        public Task<ScimUser?> FindByUserNameAsync(ScimTenantContext tenant, string userName, CancellationToken ct = default) =>
            throw new InvalidOperationException("sensitive-db-error for alice@example.com");

        public Task<ScimPage<ScimUser>> QueryAsync(ScimTenantContext tenant, ScimQuery query, CancellationToken ct = default) =>
            throw new InvalidOperationException("sensitive-db-error for alice@example.com");

        public Task<ScimUser> CreateAsync(ScimTenantContext tenant, ScimUser user, CancellationToken ct = default) =>
            throw new InvalidOperationException("sensitive-db-error for alice@example.com");

        public Task<ScimUser> ReplaceAsync(ScimTenantContext tenant, string id, ScimUser replacement, ScimVersionPrecondition precondition, CancellationToken ct = default) =>
            throw new InvalidOperationException("sensitive-db-error for alice@example.com");

        public Task<bool> DeleteAsync(ScimTenantContext tenant, string id, ScimVersionPrecondition precondition, CancellationToken ct = default) =>
            throw new InvalidOperationException("sensitive-db-error for alice@example.com");
    }
}
