using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;

namespace ScimKit.AspNetCore;

/// <summary>
/// Executes a SCIM endpoint: starts sanitized telemetry, maps all exceptions to RFC 7644 error responses,
/// and never logs request payloads, filters, tokens or PII.
/// </summary>
internal static class ScimRequestExecutor
{
    public static async Task ExecuteAsync(HttpContext http, string resourceType, Func<HttpContext, ScimKitOptions, Task> handler)
    {
        var options = http.RequestServices.GetRequiredService<ScimKitOptions>();
        var telemetry = http.RequestServices.GetRequiredService<ScimTelemetry>();
        var logger = http.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("ScimKit.Requests");
        var tenant = http.TryGetTenant();
        var tenantHash = ScimTelemetry.HashTenant(tenant?.Id);
        using var scope = telemetry.StartRequest(http.Request.Method, resourceType, tenant?.Id);
        http.Items[ScimTelemetryScope.HttpContextKey] = scope;
        try
        {
            await handler(http, options);
            var statusCode = http.Response.StatusCode;
            scope.SetStatusCode(statusCode);
            logger.LogInformation(
                "SCIM {Method} {ResourceType} responded {StatusCode} for tenant hash {TenantHash}.",
                http.Request.Method,
                resourceType,
                statusCode,
                tenantHash);
        }
        catch (ScimException exception)
        {
            scope.SetStatusCode(exception.Status);
            logger.LogWarning(
                "SCIM {Method} {ResourceType} failed with {StatusCode} ({ScimType}) for tenant hash {TenantHash}.",
                http.Request.Method,
                resourceType,
                exception.Status,
                exception.ScimType ?? "none",
                tenantHash);
            await WriteErrorAsync(http, ScimError.FromException(exception));
        }
        catch (JsonException)
        {
            var exception = new ScimInvalidSyntaxException("Request body is not valid JSON or does not match the SCIM schema.");
            scope.SetStatusCode(exception.Status);
            await WriteErrorAsync(http, ScimError.FromException(exception));
        }
        catch (BadHttpRequestException exception)
        {
            var scimException = exception.StatusCode == StatusCodes.Status413PayloadTooLarge
                ? new ScimPayloadTooLargeException()
                : (ScimException)new ScimInvalidSyntaxException("The HTTP request is invalid.");
            scope.SetStatusCode(scimException.Status);
            await WriteErrorAsync(http, ScimError.FromException(scimException));
        }
        catch (OperationCanceledException) when (http.RequestAborted.IsCancellationRequested)
        {
            scope.SetStatusCode(499);
            throw;
        }
        catch (Exception exception)
        {
            scope.SetStatusCode(StatusCodes.Status500InternalServerError);
            logger.LogError(
                "Unhandled {ExceptionType} while processing SCIM {Method} {ResourceType} for tenant hash {TenantHash}.",
                exception.GetType().FullName,
                http.Request.Method,
                resourceType,
                tenantHash);
            await WriteErrorAsync(http, ScimError.Create(StatusCodes.Status500InternalServerError, null, "An internal error occurred."));
        }
        finally
        {
            http.Items.Remove(ScimTelemetryScope.HttpContextKey);
        }
    }

    private static async Task WriteErrorAsync(HttpContext http, ScimError error)
    {
        if (http.Response.HasStarted)
        {
            return;
        }

        await ScimHttpResults.Error(error).ExecuteAsync(http);
    }
}
