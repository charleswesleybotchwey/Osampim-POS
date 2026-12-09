using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Osampim.Modules.FrontDesk.Contracts;
using Osampim.Modules.Portal.Domain;
using Osampim.Modules.Portal.Dtos;
using Osampim.Modules.Portal.Persistence;
using Osampim.Shared.Abstractions;
using Osampim.Shared.Results;

namespace Osampim.Modules.Portal.Services;

/// <summary>
/// Channel-manager connections: set-up and mappings (staff), the API a channel calls with its key (availability, rates, bookings),
/// and the webhooks we push when availability, rates or bookings change.
/// </summary>
public sealed class ChannelService
{
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly string[] Sources = { "BookingCom", "Expedia", "Airbnb", "TravelAgent", "Other" };
    private readonly PortalDbContext _db;
    private readonly PortalContext _ctx;
    private readonly IOnlineReservations _online;
    private readonly IHttpClientFactory _http;
    private readonly IClock _clock;
    private readonly ILogger<ChannelService> _log;

    public ChannelService(PortalDbContext db, PortalContext ctx, IOnlineReservations online, IHttpClientFactory http, IClock clock, ILogger<ChannelService> log)
    {
        _db = db; _ctx = ctx; _online = online; _http = http; _clock = clock; _log = log;
    }

    private DateOnly Today => DateOnly.FromDateTime(_clock.Now.DateTime);

    // ================= staff: connections =================

    public async Task<IReadOnlyList<ChannelDto>> ListAsync(Guid? branchId, CancellationToken ct)
    {
        var branch = await _ctx.BranchAsync(branchId, ct);
        var rows = await _db.ChannelConnections.AsNoTracking().Where(c => c.CompanyId == _ctx.CompanyId && c.BranchId == branch).OrderBy(c => c.Name).ToListAsync(ct);
        var ids = rows.Select(r => r.Id).ToList();
        var counts = await _db.ChannelPushes.AsNoTracking().Where(p => ids.Contains(p.ConnectionId) && p.Status != PushStatus.Sent)
            .GroupBy(p => new { p.ConnectionId, p.Status }).Select(g => new { g.Key.ConnectionId, g.Key.Status, N = g.Count() }).ToListAsync(ct);
        return rows.Select(c => ToDto(c, counts.Where(x => x.ConnectionId == c.Id && x.Status == PushStatus.Pending).Sum(x => x.N),
            counts.Where(x => x.ConnectionId == c.Id && x.Status == PushStatus.Failed).Sum(x => x.N))).ToList();
    }

    private static ChannelDto ToDto(ChannelConnection c, int pending = 0, int failed = 0) => new(c.Id, c.BranchId, c.Name, c.Source, c.KeyPrefix, c.WebhookUrl, c.PushAvailability,
        c.PushReservations, c.HorizonDays, c.IsActive, c.CreatedAt, c.LastInboundAt, c.LastPushAt, c.LastError, pending, failed);

    private static string? Check(SaveChannelRequest r)
    {
        if (string.IsNullOrWhiteSpace(r.Name) || r.Name.Trim().Length > 64) return "Give the connection a name (at most 64 characters).";
        if (!Sources.Contains(r.Source)) return $"The source must be one of {string.Join(", ", Sources)}.";
        if (r.HorizonDays is < 30 or > 400) return "Send between 30 and 400 days ahead.";
        if ((r.PushAvailability || r.PushReservations) && string.IsNullOrWhiteSpace(r.WebhookUrl)) return "Give the webhook address to push changes, or switch pushing off.";
        return PortalMath.CheckWebhookUrl(r.WebhookUrl);
    }

    public async Task<Result<ChannelSecretsDto>> CreateAsync(Guid? branchId, SaveChannelRequest r, CancellationToken ct)
    {
        if (Check(r) is { } problem) return Error.Validation(problem);
        var branch = await _ctx.BranchAsync(branchId, ct);
        var (key, prefix, hash) = PortalMath.NewApiKey();
        var secret = PortalMath.Token(24);
        var c = new ChannelConnection
        {
            CompanyId = _ctx.CompanyId, BranchId = branch, Name = r.Name.Trim(), Source = r.Source, KeyPrefix = prefix, KeyHash = hash, WebhookUrl = r.WebhookUrl?.Trim(),
            Secret = secret, PushAvailability = r.PushAvailability, PushReservations = r.PushReservations, HorizonDays = r.HorizonDays, IsActive = r.IsActive, CreatedAt = _ctx.Now
        };
        _db.ChannelConnections.Add(c);
        if (c.IsActive && c.PushAvailability && c.WebhookUrl is not null) Queue(c, "ari", null, Today, Today.AddDays(c.HorizonDays));
        await _db.SaveChangesAsync(ct);
        return new ChannelSecretsDto(ToDto(c), key, secret);
    }

    private async Task<Result<ChannelConnection>> LoadAsync(Guid id, CancellationToken ct)
    {
        var c = await _db.ChannelConnections.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == _ctx.CompanyId, ct);
        return c is null ? Error.NotFound("Channel") : c;
    }

    public async Task<Result<ChannelDto>> UpdateAsync(Guid id, SaveChannelRequest r, CancellationToken ct)
    {
        if (Check(r) is { } problem) return Error.Validation(problem);
        var loaded = await LoadAsync(id, ct);
        if (loaded.IsFailure) return loaded.Error;
        var c = loaded.Value;
        var reopened = (!c.IsActive || !c.PushAvailability) && r.IsActive && r.PushAvailability;
        c.Name = r.Name.Trim(); c.Source = r.Source; c.WebhookUrl = string.IsNullOrWhiteSpace(r.WebhookUrl) ? null : r.WebhookUrl.Trim(); c.PushAvailability = r.PushAvailability;
        c.PushReservations = r.PushReservations; c.HorizonDays = r.HorizonDays; c.IsActive = r.IsActive;
        if (reopened && c.WebhookUrl is not null) Queue(c, "ari", null, Today, Today.AddDays(c.HorizonDays));
        await _db.SaveChangesAsync(ct);
        return ToDto(c);
    }

    public async Task<Result<ChannelSecretsDto>> RotateAsync(Guid id, CancellationToken ct)
    {
        var loaded = await LoadAsync(id, ct);
        if (loaded.IsFailure) return loaded.Error;
        var c = loaded.Value;
        var (key, prefix, hash) = PortalMath.NewApiKey();
        c.KeyPrefix = prefix; c.KeyHash = hash; c.Secret = PortalMath.Token(24);
        await _db.SaveChangesAsync(ct);
        return new ChannelSecretsDto(ToDto(c), key, c.Secret);
    }

    public async Task<Result<IReadOnlyList<MappingDto>>> MappingsAsync(Guid id, CancellationToken ct)
    {
        var loaded = await LoadAsync(id, ct);
        if (loaded.IsFailure) return loaded.Error;
        var rows = await _db.ChannelMappings.AsNoTracking().Where(m => m.ConnectionId == id).OrderBy(m => m.Kind).ThenBy(m => m.ExternalCode).ToListAsync(ct);
        var types = (await _online.RoomTypesAsync(_ctx.CompanyId, ct)).ToDictionary(t => t.Id);
        var plans = (await _online.RatePlansAsync(_ctx.CompanyId, ct)).ToDictionary(p => p.Id);
        return rows.Select(m => new MappingDto(m.Kind, m.ExternalCode, m.InternalId,
            m.Kind == MappingKind.Room ? types.GetValueOrDefault(m.InternalId)?.Code : plans.GetValueOrDefault(m.InternalId)?.Code,
            m.Kind == MappingKind.Room ? types.GetValueOrDefault(m.InternalId)?.Name : plans.GetValueOrDefault(m.InternalId)?.Name)).ToList();
    }

    /// <summary>Replaces the connection's mappings. Each channel code points at one active room type or online rate plan.</summary>
    public async Task<Result<IReadOnlyList<MappingDto>>> SaveMappingsAsync(Guid id, List<SaveMappingRequest> list, CancellationToken ct)
    {
        var loaded = await LoadAsync(id, ct);
        if (loaded.IsFailure) return loaded.Error;
        list ??= new();
        if (list.Count > 500) return Error.Validation("At most 500 mappings.");
        var types = (await _online.RoomTypesAsync(_ctx.CompanyId, ct)).Select(t => t.Id).ToHashSet();
        var plans = (await _online.RatePlansAsync(_ctx.CompanyId, ct)).Select(p => p.Id).ToHashSet();
        foreach (var m in list)
        {
            var code = m.ExternalCode?.Trim() ?? "";
            if (code.Length is 0 or > 64) return Error.Validation("Every mapping needs the channel's code (at most 64 characters).");
            if (m.Kind == MappingKind.Room && !types.Contains(m.InternalId)) return Error.Validation($"{code}: choose an active room type.");
            if (m.Kind == MappingKind.Rate && !plans.Contains(m.InternalId)) return Error.Validation($"{code}: choose a rate plan that is sold online.");
            if (!Enum.IsDefined(m.Kind)) return Error.Validation("Unknown mapping kind.");
        }
        if (list.GroupBy(m => (m.Kind, m.ExternalCode.Trim().ToUpperInvariant())).Any(g => g.Count() > 1)) return Error.Validation("A channel code can be mapped once.");
        var old = await _db.ChannelMappings.Where(m => m.ConnectionId == id).ToListAsync(ct);
        _db.ChannelMappings.RemoveRange(old);
        foreach (var m in list) _db.ChannelMappings.Add(new ChannelMapping { ConnectionId = id, Kind = m.Kind, ExternalCode = m.ExternalCode.Trim(), InternalId = m.InternalId });
        var c = loaded.Value;
        if (c.IsActive && c.PushAvailability && c.WebhookUrl is not null) Queue(c, "ari", null, Today, Today.AddDays(c.HorizonDays));
        await _db.SaveChangesAsync(ct);
        return await MappingsAsync(id, ct);
    }

    public async Task<Result<ChannelActivityDto>> ActivityAsync(Guid id, CancellationToken ct)
    {
        var loaded = await LoadAsync(id, ct);
        if (loaded.IsFailure) return loaded.Error;
        var pushes = await _db.ChannelPushes.AsNoTracking().Where(p => p.ConnectionId == id).OrderByDescending(p => p.CreatedAt).Take(100).ToListAsync(ct);
        var logs = await _db.ChannelLogs.AsNoTracking().Where(l => l.ConnectionId == id).OrderByDescending(l => l.At).Take(100).ToListAsync(ct);
        return new ChannelActivityDto(
            pushes.Select(p => new PushDto(p.Id, p.Topic, p.FromDate, p.ToDate, p.ReservationId, p.Status, p.Attempts, p.NextAttemptAt, p.LastError, p.ResponseCode, p.CreatedAt, p.SentAt)).ToList(),
            logs.Select(l => new ChannelLogDto(l.Id, l.Action, l.ExternalReference, l.Ok, l.Message, l.ReservationId, l.At)).ToList());
    }

    public async Task<Result> PushNowAsync(Guid id, PushNowRequest r, CancellationToken ct)
    {
        var loaded = await LoadAsync(id, ct);
        if (loaded.IsFailure) return Result.Failure(loaded.Error);
        var c = loaded.Value;
        if (c.WebhookUrl is null) return Result.Failure(Error.Validation("This connection has no webhook address."));
        var from = r.From ?? Today;
        var to = r.To ?? Today.AddDays(c.HorizonDays);
        if (to <= from) return Result.Failure(Error.Validation("'To' must be after 'from'."));
        Queue(c, "ari", null, from, to);
        await _db.SaveChangesAsync(ct);
        return Result.Success();
    }

    public async Task<Result> RetryAsync(Guid pushId, CancellationToken ct)
    {
        var p = await _db.ChannelPushes.FirstOrDefaultAsync(x => x.Id == pushId && x.CompanyId == _ctx.CompanyId, ct);
        if (p is null) return Result.Failure(Error.NotFound("Push"));
        if (p.Status != PushStatus.Failed) return Result.Failure(Error.Conflict("Only failed pushes are sent again."));
        p.Status = PushStatus.Pending; p.Attempts = 0; p.NextAttemptAt = _clock.UtcNow;
        await _db.SaveChangesAsync(ct);
        return Result.Success();
    }

    /// <summary>Sends a signed "ping" to the webhook now and reports what came back.</summary>
    public async Task<Result<TestResultDto>> TestAsync(Guid id, CancellationToken ct)
    {
        var loaded = await LoadAsync(id, ct);
        if (loaded.IsFailure) return loaded.Error;
        var c = loaded.Value;
        if (c.WebhookUrl is null) return Error.Validation("This connection has no webhook address.");
        var branch = await _ctx.Branches.FindAsync(c.BranchId, ct);
        var (ok, status, message) = await PostAsync(c, JsonSerializer.Serialize(new { @event = "ping", branch = branch?.Code, at = _clock.UtcNow }, Json), ct);
        return new TestResultDto(ok, status, message);
    }

    // ================= queue (events) =================

    /// <summary>Adds an availability push, merged into one already waiting for the same connection.</summary>
    private void Queue(ChannelConnection c, string topic, Guid? reservationId, DateOnly? from, DateOnly? to)
    {
        if (topic == "ari")
        {
            if (PortalMath.Clamp(from!.Value, to!.Value, Today, c.HorizonDays) is not { } range) return;
            var waiting = _db.ChannelPushes.Local.FirstOrDefault(p => p.ConnectionId == c.Id && p.Topic == "ari" && p.Status == PushStatus.Pending);
            if (waiting is not null) { (waiting.FromDate, waiting.ToDate) = PortalMath.Merge(waiting.FromDate!.Value, waiting.ToDate!.Value, range.From, range.To); return; }
            _db.ChannelPushes.Add(new ChannelPush { ConnectionId = c.Id, CompanyId = c.CompanyId, Topic = topic, FromDate = range.From, ToDate = range.To, NextAttemptAt = _clock.UtcNow, CreatedAt = _clock.UtcNow });
            return;
        }
        _db.ChannelPushes.Add(new ChannelPush { ConnectionId = c.Id, CompanyId = c.CompanyId, Topic = topic, ReservationId = reservationId, NextAttemptAt = _clock.UtcNow, CreatedAt = _clock.UtcNow });
    }

    public async Task OnInventoryChangedAsync(InventoryChanged e, CancellationToken ct)
    {
        var q = _db.ChannelConnections.Where(c => c.CompanyId == e.CompanyId && c.IsActive && c.PushAvailability && c.WebhookUrl != null);
        if (e.BranchId is { } b) q = q.Where(c => c.BranchId == b);
        var connections = await q.ToListAsync(ct);
        if (connections.Count == 0) return;
        var ids = connections.Select(c => c.Id).ToList();
        // Load waiting pushes so Queue merges into them.
        await _db.ChannelPushes.Where(p => ids.Contains(p.ConnectionId) && p.Topic == "ari" && p.Status == PushStatus.Pending && p.Attempts == 0).ToListAsync(ct);
        foreach (var c in connections) Queue(c, "ari", null, e.From, e.To);
        await _db.SaveChangesAsync(ct);
    }

    public async Task OnReservationChangedAsync(ReservationChanged e, CancellationToken ct)
    {
        var connections = await _db.ChannelConnections.Where(c => c.BranchId == e.BranchId && c.CompanyId == e.CompanyId && c.IsActive && c.PushReservations && c.WebhookUrl != null).ToListAsync(ct);
        // A channel is not told about its own bookings: it made them.
        foreach (var c in connections.Where(c => c.Source != e.Source)) Queue(c, "reservation", e.ReservationId, null, null);
        await _db.SaveChangesAsync(ct);
    }

    // ================= sending =================

    /// <summary>Sends pushes that are due. Returns (sent, failed for good).</summary>
    public async Task<(int Sent, int Failed)> SendDueAsync(CancellationToken ct)
    {
        var now = _clock.UtcNow;
        var due = await _db.ChannelPushes.Where(p => p.Status == PushStatus.Pending && p.NextAttemptAt <= now).OrderBy(p => p.CreatedAt).Take(50).ToListAsync(ct);
        int sent = 0, failed = 0;
        foreach (var p in due)
        {
            var c = await _db.ChannelConnections.FirstOrDefaultAsync(x => x.Id == p.ConnectionId, ct);
            if (c is null || !c.IsActive || c.WebhookUrl is null) { p.Status = PushStatus.Failed; p.LastError = "The connection is switched off or has no webhook."; failed++; continue; }
            var body = await BodyAsync(c, p, ct);
            if (body is null) { p.Status = PushStatus.Sent; p.SentAt = now; p.LastError = "Nothing to send."; continue; }
            var (ok, status, message) = await PostAsync(c, body, ct);
            p.Attempts++; p.ResponseCode = status;
            if (ok) { p.Status = PushStatus.Sent; p.SentAt = _clock.UtcNow; p.LastError = null; c.LastPushAt = _clock.UtcNow; c.LastError = null; sent++; }
            else
            {
                p.LastError = message; c.LastError = $"{_clock.UtcNow:yyyy-MM-dd HH:mm}Z {message}";
                if (c.LastError.Length > 512) c.LastError = c.LastError[..512];
                if (p.Attempts >= PortalMath.MaxAttempts) { p.Status = PushStatus.Failed; failed++; }
                else p.NextAttemptAt = _clock.UtcNow + PortalMath.Backoff(p.Attempts);
            }
            await _db.SaveChangesAsync(ct);
        }
        if (due.Count > 0) await _db.SaveChangesAsync(ct);
        return (sent, failed);
    }

    private async Task<string?> BodyAsync(ChannelConnection c, ChannelPush p, CancellationToken ct)
    {
        var branch = await _ctx.Branches.FindAsync(c.BranchId, ct);
        if (p.Topic == "ari")
        {
            var ari = await AriAsync(c, branch?.Code ?? "", branch?.Currency ?? "GHS", p.FromDate!.Value, p.ToDate!.Value, ct);
            return ari.IsSuccess ? JsonSerializer.Serialize(ari.Value, Json) : null;
        }
        var r = await _online.RefAsync(c.CompanyId, p.ReservationId!.Value, ct);
        return r is null ? null
            : JsonSerializer.Serialize(new ReservationPayload("reservation.changed", branch?.Code ?? "", r.Number, r.Status, r.Source, r.ExternalReference, r.Arrival, r.Departure), Json);
    }

    private async Task<(bool Ok, int? Status, string Message)> PostAsync(ChannelConnection c, string body, CancellationToken ct)
    {
        var client = _http.CreateClient("portal-webhooks");
        using var req = new HttpRequestMessage(HttpMethod.Post, c.WebhookUrl) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        req.Headers.Add("X-Osampim-Signature", PortalMath.Signature(c.Secret, _clock.UtcNow.ToUnixTimeSeconds(), body));
        req.Headers.Add("X-Osampim-Connection", c.Id.ToString());
        var watch = Stopwatch.StartNew();
        try
        {
            using var res = await client.SendAsync(req, ct);
            var code = (int)res.StatusCode;
            return res.IsSuccessStatusCode ? (true, code, $"{code} in {watch.ElapsedMilliseconds} ms") : (false, code, $"The channel answered {code} {res.ReasonPhrase}.");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            _log.LogWarning("Webhook to {Url} failed: {Message}", c.WebhookUrl, ex.Message);
            return (false, null, ex is TaskCanceledException ? "No answer within 15 seconds." : $"Could not reach the channel: {ex.Message}");
        }
    }

    // ================= the channel's API =================

    /// <summary>Finds the active connection for a presented API key.</summary>
    public async Task<ChannelConnection?> AuthenticateAsync(string? key, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(key) || key.Length < 20 || key.Length > 80 || !key.StartsWith(PortalMath.KeyPrefix, StringComparison.Ordinal)) return null;
        var prefix = key[..12];
        var c = await _db.ChannelConnections.FirstOrDefaultAsync(x => x.KeyPrefix == prefix && x.IsActive, ct);
        return c is not null && PortalMath.KeyMatches(key, c.KeyHash) ? c : null;
    }

    private async Task<List<(MappingKind Kind, string External, Guid Internal)>> MapAsync(Guid connectionId, CancellationToken ct) =>
        (await _db.ChannelMappings.AsNoTracking().Where(m => m.ConnectionId == connectionId).ToListAsync(ct)).Select(m => (m.Kind, m.ExternalCode, m.InternalId)).ToList();

    public async Task<Result<AriPayload>> AriAsync(ChannelConnection c, string branchCode, string currency, DateOnly from, DateOnly to, CancellationToken ct)
    {
        var snap = await _online.AriAsync(c.CompanyId, c.BranchId, from, to, ct);
        if (snap.IsFailure) return snap.Error;
        return PortalMath.BuildAri(snap.Value, branchCode, currency, await MapAsync(c.Id, ct));
    }

    public async Task<Result<AriPayload>> AriForAsync(ChannelConnection c, DateOnly? from, DateOnly? to, CancellationToken ct)
    {
        var branch = await _ctx.Branches.FindAsync(c.BranchId, ct);
        var f = from ?? Today;
        var t = to ?? f.AddDays(30);
        if (f < Today.AddDays(-1)) return Error.Validation("'from' cannot be in the past.");
        await TouchAsync(c, ct);
        return await AriAsync(c, branch?.Code ?? "", branch?.Currency ?? "GHS", f, t, ct);
    }

    public async Task<IReadOnlyList<ChannelProductDto>> ProductsAsync(ChannelConnection c, CancellationToken ct)
    {
        var map = await MapAsync(c.Id, ct);
        var types = await _online.RoomTypesAsync(c.CompanyId, ct);
        var plans = await _online.RatePlansAsync(c.CompanyId, ct);
        await TouchAsync(c, ct);
        return types.Select(t => new ChannelProductDto("room", t.Code, t.Name, map.FirstOrDefault(m => m.Kind == MappingKind.Room && m.Internal == t.Id).External, t.MaxOccupancy))
            .Concat(plans.Select(p => new ChannelProductDto("rate", p.Code, p.Name, map.FirstOrDefault(m => m.Kind == MappingKind.Rate && m.Internal == p.Id).External, null)))
            .ToList();
    }

    private async Task TouchAsync(ChannelConnection c, CancellationToken ct)
    {
        c.LastInboundAt = _clock.UtcNow;
        await _db.SaveChangesAsync(ct);
    }

    /// <summary>A booking, change or cancellation from the channel. Every call is logged on the connection.</summary>
    public async Task<Result<ChannelReservationResultDto>> ReservationAsync(ChannelConnection c, ChannelReservationInput r, CancellationToken ct)
    {
        var action = r.Action?.Trim().ToLowerInvariant() ?? "";
        var reference = r.Reference?.Trim() ?? "";
        var result = await HandleAsync(c, action, reference, r, ct);
        _db.ChannelLogs.Add(new ChannelLog
        {
            ConnectionId = c.Id, Action = action.Length > 16 ? action[..16] : action, ExternalReference = reference.Length > 64 ? reference[..64] : reference, Ok = result.IsSuccess,
            Message = Cut(result.IsSuccess ? $"{result.Value.ReservationNumber} {result.Value.Status}{(result.Value.Warnings.Count > 0 ? " · " + string.Join(" ", result.Value.Warnings) : "")}" : result.Error.Message, 512),
            At = _clock.UtcNow
        });
        c.LastInboundAt = _clock.UtcNow;
        await _db.SaveChangesAsync(ct);
        return result;
    }

    private async Task<Result<ChannelReservationResultDto>> HandleAsync(ChannelConnection c, string action, string reference, ChannelReservationInput r, CancellationToken ct)
    {
        if (reference.Length is 0 or > 64) return Error.Validation("'reference' is required (the channel's booking number, at most 64 characters).");
        if (action == "cancel")
        {
            var cancelled = await _online.CancelChannelBookingAsync(c.CompanyId, c.BranchId, c.Source, reference, Cut(r.Reason ?? "", 200), ct);
            return cancelled.IsFailure ? cancelled.Error : new ChannelReservationResultDto(true, cancelled.Value.Number, cancelled.Value.Status, false, cancelled.Value.Warnings);
        }
        if (action is not ("new" or "modify")) return Error.Validation("'action' must be new, modify or cancel.");
        if (r.Guest is null || string.IsNullOrWhiteSpace(r.Guest.Name)) return Error.Validation("'guest.name' is required.");
        if (r.Rooms is null || r.Rooms.Count == 0) return Error.Validation("'rooms' is required.");

        var map = await MapAsync(c.Id, ct);
        var types = await _online.RoomTypesAsync(c.CompanyId, ct);
        var plans = await _online.RatePlansAsync(c.CompanyId, ct);
        var roomMap = map.Where(m => m.Kind == MappingKind.Room).ToDictionary(m => m.External, m => m.Internal, StringComparer.OrdinalIgnoreCase);
        var rateMap = map.Where(m => m.Kind == MappingKind.Rate).ToDictionary(m => m.External, m => m.Internal, StringComparer.OrdinalIgnoreCase);
        var ourTypes = types.ToDictionary(t => t.Code, t => t.Id, StringComparer.OrdinalIgnoreCase);
        var ourPlans = plans.ToDictionary(p => p.Code, p => p.Id, StringComparer.OrdinalIgnoreCase);
        var rooms = new List<ChannelRoom>();
        foreach (var x in r.Rooms)
        {
            if (PortalMath.Resolve(x.RoomCode, roomMap, ourTypes) is not { } type) return Error.Validation($"Room code '{x.RoomCode}' is not mapped to a room type.");
            if (PortalMath.Resolve(x.RateCode, rateMap, ourPlans) is not { } plan) return Error.Validation($"Rate code '{x.RateCode}' is not mapped to a rate plan sold online.");
            rooms.Add(new ChannelRoom(type, plan, x.Arrival, x.Departure, x.Adults, x.Children, x.Amount, x.GuestName));
        }
        var saved = await _online.UpsertChannelBookingAsync(new ChannelBooking(c.CompanyId, c.BranchId, c.Source, reference,
            new OnlineGuest(r.Guest.Name.Trim(), r.Guest.Phone, r.Guest.Email, r.Guest.Nationality), rooms, r.Notes, r.AmountPaid), ct);
        return saved.IsFailure ? saved.Error : new ChannelReservationResultDto(true, saved.Value.Number, saved.Value.Status, saved.Value.Created, saved.Value.Warnings);
    }

    private static string Cut(string s, int max) => s.Length > max ? s[..max] : s;
}
