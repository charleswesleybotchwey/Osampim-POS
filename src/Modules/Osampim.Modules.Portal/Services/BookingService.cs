using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Osampim.Modules.Crm.Contracts;
using Osampim.Modules.FrontDesk.Contracts;
using Osampim.Modules.Payments.Contracts;
using Osampim.Modules.Portal.Domain;
using Osampim.Modules.Portal.Dtos;
using Osampim.Modules.Portal.Persistence;
using Osampim.Shared.Abstractions;
using Osampim.Shared.Results;

namespace Osampim.Modules.Portal.Services;

/// <summary>
/// Room bookings from the public site: creating them through the front desk's rules, the guest's private link, the deposit hold
/// (unpaid bookings release their rooms when the hold ends) and the messages that tell the guest where they stand.
/// </summary>
public sealed class BookingService
{
    private readonly PortalDbContext _db;
    private readonly PortalContext _ctx;
    private readonly SiteService _sites;
    private readonly IOnlineReservations _online;
    private readonly ITransactionalMessages _messages;
    private readonly IClock _clock;
    private readonly IGatewayCharges _gateway;

    public BookingService(PortalDbContext db, PortalContext ctx, SiteService sites, IOnlineReservations online, ITransactionalMessages messages, IClock clock, IGatewayCharges gateway)
    {
        _db = db; _ctx = ctx; _sites = sites; _online = online; _messages = messages; _clock = clock; _gateway = gateway;
    }

    // ================= public =================

    public async Task<Result<OnlineSearchResult>> SearchAsync(string? branch, DateOnly arrival, DateOnly departure, int adults, int children, CancellationToken ct)
    {
        if (await _sites.ResolveAsync(branch, ct) is not { } found || !found.Site.BookingEnabled) return Error.NotFound("Online booking");
        return await _online.SearchAsync(found.Site.CompanyId, found.Site.BranchId, new OnlineSearch(arrival, departure, adults, children), ct);
    }

    public async Task<Result<PublicBookingCreatedDto>> CreateAsync(PublicBookingRequest r, CancellationToken ct)
    {
        if (!string.IsNullOrEmpty(r.Website)) return Error.Validation("Please try again.");
        if (!r.AcceptTerms) return Error.Validation("Please read and accept the booking terms.");
        if (r.Rooms is null || r.Rooms.Count == 0) return Error.Validation("Choose at least one room.");
        if (r.Rooms.Any(x => x.Quantity is < 1 or > 10)) return Error.Validation("Choose between 1 and 10 rooms of a kind.");
        if (r.Guest is null) return Error.Validation("Enter the guest's details.");
        if (await _sites.ResolveAsync(r.Branch, ct) is not { } found || !found.Site.BookingEnabled) return Error.Conflict("Online booking is closed. Please contact us.");
        var (site, branch) = found;

        var rooms = r.Rooms.SelectMany(x => Enumerable.Repeat(new OnlineRoomRequest(x.RoomTypeId, x.RatePlanId, x.Adults, x.Children), x.Quantity)).ToList();
        var id = Guid.NewGuid();
        var booked = await _online.BookAsync(site.CompanyId, site.BranchId,
            new OnlineBookingRequest(id, r.Arrival, r.Departure, rooms, new OnlineGuest(r.Guest.FullName ?? "", r.Guest.Phone, r.Guest.Email, r.Guest.Nationality), r.SpecialRequests, r.Eta), ct);
        if (booked.IsFailure) return booked.Error;
        var b = booked.Value;
        var held = b.Status == "Tentative";
        var row = new OnlineBooking
        {
            CompanyId = site.CompanyId, BranchId = site.BranchId, ReservationId = b.ReservationId, Number = b.Number, Token = PortalMath.Token(), GuestId = b.GuestId,
            GuestName = r.Guest.FullName!.Trim(), Email = Clean(r.Guest.Email)?.ToLowerInvariant(), Phone = Clean(r.Guest.Phone), Arrival = r.Arrival, Departure = r.Departure,
            GrandTotal = b.GrandTotal, DepositRequired = b.DepositRequired, State = held ? BookingState.Held : BookingState.Confirmed,
            HoldUntil = held ? PortalMath.HoldUntil(_clock.UtcNow, site.HoldHours, r.Arrival, _clock.TimeZone) : null,
            CreatedAt = _clock.UtcNow, ConfirmedAt = held ? null : _clock.UtcNow, LastStatus = b.Status
        };
        _db.OnlineBookings.Add(row);
        await _db.SaveChangesAsync(ct);
        await NotifyAsync(row, held ? "received" : "confirmed", site, branch.Currency, ct);
        return new PublicBookingCreatedDto(row.Token, row.Number, b.Status);
    }

    private Task<OnlineBooking?> ByTokenAsync(string token, bool tracking, CancellationToken ct)
    {
        var q = _db.OnlineBookings.Where(x => x.Token == token);
        return (tracking ? q : q.AsNoTracking()).FirstOrDefaultAsync(ct);
    }

    public async Task<Result<PublicBookingDto>> ViewAsync(string token, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(token) || token.Length > 32) return Error.NotFound("Booking");
        var row = await ByTokenAsync(token, false, ct);
        if (row is null) return Error.NotFound("Booking");
        var view = await _online.ViewAsync(row.CompanyId, row.ReservationId, ct);
        if (view is null) return Error.NotFound("Booking");
        var site = await _db.Sites.AsNoTracking().FirstOrDefaultAsync(x => x.BranchId == row.BranchId, ct);
        var branch = await _ctx.Branches.FindAsync(row.BranchId, ct);
        return new PublicBookingDto(row.Token, view, row.State.ToString(), row.State == BookingState.Held ? row.HoldUntil : null, branch?.Currency ?? "GHS",
            site?.Title ?? branch?.Name ?? "", site?.PaymentInstructions, site?.Phone, site?.Email, site?.WhatsApp, await PayOptionsAsync(row, view, ct));
    }

    // ================= paying the deposit online =================

    private static decimal Due(OnlineBookingView v) => Math.Max(0m, Math.Round(v.DepositRequired - v.DepositPaid, 2));

    private async Task<PublicPayOptions?> PayOptionsAsync(OnlineBooking row, OnlineBookingView view, CancellationToken ct)
    {
        if (row.State is not (BookingState.Held or BookingState.Confirmed) || Due(view) <= 0) return null;
        var g = await _gateway.InfoAsync(row.CompanyId, ct);
        return g.Enabled && (g.MobileMoney || g.PaymentLinks) ? new PublicPayOptions(Due(view), g.MobileMoney, g.PaymentLinks, g.Networks) : null;
    }

    private static PublicChargeDto Public(ChargeView c) => new(c.Id, c.Status, c.Message, c.CheckoutUrl, c.NeedsOtp, c.Amount, c.Network, c.PhoneMasked);

    /// <summary>Starts the deposit payment from the guest's own page: the amount is always what is still due, never what the page sends.</summary>
    public async Task<Result<PublicChargeDto>> PayAsync(string token, PublicPayRequest r, CancellationToken ct)
    {
        var row = string.IsNullOrWhiteSpace(token) || token.Length > 32 ? null : await ByTokenAsync(token, false, ct);
        if (row is null) return Error.NotFound("Booking");
        var view = await _online.ViewAsync(row.CompanyId, row.ReservationId, ct);
        if (view is null) return Error.NotFound("Booking");
        if (await PayOptionsAsync(row, view, ct) is not { } options) return Error.Conflict("Nothing is due on this booking now.");
        if (row.State == BookingState.Held && row.HoldUntil is { } until && until <= _clock.UtcNow) return Error.Conflict("The time to pay the deposit has passed. Please contact us.");
        var started = await _gateway.StartAsync(new StartCharge(Guid.NewGuid(), row.CompanyId, row.BranchId, ChargePurposes.OnlineBooking, row.ReservationId, row.Number, options.AmountDue,
            r.Channel, r.Phone, r.Network, string.IsNullOrWhiteSpace(r.Email) ? row.Email : r.Email, row.GuestName, null, "Booking site", $"/book/b/{row.Token}"), ct);
        return started.IsSuccess ? Public(started.Value) : started.Error;
    }

    private async Task<(OnlineBooking? Row, ChargeView? Charge)> ChargeForAsync(string token, Guid chargeId, CancellationToken ct)
    {
        var row = string.IsNullOrWhiteSpace(token) || token.Length > 32 ? null : await ByTokenAsync(token, false, ct);
        if (row is null) return (null, null);
        var c = await _gateway.GetAsync(row.CompanyId, chargeId, ct);
        return c is not null && c.Purpose == ChargePurposes.OnlineBooking && c.PurposeId == row.ReservationId ? (row, c) : (row, null);
    }

    /// <summary>The guest's page asks while it waits; once the provider confirms, the deposit is recorded on the booking straight away.</summary>
    public async Task<Result<PublicChargeDto>> PayStatusAsync(string token, Guid chargeId, CancellationToken ct)
    {
        var (row, c) = await ChargeForAsync(token, chargeId, ct);
        if (row is null || c is null) return Error.NotFound("Payment");
        c = await _gateway.CheckAsync(row.CompanyId, chargeId, ct) ?? c;
        if (c.Status == "Succeeded" && c.ClaimedBy is null)
        {
            try { await _online.AddGatewayDepositAsync(row.CompanyId, row.BranchId, row.ReservationId, chargeId, ct); }
            catch (DbUpdateException) { }   // recorded at the same moment from the provider's callback
        }
        return Public(c);
    }

    public async Task<Result<PublicChargeDto>> PayOtpAsync(string token, Guid chargeId, PublicOtpRequest r, CancellationToken ct)
    {
        var (row, c) = await ChargeForAsync(token, chargeId, ct);
        if (row is null || c is null) return Error.NotFound("Payment");
        var sent = await _gateway.SubmitOtpAsync(row.CompanyId, chargeId, r.Otp, ct);
        return sent.IsSuccess ? Public(sent.Value) : sent.Error;
    }

    /// <summary>A deposit verified by the gateway (callback or background check) after the guest left the page.</summary>
    public async Task OnChargeSucceededAsync(GatewayChargeSucceeded e, CancellationToken ct)
    {
        if (e.Purpose != ChargePurposes.OnlineBooking) return;
        await _online.AddGatewayDepositAsync(e.CompanyId, e.BranchId, e.PurposeId, e.ChargeId, ct);
    }

    public async Task<Result<PublicBookingDto>> CancelAsync(string token, PublicCancelRequest r, CancellationToken ct)
    {
        var row = string.IsNullOrWhiteSpace(token) || token.Length > 32 ? null : await ByTokenAsync(token, true, ct);
        if (row is null) return Error.NotFound("Booking");
        var reason = r.Reason?.Trim();
        if (reason?.Length > 200) reason = reason[..200];
        var cancelled = await _online.CancelByGuestAsync(row.CompanyId, row.ReservationId, reason, ct);
        if (cancelled.IsFailure) return cancelled.Error;
        if (row.State is BookingState.Held or BookingState.Confirmed)
        {
            row.State = BookingState.Cancelled; row.ClosedAt = _clock.UtcNow; row.HoldUntil = null; row.LastStatus = "Cancelled";
            await _db.SaveChangesAsync(ct);
            var site = await _db.Sites.AsNoTracking().FirstOrDefaultAsync(x => x.BranchId == row.BranchId, ct);
            if (site is not null) await NotifyAsync(row, "cancelled", site, (await _ctx.Branches.FindAsync(row.BranchId, ct))?.Currency ?? "GHS", ct);
        }
        return await ViewAsync(token, ct);
    }

    // ================= staff =================

    public async Task<IReadOnlyList<OnlineBookingDto>> ListAsync(Guid? branchId, BookingState? state, CancellationToken ct)
    {
        var branch = await _ctx.BranchAsync(branchId, ct);
        var q = _db.OnlineBookings.AsNoTracking().Where(x => x.CompanyId == _ctx.CompanyId && x.BranchId == branch);
        if (state is { } s) q = q.Where(x => x.State == s);
        var rows = await q.OrderByDescending(x => x.CreatedAt).Take(300).ToListAsync(ct);
        var url = await _ctx.PublicUrlAsync(branch, ct);
        return rows.Select(x => new OnlineBookingDto(x.Id, x.ReservationId, x.Number, x.GuestName, x.Email, x.Phone, x.Arrival, x.Departure, x.GrandTotal, x.DepositRequired, x.State,
            x.LastStatus, x.HoldUntil, x.CreatedAt, x.ConfirmedAt, Link(url, x.Token))).ToList();
    }

    /// <summary>Releases an unpaid online booking now (e.g. the guest said they will not pay), as the hold ending would.</summary>
    public async Task<Result<OnlineBookingDto>> ReleaseAsync(Guid id, CancellationToken ct)
    {
        var row = await _db.OnlineBookings.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == _ctx.CompanyId, ct);
        if (row is null) return Error.NotFound("Online booking");
        if (row.State != BookingState.Held) return Error.Conflict($"Booking {row.Number} is {row.State.ToString().ToLowerInvariant()}, not waiting for a deposit.");
        if (!await _online.ExpireUnpaidAsync(row.CompanyId, row.ReservationId, $"Online booking released by {await _ctx.UserNameAsync(ct)}: deposit not received", ct))
            return Error.Conflict($"Booking {row.Number} has its deposit or was changed at the desk; it was not released.");
        row.State = BookingState.Expired; row.ClosedAt = _clock.UtcNow; row.HoldUntil = null; row.LastStatus = "Cancelled";
        await _db.SaveChangesAsync(ct);
        var site = await _db.Sites.AsNoTracking().FirstOrDefaultAsync(x => x.BranchId == row.BranchId, ct);
        if (site is not null) await NotifyAsync(row, "expired", site, (await _ctx.Branches.FindAsync(row.BranchId, ct))?.Currency ?? "GHS", ct);
        var url = await _ctx.PublicUrlAsync(row.BranchId, ct);
        return new OnlineBookingDto(row.Id, row.ReservationId, row.Number, row.GuestName, row.Email, row.Phone, row.Arrival, row.Departure, row.GrandTotal, row.DepositRequired,
            row.State, row.LastStatus, row.HoldUntil, row.CreatedAt, row.ConfirmedAt, Link(url, row.Token));
    }

    public static string Link(string? publicUrl, string token) => $"{publicUrl}/book/b/{token}";

    // ================= holds and status (worker, events) =================

    /// <summary>Releases unpaid bookings whose hold has ended. Returns how many were cancelled.</summary>
    public async Task<int> ExpireHoldsAsync(CancellationToken ct)
    {
        var now = _clock.UtcNow;
        var due = await _db.OnlineBookings.Where(x => x.State == BookingState.Held && x.HoldUntil != null && x.HoldUntil <= now).OrderBy(x => x.HoldUntil).Take(100).ToListAsync(ct);
        var expired = 0;
        foreach (var row in due)
        {
            // A payment the guest started is still waiting for approval (or was approved and is being recorded): give it time.
            var charges = await _gateway.ForPurposeAsync(row.CompanyId, ChargePurposes.OnlineBooking, row.ReservationId, ct);
            if (charges.Any(c => c.Status == "Pending" || (c.Status == "Succeeded" && c.ClaimedBy is null))) continue;
            if (await _online.ExpireUnpaidAsync(row.CompanyId, row.ReservationId, $"Online booking: deposit not received by {TimeZoneInfo.ConvertTime(row.HoldUntil!.Value, _clock.TimeZone):d MMM HH:mm}", ct))
            {
                row.State = BookingState.Expired; row.ClosedAt = now; row.LastStatus = "Cancelled";
                expired++;
                await _db.SaveChangesAsync(ct);
                var site = await _db.Sites.AsNoTracking().FirstOrDefaultAsync(x => x.BranchId == row.BranchId, ct);
                if (site is not null) await NotifyAsync(row, "expired", site, (await _ctx.Branches.FindAsync(row.BranchId, ct))?.Currency ?? "GHS", ct);
                continue;
            }
            // Paid, confirmed or changed at the desk meanwhile: follow the booking as it is now and stop holding.
            var view = await _online.ViewAsync(row.CompanyId, row.ReservationId, ct);
            Apply(row, view?.Status ?? "Cancelled", now);
            row.HoldUntil = null;
            await _db.SaveChangesAsync(ct);
        }
        return expired;
    }

    /// <summary>Follows the reservation's status (desk deposits, cancellations, check-in) and tells the guest when it is confirmed.</summary>
    public async Task OnReservationChangedAsync(ReservationChanged e, CancellationToken ct)
    {
        var row = await _db.OnlineBookings.FirstOrDefaultAsync(x => x.ReservationId == e.ReservationId, ct);
        if (row is null) return;
        var wasHeld = row.State == BookingState.Held;
        row.Arrival = e.Arrival; row.Departure = e.Departure; row.DepositRequired = e.DepositRequired;
        Apply(row, e.Status, _clock.UtcNow);
        await _db.SaveChangesAsync(ct);
        if (wasHeld && row.State == BookingState.Confirmed)
        {
            var site = await _db.Sites.AsNoTracking().FirstOrDefaultAsync(x => x.BranchId == row.BranchId, ct);
            if (site is not null) await NotifyAsync(row, "confirmed", site, (await _ctx.Branches.FindAsync(row.BranchId, ct))?.Currency ?? "GHS", ct);
        }
    }

    public static void Apply(OnlineBooking row, string status, DateTimeOffset now)
    {
        row.LastStatus = status;
        switch (status)
        {
            case "Confirmed" when row.State == BookingState.Held:
                row.State = BookingState.Confirmed; row.ConfirmedAt = now; row.HoldUntil = null; break;
            case "Cancelled" or "NoShow" when row.State is BookingState.Held or BookingState.Confirmed:
                row.State = BookingState.Cancelled; row.ClosedAt = now; row.HoldUntil = null; break;
            case "CheckedIn" or "CheckedOut" when row.State is not BookingState.Completed:
                row.State = BookingState.Completed; row.ClosedAt ??= now; row.HoldUntil = null; break;
        }
    }

    // ================= messages =================

    private async Task NotifyAsync(OnlineBooking row, string kind, Site site, string currency, CancellationToken ct)
    {
        var url = await _ctx.PublicUrlAsync(row.BranchId, ct);
        var text = BookingText(kind, row, site.Title, currency, site.PaymentInstructions, url is null ? null : Link(url, row.Token), _clock.TimeZone);
        var channel = row.Email is not null ? "Email" : row.Phone is not null ? "Sms" : null;
        if (channel is null) return;
        await _messages.QueueAsync(new TransactionalMessage(row.CompanyId, row.GuestId, channel, row.Email ?? row.Phone!, text.Subject, channel == "Email" ? text.Body : text.Short,
            $"booking:{row.ReservationId:N}:{kind}"), ct);
    }

    /// <summary>The guest's messages: received (deposit due), confirmed, cancelled, expired. Short is the SMS version.</summary>
    public static (string Subject, string Body, string Short) BookingText(string kind, OnlineBooking b, string hotel, string currency, string? payment, string? link, TimeZoneInfo tz)
    {
        var c = CultureInfo.InvariantCulture;
        var nights = b.Departure.DayNumber - b.Arrival.DayNumber;
        var stay = $"{b.Arrival.ToString("ddd d MMM yyyy", c)} to {b.Departure.ToString("ddd d MMM yyyy", c)} ({nights} night{(nights == 1 ? "" : "s")})";
        var money = (decimal v) => $"{currency} {v.ToString("N2", c)}";
        var linkLine = link is null ? "" : $"\n\nView or manage your booking: {link}";
        var shortLink = link is null ? "" : $" {link}";
        switch (kind)
        {
            case "received":
                var until = b.HoldUntil is { } h ? TimeZoneInfo.ConvertTime(h, tz).ToString("ddd d MMM, HH:mm", c) : "";
                return ($"Booking {b.Number} received – {hotel}",
                    $"Dear {b.GuestName},\n\nThank you for booking with {hotel}. Your booking {b.Number} for {stay} is held for you until {until}.\n\n" +
                    $"To confirm it, please pay the deposit of {money(b.DepositRequired)} (total for the stay {money(b.GrandTotal)}). Use {b.Number} as the payment reference.\n" +
                    (string.IsNullOrWhiteSpace(payment) ? "" : $"{payment.Trim()}\n") +
                    $"If the deposit has not reached us by then, the booking is released.{linkLine}\n\n{hotel}",
                    $"{hotel}: booking {b.Number} held until {until}. Pay deposit {money(b.DepositRequired)}, ref {b.Number}.{shortLink}");
            case "confirmed":
                return ($"Booking {b.Number} confirmed – {hotel}",
                    $"Dear {b.GuestName},\n\nYour booking {b.Number} at {hotel} for {stay} is confirmed. Total for the stay: {money(b.GrandTotal)}.\n\nWe look forward to welcoming you.{linkLine}\n\n{hotel}",
                    $"{hotel}: booking {b.Number} confirmed for {b.Arrival.ToString("d MMM", c)}–{b.Departure.ToString("d MMM", c)}.{shortLink}");
            case "cancelled":
                return ($"Booking {b.Number} cancelled – {hotel}",
                    $"Dear {b.GuestName},\n\nYour booking {b.Number} at {hotel} for {stay} has been cancelled as you asked. Nothing is charged.\n\n{hotel}",
                    $"{hotel}: booking {b.Number} cancelled. Nothing is charged.");
            default:
                return ($"Booking {b.Number} released – {hotel}",
                    $"Dear {b.GuestName},\n\nWe did not receive the deposit for booking {b.Number} ({stay}) in time, so the rooms have been released. " +
                    $"You are welcome to book again or contact us.\n\n{hotel}",
                    $"{hotel}: booking {b.Number} released, deposit not received in time. Contact us to rebook.");
        }
    }

    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
