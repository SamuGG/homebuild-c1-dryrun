using System.Security.Claims;
using System.Security.Cryptography;

using Microsoft.EntityFrameworkCore;

using Npgsql;

namespace HomeBuild.Api.Idempotency;

/// <summary>Endpoint metadata: this POST needs an <c>Idempotency-Key</c>.</summary>
internal sealed class RequiresIdempotencyKey;

internal static class IdempotencyEndpointExtensions
{
    public static TBuilder RequireIdempotencyKey<TBuilder>(this TBuilder builder) where TBuilder : IEndpointConventionBuilder =>
        builder.WithMetadata(new RequiresIdempotencyKey());
}

/// <summary>
/// C8 Lab 3: claim the key before the endpoint runs, store the response after it. Runs after authentication, authorisation
/// and the tenant check, so their answers are never stored. A crash between the endpoint and storing leaves the key in
/// progress (409) until it expires; the business change keeps its own guard. A 5xx (or an exception) releases the claim.
/// </summary>
internal sealed partial class IdempotencyMiddleware(RequestDelegate next, TimeProvider clock, ILogger<IdempotencyMiddleware> logger)
{
    public const string Header = "Idempotency-Key";
    public static readonly TimeSpan Lifetime = TimeSpan.FromHours(24);

    public async Task InvokeAsync(HttpContext context, IdempotencyDbContext db)
    {
        if (context.GetEndpoint()?.Metadata.GetMetadata<RequiresIdempotencyKey>() is null)
        {
            await next(context);
            return;
        }

        if (!Guid.TryParse(context.Request.Headers[Header], out var key) || key == Guid.Empty)
        {
            await Results.Problem($"Send an {Header} header with a UUID, the same one when you retry.", statusCode: StatusCodes.Status400BadRequest).ExecuteAsync(context);
            return;
        }

        var caller = context.User.FindFirstValue("sub") ?? throw new InvalidOperationException("Idempotent endpoints require an authenticated caller.");
        var fingerprint = await FingerprintAsync(context.Request, context.RequestAborted);
        var now = clock.GetUtcNow();

        if (!await TryClaimAsync(db, caller, key, fingerprint, now, context.RequestAborted))
        {
            var existing = await db.Keys.AsNoTracking().SingleAsync(k => k.Caller == caller && k.Key == key, context.RequestAborted);
            await AnswerExistingAsync(context, existing, fingerprint);
            return;
        }

        var original = context.Response.Body;
        using var buffer = new MemoryStream();
        context.Response.Body = buffer;
        try
        {
            await next(context);
        }
        catch
        {
            await ReleaseAsync(db, caller, key);
            throw;
        }
        finally
        {
            context.Response.Body = original;
        }

        if (context.Response.StatusCode >= 500)
        {
            await ReleaseAsync(db, caller, key);
        }
        else
        {
            await db.Keys.Where(k => k.Caller == caller && k.Key == key).ExecuteUpdateAsync(s => s
                .SetProperty(k => k.Status, IdempotencyRecord.Completed)
                .SetProperty(k => k.ResponseStatus, context.Response.StatusCode)
                .SetProperty(k => k.ResponseContentType, context.Response.ContentType)
                .SetProperty(k => k.ResponseLocation, context.Response.Headers.Location.ToString())
                .SetProperty(k => k.ResponseBody, buffer.ToArray()), CancellationToken.None);
        }

        buffer.Position = 0;
        await buffer.CopyToAsync(original, context.RequestAborted);
    }

    private static async Task<string> FingerprintAsync(HttpRequest request, CancellationToken cancellationToken)
    {
        request.EnableBuffering();
        var hash = await SHA256.HashDataAsync(request.Body, cancellationToken);
        request.Body.Position = 0;
        return $"{request.Method} {request.Path} {Convert.ToHexStringLower(hash)}";
    }

    /// <summary>Insert under the (caller, key) unique key; an expired record is replaced.</summary>
    private static async Task<bool> TryClaimAsync(IdempotencyDbContext db, string caller, Guid key, string fingerprint, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await db.Keys.Where(k => k.Caller == caller && k.Key == key && k.ExpiresAt < now).ExecuteDeleteAsync(cancellationToken);
        db.Keys.Add(new IdempotencyRecord { Caller = caller, Key = key, Fingerprint = fingerprint, CreatedAt = now, ExpiresAt = now + Lifetime });
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            db.ChangeTracker.Clear();
            return false;
        }
    }

    private async Task AnswerExistingAsync(HttpContext context, IdempotencyRecord existing, string fingerprint)
    {
        if (existing.Fingerprint != fingerprint)
        {
            LogMismatch(logger, existing.Key);
            await Results.Problem("This Idempotency-Key was used with a different request.", statusCode: StatusCodes.Status422UnprocessableEntity).ExecuteAsync(context);
            return;
        }

        if (existing.Status != IdempotencyRecord.Completed)
        {
            await Results.Problem("A request with this Idempotency-Key is still in progress.", statusCode: StatusCodes.Status409Conflict).ExecuteAsync(context);
            return;
        }

        LogReplay(logger, existing.Key, existing.ResponseStatus ?? 0);
        context.Response.StatusCode = existing.ResponseStatus ?? StatusCodes.Status200OK;
        if (!string.IsNullOrEmpty(existing.ResponseContentType))
        {
            context.Response.ContentType = existing.ResponseContentType;
        }

        if (!string.IsNullOrEmpty(existing.ResponseLocation))
        {
            context.Response.Headers.Location = existing.ResponseLocation;
        }

        context.Response.Headers["Idempotent-Replayed"] = "true";
        await context.Response.Body.WriteAsync(existing.ResponseBody ?? [], context.RequestAborted);
    }

    private static Task<int> ReleaseAsync(IdempotencyDbContext db, string caller, Guid key) =>
        db.Keys.Where(k => k.Caller == caller && k.Key == key).ExecuteDeleteAsync(CancellationToken.None);

    [LoggerMessage(Level = LogLevel.Information, Message = "Idempotency-Key {Key} replayed with status {Status}")]
    static partial void LogReplay(ILogger logger, Guid key, int status);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Idempotency-Key {Key} reused with a different request")]
    static partial void LogMismatch(ILogger logger, Guid key);
}