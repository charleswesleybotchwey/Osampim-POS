using Microsoft.EntityFrameworkCore;
using Osampim.Modules.FrontDesk.Contracts;
using Osampim.Modules.FrontDesk.Domain;
using Osampim.Modules.FrontDesk.Dtos;
using Osampim.Modules.FrontDesk.Persistence;
using Osampim.Shared.Abstractions;
using Osampim.Shared.Results;

namespace Osampim.Modules.FrontDesk.Services;

/// <summary>
/// Bookings from the public site and from channel managers. Prices, availability, deposits and cancellation rules are the
/// front desk's own (ReservationService); this class only decides what an outside caller may see and do.
/// </summary>
public sealed class OnlineReservations : IOnlineReservations
{
    private readonly FrontDeskDbContext _db;
    private readonly FrontDeskScope _scope;
    private readonly ReservationService _res;
    private readonly IClock _clock;

    public OnlineReservations(FrontDeskDbContext db, FrontDeskScope scope, ReservationService res, IClock clock)
    {
        _db = db; _scope = scope; _res = res; _clock = clock;
    }

    private DateOnly Today => DateOnly.FromDateTime(_clock.Now.DateTime);

    private static OnlineRoomType ToOnline(RoomType t) => new(t.Id, t.Code, t.Name, t.Description, t.BedType, t.BaseOccupancy, t.MaxAdults, t.MaxChildren, t.MaxOccupancy,
        t.Amenities, t.Photos);
    private static OnlineRatePlan ToOnline(RatePlan p) => new(p.Id, p.Code, p.Name, p.Description, p.IncludesBreakfast, p.PricesIncludeTax, p.MinNights, p.DepositPercent,
        p.FreeCancellationHours, p.CancellationFeePercent);

    public async Task<IReadOnlyList<OnlineRoomType>> RoomTypesAsync(Guid companyId, CancellationToken ct) =>
        (await _db.RoomTypes.AsNoTracking().Where(t => t.CompanyId == companyId && t.IsActive).OrderBy(t => t.SortOrder).ThenBy(t => t.Name).ToListAsync(ct))
            .Select(ToOnline).ToList();

    public async Task<IReadOnlyList<OnlineRatePlan>> RatePlansAsync(Guid companyId, CancellationToken ct) =>
        (await OnlinePlansAsync(companyId, ct)).Select(ToOnline).ToList();

    private Task<List<RatePlan>> OnlinePlansAsync(Guid companyId, CancellationToken ct) =>
        _db.RatePlans.AsNoTracking().Include(p => p.Prices).Where(p => p.CompanyId == companyId && p.IsActive && p.IsOnline && p.CorporateAccountId == null)
            .OrderBy(p => p.SortOrder).ThenBy(p => p.Name).ToListAsync(ct);

    // ================= search =================

    public async Task<Result<OnlineSearchResult>> SearchAsync(Guid companyId, Guid branchId, OnlineSearch q, CancellationToken ct)
    {
        if (OnlineMath.CheckStay(q.Arrival, q.Departure, Today, q.Adults, q.Children) is { } problem) return Error.Validation(problem);
        _scope.ActFor(companyId, branchId);
        var nights = q.Departure.DayNumber - q.Arrival.DayNumber;
        var policy = await _res.PolicyAsync(branchId, ct);
        var types = (await _db.RoomTypes.AsNoTracking().Where(t => t.CompanyId == companyId && t.IsActive).OrderBy(t => t.SortOrder).ThenBy(t => t.Name).ToListAsync(ct))
            .Where(t => t.MaxAdults >= q.Adults && t.MaxChildren >= q.Children && t.MaxOccupancy >= q.Adults + q.Children).ToList();
        var plans = (await OnlinePlansAsync(companyId, ct))
            .Where(p => (p.ValidFrom is null || q.Arrival >= p.ValidFrom) && (p.ValidTo is null || q.Arrival <= p.ValidTo)).ToList();
        var (rooms, blocks, bookings) = await _res.InventoryAsync(branchId, q.Arrival, q.Departure, null, ct);
        var stay = StayMath.Nights(q.Arrival, q.Departure).ToList();

        var offers = new List<OnlineOffer>();
        foreach (var t in types)
        {
            if (!rooms.Any(r => r.RoomTypeId == t.Id)) continue;   // a type with no rooms in this branch is not sold here
            var free = OnlineMath.MinAvailable(stay.Select(n => StayMath.Available(n, t.Id, rooms, blocks, bookings)));
            foreach (var p in plans.Where(p => p.Prices.Any(x => x.RoomTypeId == t.Id) && nights >= p.MinNights))
            {
                var priced = await _res.PriceAsync(new[] { new ReservationService.Line(t.Id, p.Id, q.Arrival, q.Departure, q.Adults, q.Children) }, null, policy, ct);
                if (priced.IsFailure) continue;
                var line = priced.Value[0];
                var (_, tax, grand) = await _res.TaxesAsync(new[] { (line.Total, p.PricesIncludeTax) }, ct);
                offers.Add(new OnlineOffer(t.Id, p.Id, free, line.Nights.Select(n => new OnlineNight(n.Date, n.Rate)).ToList(), line.Total, tax, grand,
                    StayMath.R2(line.Total * p.DepositPercent / 100m)));
            }
        }
        var notices = new List<string>();
        if (plans.Count == 0) notices.Add("Online booking is not open yet. Please call us to book.");
        else if (offers.Count == 0) notices.Add("No room suits that stay and party size. Try other dates or fewer guests per room.");
        else if (offers.All(o => o.Available == 0)) notices.Add("We are fully booked for those dates.");
        var shownTypes = types.Where(t => offers.Any(o => o.RoomTypeId == t.Id)).Select(ToOnline).ToList();
        var shownPlans = plans.Where(p => offers.Any(o => o.RatePlanId == p.Id)).Select(ToOnline).ToList();
        return new OnlineSearchResult(q.Arrival, q.Departure, nights, shownTypes, shownPlans, offers, notices);
    }

    // ================= book =================

    private async Task<Guid?> MatchGuestAsync(Guid companyId, OnlineGuest g, CancellationToken ct)
    {
        var name = g.FullName.Trim().ToLower();
        var candidates = await _db.Guests.AsNoTracking().Where(x => x.CompanyId == companyId && x.FullName.ToLower() == name)
            .OrderByDescending(x => x.CreatedAt).Take(20).ToListAsync(ct);
        return candidates.FirstOrDefault(x => OnlineMath.SameGuest(x.FullName, x.Email, x.Phone, g.FullName, g.Email, g.Phone))?.Id;
    }

    public async Task<Result<OnlineBookingResult>> BookAsync(Guid companyId, Guid branchId, OnlineBookingRequest r, CancellationToken ct)
    {
        if (r.Rooms is null || r.Rooms.Count == 0) return Error.Validation("Choose at least one room.");
        if (r.Rooms.Count > OnlineMath.MaxRooms) return Error.Validation($"Book at most {OnlineMath.MaxRooms} rooms online; contact us for groups.");
        foreach (var room in r.Rooms)
            if (OnlineMath.CheckStay(r.Arrival, r.Departure, Today, room.Adults, room.Children) is { } problem) return Error.Validation(problem);
        if (OnlineMath.CheckGuest(r.Guest?.FullName, r.Guest?.Phone, r.Guest?.Email) is { } guestProblem) return Error.Validation(guestProblem);
        if (r.SpecialRequests?.Length > 1000) return Error.Validation("Special requests are limited to 1000 characters.");
        _scope.ActFor(companyId, branchId);

        var existing = await _db.Reservations.AsNoTracking().FirstOrDefaultAsync(x => x.Id == r.ReservationId, ct);
        if (existing is not null)   // the same submission arriving twice
            return existing.CompanyId == companyId ? await ResultAsync(existing.Id, ct) : Error.Conflict("Please try again.");

        var guest = r.Guest!;
        var guestId = await MatchGuestAsync(companyId, guest, ct);
        var request = new SaveReservationRequest(ReservationKind.Individual, BookingSource.Website, guestId,
            guestId is null ? new NewGuestRequest(guest.FullName.Trim(), Clean(guest.Phone), Clean(guest.Email)?.ToLowerInvariant(), Clean(guest.Nationality)) : null,
            null, null, r.Eta, "Booked on the website", Clean(r.SpecialRequests), null,
            r.Rooms.Select(x => new SaveReservationRoomRequest(Guid.NewGuid(), x.RoomTypeId, x.RatePlanId, null, r.Arrival, r.Departure, x.Adults, x.Children, null, null)).ToList());
        var saved = await _res.UpsertAsync(r.ReservationId, request, new ReservationService.SaveOptions(OnlinePlansOnly: true), ct);
        if (saved.IsFailure) return saved.Error;
        // Nothing to pay up front: the booking is confirmed straight away.
        if (saved.Value.DepositRequired <= 0m) { var c = await _res.ConfirmAsync(r.ReservationId, ct); if (c.IsFailure) return c.Error; }
        return await ResultAsync(r.ReservationId, ct);
    }

    private async Task<OnlineBookingResult> ResultAsync(Guid id, CancellationToken ct)
    {
        var res = (await _res.LoadAsync(id, tracking: false, ct))!;
        var planIds = res.Rooms.Select(x => x.RatePlanId).Distinct().ToList();
        var inclusive = await _db.RatePlans.AsNoTracking().Where(p => planIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.PricesIncludeTax, ct);
        var (_, tax, grand) = await _res.TaxesAsync(res.Rooms.Where(x => !x.IsCancelled).Select(x => (x.Total, inclusive.GetValueOrDefault(x.RatePlanId, true))).ToList(), ct);
        var (_, freeUntil) = await _res.CancellationFeeAsync(res, ct);
        return new OnlineBookingResult(res.Id, res.Number, res.Status.ToString(), res.TotalAmount, tax, grand, res.DepositRequired, freeUntil, res.GuestId);
    }

    // ================= the guest's own booking =================

    public async Task<OnlineBookingView?> ViewAsync(Guid companyId, Guid reservationId, CancellationToken ct)
    {
        var res = await _res.LoadAsync(reservationId, tracking: false, ct);
        if (res is null || res.CompanyId != companyId) return null;
        return await ViewAsync(res, ct);
    }

    public async Task<OnlineReservationRef?> RefAsync(Guid companyId, Guid reservationId, CancellationToken ct)
    {
        var r = await _db.Reservations.AsNoTracking().FirstOrDefaultAsync(x => x.Id == reservationId && x.CompanyId == companyId, ct);
        return r is null ? null : new OnlineReservationRef(r.Id, r.Number, r.Status.ToString(), r.Source.ToString(), r.ExternalReference, r.Arrival, r.Departure);
    }

    private async Task<OnlineBookingView> ViewAsync(Reservation res, CancellationToken ct)
    {
        var typeIds = res.Rooms.Select(x => x.RoomTypeId).Distinct().ToList();
        var planIds = res.Rooms.Select(x => x.RatePlanId).Distinct().ToList();
        var types = await _db.RoomTypes.AsNoTracking().Where(t => typeIds.Contains(t.Id)).ToDictionaryAsync(t => t.Id, t => t.Name, ct);
        var plans = await _db.RatePlans.AsNoTracking().Where(p => planIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, ct);
        var open = res.Status is ReservationStatus.Tentative or ReservationStatus.Confirmed;
        var (fee, freeUntil) = open ? await _res.CancellationFeeAsync(res, ct) : (0m, res.CancelledAt ?? _clock.UtcNow);
        return new OnlineBookingView(res.Id, res.Number, res.Status.ToString(), res.Guest.FullName, res.Arrival, res.Departure, res.Departure.DayNumber - res.Arrival.DayNumber,
            res.Eta, res.SpecialRequests,
            res.Rooms.Where(x => !x.IsCancelled).OrderBy(x => x.Arrival).Select(x => new OnlineBookingRoomView(types.GetValueOrDefault(x.RoomTypeId, "Room"),
                plans.TryGetValue(x.RatePlanId, out var p) ? p.Name : "", p?.IncludesBreakfast == true, x.Adults, x.Children, x.Total)).ToList(),
            res.TotalAmount, res.DepositRequired, StayMath.R2(res.DepositBalance), freeUntil, open ? fee : 0m,
            open && fee == 0m && res.Arrival >= Today, res.CancelReason);
    }

    public async Task<Result<OnlineBookingView>> CancelByGuestAsync(Guid companyId, Guid reservationId, string? reason, CancellationToken ct)
    {
        var res = await _res.LoadAsync(reservationId, tracking: true, ct);
        if (res is null || res.CompanyId != companyId) return Error.NotFound("Booking");
        if (res.Status == ReservationStatus.Cancelled) return await ViewAsync(res, ct);
        if (res.Status is not (ReservationStatus.Tentative or ReservationStatus.Confirmed)) return Error.Conflict("This booking can no longer be cancelled online.");
        var (fee, freeUntil) = await _res.CancellationFeeAsync(res, ct);
        if (fee > 0m || res.Arrival < Today)
            return Error.Conflict($"Free cancellation ended on {TimeZoneInfo.ConvertTime(freeUntil, _clock.TimeZone):ddd d MMM yyyy, HH:mm}. Please contact us to cancel.");
        var note = string.IsNullOrWhiteSpace(reason) ? "" : $": {reason.Trim()}";
        res.Status = ReservationStatus.Cancelled; res.CancelledAt = _clock.UtcNow; res.CancelledBy = null; res.CancellationFee = 0m;
        res.CancelReason = Cut($"Cancelled by the guest online{note}", 256); res.Version++;
        ReservationService.Changed(res, inventory: true);
        await _db.SaveChangesAsync(ct);
        return await ViewAsync(res, ct);
    }

    public async Task<Result<OnlineBookingView>> AddGatewayDepositAsync(Guid companyId, Guid branchId, Guid reservationId, Guid chargeId, CancellationToken ct)
    {
        _scope.ActFor(companyId, branchId);
        var added = await _res.AddGatewayDepositAsync(reservationId, chargeId, ct);
        if (!added.IsSuccess) return added.Error;
        return await ViewAsync(added.Value, ct);
    }

    public async Task<bool> ExpireUnpaidAsync(Guid companyId, Guid reservationId, string reason, CancellationToken ct)
    {
        var res = await _res.LoadAsync(reservationId, tracking: true, ct);
        if (res is null || res.CompanyId != companyId || res.Status != ReservationStatus.Tentative) return false;
        if (res.DepositRequired <= 0m || res.DepositBalance >= res.DepositRequired - 0.004m) return false;
        res.Status = ReservationStatus.Cancelled; res.CancelledAt = _clock.UtcNow; res.CancelledBy = null; res.CancellationFee = 0m;
        res.CancelReason = Cut(reason, 256); res.Version++;
        ReservationService.Changed(res, inventory: true);
        await _db.SaveChangesAsync(ct);
        return true;
    }

    // ================= channel manager =================

    public async Task<Result<AriSnapshot>> AriAsync(Guid companyId, Guid branchId, DateOnly from, DateOnly to, CancellationToken ct)
    {
        if (to <= from) return Error.Validation("'to' must be after 'from'.");
        if (to.DayNumber - from.DayNumber > 400) return Error.Validation("Ask for at most 400 nights at a time.");
        _scope.ActFor(companyId, branchId);
        var policy = await _res.PolicyAsync(branchId, ct);
        var types = await _db.RoomTypes.AsNoTracking().Where(t => t.CompanyId == companyId && t.IsActive).OrderBy(t => t.SortOrder).ThenBy(t => t.Name).ToListAsync(ct);
        var plans = await _db.RatePlans.AsNoTracking().Include(p => p.Prices).Include(p => p.Seasons)
            .Where(p => p.CompanyId == companyId && p.IsActive && p.IsOnline && p.CorporateAccountId == null).OrderBy(p => p.SortOrder).ToListAsync(ct);
        var (rooms, blocks, bookings) = await _res.InventoryAsync(branchId, from, to, null, ct);
        var nights = StayMath.Nights(from, to).ToList();
        var result = new List<AriRoomType>();
        foreach (var t in types)
        {
            var count = rooms.Count(r => r.RoomTypeId == t.Id);
            if (count == 0) continue;
            var available = nights.Select(n => Math.Max(0, StayMath.Available(n, t.Id, rooms, blocks, bookings))).ToList();
            var rates = new List<AriRate>();
            foreach (var p in plans)
            {
                var price = p.Prices.FirstOrDefault(x => x.RoomTypeId == t.Id);
                if (price is null) continue;
                var sp = new StayMath.Price(price.Rate, price.WeekendRate, price.ExtraAdult, price.ExtraChild);
                var seasons = p.Seasons.Select(s => new StayMath.Season(s.From, s.To, s.RoomTypeId, s.AdjustPercent, s.FixedRate)).ToList();
                var adults = Math.Min(t.BaseOccupancy, t.MaxAdults);
                // A night outside the plan's dates is not sold on that plan: 0 tells the channel to close it.
                rates.Add(new AriRate(p.Id, nights.Select(n => (p.ValidFrom is { } vf && n < vf) || (p.ValidTo is { } vt && n > vt) ? 0m
                    : StayMath.NightRate(n, t.Id, sp, seasons, policy.Weekend, adults, 0, t.BaseOccupancy)).ToList()));
            }
            result.Add(new AriRoomType(t.Id, t.Code, t.Name, count, available, rates));
        }
        return new AriSnapshot(from, to, result, plans.Select(ToOnline).ToList());
    }

    private Task<Reservation?> FindChannelAsync(Guid branchId, BookingSource source, string reference, CancellationToken ct) =>
        _db.Reservations.AsNoTracking().Where(x => x.BranchId == branchId && x.Source == source && x.ExternalReference == reference)
            .OrderByDescending(x => x.CreatedAt).FirstOrDefaultAsync(ct);

    public async Task<Result<ChannelBookingResult>> UpsertChannelBookingAsync(ChannelBooking b, CancellationToken ct)
    {
        if (OnlineMath.ParseChannelSource(b.Source) is not { } source) return Error.Validation($"'{b.Source}' is not a channel source.");
        var reference = b.ExternalReference?.Trim() ?? "";
        if (reference.Length is 0 or > 64) return Error.Validation("The channel's booking reference is required (at most 64 characters).");
        if (b.Rooms is null || b.Rooms.Count == 0) return Error.Validation("The booking has no rooms.");
        if (b.Rooms.Count > 50) return Error.Validation("At most 50 rooms per booking.");
        if (string.IsNullOrWhiteSpace(b.Guest?.FullName)) return Error.Validation("The guest's name is required.");
        foreach (var room in b.Rooms)
        {
            if (room.Departure <= room.Arrival) return Error.Validation("Each room's departure must be after its arrival.");
            if (room.Departure.DayNumber - room.Arrival.DayNumber > 365) return Error.Validation("A room can be booked for at most 365 nights.");
            if (room.Amount is < 0) return Error.Validation("A room's amount cannot be negative.");
        }
        _scope.ActFor(b.CompanyId, b.BranchId);

        var existing = await FindChannelAsync(b.BranchId, source, reference, ct);
        if (existing is not null)
        {
            if (existing.CompanyId != b.CompanyId) return Error.Conflict("Reference already used.");
            if (existing.Status == ReservationStatus.Cancelled) return Error.Conflict($"Booking {existing.Number} was cancelled; send it as a new booking with a new reference.");
            if (existing.Status is not (ReservationStatus.Tentative or ReservationStatus.Confirmed))
                return Error.Conflict($"Booking {existing.Number} is {existing.Status}; the front desk changes it from here.");
        }
        var current = existing is null ? null : await _res.LoadAsync(existing.Id, tracking: false, ct);
        var oldLines = current?.Rooms.Where(x => !x.IsCancelled).OrderBy(x => x.Arrival).ThenBy(x => x.Id).ToList() ?? new();

        var lines = new List<SaveReservationRoomRequest>();
        for (var i = 0; i < b.Rooms.Count; i++)
        {
            var r = b.Rooms[i];
            var old = i < oldLines.Count ? oldLines[i] : null;
            // Keep the line (and its room assignment while the type and dates still fit).
            var keepRoom = old is not null && old.RoomTypeId == r.RoomTypeId && old.Arrival == r.Arrival && old.Departure == r.Departure ? old.RoomId : null;
            var overrides = r.Amount is { } amount
                ? StayMath.Nights(r.Arrival, r.Departure).Zip(OnlineMath.SplitAmount(amount, r.Departure.DayNumber - r.Arrival.DayNumber), (d, a) => new NightOverride(d, a)).ToList()
                : null;
            lines.Add(new SaveReservationRoomRequest(old?.Id ?? Guid.NewGuid(), r.RoomTypeId, r.RatePlanId, keepRoom, r.Arrival, r.Departure, r.Adults, r.Children,
                Clean(r.GuestName), overrides));
        }

        var guestId = current?.GuestId ?? await MatchGuestAsync(b.CompanyId, b.Guest!, ct);
        var paid = b.DepositPaid is > 0 ? $"Paid to {source}: {b.DepositPaid:N2}. " : "";
        var notes = Cut($"{paid}{b.Notes}".Trim(), 1024);
        var request = new SaveReservationRequest(ReservationKind.Individual, source, guestId,
            guestId is null ? new NewGuestRequest(b.Guest!.FullName.Trim(), Clean(b.Guest.Phone), Clean(b.Guest.Email)?.ToLowerInvariant(), Clean(b.Guest.Nationality)) : null,
            null, null, null, string.IsNullOrEmpty(notes) ? null : notes, null, reference, lines, Confirm: true, DepositRequired: 0m, Version: null);

        var warnings = (await _res.ShortagesAsync(b.BranchId, lines.Select(l => new ReservationService.Line(l.RoomTypeId, l.RatePlanId, l.Arrival, l.Departure, l.Adults, l.Children)).ToList(),
                existing?.Id, ct))
            .Select(s => $"Overbooked: {s.RoomTypeName} on {s.Date:ddd d MMM} ({s.Available} free, {s.Requested} needed).").ToList();
        var id = existing?.Id ?? Guid.NewGuid();
        var saved = await _res.UpsertAsync(id, request, new ReservationService.SaveOptions(TrustRates: true, AcceptOverbooking: true), ct);
        if (saved.IsFailure) return saved.Error;
        return new ChannelBookingResult(id, saved.Value.Number, saved.Value.Status.ToString(), existing is null, warnings);
    }

    public async Task<Result<ChannelBookingResult>> CancelChannelBookingAsync(Guid companyId, Guid branchId, string source, string externalReference, string? reason, CancellationToken ct)
    {
        if (OnlineMath.ParseChannelSource(source) is not { } src) return Error.Validation($"'{source}' is not a channel source.");
        var found = await FindChannelAsync(branchId, src, externalReference?.Trim() ?? "", ct);
        if (found is null || found.CompanyId != companyId) return Error.NotFound("Booking");
        var res = (await _res.LoadAsync(found.Id, tracking: true, ct))!;
        if (res.Status == ReservationStatus.Cancelled) return new ChannelBookingResult(res.Id, res.Number, res.Status.ToString(), false, Array.Empty<string>());
        if (res.Status is not (ReservationStatus.Tentative or ReservationStatus.Confirmed))
            return Error.Conflict($"Booking {res.Number} is {res.Status} and cannot be cancelled from the channel.");
        // The channel settles any cancellation charge with the guest; the hotel's own fee is not added.
        res.Status = ReservationStatus.Cancelled; res.CancelledAt = _clock.UtcNow; res.CancelledBy = null; res.CancellationFee = 0m;
        res.CancelReason = Cut($"Cancelled on {src}" + (string.IsNullOrWhiteSpace(reason) ? "" : $": {reason.Trim()}"), 256); res.Version++;
        ReservationService.Changed(res, inventory: true);
        await _db.SaveChangesAsync(ct);
        return new ChannelBookingResult(res.Id, res.Number, res.Status.ToString(), false, Array.Empty<string>());
    }

    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
    private static string Cut(string s, int max) => s.Length > max ? s[..max] : s;
}
