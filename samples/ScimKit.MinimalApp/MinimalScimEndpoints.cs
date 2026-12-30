using Microsoft.AspNetCore.Http;
using ScimKit.EntityFrameworkCore;

namespace ScimKit.MinimalApp;

public static class MinimalScimEndpoints
{
    public static async Task<IResult> ReadyAsync(ScimDbContext db, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(db);
        try
        {
            return await db.Database.CanConnectAsync(cancellationToken).ConfigureAwait(false)
                ? Results.Text("ready")
                : Results.Text("not ready", statusCode: StatusCodes.Status503ServiceUnavailable);
        }
        catch (Exception)
        {
            return Results.Text("not ready", statusCode: StatusCodes.Status503ServiceUnavailable);
        }
    }
}
