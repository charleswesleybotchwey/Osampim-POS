using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Osampim.Modules.FrontDesk.Contracts;
using Osampim.Modules.Payments.Contracts;
using Osampim.Modules.Platform.Domain;
using Osampim.Modules.Platform.Persistence;
using Osampim.Modules.Sales.Events;
using Osampim.Shared.Abstractions;
using Osampim.Shared.Domain;
using Osampim.Shared.Results;

namespace Osampim.Modules.Platform.Services;

public sealed record WebhookDto(Guid Id, string Name, string Url, IReadOnlyList<string> Events, bool Active, DateTimeOffset CreatedAt, string CreatedByName, int FailCount,
    DateTimeOffset? LastSuccessAt, DateTimeOffset? LastFailureAt, string? LastError);
public sealed record SaveWebhookRequest(string Name, string Url, List<string> Events, bool Active);
public sealed record WebhookCreatedDto(WebhookDto Webhook, string Secret);
public sealed record DeliveryDto(Guid Id, string Event, DeliveryStatus Status, int Attempts, DateTimeOffset NextAttemptAt, int? LastStatusCode, string? LastError, DateTimeOffset CreatedAt,
    DateTimeOffset? SentAt);

/// <summary>
/// Sprint 5.1 — webhooks: other systems are told about bookings, bills, refunds, gateway payments and memberships as they happen.
/// Each delivery is signed (X-Osampim-Signature) and retried with growing gaps; an address failing 20 times in a row is switched off.
/// </summary>
public sealed class WebhookService : IWebhookPublisher
{
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly PlatformDbContext _db;
    private readonly IClock _clock;
    private readonly ICurrentUser _user;
    private readonly bool _allowLocal;

    public WebhookService(PlatformDbContext db, IClock clock, ICurrentUser user, IConfiguration config)
    {
        _db = db; _clock = clock; _user = user; _allowLocal = config.GetValue("Platform:AllowLocalWebhooks", false);
    }

    private static WebhookDto Dto(Webhook w) => new(w.Id, w.Name, w.Url, w.Events, w.Active, w.CreatedAt, w.CreatedByName, w.FailCount, w.LastSuccessAt, w.LastFailureAt, w.LastError);

    public async Task<IReadOnlyList<WebhookDto>> ListAsync(CancellationToken ct) =>
        (await _db.Webhooks.AsNoTracking().Where(w => w.CompanyId == _user.CompanyId).OrderBy(w => w.Name).ToListAsync(ct)).Select(Dto).ToList();

    private string? Check(SaveWebhookRequest r)
    {
        if (string.IsNullOrWhiteSpace(r.Name) || r.Name.Trim().Length > 128) return "Name the webhook (at most 128 characters).";
        if (ApiMath.CheckUrl(r.Url, _allowLocal) is { } why) return why;
        if (r.Url.Trim().Length > 512) return "The address is too long.";
        if (r.Events is null || r.Events.Count == 0 || r.Events.Any(e => !ApiMath.Events.Contains(e))) return $"Choose the events: {string.Join(", ", ApiMath.Events)}.";
        return null;
    }

    public async Task<Result<WebhookCreatedDto>> CreateAsync(SaveWebhookRequest r, CancellationToken ct)
    {
        if (Check(r) is { } why) return Error.Validation(why);
        var w = new Webhook(Guid.NewGuid())
        {
            CompanyId = _user.CompanyId ?? throw new InvalidOperationException("No tenant."), Name = r.Name.Trim(), Url = r.Url.Trim(), Secret = ApiMath.NewSecret(),
            Events = r.Events.Distinct().ToList(), Active = r.Active, CreatedAt = _clock.UtcNow, CreatedByName = _user.Username ?? "System"
        };
        _db.Webhooks.Add(w);
        await _db.SaveChangesAsync(ct);
        return new WebhookCreatedDto(Dto(w), w.Secret);
    }

    public async Task<Result<WebhookDto>> UpdateAsync(Guid id, SaveWebhookRequest r, CancellationToken ct)
    {
        if (Check(r) is { } why) return Error.Validation(why);
        var w = await _db.Webhooks.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == _user.CompanyId, ct);
        if (w is null) return Error.NotFound("Webhook");
        w.Name = r.Name.Trim(); w.Url = r.Url.Trim(); w.Events = r.Events.Distinct().ToList();
        if (r.Active && !w.Active) w.FailCount = 0;
        w.Active = r.Active;
        await _db.SaveChangesAsync(ct);
        return Dto(w);
    }

    public async Task<Result> DeleteAsync(Guid id, CancellationToken ct)
    {
        var w = await _db.Webhooks.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == _user.CompanyId, ct);
        if (w is null) return Result.Failure(Error.NotFound("Webhook"));
        await _db.Deliveries.Where(d => d.WebhookId == id).ExecuteDeleteAsync(ct);
        _db.Webhooks.Remove(w);
        await _db.SaveChangesAsync(ct);
        return Result.Success();
    }

    public async Task<Result<IReadOnlyList<DeliveryDto>>> DeliveriesAsync(Guid id, CancellationToken ct)
    {
        if (!await _db.Webhooks.AnyAsync(x => x.Id == id && x.CompanyId == _user.CompanyId, ct)) return Error.NotFound("Webhook");
        var list = await _db.Deliveries.AsNoTracking().Where(d => d.WebhookId == id).OrderByDescending(d => d.CreatedAt).Take(50).ToListAsync(ct);
        return list.Select(d => new DeliveryDto(d.Id, d.Event, d.Status, d.Attempts, d.NextAttemptAt, d.LastStatusCode, d.LastError, d.CreatedAt, d.SentAt)).ToList();
    }

    /// <summary>Sends a "ping" to the address now (through the normal queue).</summary>
    public async Task<Result> TestAsync(Guid id, CancellationToken ct)
    {
        var w = await _db.Webhooks.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == _user.CompanyId, ct);
        if (w is null) return Result.Failure(Error.NotFound("Webhook"));
        Enqueue(w, "ping", new { message = "Test from Osampim", webhook = w.Name });
        await _db.SaveChangesAsync(ct);
        return Result.Success();
    }

    public async Task<Result> RetryAsync(Guid deliveryId, CancellationToken ct)
    {
        var d = await _db.Deliveries.FirstOrDefaultAsync(x => x.Id == deliveryId, ct);
        if (d is null || !await _db.Webhooks.AnyAsync(w => w.Id == d.WebhookId && w.CompanyId == _user.CompanyId, ct)) return Result.Failure(Error.NotFound("Delivery"));
        d.Status = DeliveryStatus.Pending; d.NextAttemptAt = _clock.UtcNow;
        await _db.SaveChangesAsync(ct);
        return Result.Success();
    }

    private void Enqueue(Webhook w, string evt, object data)
    {
        var id = Guid.NewGuid();
        var body = JsonSerializer.Serialize(new { id, @event = evt, occurredAt = _clock.UtcNow, data }, Json);
        _db.Deliveries.Add(new WebhookDelivery { Id = id, WebhookId = w.Id, Event = evt, PayloadJson = body, NextAttemptAt = _clock.UtcNow, CreatedAt = _clock.UtcNow });
    }

    /// <summary>Queues an event for every active webhook of the company that asked for it.</summary>
    public async Task PublishAsync(Guid companyId, string evt, object data, CancellationToken ct)
    {
        var hooks = await _db.Webhooks.Where(w => w.CompanyId == companyId && w.Active && w.Events.Contains(evt)).ToListAsync(ct);
        if (hooks.Count == 0) return;
        foreach (var w in hooks) Enqueue(w, evt, data);
        await _db.SaveChangesAsync(ct);
    }

    // ================= sending =================

    private static readonly SocketsHttpHandler PublicOnly = new()
    {
        PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        // Resolves the name and refuses private addresses, so a webhook cannot be pointed at this network (also after DNS changes).
        ConnectCallback = async (ctx, ct) =>
        {
            var addresses = await Dns.GetHostAddressesAsync(ctx.DnsEndPoint.Host, ct);
            var target = addresses.FirstOrDefault(a => !ApiMath.IsPrivate(a)) ?? throw new HttpRequestException("The address points to a private network.");
            var socket = new Socket(target.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            try { await socket.ConnectAsync(new IPEndPoint(target, ctx.DnsEndPoint.Port), ct); return new NetworkStream(socket, ownsSocket: true); }
            catch { socket.Dispose(); throw; }
        }
    };
    private static readonly HttpClient PublicClient = new(PublicOnly) { Timeout = TimeSpan.FromSeconds(10) };
    private static readonly HttpClient LocalClient = new() { Timeout = TimeSpan.FromSeconds(10) };

    /// <summary>Sends what is due. Returns how many were sent.</summary>
    public async Task<int> SendDueAsync(CancellationToken ct)
    {
        var now = _clock.UtcNow;
        var due = await _db.Deliveries.Where(d => d.Status == DeliveryStatus.Pending && d.NextAttemptAt <= now).OrderBy(d => d.NextAttemptAt).Take(50).ToListAsync(ct);
        if (due.Count == 0) return 0;
        var ids = due.Select(d => d.WebhookId).Distinct().ToList();
        var hooks = await _db.Webhooks.Where(w => ids.Contains(w.Id)).ToDictionaryAsync(w => w.Id, ct);
        var sent = 0;
        foreach (var d in due)
        {
            if (!hooks.TryGetValue(d.WebhookId, out var w) || !w.Active) { d.Status = DeliveryStatus.Failed; d.LastError = "The webhook is switched off."; continue; }
            d.Attempts++;
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Post, w.Url) { Content = new StringContent(d.PayloadJson, Encoding.UTF8, "application/json") };
                req.Headers.TryAddWithoutValidation("X-Osampim-Event", d.Event);
                req.Headers.TryAddWithoutValidation("X-Osampim-Delivery", d.Id.ToString());
                req.Headers.TryAddWithoutValidation("X-Osampim-Signature", ApiMath.Signature(w.Secret, _clock.UtcNow.ToUnixTimeSeconds(), d.PayloadJson));
                req.Headers.UserAgent.ParseAdd("Osampim-Webhooks/1");
                using var res = await (_allowLocal ? LocalClient : PublicClient).SendAsync(req, ct);
                d.LastStatusCode = (int)res.StatusCode;
                if (!res.IsSuccessStatusCode) throw new HttpRequestException($"The address answered {(int)res.StatusCode}.");
                d.Status = DeliveryStatus.Sent; d.SentAt = _clock.UtcNow; d.LastError = null;
                w.FailCount = 0; w.LastSuccessAt = _clock.UtcNow;
                sent++;
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException)
            {
                if (ex is TaskCanceledException && ct.IsCancellationRequested) throw;
                d.LastError = ex.Message.Length > 500 ? ex.Message[..500] : ex.Message;
                w.FailCount++; w.LastFailureAt = _clock.UtcNow; w.LastError = d.LastError;
                if (ApiMath.Backoff(d.Attempts) is { } wait) d.NextAttemptAt = _clock.UtcNow + wait; else d.Status = DeliveryStatus.Failed;
                if (w.FailCount >= 20) w.Active = false;
            }
        }
        await _db.SaveChangesAsync(ct);
        return sent;
    }
}

/// <summary>Turns events in the modules into webhook deliveries.</summary>
public sealed class WebhookEventsHandler : IDomainEventHandler<ReservationChanged>, IDomainEventHandler<OrderClosed>, IDomainEventHandler<OrderRefunded>, IDomainEventHandler<GatewayChargeSucceeded>
{
    private readonly WebhookService _hooks;
    public WebhookEventsHandler(WebhookService hooks) { _hooks = hooks; }

    public Task HandleAsync(ReservationChanged e, CancellationToken ct) => _hooks.PublishAsync(e.CompanyId, "reservation.changed",
        new { reservationId = e.ReservationId, e.BranchId, e.Number, e.Status, e.Source, e.ExternalReference, e.Arrival, e.Departure, e.DepositRequired, e.DepositBalance }, ct);

    public Task HandleAsync(OrderClosed e, CancellationToken ct) => _hooks.PublishAsync(e.CompanyId, "order.closed",
        new { orderId = e.OrderId, e.BranchId, e.OutletId, e.Number, e.Total, e.TaxTotal, e.ClosedAt, lines = e.Lines.Select(l => new { l.Sku, l.Qty, l.LineTotal }) }, ct);

    public Task HandleAsync(OrderRefunded e, CancellationToken ct) => _hooks.PublishAsync(e.CompanyId, "order.refunded",
        new { orderId = e.OrderId, refundId = e.RefundId, e.BranchId, e.OutletId, e.OrderNumber, e.RefundNumber, e.Amount }, ct);

    public Task HandleAsync(GatewayChargeSucceeded e, CancellationToken ct) => _hooks.PublishAsync(e.CompanyId, "payment.received",
        new { chargeId = e.ChargeId, e.BranchId, e.Purpose, e.PurposeId, e.Amount, e.Provider, e.Network, e.Reference }, ct);
}

public sealed class WebhookWorker : BackgroundService
{
    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<WebhookWorker> _log;
    public WebhookWorker(IServiceScopeFactory scopes, ILogger<WebhookWorker> log) { _scopes = scopes; _log = log; }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Delay(TimeSpan.FromSeconds(20), stoppingToken);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = _scopes.CreateScope();
                await scope.ServiceProvider.GetRequiredService<WebhookService>().SendDueAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { _log.LogError(ex, "Webhook deliveries failed"); }
            await Task.Delay(TimeSpan.FromSeconds(10), stoppingToken);
        }
    }
}
