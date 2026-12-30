using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;

namespace ScimKit.AspNetCore;

/// <summary>
/// OpenTelemetry-compatible ActivitySource/Meter for ScimKit. Tags contain no PII, tokens, filters, request bodies or resource IDs.
/// Tenant identifiers are pseudonymized with a truncated SHA-256 hash.
/// </summary>
public sealed class ScimTelemetry
{
    public const string SourceName = "ScimKit";

    internal static readonly ActivitySource Source = new(SourceName);
    private readonly IOptions<ScimKitOptions>? _options;

    public ScimTelemetry(IOptions<ScimKitOptions>? options = null)
    {
        _options = options;
    }

    public ScimTelemetryScope StartRequest(string method, string resourceType, string? tenantId)
    {
        if (_options?.Value.TelemetryEnabled == false)
        {
            return new ScimTelemetryScope(null, method, resourceType, tenantId, enabled: false);
        }

        var activity = Source.StartActivity($"SCIM {method} {resourceType}", ActivityKind.Server);
        activity?.SetTag("scim.operation", method);
        activity?.SetTag("scim.resource.type", resourceType);
        activity?.SetTag("scim.tenant.hash", HashTenant(tenantId));
        return new ScimTelemetryScope(activity, method, resourceType, tenantId, enabled: true);
    }

    public static string HashTenant(string? tenantId)
    {
        if (string.IsNullOrEmpty(tenantId))
        {
            return "anonymous";
        }

        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(tenantId));
        return Convert.ToHexString(hash.AsSpan(0, 6)).ToLowerInvariant();
    }
}

internal static class ScimTelemetryInstruments
{
    private static readonly Meter Meter = new(ScimTelemetry.SourceName);

    public static readonly Counter<long> Requests = Meter.CreateCounter<long>("scim.requests", "requests", "Number of SCIM HTTP requests.");
    public static readonly Histogram<double> Duration = Meter.CreateHistogram<double>("scim.request.duration", "ms", "Duration of SCIM HTTP requests.");
    public static readonly Histogram<int> FilterComplexity = Meter.CreateHistogram<int>("scim.filter.complexity", "nodes", "Number of parsed filter AST nodes (optional).");
    public static readonly Histogram<int> PatchOperations = Meter.CreateHistogram<int>("scim.patch.operations", "operations", "Number of PATCH operations (optional).");
}

public sealed class ScimTelemetryScope : IDisposable
{
    internal const string HttpContextKey = "ScimKit.TelemetryScope";

    private readonly Activity? _activity;
    private readonly string _method;
    private readonly string _resourceType;
    private readonly bool _enabled;
    private readonly string _tenantHash;
    private readonly long _startedAt;
    private int _statusCode = 500;
    private int? _filterNodes;
    private int? _patchOperationCount;
    private bool _disposed;

    internal ScimTelemetryScope(Activity? activity, string method, string resourceType, string? tenantId, bool enabled)
    {
        _activity = activity;
        _method = method;
        _resourceType = resourceType;
        _enabled = enabled;
        _tenantHash = ScimTelemetry.HashTenant(tenantId);
        _startedAt = Stopwatch.GetTimestamp();
    }

    public void SetStatusCode(int statusCode)
    {
        _statusCode = statusCode;
        _activity?.SetTag("http.response.status_code", statusCode);
    }

    public void SetFilterComplexity(int nodes)
    {
        _filterNodes = nodes;
        _activity?.SetTag("scim.filter.complexity", nodes);
    }

    public void SetPatchOperationCount(int count)
    {
        _patchOperationCount = count;
        _activity?.SetTag("scim.patch.operation_count", count);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (!_enabled)
        {
            return;
        }

        var elapsedMs = Stopwatch.GetElapsedTime(_startedAt).TotalMilliseconds;
        var tags = new TagList
        {
            { "scim.operation", _method },
            { "scim.resource.type", _resourceType },
            { "http.response.status_code", _statusCode },
            { "scim.tenant.hash", _tenantHash },
        };

        ScimTelemetryInstruments.Requests.Add(1, tags);
        ScimTelemetryInstruments.Duration.Record(elapsedMs, tags);
        var tenantTag = new KeyValuePair<string, object?>("scim.tenant.hash", _tenantHash);
        if (_filterNodes.HasValue)
        {
            ScimTelemetryInstruments.FilterComplexity.Record(_filterNodes.Value, tenantTag);
        }

        if (_patchOperationCount.HasValue)
        {
            ScimTelemetryInstruments.PatchOperations.Record(_patchOperationCount.Value, tenantTag);
        }

        _activity?.Dispose();
    }
}
