using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Osampim.Infrastructure.Persistence;
using Osampim.Shared.Abstractions;

namespace Osampim.Infrastructure.Sync;

/// <summary>
/// Makes POST/PUT/PATCH/DELETE under /api safe to repeat. When a request carries <c>Idempotency-Key</c> and an earlier
/// request with the same key succeeded, the stored response is returned instead of running the handler again.
/// Only successful (2xx) responses are stored, so a request that failed can be retried after the problem is fixed.
/// Terminals send the outbox item id as the key; a sale whose response was lost on a flaky network is never applied twice.
/// </summary>
public sealed class IdempotencyMiddleware
{
    public const string Header = "Idempotency-Key";
    public const string ReplayedHeader = "Idempotent-Replayed";
    private const int MaxStoredBytes = 1_048_576;
    private readonly RequestDelegate _next;
    private readonly ILogger<IdempotencyMiddleware> _log;

    public IdempotencyMiddleware(RequestDelegate next, ILogger<IdempotencyMiddleware> log)
    {
        _next = next; _log = log;
    }

    public async Task InvokeAsync(HttpContext ctx, InfrastructureDbContext db, ICurrentUser user, IClock clock)
    {
        var method = ctx.Request.Method;
        var key = ctx.Request.Headers[Header].FirstOrDefault()?.Trim();
        if (string.IsNullOrEmpty(key) || HttpMethods.IsGet(method) || HttpMethods.IsHead(method) || HttpMethods.IsOptions(method)
            || !ctx.Request.Path.StartsWithSegments("/api"))
        {
            await _next(ctx);
            return;
        }
        if (key.Length > 64)
        {
            await Problem(ctx, 400, "Idempotency-Key must be at most 64 characters.");
            return;
        }

        var path = ctx.Request.Path.Value ?? string.Empty;
        if (path.Length > 256) path = path[..256];
        var existing = await db.IdempotencyRecords.AsNoTracking().FirstOrDefaultAsync(r => r.Key == key, ctx.RequestAborted);
        if (existing is not null)
        {
            if (existing.UserId != user.UserId || existing.Method != method || !string.Equals(existing.Path, path, StringComparison.OrdinalIgnoreCase))
            {
                await Problem(ctx, 422, "This Idempotency-Key was already used for a different request.");
                return;
            }
            ctx.Response.StatusCode = existing.StatusCode;
            ctx.Response.Headers[ReplayedHeader] = "true";
            if (existing.Body is not null)
            {
                ctx.Response.ContentType = existing.ContentType ?? "application/json";
                await ctx.Response.WriteAsync(existing.Body, ctx.RequestAborted);
            }
            return;
        }

        var original = ctx.Response.Body;
        await using var buffer = new MemoryStream();
        ctx.Response.Body = buffer;
        try
        {
            await _next(ctx);
        }
        finally
        {
            ctx.Response.Body = original;
            buffer.Position = 0;
            await buffer.CopyToAsync(original, ctx.RequestAborted);
        }

        if (ctx.Response.StatusCode is < 200 or > 299 || buffer.Length > MaxStoredBytes) return;
        try
        {
            db.IdempotencyRecords.Add(new IdempotencyRecord
            {
                Key = key, UserId = user.UserId, Method = method, Path = path, StatusCode = ctx.Response.StatusCode,
                ContentType = ctx.Response.ContentType, Body = buffer.Length == 0 ? null : Encoding.UTF8.GetString(buffer.ToArray()),
                CreatedAt = clock.UtcNow
            });
            await db.SaveChangesAsync(CancellationToken.None);
        }
        catch (Exception ex)
        {
            // A concurrent duplicate already stored it, or the table is unavailable: the response has been sent either way.
            _log.LogWarning(ex, "Could not store idempotency record {Key}", key);
        }
    }

    private static Task Problem(HttpContext ctx, int status, string detail)
    {
        ctx.Response.StatusCode = status;
        ctx.Response.ContentType = "application/problem+json";
        return ctx.Response.WriteAsync(System.Text.Json.JsonSerializer.Serialize(new { title = "Idempotency", status, detail }));
    }
}
