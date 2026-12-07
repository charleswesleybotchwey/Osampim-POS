using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Osampim.Shared.Abstractions;

namespace Osampim.Infrastructure.Sync;

/// <summary>Reads <c>X-Offline-At</c> once per request. Sync:MaxOfflineHours (default 72) bounds how far back a replay may date itself.</summary>
public sealed class HttpOperationClock : IOperationClock
{
    private readonly DateTimeOffset _now;

    public HttpOperationClock(IClock clock, IHttpContextAccessor http, IConfiguration configuration)
    {
        _now = clock.UtcNow;
        var hours = configuration.GetValue("Sync:MaxOfflineHours", 72);
        var header = http.HttpContext?.Request.Headers[OfflineTime.Header].FirstOrDefault();
        CapturedOfflineAt = OfflineTime.Resolve(header, _now, TimeSpan.FromHours(Math.Max(1, hours)), TimeSpan.FromMinutes(5));
    }

    public DateTimeOffset UtcNow => CapturedOfflineAt ?? _now;
    public DateTimeOffset? CapturedOfflineAt { get; }
}
