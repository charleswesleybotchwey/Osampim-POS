using Microsoft.EntityFrameworkCore;
using Osampim.Modules.FrontDesk.Contracts;
using Osampim.Modules.FrontDesk.Domain;
using Osampim.Modules.FrontDesk.Dtos;
using Osampim.Modules.FrontDesk.Persistence;
using Osampim.Modules.Organisation.Contracts;
using Osampim.Modules.Payments.Contracts;
using Osampim.Shared.Abstractions;
using Osampim.Shared.Results;
using Osampim.Shared.Security;

namespace Osampim.Modules.FrontDesk.Services;

/// <summary>
/// Reservations: pricing from rate plans, availability (no overbooking unless the branch allows it), room assignment,
/// deposits, cancellation and no-show fees. Writes that change inventory take a per-branch database lock so two clerks
/// cannot both sell the last room.
/// </summary>
public sealed class ReservationService
{
    internal static readonly ReservationStatus[] Holding = { ReservationStatus.Tentative, ReservationStatus.Confirmed, ReservationStatus.CheckedIn };
    private readonly FrontDeskDbContext _db;
    private readonly FrontDeskScope _scope;
    private readonly ICurrentUser _user;
    private readonly IClock _clock;
    private readonly ITaxDirectory _taxes;
    private readonly ISettingsReader _settings;
    private readonly INumberSequences _numbers;
    private readonly SetupService _setup;
    private readonly IGatewayCharges _gateway;

    public ReservationService(FrontDeskDbContext db, FrontDeskScope scope, ICurrentUser user, IClock clock, ITaxDirectory taxes, ISettingsReader settings, INumberSequences numbers, SetupService setup, IGatewayCharges gateway)
    {
        _db = db; _scope = scope; _user = user; _clock = clock; _taxes = taxes; _settings = settings; _numbers = numbers; _setup = setup; _gateway = gateway;
    }

    private Guid CompanyId => _scope.CompanyId;
    internal DateOnly Today => DateOnly.FromDateTime(_clock.Now.DateTime);

    internal sealed record Policy(HashSet<DayOfWeek> Weekend, TimeOnly CheckIn, bool AllowOverbooking);
    internal async Task<Policy> PolicyAsync(Guid branch, CancellationToken ct)
    {
        var s = await _settings.GetAllAsync(branch, ct);
        var checkIn = s.TryGetValue("frontdesk.checkin_time", out var ci) && TimeOnly.TryParse(ci, out var t) ? t : new TimeOnly(14, 0);
        return new Policy(StayMath.ParseWeekend(s.GetValueOrDefault("frontdesk.weekend_days")), checkIn,
            string.Equals(s.GetValueOrDefault("frontdesk.allow_overbooking"), "true", StringComparison.OrdinalIgnoreCase));
    }

    internal DateTimeOffset CheckInAt(DateOnly day, Policy p)
    {
        var local = day.ToDateTime(p.CheckIn, DateTimeKind.Unspecified);
        return new DateTimeOffset(local, _clock.TimeZone.GetUtcOffset(local));
    }

    // ================= pricing =================

    internal sealed record Line(Guid RoomTypeId, Guid RatePlanId, DateOnly Arrival, DateOnly Departure, int Adults, int Children);
    internal sealed record Priced(Line Line, RatePlan Plan, RoomType Type, List<(DateOnly Date, decimal Rate)> Nights)
    {
        public decimal Total => StayMath.R2(Nights.Sum(n => n.Rate));
    }

    internal async Task<Result<List<Priced>>> PriceAsync(IReadOnlyList<Line> lines, Guid? corporateId, Policy policy, CancellationToken ct)
    {
        var planIds = lines.Select(l => l.RatePlanId).Distinct().ToList();
        var typeIds = lines.Select(l => l.RoomTypeId).Distinct().ToList();
        var plans = await _db.RatePlans.AsNoTracking().Include(p => p.Prices).Include(p => p.Seasons).Where(p => p.CompanyId == CompanyId && planIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, ct);
        var types = await _db.RoomTypes.AsNoTracking().Where(t => t.CompanyId == CompanyId && typeIds.Contains(t.Id)).ToDictionaryAsync(t => t.Id, ct);
        var result = new List<Priced>();
        foreach (var l in lines)
        {
            if (!types.TryGetValue(l.RoomTypeId, out var type) || !type.IsActive) return Error.Validation("Choose an active room type for every room.");
            if (!plans.TryGetValue(l.RatePlanId, out var plan) || !plan.IsActive) return Error.Validation("Choose an active rate plan for every room.");
            if (l.Departure <= l.Arrival) return Error.Validation("Departure must be after arrival.");
            var nights = l.Departure.DayNumber - l.Arrival.DayNumber;
            if (nights > 365) return Error.Validation("A booking can be at most 365 nights.");
            if (nights < plan.MinNights) return Error.Validation($"{plan.Name} needs at least {plan.MinNights} nights.");
            if (plan.ValidFrom is { } vf && l.Arrival < vf || plan.ValidTo is { } vt && l.Arrival > vt) return Error.Validation($"{plan.Name} is not available for arrival on {l.Arrival:d MMM yyyy}.");
            if (plan.CorporateAccountId is { } corp && corp != corporateId) return Error.Validation($"{plan.Name} is reserved for its corporate account.");
            var price = plan.Prices.FirstOrDefault(p => p.RoomTypeId == l.RoomTypeId);
            if (price is null) return Error.Validation($"{plan.Name} has no rate for {type.Name}.");
            if (l.Adults < 1 || l.Children < 0) return Error.Validation("Each room needs at least one adult.");
            if (l.Adults > type.MaxAdults || l.Children > type.MaxChildren || l.Adults + l.Children > type.MaxOccupancy)
                return Error.Validation($"{type.Name} takes at most {type.MaxAdults} adults, {type.MaxChildren} children and {type.MaxOccupancy} guests in total.");
            var p = new StayMath.Price(price.Rate, price.WeekendRate, price.ExtraAdult, price.ExtraChild);
            var seasons = plan.Seasons.Select(s => new StayMath.Season(s.From, s.To, s.RoomTypeId, s.AdjustPercent, s.FixedRate)).ToList();
            result.Add(new Priced(l, plan, type, StayMath.Nights(l.Arrival, l.Departure)
                .Select(d => (d, StayMath.NightRate(d, l.RoomTypeId, p, seasons, policy.Weekend, l.Adults, l.Children, type.BaseOccupancy))).ToList()));
        }
        return result;
    }

    // ================= availability =================

    internal async Task<(List<(Guid RoomId, Guid RoomTypeId)> Rooms, List<StayMath.Block> Blocks, List<StayMath.Booking> Bookings)> InventoryAsync(
        Guid branch, DateOnly from, DateOnly to, Guid? excludeReservationId, CancellationToken ct)
    {
        var rooms = (await _db.Rooms.AsNoTracking().Where(r => r.BranchId == branch && r.IsActive).Select(r => new { r.Id, r.RoomTypeId }).ToListAsync(ct))
            .Select(r => (r.Id, r.RoomTypeId)).ToList();
        var blocks = (await _db.RoomBlocks.AsNoTracking().Where(b => b.BranchId == branch && b.From < to && b.To > from).ToListAsync(ct))
            .Select(b => new StayMath.Block(b.RoomId, b.From, b.To)).ToList();
        var bookings = (await _db.ReservationRooms.AsNoTracking()
            .Where(x => x.Reservation.BranchId == branch && Holding.Contains(x.Reservation.Status) && !x.IsCancelled && x.Arrival < to && x.Departure > from
                && (excludeReservationId == null || x.ReservationId != excludeReservationId))
            .Select(x => new { x.RoomTypeId, x.RoomId, x.Arrival, x.Departure }).ToListAsync(ct))
            .Select(x => new StayMath.Booking(x.RoomTypeId, x.RoomId, x.Arrival, x.Departure)).ToList();
        return (rooms, blocks, bookings);
    }

    internal async Task<List<ShortageDto>> ShortagesAsync(Guid branch, IReadOnlyList<Line> lines, Guid? excludeReservationId, CancellationToken ct)
    {
        if (lines.Count == 0) return new();
        var from = lines.Min(l => l.Arrival);
        var to = lines.Max(l => l.Departure);
        var (rooms, blocks, bookings) = await InventoryAsync(branch, from, to, excludeReservationId, ct);
        var names = await _db.RoomTypes.AsNoTracking().Where(t => t.CompanyId == CompanyId).ToDictionaryAsync(t => t.Id, t => t.Name, ct);
        var shortages = new List<ShortageDto>();
        foreach (var type in lines.Select(l => l.RoomTypeId).Distinct())
            foreach (var night in StayMath.Nights(from, to))
            {
                var requested = lines.Count(l => l.RoomTypeId == type && l.Arrival <= night && night < l.Departure);
                if (requested == 0) continue;
                var available = StayMath.Available(night, type, rooms, blocks, bookings);
                if (requested > available) shortages.Add(new ShortageDto(type, names.GetValueOrDefault(type, "Room"), night, Math.Max(0, available), requested));
            }
        return shortages;
    }

    internal async Task<Error?> CheckRoomAsync(Guid branch, Guid roomId, Guid roomTypeId, DateOnly arrival, DateOnly departure, Guid? excludeLineId, CancellationToken ct)
    {
        var room = await _db.Rooms.AsNoTracking().FirstOrDefaultAsync(r => r.Id == roomId && r.BranchId == branch, ct);
        if (room is null || !room.IsActive) return Error.Validation("That room does not exist or is inactive.");
        if (room.RoomTypeId != roomTypeId) return Error.Validation($"Room {room.Number} is not of the booked room type.");
        if (await _db.RoomBlocks.AnyAsync(b => b.RoomId == roomId && b.From < departure && b.To > arrival, ct))
            return Error.Conflict($"Room {room.Number} is out of order or blocked in those dates.");
        var clash = await _db.ReservationRooms.AsNoTracking()
            .Where(x => x.RoomId == roomId && x.Id != excludeLineId && !x.IsCancelled && Holding.Contains(x.Reservation.Status) && x.Arrival < departure && x.Departure > arrival)
            .Select(x => x.Reservation.Number).FirstOrDefaultAsync(ct);
        return clash is null ? null : Error.Conflict($"Room {room.Number} is already assigned to {clash} in those dates.");
    }

    /// <summary>Rooms already given to a booking that holds them in those dates (Sprint 5.6: not sold for day use).</summary>
    internal Task<List<Guid>> AssignedRoomIdsAsync(Guid branch, DateOnly arrival, DateOnly departure, CancellationToken ct) =>
        _db.ReservationRooms.AsNoTracking()
            .Where(x => x.RoomId != null && !x.IsCancelled && x.Reservation.BranchId == branch && Holding.Contains(x.Reservation.Status) && x.Arrival < departure && x.Departure > arrival)
            .Select(x => x.RoomId!.Value).Distinct().ToListAsync(ct);

    public async Task<AvailabilityDto> AvailabilityAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        if (to <= from) to = from.AddDays(1);
        if (to.DayNumber - from.DayNumber > 92) to = from.AddDays(92);
        var branch = await _scope.BranchIdAsync(ct);
        var (rooms, blocks, bookings) = await InventoryAsync(branch, from, to, null, ct);
        var types = await _db.RoomTypes.AsNoTracking().Where(t => t.CompanyId == CompanyId && t.IsActive).OrderBy(t => t.SortOrder).ThenBy(t => t.Name).ToListAsync(ct);
        var nights = StayMath.Nights(from, to).ToList();
        return new AvailabilityDto(from, to, types.Select(t => new AvailabilityTypeDto(t.Id, t.Code, t.Name, rooms.Count(r => r.RoomTypeId == t.Id),
            nights.Select(n => StayMath.Available(n, t.Id, rooms, blocks, bookings)).ToList())).ToList());
    }

    // ================= quote =================

    public async Task<Result<QuoteDto>> QuoteAsync(QuoteRequest req, Guid? corporateId, CancellationToken ct)
    {
        if (req.Rooms is null || req.Rooms.Count == 0) return Error.Validation("Add at least one room.");
        var branch = await _scope.BranchIdAsync(ct);
        var policy = await PolicyAsync(branch, ct);
        var lines = req.Rooms.Select(r => new Line(r.RoomTypeId, r.RatePlanId, r.Arrival, r.Departure, r.Adults, r.Children)).ToList();
        var priced = await PriceAsync(lines, corporateId, policy, ct);
        if (priced.IsFailure) return priced.Error;
        var shortages = await ShortagesAsync(branch, lines, req.ExcludeReservationId, ct);
        var rooms = priced.Value.Select(p => new QuoteRoomDto(p.Line.RoomTypeId, p.Line.RatePlanId, p.Nights.Select(n => new NightDto(n.Date, n.Rate, false)).ToList(), p.Total,
            StayMath.R2(p.Total * p.Plan.DepositPercent / 100m))).ToList();
        var (taxLines, taxTotal, grand) = await TaxesAsync(priced.Value.Select(p => (p.Total, p.Plan.PricesIncludeTax)).ToList(), ct);
        var warnings = new List<string>();
        if (shortages.Count > 0) warnings.Add(policy.AllowOverbooking ? "Overbooking: some nights have more rooms booked than available." : "Not enough rooms free on some nights.");
        if (lines.Any(l => l.Arrival < Today)) warnings.Add("Arrival is in the past.");
        return new QuoteDto(rooms, StayMath.R2(rooms.Sum(r => r.Total)), taxLines, taxTotal, grand, StayMath.R2(rooms.Sum(r => r.Deposit)), shortages, warnings);
    }

    internal async Task<(List<TaxLineDto> Lines, decimal Total, decimal Grand)> TaxesAsync(IReadOnlyList<(decimal Amount, bool Inclusive)> parts, CancellationToken ct)
    {
        var components = await _taxes.GetActiveAsync(CompanyId, ct);
        var lines = new Dictionary<string, TaxLineDto>();
        decimal grand = 0m;
        foreach (var (amount, inclusive) in parts)
        {
            var b = TaxCalculator.Compute(amount, components, inclusive);
            grand += inclusive ? amount : amount + b.TotalTax;
            foreach (var l in b.Lines)
                lines[l.Code] = lines.TryGetValue(l.Code, out var e) ? e with { Amount = e.Amount + l.Amount } : new TaxLineDto(l.Code, l.Name, l.Rate, l.Amount);
        }
        var list = lines.Values.Select(l => l with { Amount = StayMath.R2(l.Amount) }).OrderBy(l => l.Code).ToList();
        return (list, StayMath.R2(list.Sum(l => l.Amount)), StayMath.R2(grand));
    }

    // ================= create / update =================

    /// <summary>Runs a write inside one transaction holding the branch's booking lock (works with the retrying execution strategy).</summary>
    internal async Task<Result<T>> LockedAsync<T>(Guid branch, Func<Task<Result<T>>> work, CancellationToken ct)
    {
        var strategy = _db.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            _db.ChangeTracker.Clear();
            await using var tx = await _db.Database.BeginTransactionAsync(ct);
            var bytes = branch.ToByteArray();
            await _db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock({0})", new object[] { BitConverter.ToInt64(bytes, 0) ^ 0x4F53414D50494DL }, ct);
            Result<T> result;
            try { result = await work(); }
            catch (DbUpdateConcurrencyException) { result = Error.Conflict("The booking was changed by someone else. Reload it and try again."); }
            if (result.IsSuccess) await tx.CommitAsync(ct); else await tx.RollbackAsync(ct);
            return result;
        });
    }

    /// <summary>Options for bookings that do not come from a clerk: channel prices are kept as sold, and an OTA booking is taken even past availability.</summary>
    internal sealed record SaveOptions(bool TrustRates = false, bool AcceptOverbooking = false, bool OnlinePlansOnly = false);

    public Task<Result<ReservationDto>> UpsertAsync(Guid id, SaveReservationRequest req, CancellationToken ct) => UpsertAsync(id, req, null, ct);

    internal async Task<Result<ReservationDto>> UpsertAsync(Guid id, SaveReservationRequest req, SaveOptions? options, CancellationToken ct)
    {
        options ??= new SaveOptions();
        if (req.Rooms is null || req.Rooms.Count == 0) return Error.Validation("Add at least one room.");
        if (req.Rooms.Select(r => r.Id).Distinct().Count() != req.Rooms.Count) return Error.Validation("Room lines need distinct ids.");
        if (req.Kind == ReservationKind.Corporate && req.CorporateAccountId is null) return Error.Validation("A corporate booking needs the corporate account.");
        if (req.Kind == ReservationKind.Group && string.IsNullOrWhiteSpace(req.GroupName)) return Error.Validation("Give the group a name.");
        if (req.GuestId is null && string.IsNullOrWhiteSpace(req.NewGuest?.FullName)) return Error.Validation("Choose a guest or enter the guest's name.");
        if (req.DepositRequired is < 0) return Error.Validation("The deposit cannot be negative.");
        var branch = await _scope.BranchIdAsync(ct);
        var policy = await PolicyAsync(branch, ct);

        return await LockedAsync(branch, async () =>
        {
            var res = await LoadAsync(id, tracking: true, ct);
            DateOnly? oldArrival = res?.Arrival, oldDeparture = res?.Departure;
            if (res is not null)
            {
                if (res.BranchId != branch) return Error.NotFound("Reservation");
                if (res.Status is not (ReservationStatus.Tentative or ReservationStatus.Confirmed)) return Error.Conflict($"Booking {res.Number} is {res.Status} and cannot be changed here.");
                if (req.Version is { } v && v != res.Version) return Error.Conflict("The booking was changed by someone else. Reload it and try again.");
            }

            // Guest and company
            Guid guestId;
            if (req.GuestId is { } gid)
            {
                if (!await _db.Guests.AnyAsync(g => g.Id == gid && g.CompanyId == CompanyId, ct)) return Error.Validation("Guest not found.");
                guestId = gid;
            }
            else
            {
                var g = new Guest { CompanyId = CompanyId, FullName = req.NewGuest!.FullName.Trim(), Phone = req.NewGuest.Phone?.Trim(), Email = req.NewGuest.Email?.Trim(),
                    Nationality = req.NewGuest.Nationality, CorporateAccountId = req.CorporateAccountId };
                _db.Guests.Add(g);
                guestId = g.Id;
            }
            if (req.CorporateAccountId is { } corp && !await _db.CorporateAccounts.AnyAsync(c => c.Id == corp && c.CompanyId == CompanyId && c.IsActive, ct))
                return Error.Validation("The corporate account is not active.");

            var lines = req.Rooms.Select(r => new Line(r.RoomTypeId, r.RatePlanId, r.Arrival, r.Departure, r.Adults, r.Children)).ToList();
            var priced = await PriceAsync(lines, req.CorporateAccountId, policy, ct);
            if (priced.IsFailure) return priced.Error;
            if (options.OnlinePlansOnly && priced.Value.Any(p => !p.Plan.IsOnline)) return Error.Validation("That rate is not offered online.");
            var shortages = await ShortagesAsync(branch, lines, res?.Id, ct);
            if (shortages.Count > 0 && !policy.AllowOverbooking && !options.AcceptOverbooking)
            {
                var s = shortages[0];
                return Error.Conflict($"Not enough {s.RoomTypeName} rooms on {s.Date:ddd d MMM}: {s.Available} free, {s.Requested} requested.");
            }
            for (var i = 0; i < req.Rooms.Count; i++)
                if (req.Rooms[i].RoomId is { } roomId && await CheckRoomAsync(branch, roomId, req.Rooms[i].RoomTypeId, req.Rooms[i].Arrival, req.Rooms[i].Departure, req.Rooms[i].Id, ct) is { } err)
                    return err;

            var now = _clock.UtcNow;
            if (res is null)
            {
                res = new Reservation(id) { CompanyId = CompanyId, BranchId = branch, Number = await _numbers.NextAsync(branch, "RES", "RES", ct) };
                _db.Reservations.Add(res);
            }
            res.Kind = req.Kind; res.Source = req.Source; res.GuestId = guestId; res.CorporateAccountId = req.CorporateAccountId; res.GroupName = req.GroupName?.Trim();
            res.Eta = req.Eta; res.Notes = req.Notes; res.SpecialRequests = req.SpecialRequests; res.ExternalReference = req.ExternalReference?.Trim();

            // Room lines: keep ids, rebuild nights, keep earlier price overrides on unchanged nights.
            var removed = res.Rooms.Where(x => req.Rooms.All(r => r.Id != x.Id)).ToList();
            foreach (var x in removed) { res.Rooms.Remove(x); _db.ReservationRooms.Remove(x); }
            for (var i = 0; i < req.Rooms.Count; i++)
            {
                var r = req.Rooms[i];
                var p = priced.Value[i];
                var line = res.Rooms.FirstOrDefault(x => x.Id == r.Id);
                var previous = line?.Nights.Where(n => n.IsOverride).ToDictionary(n => n.Date, n => n.Rate) ?? new();
                if (line is null) { line = new ReservationRoom { Id = r.Id, Reservation = res, ReservationId = res.Id }; res.Rooms.Add(line); _db.ReservationRooms.Add(line); }
                line.RoomTypeId = r.RoomTypeId; line.RatePlanId = r.RatePlanId; line.RoomId = r.RoomId; line.Arrival = r.Arrival; line.Departure = r.Departure;
                line.Adults = r.Adults; line.Children = r.Children; line.GuestName = string.IsNullOrWhiteSpace(r.GuestName) ? null : r.GuestName.Trim(); line.IsCancelled = false;
                var overrides = (r.Overrides ?? new()).ToDictionary(o => o.Date, o => o.Rate);
                foreach (var n in line.Nights.ToList()) { line.Nights.Remove(n); _db.ReservationNights.Remove(n); }
                foreach (var (date, rate) in p.Nights)
                {
                    var isOverride = overrides.TryGetValue(date, out var o) && o != rate;
                    if (isOverride)
                    {
                        if (o < 0) return Error.Validation("A night's rate cannot be negative.");
                        var unchanged = previous.TryGetValue(date, out var before) && before == o;
                        if (!unchanged && !options.TrustRates && !_user.Has(Permissions.RatesManage)) return Error.Forbidden("You are not allowed to change room rates.");
                    }
                    var night = new ReservationNight { ReservationRoom = line, ReservationRoomId = line.Id, Date = date, Rate = isOverride ? StayMath.R2(o) : rate, IsOverride = isOverride };
                    line.Nights.Add(night); _db.ReservationNights.Add(night);
                }
                line.Total = StayMath.R2(line.Nights.Sum(n => n.Rate));
            }
            Recalculate(res);
            res.DepositRequired = req.DepositRequired is { } dr ? StayMath.R2(dr)
                : StayMath.R2(res.Rooms.Sum(l => l.Total * (priced.Value.First(p => p.Line.RatePlanId == l.RatePlanId).Plan.DepositPercent / 100m)));
            if (req.Confirm && res.Status == ReservationStatus.Tentative) { res.Status = ReservationStatus.Confirmed; res.ConfirmedAt = now; }
            res.Version++;
            Changed(res, inventory: true, oldArrival, oldDeparture);
            await _db.SaveChangesAsync(ct);
            return Result.Success(await DtoAsync(res.Id, ct));
        }, ct);
    }

    /// <summary>
    /// Tells the booking site and channel managers (via the outbox) that a booking changed and, when rooms are taken or released,
    /// which nights' availability moved. Call before SaveChanges on the tracked booking.
    /// </summary>
    internal static void Changed(Reservation res, bool inventory, DateOnly? oldArrival = null, DateOnly? oldDeparture = null)
    {
        res.Raise(new ReservationChanged(res.CompanyId, res.BranchId, res.Id, res.Number, res.Status.ToString(), res.Source.ToString(), res.ExternalReference,
            res.Arrival, res.Departure, res.DepositRequired, res.DepositBalance));
        if (!inventory || res.Departure <= res.Arrival) return;
        var from = oldArrival is { } oa && oa < res.Arrival ? oa : res.Arrival;
        var to = oldDeparture is { } od && od > res.Departure ? od : res.Departure;
        res.Raise(new InventoryChanged(res.CompanyId, res.BranchId, from, to));
    }

    internal static void Recalculate(Reservation res)
    {
        var active = res.Rooms.Where(r => !r.IsCancelled).ToList();
        if (active.Count > 0) { res.Arrival = active.Min(r => r.Arrival); res.Departure = active.Max(r => r.Departure); }
        res.TotalAmount = StayMath.R2(active.Sum(r => r.Total));
        res.DepositBalance = StayMath.R2(res.Deposits.Sum(d => d.Amount));
    }

    // ================= status changes =================

    public async Task<Result<ReservationDto>> ConfirmAsync(Guid id, CancellationToken ct)
    {
        var res = await LoadAsync(id, tracking: true, ct);
        if (res is null || res.CompanyId != CompanyId) return Error.NotFound("Reservation");
        if (res.Status == ReservationStatus.Confirmed) return await DtoAsync(id, ct);
        if (res.Status != ReservationStatus.Tentative) return Error.Conflict($"Only tentative bookings can be confirmed; this one is {res.Status}.");
        res.Status = ReservationStatus.Confirmed; res.ConfirmedAt = _clock.UtcNow; res.Version++;
        Changed(res, inventory: false);
        await _db.SaveChangesAsync(ct);
        return await DtoAsync(id, ct);
    }

    public async Task<Result<CancellationPreviewDto>> CancellationPreviewAsync(Guid id, CancellationToken ct)
    {
        var res = await LoadAsync(id, tracking: false, ct);
        if (res is null || res.CompanyId != CompanyId) return Error.NotFound("Reservation");
        var (fee, freeUntil) = await CancellationFeeAsync(res, ct);
        return new CancellationPreviewDto(fee, fee == 0m, freeUntil, res.DepositBalance, StayMath.R2(Math.Max(0m, res.DepositBalance - res.DepositApplied - fee)));
    }

    internal async Task<(decimal Fee, DateTimeOffset FreeUntil)> CancellationFeeAsync(Reservation res, CancellationToken ct)
    {
        var policy = await PolicyAsync(res.BranchId, ct);
        var planIds = res.Rooms.Select(r => r.RatePlanId).Distinct().ToList();
        var plans = await _db.RatePlans.AsNoTracking().Where(p => planIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, ct);
        var now = _clock.UtcNow;
        decimal fee = 0m;
        var freeUntil = DateTimeOffset.MaxValue;
        foreach (var r in res.Rooms.Where(r => !r.IsCancelled))
        {
            var plan = plans[r.RatePlanId];
            var checkIn = CheckInAt(r.Arrival, policy);
            var until = checkIn.AddHours(-plan.FreeCancellationHours);
            if (until < freeUntil) freeUntil = until;
            var first = r.Nights.OrderBy(n => n.Date).FirstOrDefault()?.Rate ?? 0m;
            fee += StayMath.CancellationFee(now, checkIn, plan.FreeCancellationHours, plan.CancellationFeePercent, first);
        }
        return (StayMath.R2(fee), freeUntil == DateTimeOffset.MaxValue ? now : freeUntil);
    }

    public async Task<Result<ReservationDto>> CancelAsync(Guid id, CancelReservationRequest req, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.Reason)) return Error.Validation("A reason is required.");
        if (req.WaiveFee && !_user.Has(Permissions.FolioAdjust)) return Error.Forbidden("Only a supervisor can waive a cancellation fee.");
        var res = await LoadAsync(id, tracking: true, ct);
        if (res is null || res.CompanyId != CompanyId) return Error.NotFound("Reservation");
        if (res.Status == ReservationStatus.Cancelled) return await DtoAsync(id, ct);
        if (res.Status is not (ReservationStatus.Tentative or ReservationStatus.Confirmed)) return Error.Conflict($"A booking that is {res.Status} cannot be cancelled.");
        var (fee, _) = await CancellationFeeAsync(res, ct);
        res.Status = ReservationStatus.Cancelled; res.CancelledAt = _clock.UtcNow; res.CancelledBy = _user.UserId; res.CancelReason = req.Reason.Trim();
        res.CancellationFee = req.WaiveFee ? 0m : fee; res.Version++;
        Changed(res, inventory: true);
        await _db.SaveChangesAsync(ct);
        return await DtoAsync(id, ct);
    }

    public async Task<Result<ReservationDto>> NoShowAsync(Guid id, NoShowRequest req, CancellationToken ct)
    {
        if (req.WaiveFee && !_user.Has(Permissions.FolioAdjust)) return Error.Forbidden("Only a supervisor can waive a no-show fee.");
        var res = await LoadAsync(id, tracking: true, ct);
        if (res is null || res.CompanyId != CompanyId) return Error.NotFound("Reservation");
        if (res.Status == ReservationStatus.NoShow) return await DtoAsync(id, ct);
        if (res.Status is not (ReservationStatus.Tentative or ReservationStatus.Confirmed)) return Error.Conflict($"A booking that is {res.Status} cannot be a no-show.");
        if (Today < res.Arrival) return Error.Conflict("A booking can be marked no-show from its arrival day.");
        await ApplyNoShowAsync(res, req.WaiveFee, req.Note, ct);
        await _db.SaveChangesAsync(ct);
        return await DtoAsync(id, ct);
    }

    /// <summary>Marks a loaded, tracked booking as a no-show and sets the fee from its rate plans (the caller saves).</summary>
    internal async Task ApplyNoShowAsync(Reservation res, bool waive, string? note, CancellationToken ct)
    {
        var planIds = res.Rooms.Select(r => r.RatePlanId).Distinct().ToList();
        var plans = await _db.RatePlans.AsNoTracking().Where(p => planIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, ct);
        var fee = res.Rooms.Where(r => !r.IsCancelled).Sum(r => StayMath.NoShowFee(r.Nights.OrderBy(n => n.Date).Select(n => n.Rate).ToList(), plans[r.RatePlanId].NoShowNights));
        res.Status = ReservationStatus.NoShow; res.NoShowAt = _clock.UtcNow; res.NoShowFee = waive ? 0m : StayMath.R2(fee);
        if (!string.IsNullOrWhiteSpace(note)) res.Notes = string.IsNullOrWhiteSpace(res.Notes) ? note : $"{res.Notes}\n{note}";
        res.Version++;
        Changed(res, inventory: true);
    }

    public async Task<Result<ReservationDto>> AddDepositAsync(Guid id, AddDepositRequest req, CancellationToken ct)
    {
        if (req.Amount <= 0) return Error.Validation("The amount must be positive.");
        if (req.GatewayChargeId is not null && req.Method is not (DepositMethod.MobileMoney or DepositMethod.Card)) return Error.Validation("A gateway payment is mobile money or card.");
        if (req.GatewayChargeId is null && req.Method != DepositMethod.Cash && string.IsNullOrWhiteSpace(req.Reference)) return Error.Validation($"{req.Method} deposits need the transaction reference.");
        var res = await LoadAsync(id, tracking: true, ct);
        if (res is null || res.CompanyId != CompanyId) return Error.NotFound("Reservation");
        if (res.Deposits.Any(d => d.Id == req.Id)) return await DtoAsync(id, ct); // replay
        if (res.Status is not (ReservationStatus.Tentative or ReservationStatus.Confirmed or ReservationStatus.CheckedIn)) return Error.Conflict($"Deposits cannot be taken on a booking that is {res.Status}.");
        if (req.GatewayChargeId is null && req.Method == DepositMethod.MobileMoney && !await ManualMoMoAllowedAsync(res.BranchId, ct))
            return Error.Forbidden("Mobile money is taken with the payment prompt here. Recording it by hand needs a supervisor (payments.manual_verify).");
        var d = new ReservationDeposit { Id = req.Id, Reservation = res, ReservationId = res.Id, Amount = StayMath.R2(req.Amount), Method = req.Method, Reference = req.Reference?.Trim(),
            Note = req.Note, ReceivedAt = _clock.UtcNow, ReceivedBy = _user.UserId };
        if (req.GatewayChargeId is { } chargeId)
        {
            var claim = await _gateway.ClaimAsync(CompanyId, chargeId, ChargePurposes.Deposit, res.Id, d.Amount, d.Id, ct);
            if (!claim.IsSuccess) return claim.Error;
            d.GatewayChargeId = chargeId; d.Reference = claim.Value.Reference;
            d.Note = string.IsNullOrWhiteSpace(d.Note) ? $"Verified with {claim.Value.Provider}" : d.Note;
        }
        else if (req.Method == DepositMethod.MobileMoney && string.IsNullOrWhiteSpace(d.Note)) d.Note = "Verified by hand";
        await SaveDepositAsync(res, d, ct);
        return await DtoAsync(id, ct);
    }

    private async Task SaveDepositAsync(Reservation res, ReservationDeposit d, CancellationToken ct, bool releaseOnFailure = true)
    {
        res.Deposits.Add(d); _db.ReservationDeposits.Add(d);
        Recalculate(res);
        // Paying the required deposit confirms a tentative booking.
        if (res.Status == ReservationStatus.Tentative && res.DepositRequired > 0 && res.DepositBalance >= res.DepositRequired) { res.Status = ReservationStatus.Confirmed; res.ConfirmedAt = _clock.UtcNow; }
        res.Version++;
        Changed(res, inventory: false);
        try { await _db.SaveChangesAsync(ct); }
        catch (DbUpdateException) { if (releaseOnFailure && d.GatewayChargeId is { } c) await _gateway.ReleaseAsync(CompanyId, c, d.Id, ct); throw; }
    }

    /// <summary>
    /// A deposit the guest paid on the booking site, applied when the gateway confirms it (no staff involved). Recorded even if the booking
    /// lapsed meanwhile — the money arrived, and the desk sees it to rebook or refund.
    /// </summary>
    internal async Task<Result<Reservation>> AddGatewayDepositAsync(Guid reservationId, Guid chargeId, CancellationToken ct)
    {
        var res = await LoadAsync(reservationId, tracking: true, ct);
        if (res is null || res.CompanyId != CompanyId) return Error.NotFound("Reservation");
        if (res.Deposits.Any(d => d.Id == chargeId)) return res; // already applied
        var charge = await _gateway.GetAsync(CompanyId, chargeId, ct);
        if (charge is null) return Error.NotFound("Gateway payment");
        var claim = await _gateway.ClaimAsync(CompanyId, chargeId, ChargePurposes.OnlineBooking, res.Id, charge.Amount, chargeId, ct);
        if (!claim.IsSuccess) return claim.Error;
        var lapsed = res.Status is not (ReservationStatus.Tentative or ReservationStatus.Confirmed or ReservationStatus.CheckedIn);
        var d = new ReservationDeposit
        {
            Id = chargeId, Reservation = res, ReservationId = res.Id, Amount = StayMath.R2(charge.Amount), Method = charge.Channel == "MobileMoney" ? DepositMethod.MobileMoney : DepositMethod.Card,
            Reference = claim.Value.Reference, GatewayChargeId = chargeId, ReceivedAt = _clock.UtcNow,
            Note = $"Paid online, verified with {claim.Value.Provider}" + (lapsed ? $" — booking was {res.Status} when it arrived: rebook or refund" : "")
        };
        // Not released on failure: the same charge applied at the same moment by the guest's page and the callback collides here,
        // and the claim (keyed by the charge) is what lets the next attempt finish the job.
        await SaveDepositAsync(res, d, ct, releaseOnFailure: false);
        return res;
    }

    private async Task<bool> ManualMoMoAllowedAsync(Guid branchId, CancellationToken ct) =>
        _user.Has(Permissions.PaymentsManualVerify) || !string.Equals(await _settings.GetAsync(branchId, "payments.require_gateway_momo", ct), "true", StringComparison.OrdinalIgnoreCase)
        || !(await _gateway.InfoAsync(CompanyId, ct)).Enabled;

    public async Task<Result<ReservationDto>> RefundDepositAsync(Guid id, RefundDepositRequest req, CancellationToken ct)
    {
        if (req.Amount <= 0) return Error.Validation("The amount must be positive.");
        if (string.IsNullOrWhiteSpace(req.Reason)) return Error.Validation("A reason is required.");
        if (req.GatewayChargeId is null && req.Method != DepositMethod.Cash && string.IsNullOrWhiteSpace(req.Reference)) return Error.Validation("Non-cash refunds need the transaction reference.");
        var res = await LoadAsync(id, tracking: true, ct);
        if (res is null || res.CompanyId != CompanyId) return Error.NotFound("Reservation");
        if (res.Deposits.Any(d => d.Id == req.Id)) return await DtoAsync(id, ct); // replay
        var retained = res.Status switch { ReservationStatus.Cancelled => res.CancellationFee, ReservationStatus.NoShow => res.NoShowFee, _ => 0m };
        var refundable = StayMath.R2(res.DepositBalance - res.DepositApplied - retained);
        if (req.Amount > refundable + 0.004m) return Error.Validation($"At most {refundable:N2} can be refunded{(retained > 0 ? $" ({retained:N2} is kept as the fee)" : "")}.");
        var d = new ReservationDeposit { Id = req.Id, Reservation = res, ReservationId = res.Id, Amount = -StayMath.R2(req.Amount), Method = req.Method, Reference = req.Reference?.Trim(),
            Note = req.Reason.Trim(), RefundOfId = res.Deposits.Where(x => x.Amount > 0).OrderByDescending(x => x.ReceivedAt).FirstOrDefault()?.Id, ReceivedAt = _clock.UtcNow, ReceivedBy = _user.UserId };
        if (req.GatewayChargeId is { } chargeId)
        {
            var paid = res.Deposits.FirstOrDefault(x => x.GatewayChargeId == chargeId && x.Amount > 0);
            if (paid is null) return Error.Validation("That gateway payment did not pay this booking.");
            if (req.Method is not (DepositMethod.MobileMoney or DepositMethod.Card)) return Error.Validation("A gateway refund goes back as mobile money or card.");
            // The money goes back through the provider first; nothing is recorded if the provider refuses.
            var sent = await _gateway.RefundAsync(CompanyId, chargeId, StayMath.R2(req.Amount), req.Reason.Trim(), req.Id, _user.UserId, _user.Username ?? "Front desk", ct);
            if (!sent.IsSuccess) return sent.Error;
            d.GatewayChargeId = chargeId; d.RefundOfId = paid.Id; d.Reference = sent.Value.Reference ?? $"Gateway refund {sent.Value.Status.ToLowerInvariant()}";
        }
        res.Deposits.Add(d); _db.ReservationDeposits.Add(d);
        Recalculate(res); res.Version++;
        Changed(res, inventory: false);
        await _db.SaveChangesAsync(ct);
        return await DtoAsync(id, ct);
    }

    public async Task<Result<ReservationDto>> AssignRoomAsync(Guid id, Guid lineId, Guid? roomId, CancellationToken ct)
    {
        var branch = await _scope.BranchIdAsync(ct);
        return await LockedAsync(branch, async () =>
        {
            var res = await LoadAsync(id, tracking: true, ct);
            if (res is null || res.BranchId != branch) return Error.NotFound("Reservation");
            if (res.Status is not (ReservationStatus.Tentative or ReservationStatus.Confirmed)) return Error.Conflict($"Rooms are moved at the desk once a guest is {res.Status}.");
            var line = res.Rooms.FirstOrDefault(r => r.Id == lineId && !r.IsCancelled);
            if (line is null) return Error.NotFound("Room line");
            if (roomId is { } rid && await CheckRoomAsync(branch, rid, line.RoomTypeId, line.Arrival, line.Departure, line.Id, ct) is { } err) return err;
            line.RoomId = roomId; res.Version++;
            await _db.SaveChangesAsync(ct);
            return Result.Success(await DtoAsync(id, ct));
        }, ct);
    }

    // ================= reads =================

    public async Task<ReservationDto?> GetAsync(Guid id, CancellationToken ct)
    {
        var res = await LoadAsync(id, tracking: false, ct);
        return res is null || res.CompanyId != CompanyId ? null : await DtoAsync(id, ct);
    }

    public async Task<PagedResult<ReservationSummaryDto>> ListAsync(DateOnly? from, DateOnly? to, ReservationStatus? status, string? search, string? view, PageRequest pr, CancellationToken ct)
    {
        var branch = await _scope.BranchIdAsync(ct);
        var q = _db.Reservations.AsNoTracking().Where(r => r.BranchId == branch);
        var today = Today;
        switch (view)
        {
            case "arrivals": q = q.Where(r => r.Arrival == (from ?? today) && (r.Status == ReservationStatus.Tentative || r.Status == ReservationStatus.Confirmed)); break;
            case "departures": q = q.Where(r => r.Departure == (from ?? today) && r.Status == ReservationStatus.CheckedIn); break;
            case "inhouse": q = q.Where(r => r.Status == ReservationStatus.CheckedIn); break;
            default:
                if (from is not null) q = q.Where(r => r.Departure > from);
                if (to is not null) q = q.Where(r => r.Arrival <= to);
                break;
        }
        if (status is not null) q = q.Where(r => r.Status == status);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var like = $"%{search.Trim()}%";
            q = q.Where(r => EF.Functions.ILike(r.Number, like) || EF.Functions.ILike(r.Guest.FullName, like) || (r.Guest.Phone != null && EF.Functions.ILike(r.Guest.Phone, like))
                || (r.GroupName != null && EF.Functions.ILike(r.GroupName, like)) || (r.ExternalReference != null && EF.Functions.ILike(r.ExternalReference, like)));
        }
        var total = await q.LongCountAsync(ct);
        var rows = await q.OrderBy(r => r.Arrival).ThenBy(r => r.Number).Skip(pr.Skip).Take(pr.Take)
            .Select(r => new
            {
                r.Id, r.Number, r.Kind, r.Status, r.Source, GuestName = r.Guest.FullName, GuestPhone = r.Guest.Phone, r.CorporateAccountId, r.GroupName, r.Arrival, r.Departure,
                Rooms = r.Rooms.Count(x => !x.IsCancelled), RoomIds = r.Rooms.Where(x => !x.IsCancelled && x.RoomId != null).Select(x => x.RoomId!.Value).ToList(), r.TotalAmount, r.DepositRequired, r.DepositBalance
            }).ToListAsync(ct);
        var roomIds = rows.SelectMany(r => r.RoomIds).Distinct().ToList();
        var numbers = await _db.Rooms.AsNoTracking().Where(r => roomIds.Contains(r.Id)).ToDictionaryAsync(r => r.Id, r => r.Number, ct);
        var corpIds = rows.Where(r => r.CorporateAccountId != null).Select(r => r.CorporateAccountId!.Value).Distinct().ToList();
        var corps = await _db.CorporateAccounts.AsNoTracking().Where(c => corpIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.Name, ct);
        var items = rows.Select(r => new ReservationSummaryDto(r.Id, r.Number, r.Kind, r.Status, r.Source, r.GuestName, r.GuestPhone,
            r.CorporateAccountId is { } c ? corps.GetValueOrDefault(c) : null, r.GroupName, r.Arrival, r.Departure, r.Rooms,
            string.Join(", ", r.RoomIds.Select(id => numbers.GetValueOrDefault(id)).Where(n => n is not null)), r.TotalAmount, r.DepositRequired, r.DepositBalance)).ToList();
        return new PagedResult<ReservationSummaryDto>(items, pr.Page, pr.Take, total);
    }

    public async Task<CalendarDto> CalendarAsync(DateOnly from, int days, CancellationToken ct)
    {
        days = Math.Clamp(days, 1, 62);
        var to = from.AddDays(days);
        var branch = await _scope.BranchIdAsync(ct);
        var types = await _db.RoomTypes.AsNoTracking().Where(t => t.CompanyId == CompanyId && t.IsActive).OrderBy(t => t.SortOrder).ThenBy(t => t.Name).ToListAsync(ct);
        var rooms = await _db.Rooms.AsNoTracking().Where(r => r.BranchId == branch && r.IsActive).OrderBy(r => r.Floor).ThenBy(r => r.SortOrder).ThenBy(r => r.Number).ToListAsync(ct);
        var (inv, blocks, bookings) = await InventoryAsync(branch, from, to, null, ct);
        var nights = StayMath.Nights(from, to).ToList();
        var lines = await _db.ReservationRooms.AsNoTracking()
            .Where(x => x.Reservation.BranchId == branch && Holding.Contains(x.Reservation.Status) && !x.IsCancelled && x.Arrival < to && x.Departure > from)
            .Select(x => new CalendarBookingDto(x.Id, x.ReservationId, x.Reservation.Number, x.Reservation.Status, x.Reservation.Kind,
                x.GuestName ?? x.Reservation.GroupName ?? x.Reservation.Guest.FullName, x.RoomTypeId, x.RoomId, x.Arrival, x.Departure, x.Adults, x.Children,
                x.Reservation.DepositBalance, x.Reservation.DepositRequired))
            .ToListAsync(ct);
        var blockRows = await _db.RoomBlocks.AsNoTracking().Where(b => b.BranchId == branch && b.From < to && b.To > from).ToListAsync(ct);
        return new CalendarDto(from, days,
            types.Select(t => new CalendarTypeDto(t.Id, t.Code, t.Name,
                rooms.Where(r => r.RoomTypeId == t.Id).Select(r => new CalendarRoomDto(r.Id, r.Number, r.Floor, r.Housekeeping, r.IsOccupied)).ToList(),
                nights.Select(n => StayMath.Available(n, t.Id, inv, blocks, bookings)).ToList())).ToList(),
            lines, blockRows.Select(SetupService.ToDto).ToList());
    }

    internal Task<Reservation?> LoadAsync(Guid id, bool tracking, CancellationToken ct)
    {
        var q = _db.Reservations.Include(r => r.Rooms).ThenInclude(x => x.Nights).Include(r => r.Deposits).Include(r => r.Guest).Where(r => r.Id == id);
        return (tracking ? q : q.AsNoTracking()).AsSplitQuery().FirstOrDefaultAsync(ct);
    }

    internal async Task<ReservationDto> DtoAsync(Guid id, CancellationToken ct)
    {
        var r = (await _db.Reservations.AsNoTracking().Include(x => x.Rooms).ThenInclude(x => x.Nights).Include(x => x.Deposits).Include(x => x.Guest)
            .AsSplitQuery().FirstAsync(x => x.Id == id, ct));
        var typeIds = r.Rooms.Select(x => x.RoomTypeId).ToList();
        var planIds = r.Rooms.Select(x => x.RatePlanId).ToList();
        var roomIds = r.Rooms.Where(x => x.RoomId != null).Select(x => x.RoomId!.Value).ToList();
        var types = await _db.RoomTypes.AsNoTracking().Where(t => typeIds.Contains(t.Id)).ToDictionaryAsync(t => t.Id, t => t.Name, ct);
        var plans = await _db.RatePlans.AsNoTracking().Where(p => planIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Name, ct);
        var rooms = await _db.Rooms.AsNoTracking().Where(x => roomIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.Number, ct);
        var corp = r.CorporateAccountId is { } c ? await _db.CorporateAccounts.AsNoTracking().Where(x => x.Id == c).Select(x => x.Name).FirstOrDefaultAsync(ct) : null;
        var stays = await _db.Reservations.CountAsync(x => x.GuestId == r.GuestId && x.Status == ReservationStatus.CheckedOut, ct);
        return new ReservationDto(r.Id, r.Number, r.Kind, r.Status, r.Source, r.ExternalReference, _setup.ToDto(r.Guest, stays), r.CorporateAccountId, corp, r.GroupName,
            r.Arrival, r.Departure, r.Departure.DayNumber - r.Arrival.DayNumber, r.Eta, r.Notes, r.SpecialRequests, r.TotalAmount, r.DepositRequired, r.DepositBalance,
            r.ConfirmedAt, r.CancelledAt, r.CancelReason, r.CancellationFee, r.NoShowAt, r.NoShowFee, r.Version, r.CreatedAt,
            r.Rooms.OrderBy(x => x.Arrival).ThenBy(x => x.Id).Select(x => new ReservationRoomDto(x.Id, x.RoomTypeId, types.GetValueOrDefault(x.RoomTypeId, ""), x.RatePlanId,
                plans.GetValueOrDefault(x.RatePlanId, ""), x.RoomId, x.RoomId is { } rid ? rooms.GetValueOrDefault(rid) : null, x.Arrival, x.Departure, x.Adults, x.Children,
                x.GuestName, x.IsCancelled, x.Total, x.Nights.OrderBy(n => n.Date).Select(n => new NightDto(n.Date, n.Rate, n.IsOverride)).ToList())).ToList(),
            r.Deposits.OrderBy(d => d.ReceivedAt).Select(d => new DepositDto(d.Id, d.Amount, d.Method, d.Reference, d.Note, d.RefundOfId, d.ReceivedAt, d.ReceivedBy, d.GatewayChargeId)).ToList());
    }
}
