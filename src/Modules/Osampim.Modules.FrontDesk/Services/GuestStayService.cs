using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Osampim.Modules.Crm.Contracts;
using Osampim.Modules.FrontDesk.Contracts;
using Osampim.Modules.FrontDesk.Domain;
using Osampim.Modules.FrontDesk.Dtos;
using Osampim.Modules.FrontDesk.Persistence;
using Osampim.Modules.Organisation.Contracts;
using Osampim.Modules.Payments.Contracts;
using Osampim.Shared.Abstractions;
using Osampim.Shared.Domain;
using Osampim.Shared.Results;

namespace Osampim.Modules.FrontDesk.Services;

/// <summary>Rules of the guest's stay page that need no database (unit-tested).</summary>
public static class GuestStayMath
{
    /// <summary>A 128-bit link code, URL-safe (22 characters).</summary>
    public static string Token() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(16)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public static bool LooksLikeToken(string? token) => token is { Length: >= 20 and <= 32 } && token.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

    /// <summary>The housekeeping task a cleaning-type request opens (null: not a housekeeping request).</summary>
    public static HkTaskKind? TaskFor(StayRequestKind kind) => kind switch
    {
        StayRequestKind.Cleaning or StayRequestKind.Towels or StayRequestKind.Amenities => HkTaskKind.Touchup,
        StayRequestKind.Turndown => HkTaskKind.Turndown,
        _ => null
    };

    /// <summary>Kinds that need a time (wake-up call, late check-out, pick-up).</summary>
    public static bool NeedsTime(StayRequestKind kind) => kind is StayRequestKind.WakeUp or StayRequestKind.LateCheckout or StayRequestKind.Transport;

    /// <summary>Why a request cannot be made, or null.</summary>
    public static string? Check(StayRequestKind kind, string? details, DateTimeOffset? at, DateTimeOffset now, DateOnly departure, TimeZoneInfo tz)
    {
        if (details?.Length > 512) return "Keep the note under 512 characters.";
        if (kind is StayRequestKind.Maintenance or StayRequestKind.Amenities or StayRequestKind.Concierge && string.IsNullOrWhiteSpace(details)) return "Tell us a little more.";
        if (NeedsTime(kind))
        {
            if (at is null) return "Choose the time.";
            if (at <= now) return "Choose a time later than now.";
            if (at > now.AddDays(14)) return "Choose a time within your stay.";
        }
        if (kind == StayRequestKind.LateCheckout && at is { } t && DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(t, tz).DateTime) != departure)
            return "A late check-out is on your departure day.";
        return null;
    }

    public static string Label(StayRequestKind kind) => kind switch
    {
        StayRequestKind.Cleaning => "Clean my room", StayRequestKind.Towels => "Fresh towels", StayRequestKind.Amenities => "Toiletries and amenities",
        StayRequestKind.Turndown => "Turndown service", StayRequestKind.Maintenance => "Something is not working", StayRequestKind.LateCheckout => "Late check-out",
        StayRequestKind.WakeUp => "Wake-up call", StayRequestKind.Transport => "Transport", StayRequestKind.Concierge => "Concierge", StayRequestKind.Checkout => "Express check-out",
        _ => kind.ToString()
    };
}

/// <summary>
/// Sprint 4.4 — the in-house guest's self-service: their bill, requests to housekeeping, maintenance and the desk, Do Not Disturb, and the
/// link itself (made at check-in, shown or sent by the desk). Staff see and answer the requests on the desk's request board.
/// </summary>
public sealed class GuestStayService : IGuestStays
{
    private readonly FrontDeskDbContext _db;
    private readonly FrontDeskScope _scope;
    private readonly IClock _clock;
    private readonly INotifier _notifier;
    private readonly ISettingsReader _settings;
    private readonly ITransactionalMessages _messages;
    private readonly ICurrentUser _user;
    private readonly IUserDirectory _users;
    private readonly FrontOfficeService _office;

    public GuestStayService(FrontDeskDbContext db, FrontDeskScope scope, IClock clock, INotifier notifier, ISettingsReader settings, ITransactionalMessages messages, ICurrentUser user,
        IUserDirectory users, FrontOfficeService office)
    {
        _db = db; _scope = scope; _clock = clock; _notifier = notifier; _settings = settings; _messages = messages; _user = user; _users = users; _office = office;
    }

    public Task<Result> AddGatewayPaymentAsync(Guid companyId, Guid branchId, Guid folioId, Guid chargeId, CancellationToken ct) =>
        _office.AddGuestGatewayPaymentAsync(companyId, branchId, folioId, chargeId, ct);

    /// <summary>The stay behind a link: in house, or checked out in the last 3 days (read-only, to see the final bill).</summary>
    private async Task<Stay?> ByTokenAsync(string token, CancellationToken ct)
    {
        if (!GuestStayMath.LooksLikeToken(token)) return null;
        var s = await _db.Stays.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.PortalToken == token && !x.IsDeleted, ct);
        if (s is null) return null;
        return s.Status == StayStatus.InHouse || s.CheckedOutAt is { } at && _clock.UtcNow - at < TimeSpan.FromDays(3) ? s : null;
    }

    private static GuestRequestView View(StayRequest r) =>
        new(r.Id, r.Kind.ToString(), r.Details, r.RequestedFor, r.Status.ToString(), r.Response, r.CreatedAt, r.HandledAt);

    public async Task<GuestStayView?> StayAsync(string token, CancellationToken ct)
    {
        var s = await ByTokenAsync(token, ct);
        if (s is null) return null;
        var room = await _db.Rooms.IgnoreQueryFilters().AsNoTracking().Include(r => r.RoomType).FirstAsync(r => r.Id == s.RoomId, ct);
        var folio = await _db.Folios.IgnoreQueryFilters().AsNoTracking().Include(f => f.Postings).FirstAsync(f => f.Id == s.FolioId, ct);
        var requests = await _db.StayRequests.IgnoreQueryFilters().AsNoTracking().Where(r => r.StayId == s.Id).OrderByDescending(r => r.CreatedAt).Take(30).ToListAsync(ct);
        var lines = folio.Postings.OrderBy(p => p.PostedAt).ThenBy(p => p.SourceDate)
            .Select(p => new GuestFolioLine(p.SourceDate ?? p.BusinessDate, p.Description, p.Amount)).ToList();
        return new GuestStayView(s.Id, s.CompanyId, s.BranchId, folio.Id, folio.Number, s.GuestName, room.Number, room.RoomType?.Name ?? "", s.Arrival, s.Departure, s.Status.ToString(),
            room.DoNotDisturb, folio.Balance, lines, requests.Select(View).ToList());
    }

    public async Task<Result<GuestRequestView>> RequestAsync(string token, GuestRequestInput r, CancellationToken ct)
    {
        var s = await ByTokenAsync(token, ct);
        if (s is null || s.Status != StayStatus.InHouse) return Error.NotFound("Stay");
        if (await _db.StayRequests.IgnoreQueryFilters().AsNoTracking().FirstOrDefaultAsync(x => x.Id == r.Id, ct) is { } done)
            return done.StayId == s.Id ? View(done) : Error.Conflict("Please try again.");
        if (!Enum.TryParse<StayRequestKind>(r.Kind, true, out var kind)) return Error.Validation("Choose what you need.");
        var now = _clock.UtcNow;
        if (GuestStayMath.Check(kind, r.Details, r.RequestedFor, now, s.Departure, _clock.TimeZone) is { } why) return Error.Validation(why);
        var open = await _db.StayRequests.IgnoreQueryFilters().CountAsync(x => x.StayId == s.Id && (x.Status == StayRequestStatus.New || x.Status == StayRequestStatus.InProgress), ct);
        if (open >= 10) return Error.Conflict("You have several requests waiting. We will be with you shortly, or call the front desk.");
        var room = await _db.Rooms.IgnoreQueryFilters().FirstAsync(x => x.Id == s.RoomId, ct);
        var req = new StayRequest(r.Id)
        {
            CompanyId = s.CompanyId, BranchId = s.BranchId, StayId = s.Id, RoomId = room.Id, RoomNumber = room.Number, GuestName = s.GuestName, Kind = kind,
            Details = string.IsNullOrWhiteSpace(r.Details) ? null : r.Details.Trim(), RequestedFor = GuestStayMath.NeedsTime(kind) || kind == StayRequestKind.Checkout ? r.RequestedFor : null, CreatedAt = now
        };
        if (GuestStayMath.TaskFor(kind) is { } taskKind)
        {
            var date = DateOnly.FromDateTime(_clock.Now.DateTime);
            var note = $"Guest asked: {GuestStayMath.Label(kind)}{(req.Details is null ? "" : $" — {req.Details}")}";
            var task = await HousekeepingService.EnsureTaskAsync(_db, s.CompanyId, room, date, taskKind, ct, priority: kind == StayRequestKind.Cleaning, notes: note);
            task ??= await _db.HousekeepingTasks.FirstOrDefaultAsync(t => t.RoomId == room.Id && (t.Status == HkTaskStatus.Pending || t.Status == HkTaskStatus.InProgress || t.Status == HkTaskStatus.Skipped), ct);
            if (task is not null)
            {
                if (task.Notes is null || !task.Notes.Contains(note)) task.Notes = string.IsNullOrWhiteSpace(task.Notes) ? note : $"{task.Notes}\n{note}";
                if (task.Status == HkTaskStatus.Skipped) { task.Status = HkTaskStatus.Pending; task.SkipReason = null; }   // skipped for DND: the guest now wants it
                if (kind == StayRequestKind.Cleaning) task.Priority = true;
                req.HousekeepingTaskId = task.Id; req.Status = StayRequestStatus.InProgress; req.Response = "Housekeeping has it.";
            }
            if (room.DoNotDisturb) { room.DoNotDisturb = false; room.DndSince = null; }   // asking for service lifts Do Not Disturb
        }
        if (kind == StayRequestKind.Maintenance)
        {
            req.Raise(new GuestIssueReported(s.CompanyId, s.BranchId, req.Id, room.Id, room.Number, s.GuestName, req.Details!));
            req.Status = StayRequestStatus.InProgress; req.Response = "Passed to maintenance.";
        }
        _db.StayRequests.Add(req);
        await _db.SaveChangesAsync(ct);
        try { await _notifier.BranchAsync(s.BranchId, "guest.request", new { id = req.Id, room = room.Number, kind = req.Kind.ToString(), label = GuestStayMath.Label(kind) }, ct); } catch { }
        return View(req);
    }

    public async Task<Result> CancelRequestAsync(string token, Guid requestId, CancellationToken ct)
    {
        var s = await ByTokenAsync(token, ct);
        if (s is null) return Result.Failure(Error.NotFound("Stay"));
        var r = await _db.StayRequests.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.Id == requestId && x.StayId == s.Id, ct);
        if (r is null) return Result.Failure(Error.NotFound("Request"));
        if (r.Status != StayRequestStatus.New) return Result.Failure(Error.Conflict("We are already on it — call the front desk to change it."));
        r.Status = StayRequestStatus.Cancelled; r.HandledAt = _clock.UtcNow; r.HandledByName = "Guest";
        await _db.SaveChangesAsync(ct);
        return Result.Success();
    }

    public async Task<Result> SetDoNotDisturbAsync(string token, bool on, CancellationToken ct)
    {
        var s = await ByTokenAsync(token, ct);
        if (s is null || s.Status != StayStatus.InHouse) return Result.Failure(Error.NotFound("Stay"));
        var room = await _db.Rooms.IgnoreQueryFilters().FirstAsync(x => x.Id == s.RoomId, ct);
        if (room.DoNotDisturb == on) return Result.Success();
        room.DoNotDisturb = on; room.DndSince = on ? _clock.UtcNow : null;
        await _db.SaveChangesAsync(ct);
        try { await _notifier.BranchAsync(room.BranchId, "housekeeping.room", new { roomId = room.Id, room.Number, status = room.Housekeeping.ToString(), dnd = on }, ct); } catch { }
        return Result.Success();
    }

    // ================= staff =================

    public async Task<IReadOnlyList<StayRequestDto>> ListAsync(string? status, CancellationToken ct)
    {
        var branch = await _scope.BranchIdAsync(ct);
        var q = _db.StayRequests.AsNoTracking().Where(r => r.BranchId == branch);
        q = status == "Open" ? q.Where(r => r.Status == StayRequestStatus.New || r.Status == StayRequestStatus.InProgress)
            : Enum.TryParse<StayRequestStatus>(status, true, out var st) ? q.Where(r => r.Status == st) : q;
        var list = await q.OrderByDescending(r => r.CreatedAt).Take(300).ToListAsync(ct);
        return list.Select(Dto).ToList();
    }

    private static StayRequestDto Dto(StayRequest r) => new(r.Id, r.StayId, r.RoomNumber, r.GuestName, r.Kind.ToString(), GuestStayMath.Label(r.Kind), r.Details, r.RequestedFor,
        r.Status.ToString(), r.Response, r.HousekeepingTaskId, r.CreatedAt, r.HandledAt, r.HandledByName);

    public async Task<Result<StayRequestDto>> UpdateAsync(Guid id, UpdateStayRequest u, CancellationToken ct)
    {
        var branch = await _scope.BranchIdAsync(ct);
        var r = await _db.StayRequests.FirstOrDefaultAsync(x => x.Id == id && x.BranchId == branch, ct);
        if (r is null) return Error.NotFound("Request");
        if (r.Status is StayRequestStatus.Done or StayRequestStatus.Declined or StayRequestStatus.Cancelled) return Error.Conflict("This request is closed.");
        if (!Enum.TryParse<StayRequestStatus>(u.Status, true, out var st) || st is StayRequestStatus.New or StayRequestStatus.Cancelled) return Error.Validation("Mark it in progress, done or declined.");
        if (st == StayRequestStatus.Declined && string.IsNullOrWhiteSpace(u.Response)) return Error.Validation("Tell the guest why.");
        r.Status = st;
        if (!string.IsNullOrWhiteSpace(u.Response)) r.Response = u.Response.Trim().Length > 256 ? u.Response.Trim()[..256] : u.Response.Trim();
        if (st is StayRequestStatus.Done or StayRequestStatus.Declined)
        {
            r.HandledAt = _clock.UtcNow; r.HandledBy = _user.UserId;
            r.HandledByName = _user.UserId is { } uid ? (await _users.GetNamesAsync(new[] { uid }, ct)).GetValueOrDefault(uid) ?? _user.Username : _user.Username;
        }
        await _db.SaveChangesAsync(ct);
        return Dto(r);
    }

    private async Task<string?> PublicUrlAsync(Guid branchId, CancellationToken ct)
    {
        var url = await _settings.GetAsync(branchId, "crm.messaging.public_url", ct);
        return string.IsNullOrWhiteSpace(url) ? null : url.Trim().TrimEnd('/');
    }

    /// <summary>The guest's link for a stay (made now if the stay has none; <paramref name="renew"/> replaces it so an old link stops working).</summary>
    public async Task<Result<GuestLinkDto>> LinkAsync(Guid stayId, bool renew, CancellationToken ct)
    {
        var branch = await _scope.BranchIdAsync(ct);
        var s = await _db.Stays.FirstOrDefaultAsync(x => x.Id == stayId && x.BranchId == branch, ct);
        if (s is null) return Error.NotFound("Stay");
        if (s.Status != StayStatus.InHouse) return Error.Conflict("The guest has checked out.");
        if (s.PortalToken is null || renew) { s.PortalToken = GuestStayMath.Token(); await _db.SaveChangesAsync(ct); }
        var url = await PublicUrlAsync(branch, ct);
        var guest = await _db.Guests.AsNoTracking().FirstOrDefaultAsync(g => g.Id == s.GuestId, ct);
        return new GuestLinkDto(s.PortalToken!, $"/stay/{s.PortalToken}", url is null ? null : $"{url}/stay/{s.PortalToken}", guest?.Phone, guest?.Email);
    }

    /// <summary>Sends the link to the guest by SMS and/or e-mail through the CRM message queue.</summary>
    public async Task<Result<int>> SendLinkAsync(Guid stayId, CancellationToken ct)
    {
        var link = await LinkAsync(stayId, false, ct);
        if (!link.IsSuccess) return link.Error;
        if (link.Value.PublicUrl is null) return Error.Validation("Set the public address of the server first (Settings → crm.messaging.public_url).");
        var s = await _db.Stays.AsNoTracking().FirstAsync(x => x.Id == stayId, ct);
        return await QueueLinkAsync(s, link.Value.PublicUrl, link.Value.Phone, link.Value.Email, "manual", ct);
    }

    private async Task<int> QueueLinkAsync(Stay s, string url, string? phone, string? email, string reason, CancellationToken ct)
    {
        var hotel = await _settings.GetAsync(s.BranchId, "crm.messaging.sender_name", ct);
        var name = string.IsNullOrWhiteSpace(hotel) ? "the hotel" : hotel.Trim();
        var first = s.GuestName.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? s.GuestName;
        var sent = 0;
        if (!string.IsNullOrWhiteSpace(phone)
            && await _messages.QueueAsync(new TransactionalMessage(s.CompanyId, s.GuestId, "Sms", phone, null,
                $"Welcome to {name}, {first}! Your stay page — requests, your bill and hotel info: {url}", $"stay-link:{s.Id}:{reason}:sms:{s.PortalToken}"), ct)) sent++;
        if (!string.IsNullOrWhiteSpace(email)
            && await _messages.QueueAsync(new TransactionalMessage(s.CompanyId, s.GuestId, "Email", email, $"Your stay at {name}",
                $"Dear {first},\n\nWelcome to {name}. From your stay page you can ask for housekeeping or anything else, see your bill as it grows, pay it, and find hotel information:\n\n{url}\n\nKeep this link private: anyone with it can see your bill.\n\nEnjoy your stay.",
                $"stay-link:{s.Id}:{reason}:email:{s.PortalToken}"), ct)) sent++;
        return sent;
    }

    /// <summary>At check-in: every new stay gets its link, sent to the guest when the property has switched that on and the server is reachable.</summary>
    public async Task OnCheckedInAsync(IReadOnlyList<Guid> stayIds, CancellationToken ct)
    {
        var stays = await _db.Stays.AsNoTracking().Where(x => stayIds.Contains(x.Id)).ToListAsync(ct);
        foreach (var s in stays)
        {
            if (!string.Equals(await _settings.GetAsync(s.BranchId, "frontdesk.stay_link_on_checkin", ct), "true", StringComparison.OrdinalIgnoreCase)) continue;
            var url = await PublicUrlAsync(s.BranchId, ct);
            if (url is null || s.PortalToken is null) continue;
            var guest = await _db.Guests.AsNoTracking().FirstOrDefaultAsync(g => g.Id == s.GuestId, ct);
            try { await QueueLinkAsync(s, $"{url}/stay/{s.PortalToken}", guest?.Phone, guest?.Email, "checkin", ct); } catch { /* the desk can send it again */ }
        }
    }
}

/// <summary>Records a balance the guest paid from their stay page once the gateway confirms it.</summary>
public sealed class GuestFolioPaymentHandler : IDomainEventHandler<GatewayChargeSucceeded>
{
    private readonly FrontOfficeService _office;
    public GuestFolioPaymentHandler(FrontOfficeService office) { _office = office; }

    public async Task HandleAsync(GatewayChargeSucceeded e, CancellationToken ct)
    {
        if (e.Purpose != ChargePurposes.GuestFolio) return;
        try { await _office.AddGuestGatewayPaymentAsync(e.CompanyId, e.BranchId, e.PurposeId, e.ChargeId, ct); }
        catch (DbUpdateException) { }   // recorded at the same moment from the guest's page
    }
}
