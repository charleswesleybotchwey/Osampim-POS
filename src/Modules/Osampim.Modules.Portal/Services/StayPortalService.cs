using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Osampim.Modules.Catalogue.Contracts;
using Osampim.Modules.FrontDesk.Contracts;
using Osampim.Modules.Payments.Contracts;
using Osampim.Modules.Portal.Domain;
using Osampim.Modules.Portal.Dtos;
using Osampim.Modules.Portal.Persistence;
using Osampim.Modules.Sales.Events;
using Osampim.Shared.Abstractions;
using Osampim.Shared.Results;

namespace Osampim.Modules.Portal.Services;

/// <summary>
/// Sprint 4.4 — the in-house guest's stay page (<c>/stay/{token}</c>): their bill and paying it, requests, Do Not Disturb, room service from the
/// property's room-service outlet, and the digital concierge (Wi-Fi, check-out time, the hotel guide). FrontDesk owns the stay; this adds the site's parts.
/// </summary>
public sealed class StayPortalService
{
    public static readonly string[] GuideCategories = { "Hotel", "Dining", "Wellness", "Transport", "Explore", "Emergency" };
    private const int MaxPendingRoomService = 3;

    private readonly PortalDbContext _db;
    private readonly PortalContext _ctx;
    private readonly IGuestStays _stays;
    private readonly IGatewayCharges _gateway;
    private readonly IMenuReader _menu;
    private readonly IOutletScope _outlets;
    private readonly INotifier _notifier;

    public StayPortalService(PortalDbContext db, PortalContext ctx, IGuestStays stays, IGatewayCharges gateway, IMenuReader menu, IOutletScope outlets, INotifier notifier)
    {
        _db = db; _ctx = ctx; _stays = stays; _gateway = gateway; _menu = menu; _outlets = outlets; _notifier = notifier;
    }

    private static bool Plausible(string token) => !string.IsNullOrWhiteSpace(token) && token.Length <= 32;

    private async Task<string> CurrencyAsync(Guid branchId, CancellationToken ct) => (await _ctx.Branches.FindAsync(branchId, ct))?.Currency ?? "GHS";

    private async Task<Guid?> RoomServiceOutletAsync(Site? site, Guid branchId, CancellationToken ct)
    {
        if (site?.RoomServiceOutletId is not { } outletId) return null;
        var outlet = (await _ctx.Branches.ListOutletsAsync(branchId, ct)).FirstOrDefault(o => o.OutletId == outletId);
        return outlet is { IsActive: true } ? outletId : null;
    }

    private async Task<PublicPayOptions?> PayOptionsAsync(GuestStayView v, CancellationToken ct)
    {
        if (v.Status != "InHouse" || v.Balance <= 0.004m) return null;
        var g = await _gateway.InfoAsync(v.CompanyId, ct);
        return g.Enabled && (g.MobileMoney || g.PaymentLinks) ? new PublicPayOptions(Math.Round(v.Balance, 2), g.MobileMoney, g.PaymentLinks, g.Networks) : null;
    }

    public async Task<Result<PublicStayDto>> ViewAsync(string token, CancellationToken ct)
    {
        if (!Plausible(token) || await _stays.StayAsync(token, ct) is not { } v) return Error.NotFound("This link is not in use");
        var site = await _db.Sites.AsNoTracking().FirstOrDefaultAsync(x => x.BranchId == v.BranchId, ct);
        var branch = await _ctx.Branches.FindAsync(v.BranchId, ct);
        var guide = await _db.GuideEntries.AsNoTracking().Where(x => x.BranchId == v.BranchId && x.IsActive).OrderBy(x => x.SortOrder).ThenBy(x => x.Title).ToListAsync(ct);
        var orders = await _db.GuestRequests.AsNoTracking().Where(x => x.StayId == v.StayId).OrderByDescending(x => x.CreatedAt).Take(20).ToListAsync(ct);
        var roomService = v.Status == "InHouse" ? await RoomServiceOutletAsync(site, v.BranchId, ct) : null;
        return new PublicStayDto(v.GuestName, v.RoomNumber, v.RoomType, v.Arrival, v.Departure, v.Status, v.DoNotDisturb, branch?.Currency ?? "GHS",
            site?.Title ?? branch?.Name ?? "Your hotel", site?.AccentColor, site?.Phone, site?.WhatsApp, site?.WifiName, site?.WifiPassword, site?.CheckoutTime,
            v.FolioNumber, v.Balance, v.Folio, await PayOptionsAsync(v, ct), v.Requests,
            roomService is not null, orders.Select(o => new PublicRequestDto(o.Id, o.Kind, o.Status, o.CreatedAt, o.HandledAt, o.RejectReason, o.OrderNumber, QrService.Items(o), o.EstimatedTotal)).ToList(),
            guide.Select(g => new GuideEntryPublicDto(g.Id, g.Category, g.Title, g.Body, g.Hours, g.Phone, g.Url)).ToList());
    }

    public Task<Result<GuestRequestView>> RequestAsync(string token, GuestRequestInput r, CancellationToken ct) =>
        Plausible(token) ? _stays.RequestAsync(token, r, ct) : Task.FromResult<Result<GuestRequestView>>(Error.NotFound("This link is not in use"));

    public Task<Result> CancelRequestAsync(string token, Guid id, CancellationToken ct) =>
        Plausible(token) ? _stays.CancelRequestAsync(token, id, ct) : Task.FromResult(Result.Failure(Error.NotFound("This link is not in use")));

    public Task<Result> DoNotDisturbAsync(string token, bool on, CancellationToken ct) =>
        Plausible(token) ? _stays.SetDoNotDisturbAsync(token, on, ct) : Task.FromResult(Result.Failure(Error.NotFound("This link is not in use")));

    // ================= paying the bill =================

    private static PublicChargeDto Public(ChargeView c) => new(c.Id, c.Status, c.Message, c.CheckoutUrl, c.NeedsOtp, c.Amount, c.Network, c.PhoneMasked);

    /// <summary>Starts paying the whole balance: the amount is always the folio's balance now, never what the page sends.</summary>
    public async Task<Result<PublicChargeDto>> PayAsync(string token, PublicPayRequest r, CancellationToken ct)
    {
        if (!Plausible(token) || await _stays.StayAsync(token, ct) is not { } v) return Error.NotFound("This link is not in use");
        if (await PayOptionsAsync(v, ct) is not { } options) return Error.Conflict("Nothing is due on your bill now.");
        var started = await _gateway.StartAsync(new StartCharge(Guid.NewGuid(), v.CompanyId, v.BranchId, ChargePurposes.GuestFolio, v.FolioId, v.FolioNumber, options.AmountDue,
            r.Channel, r.Phone, r.Network, r.Email, v.GuestName, null, $"Guest, room {v.RoomNumber}", $"/stay/{token}"), ct);
        return started.IsSuccess ? Public(started.Value) : started.Error;
    }

    private async Task<(GuestStayView? Stay, ChargeView? Charge)> ChargeForAsync(string token, Guid chargeId, CancellationToken ct)
    {
        if (!Plausible(token) || await _stays.StayAsync(token, ct) is not { } v) return (null, null);
        var c = await _gateway.GetAsync(v.CompanyId, chargeId, ct);
        return c is not null && c.Purpose == ChargePurposes.GuestFolio && c.PurposeId == v.FolioId ? (v, c) : (v, null);
    }

    public async Task<Result<PublicChargeDto>> PayStatusAsync(string token, Guid chargeId, CancellationToken ct)
    {
        var (v, c) = await ChargeForAsync(token, chargeId, ct);
        if (v is null || c is null) return Error.NotFound("Payment");
        c = await _gateway.CheckAsync(v.CompanyId, chargeId, ct) ?? c;
        if (c.Status == "Succeeded" && c.ClaimedBy is null)
        {
            try { await _stays.AddGatewayPaymentAsync(v.CompanyId, v.BranchId, v.FolioId, chargeId, ct); }
            catch (DbUpdateException) { }   // recorded at the same moment from the provider's callback
        }
        return Public(c);
    }

    public async Task<Result<PublicChargeDto>> PayOtpAsync(string token, Guid chargeId, PublicOtpRequest r, CancellationToken ct)
    {
        var (v, c) = await ChargeForAsync(token, chargeId, ct);
        if (v is null || c is null) return Error.NotFound("Payment");
        var sent = await _gateway.SubmitOtpAsync(v.CompanyId, chargeId, r.Otp, ct);
        return sent.IsSuccess ? Public(sent.Value) : sent.Error;
    }

    // ================= room service =================

    public async Task<Result<PublicMenu>> MenuAsync(string token, CancellationToken ct)
    {
        if (!Plausible(token) || await _stays.StayAsync(token, ct) is not { Status: "InHouse" } v) return Error.NotFound("This link is not in use");
        var site = await _db.Sites.AsNoTracking().FirstOrDefaultAsync(x => x.BranchId == v.BranchId, ct);
        if (await RoomServiceOutletAsync(site, v.BranchId, ct) is not { } outletId) return Error.NotFound("Room service is not offered online");
        return await _menu.MenuAsync(v.CompanyId, outletId, await _outlets.VendorForOutletAsync(outletId, ct) is not null, _ctx.Now, ct);
    }

    /// <summary>The hidden request point behind room service at an outlet (made on first use).</summary>
    private async Task<QrPoint> RoomServicePointAsync(Guid companyId, Guid branchId, Guid outletId, CancellationToken ct)
    {
        var p = await _db.QrPoints.FirstOrDefaultAsync(x => x.OutletId == outletId && x.Kind == QrKind.RoomService, ct);
        if (p is not null) return p;
        p = new QrPoint { CompanyId = companyId, BranchId = branchId, OutletId = outletId, Kind = QrKind.RoomService, Label = "Room service", Token = PortalMath.Token(), CreatedAt = _ctx.Now };
        _db.QrPoints.Add(p);
        return p;
    }

    /// <summary>A room-service order: lands in the outlet's guest-order queue like a QR order, labelled with the room; staff accept it onto a bill and charge it to the room.</summary>
    public async Task<Result<PublicRequestDto>> OrderAsync(string token, PublicRoomServiceRequest r, CancellationToken ct)
    {
        if (!Plausible(token) || await _stays.StayAsync(token, ct) is not { Status: "InHouse" } v) return Error.NotFound("This link is not in use");
        if (await _db.GuestRequests.AsNoTracking().FirstOrDefaultAsync(x => x.Id == r.Id, ct) is { } done)
            return done.StayId == v.StayId ? new PublicRequestDto(done.Id, done.Kind, done.Status, done.CreatedAt, done.HandledAt, done.RejectReason, done.OrderNumber, QrService.Items(done), done.EstimatedTotal)
                : Error.Conflict("Please try again.");
        var site = await _db.Sites.AsNoTracking().FirstOrDefaultAsync(x => x.BranchId == v.BranchId, ct);
        if (await RoomServiceOutletAsync(site, v.BranchId, ct) is not { } outletId) return Error.NotFound("Room service is not offered online");
        var note = string.IsNullOrWhiteSpace(r.Note) ? null : r.Note.Trim();
        if (note?.Length > 256) return Error.Validation("Keep the note under 256 characters.");
        var pending = await _db.GuestRequests.CountAsync(x => x.StayId == v.StayId && x.Status == RequestStatus.Pending, ct);
        if (pending >= MaxPendingRoomService) return Error.Conflict("Your earlier orders are still waiting. Please call the front desk.");
        var menu = await _menu.MenuAsync(v.CompanyId, outletId, await _outlets.VendorForOutletAsync(outletId, ct) is not null, _ctx.Now, ct);
        var (items, error) = PortalMath.PriceCart(menu, r.Items);
        if (error is not null) return Error.Validation(error);
        var point = await RoomServicePointAsync(v.CompanyId, v.BranchId, outletId, ct);
        var label = $"Room {v.RoomNumber} · {v.GuestName}";
        var request = new GuestRequest(r.Id)
        {
            CompanyId = v.CompanyId, BranchId = v.BranchId, OutletId = outletId, QrPointId = point.Id, Label = label.Length > 64 ? label[..64] : label, Kind = RequestKind.Order,
            CustomerName = v.GuestName.Length > 64 ? v.GuestName[..64] : v.GuestName, Note = note, AccessKey = PortalMath.Token(), CreatedAt = _ctx.Now, StayId = v.StayId,
            ItemsJson = JsonSerializer.Serialize(items, QrService.Json), ItemCount = items!.Sum(i => i.Qty), EstimatedTotal = PortalMath.Estimate(items!)
        };
        _db.GuestRequests.Add(request);
        await _db.SaveChangesAsync(ct);
        try { await _notifier.OutletAsync(outletId, "qr.request", new { request.Id, request.Kind, request.Label, request.ItemCount }, ct); } catch { }
        return new PublicRequestDto(request.Id, request.Kind, request.Status, request.CreatedAt, null, null, null, items!, request.EstimatedTotal);
    }

    // ================= staff: the hotel guide =================

    public async Task<IReadOnlyList<GuideEntryDto>> GuideAsync(Guid? branchId, CancellationToken ct)
    {
        var branch = await _ctx.BranchAsync(branchId, ct);
        var rows = await _db.GuideEntries.AsNoTracking().Where(x => x.CompanyId == _ctx.CompanyId && x.BranchId == branch).OrderBy(x => x.SortOrder).ThenBy(x => x.Title).ToListAsync(ct);
        return rows.Select(Dto).ToList();
    }

    private static GuideEntryDto Dto(GuideEntry g) => new(g.Id, g.BranchId, g.Category, g.Title, g.Body, g.Hours, g.Phone, g.Url, g.SortOrder, g.IsActive, g.UpdatedAt, g.UpdatedByName);

    public static string? CheckGuide(SaveGuideEntryRequest r)
    {
        if (!GuideCategories.Contains(r.Category)) return $"Choose a section: {string.Join(", ", GuideCategories)}.";
        if (string.IsNullOrWhiteSpace(r.Title) || r.Title.Trim().Length > 128) return "Give it a title (at most 128 characters).";
        if (string.IsNullOrWhiteSpace(r.Body) || r.Body.Trim().Length > 2000) return "Write the text (at most 2000 characters).";
        if (r.Hours?.Trim().Length > 64 || r.Phone?.Trim().Length > 32) return "Keep the hours and phone short.";
        if (!string.IsNullOrWhiteSpace(r.Url) && (r.Url.Trim().Length > 512 || !Uri.TryCreate(r.Url.Trim(), UriKind.Absolute, out var u) || u.Scheme is not ("https" or "http")))
            return "The link must be a web address starting with https://.";
        return null;
    }

    public async Task<Result<GuideEntryDto>> SaveGuideAsync(Guid? id, SaveGuideEntryRequest r, CancellationToken ct)
    {
        if (CheckGuide(r) is { } why) return Error.Validation(why);
        var branch = await _ctx.BranchAsync(r.BranchId, ct);
        GuideEntry? g;
        if (id is { } existing)
        {
            g = await _db.GuideEntries.FirstOrDefaultAsync(x => x.Id == existing && x.CompanyId == _ctx.CompanyId, ct);
            if (g is null) return Error.NotFound("Guide entry");
        }
        else
        {
            g = new GuideEntry { CompanyId = _ctx.CompanyId, BranchId = branch };
            _db.GuideEntries.Add(g);
        }
        static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
        g.Category = r.Category; g.Title = r.Title.Trim(); g.Body = r.Body.Trim(); g.Hours = Clean(r.Hours); g.Phone = Clean(r.Phone); g.Url = Clean(r.Url);
        g.SortOrder = r.SortOrder; g.IsActive = r.IsActive; g.UpdatedAt = _ctx.Now; g.UpdatedByName = await _ctx.UserNameAsync(ct);
        try { await _db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return Error.Conflict("Someone else changed this entry. Reload and try again."); }
        return Dto(g);
    }

    public async Task<Result> DeleteGuideAsync(Guid id, CancellationToken ct)
    {
        var g = await _db.GuideEntries.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == _ctx.CompanyId, ct);
        if (g is null) return Result.Failure(Error.NotFound("Guide entry"));
        _db.GuideEntries.Remove(g);
        await _db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
