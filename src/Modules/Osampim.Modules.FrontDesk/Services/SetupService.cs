using Microsoft.EntityFrameworkCore;
using Osampim.Modules.FrontDesk.Contracts;
using Osampim.Modules.FrontDesk.Domain;
using Osampim.Modules.FrontDesk.Dtos;
using Osampim.Modules.FrontDesk.Persistence;
using Osampim.Shared.Abstractions;
using Osampim.Shared.Results;
using Osampim.Shared.Security;

namespace Osampim.Modules.FrontDesk.Services;

/// <summary>Room types, rooms, blocks, rate plans, corporate accounts and guests.</summary>
public sealed class SetupService
{
    private readonly FrontDeskDbContext _db;
    private readonly FrontDeskScope _scope;
    private readonly ICurrentUser _user;
    private readonly IClock _clock;

    public SetupService(FrontDeskDbContext db, FrontDeskScope scope, ICurrentUser user, IClock clock) { _db = db; _scope = scope; _user = user; _clock = clock; }

    private Guid CompanyId => _scope.CompanyId;
    private DateOnly Today => DateOnly.FromDateTime(_clock.Now.DateTime);

    // ---------- room types ----------
    public async Task<IReadOnlyList<RoomTypeDto>> RoomTypesAsync(CancellationToken ct)
    {
        var branch = await _scope.BranchIdAsync(ct);
        var counts = await _db.Rooms.AsNoTracking().Where(r => r.BranchId == branch && r.IsActive).GroupBy(r => r.RoomTypeId).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N, ct);
        return (await _db.RoomTypes.AsNoTracking().Where(t => t.CompanyId == CompanyId).OrderBy(t => t.SortOrder).ThenBy(t => t.Name).ToListAsync(ct))
            .Select(t => ToDto(t, counts.GetValueOrDefault(t.Id))).ToList();
    }

    public async Task<Result<RoomTypeDto>> SaveRoomTypeAsync(Guid? id, SaveRoomTypeRequest r, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(r.Name)) return Error.Validation("Name the room type.");
        var code = await Osampim.Shared.Codes.PickAsync(r.Code, r.Name, c => _db.RoomTypes.AnyAsync(t => t.CompanyId == CompanyId && t.Code == c && t.Id != id, ct));
        if (r.MaxAdults < 1 || r.BaseOccupancy < 1 || r.MaxOccupancy < r.BaseOccupancy || r.MaxChildren < 0) return Error.Validation("Check the occupancy numbers: at least 1 adult, and maximum ≥ included guests.");
        if (await _db.RoomTypes.AnyAsync(t => t.CompanyId == CompanyId && t.Code == code && t.Id != id, ct)) return Error.Conflict($"Room type {code} already exists.");
        var t = id is null ? new RoomType { CompanyId = CompanyId } : await _db.RoomTypes.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == CompanyId, ct);
        if (t is null) return Error.NotFound("Room type");
        if (id is null) _db.RoomTypes.Add(t);
        t.Code = code; t.Name = r.Name.Trim(); t.Description = r.Description; t.BedType = r.BedType; t.BaseOccupancy = r.BaseOccupancy; t.MaxAdults = r.MaxAdults;
        t.MaxChildren = r.MaxChildren; t.MaxOccupancy = r.MaxOccupancy; t.Amenities = (r.Amenities ?? new()).Where(a => !string.IsNullOrWhiteSpace(a)).Select(a => a.Trim()).Distinct().ToList();
        var photos = (r.Photos ?? new()).Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x.Trim()).Distinct().ToList();
        if (photos.Count > 8) return Error.Validation("A room type can have at most 8 photos.");
        if (photos.Any(x => x.Length > 512 || !IsPictureAddress(x))) return Error.Validation("Photos must be uploaded pictures or web addresses starting with https://.");
        t.Photos = photos;
        t.SortOrder = r.SortOrder; t.IsActive = r.IsActive;
        await _db.SaveChangesAsync(ct);
        return ToDto(t, await _db.Rooms.CountAsync(x => x.RoomTypeId == t.Id && x.IsActive, ct));
    }

    // ---------- rooms ----------
    public async Task<IReadOnlyList<RoomDto>> RoomsAsync(CancellationToken ct)
    {
        var branch = await _scope.BranchIdAsync(ct);
        var today = Today;
        var rooms = await _db.Rooms.AsNoTracking().Include(r => r.RoomType).Where(r => r.BranchId == branch).OrderBy(r => r.Floor).ThenBy(r => r.SortOrder).ThenBy(r => r.Number).ToListAsync(ct);
        var blocks = await _db.RoomBlocks.AsNoTracking().Where(b => b.BranchId == branch && b.From <= today && b.To > today).ToListAsync(ct);
        return rooms.Select(r => ToDto(r, blocks.FirstOrDefault(b => b.RoomId == r.Id))).ToList();
    }

    public async Task<Result<RoomDto>> SaveRoomAsync(Guid? id, SaveRoomRequest r, CancellationToken ct)
    {
        var branch = await _scope.BranchIdAsync(ct);
        var number = (r.Number ?? "").Trim().ToUpperInvariant();
        // No number typed: the next free one on that floor (101, 102… on floor 1; G01… on the ground floor).
        if (number.Length == 0) number = Osampim.Shared.Codes.NextRoom(await _db.Rooms.IgnoreQueryFilters().Where(x => x.BranchId == branch).Select(x => x.Number).ToListAsync(ct), r.Floor);
        if (!await _db.RoomTypes.AnyAsync(t => t.Id == r.RoomTypeId && t.CompanyId == CompanyId, ct)) return Error.Validation("Choose a room type.");
        if (await _db.Rooms.AnyAsync(x => x.BranchId == branch && x.Number == number && x.Id != id, ct)) return Error.Conflict($"Room {number} already exists.");
        var room = id is null ? new Room { CompanyId = CompanyId, BranchId = branch } : await _db.Rooms.FirstOrDefaultAsync(x => x.Id == id && x.BranchId == branch, ct);
        if (room is null) return Error.NotFound("Room");
        if (id is not null && room.RoomTypeId != r.RoomTypeId && await HasFutureBookingsAsync(room.Id, ct))
            return Error.Conflict("The room has bookings assigned from today on; unassign them before changing its type.");
        if (id is null) _db.Rooms.Add(room);
        room.Number = number; room.RoomTypeId = r.RoomTypeId; room.Floor = r.Floor; room.Building = r.Building; room.Features = r.Features; room.IsActive = r.IsActive;
        room.SortOrder = r.SortOrder; room.Notes = r.Notes;
        await _db.SaveChangesAsync(ct);
        return (await RoomsAsync(ct)).First(x => x.Id == room.Id);
    }

    public async Task<Result<int>> BulkRoomsAsync(BulkRoomsRequest r, CancellationToken ct)
    {
        var branch = await _scope.BranchIdAsync(ct);
        if (r.To < r.From || r.To - r.From > 199) return Error.Validation("Give a range of at most 200 rooms.");
        if (!await _db.RoomTypes.AnyAsync(t => t.Id == r.RoomTypeId && t.CompanyId == CompanyId, ct)) return Error.Validation("Choose a room type.");
        var existing = await _db.Rooms.Where(x => x.BranchId == branch).Select(x => x.Number).ToListAsync(ct);
        var added = 0;
        for (var n = r.From; n <= r.To; n++)
        {
            var number = $"{r.Prefix?.Trim().ToUpperInvariant()}{n}";
            if (existing.Contains(number)) continue;
            _db.Rooms.Add(new Room { CompanyId = CompanyId, BranchId = branch, Number = number, RoomTypeId = r.RoomTypeId, Floor = r.Floor, Building = r.Building, SortOrder = n });
            added++;
        }
        await _db.SaveChangesAsync(ct);
        return added;
    }

    public async Task<Result<RoomDto>> SetHousekeepingAsync(Guid id, HousekeepingStatus status, CancellationToken ct)
    {
        var branch = await _scope.BranchIdAsync(ct);
        var room = await _db.Rooms.FirstOrDefaultAsync(x => x.Id == id && x.BranchId == branch, ct);
        if (room is null) return Error.NotFound("Room");
        room.Housekeeping = status;
        await _db.SaveChangesAsync(ct);
        return (await RoomsAsync(ct)).First(x => x.Id == id);
    }

    public async Task<IReadOnlyList<RoomBlockDto>> BlocksAsync(Guid roomId, CancellationToken ct) =>
        (await _db.RoomBlocks.AsNoTracking().Where(b => b.RoomId == roomId && b.To >= Today).OrderBy(b => b.From).ToListAsync(ct)).Select(ToDto).ToList();

    public async Task<Result<RoomBlockDto>> AddBlockAsync(Guid roomId, SaveBlockRequest r, CancellationToken ct)
    {
        var branch = await _scope.BranchIdAsync(ct);
        if (r.To <= r.From) return Error.Validation("The block must end after it starts.");
        if (string.IsNullOrWhiteSpace(r.Reason)) return Error.Validation("A reason is required.");
        var room = await _db.Rooms.FirstOrDefaultAsync(x => x.Id == roomId && x.BranchId == branch, ct);
        if (room is null) return Error.NotFound("Room");
        var clash = await _db.ReservationRooms.AsNoTracking()
            .Where(x => x.RoomId == roomId && !x.IsCancelled && x.Arrival < r.To && x.Departure > r.From
                && (x.Reservation.Status == ReservationStatus.Tentative || x.Reservation.Status == ReservationStatus.Confirmed || x.Reservation.Status == ReservationStatus.CheckedIn))
            .Select(x => x.Reservation.Number).FirstOrDefaultAsync(ct);
        if (clash is not null) return Error.Conflict($"Booking {clash} is assigned to room {room.Number} in those dates. Move it first.");
        var block = new RoomBlock { CompanyId = CompanyId, BranchId = branch, RoomId = roomId, Kind = r.Kind, From = r.From, To = r.To, Reason = r.Reason.Trim() };
        block.Raise(new InventoryChanged(CompanyId, branch, block.From, block.To));
        _db.RoomBlocks.Add(block);
        await _db.SaveChangesAsync(ct);
        return ToDto(block);
    }

    public async Task<Result> RemoveBlockAsync(Guid blockId, CancellationToken ct)
    {
        var branch = await _scope.BranchIdAsync(ct);
        var b = await _db.RoomBlocks.FirstOrDefaultAsync(x => x.Id == blockId && x.BranchId == branch, ct);
        if (b is null) return Result.Failure(Error.NotFound("Block"));
        b.Raise(new InventoryChanged(b.CompanyId, b.BranchId, b.From, b.To));
        _db.RoomBlocks.Remove(b);
        await _db.SaveChangesAsync(ct);
        return Result.Success();
    }

    private Task<bool> HasFutureBookingsAsync(Guid roomId, CancellationToken ct)
    {
        var today = Today;
        return _db.ReservationRooms.AnyAsync(x => x.RoomId == roomId && !x.IsCancelled && x.Departure > today
            && (x.Reservation.Status == ReservationStatus.Tentative || x.Reservation.Status == ReservationStatus.Confirmed || x.Reservation.Status == ReservationStatus.CheckedIn), ct);
    }

    // ---------- rate plans ----------
    public async Task<IReadOnlyList<RatePlanDto>> RatePlansAsync(CancellationToken ct) =>
        (await _db.RatePlans.AsNoTracking().Include(p => p.Prices).Include(p => p.Seasons).Where(p => p.CompanyId == CompanyId)
            .OrderBy(p => p.SortOrder).ThenBy(p => p.Name).ToListAsync(ct)).Select(ToDto).ToList();

    public async Task<Result<RatePlanDto>> SaveRatePlanAsync(Guid? id, SaveRatePlanRequest r, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(r.Name)) return Error.Validation("Name the rate plan.");
        var code = await Osampim.Shared.Codes.PickAsync(r.Code, r.Name, c => _db.RatePlans.AnyAsync(p => p.CompanyId == CompanyId && p.Code == c && p.Id != id, ct));
        if (r.Prices is null || r.Prices.Count == 0) return Error.Validation("Give a rate for at least one room type.");
        if (r.Prices.Any(p => p.Rate < 0 || p.WeekendRate < 0 || p.ExtraAdult < 0 || p.ExtraChild < 0)) return Error.Validation("Rates cannot be negative.");
        if (r.Prices.GroupBy(p => p.RoomTypeId).Any(g => g.Count() > 1)) return Error.Validation("Each room type can appear once.");
        if (r.DepositPercent is < 0 or > 100 || r.CancellationFeePercent is < 0 or > 100) return Error.Validation("Percentages must be between 0 and 100.");
        if (r.MinNights < 1 || r.NoShowNights < 0 || r.FreeCancellationHours < 0) return Error.Validation("Check the minimum nights, no-show nights and free cancellation hours.");
        if (r.Kind == RatePlanKind.Corporate && r.CorporateAccountId is null) return Error.Validation("A corporate rate plan needs its corporate account.");
        if (r.IsOnline && r.Kind == RatePlanKind.Corporate) return Error.Validation("Corporate rates are not sold online.");
        foreach (var s in r.Seasons ?? new())
        {
            if (s.To < s.From) return Error.Validation($"Season {s.Name}: the end date is before the start.");
            if (string.IsNullOrWhiteSpace(s.Name)) return Error.Validation("Every season needs a name.");
            if (s.FixedRate is not null && s.RoomTypeId is null) return Error.Validation($"Season {s.Name}: a fixed rate applies to one room type.");
        }
        var typeIds = r.Prices.Select(p => p.RoomTypeId).ToList();
        if (await _db.RoomTypes.CountAsync(t => t.CompanyId == CompanyId && typeIds.Contains(t.Id), ct) != typeIds.Count) return Error.Validation("Unknown room type in prices.");
        if (await _db.RatePlans.AnyAsync(p => p.CompanyId == CompanyId && p.Code == code && p.Id != id, ct)) return Error.Conflict($"Rate plan {code} already exists.");

        var plan = id is null ? new RatePlan { CompanyId = CompanyId }
            : await _db.RatePlans.Include(p => p.Prices).Include(p => p.Seasons).FirstOrDefaultAsync(p => p.Id == id && p.CompanyId == CompanyId, ct);
        if (plan is null) return Error.NotFound("Rate plan");
        if (id is null) _db.RatePlans.Add(plan);
        var wasOnline = plan.IsOnline;
        plan.Code = code; plan.Name = r.Name.Trim(); plan.Kind = r.Kind; plan.Description = r.Description; plan.PricesIncludeTax = r.PricesIncludeTax; plan.IncludesBreakfast = r.IncludesBreakfast;
        plan.CorporateAccountId = r.Kind == RatePlanKind.Corporate ? r.CorporateAccountId : null; plan.MinNights = r.MinNights; plan.ValidFrom = r.ValidFrom; plan.ValidTo = r.ValidTo;
        plan.DepositPercent = r.DepositPercent; plan.FreeCancellationHours = r.FreeCancellationHours; plan.CancellationFeePercent = r.CancellationFeePercent; plan.NoShowNights = r.NoShowNights;
        plan.IsActive = r.IsActive; plan.SortOrder = r.SortOrder; plan.IsOnline = r.IsOnline;

        plan.Prices.RemoveAll(p => r.Prices.All(x => x.RoomTypeId != p.RoomTypeId));
        foreach (var p in r.Prices)
        {
            var row = plan.Prices.FirstOrDefault(x => x.RoomTypeId == p.RoomTypeId);
            if (row is null) { row = new RatePlanPrice { RatePlan = plan, RoomTypeId = p.RoomTypeId }; plan.Prices.Add(row); }
            row.Rate = p.Rate; row.WeekendRate = p.WeekendRate; row.ExtraAdult = p.ExtraAdult; row.ExtraChild = p.ExtraChild;
        }
        var seasons = r.Seasons ?? new();
        plan.Seasons.RemoveAll(s => seasons.All(x => x.Id != s.Id));
        foreach (var s in seasons)
        {
            var row = s.Id is null ? null : plan.Seasons.FirstOrDefault(x => x.Id == s.Id);
            if (row is null) { row = new RateSeason { RatePlan = plan }; plan.Seasons.Add(row); }
            row.Name = s.Name.Trim(); row.From = s.From; row.To = s.To; row.RoomTypeId = s.RoomTypeId; row.AdjustPercent = s.AdjustPercent; row.FixedRate = s.FixedRate;
        }
        if (plan.IsOnline || wasOnline)
            plan.Raise(new InventoryChanged(CompanyId, null, Today, (plan.ValidTo is { } vt && vt > Today ? vt : Today).AddDays(400)));
        await _db.SaveChangesAsync(ct);
        return ToDto(plan);
    }

    // ---------- corporates ----------
    public async Task<IReadOnlyList<CorporateDto>> CorporatesAsync(CancellationToken ct) =>
        (await _db.CorporateAccounts.AsNoTracking().Where(c => c.CompanyId == CompanyId).OrderBy(c => c.Name).ToListAsync(ct)).Select(ToDto).ToList();

    public async Task<Result<CorporateDto>> SaveCorporateAsync(Guid? id, SaveCorporateRequest r, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(r.Name)) return Error.Validation("Name the company.");
        var code = await Osampim.Shared.Codes.PickAsync(r.Code, r.Name, c => _db.CorporateAccounts.AnyAsync(x => x.CompanyId == CompanyId && x.Code == c && x.Id != id, ct));
        if (r.CreditLimit < 0 || r.PaymentTermsDays < 0) return Error.Validation("Credit limit and payment terms cannot be negative.");
        if (await _db.CorporateAccounts.AnyAsync(c => c.CompanyId == CompanyId && c.Code == code && c.Id != id, ct)) return Error.Conflict($"Account {code} already exists.");
        var c = id is null ? new CorporateAccount { CompanyId = CompanyId } : await _db.CorporateAccounts.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == CompanyId, ct);
        if (c is null) return Error.NotFound("Corporate account");
        if (id is null) _db.CorporateAccounts.Add(c);
        c.Code = code; c.Name = r.Name.Trim(); c.ContactName = r.ContactName; c.Phone = r.Phone; c.Email = r.Email; c.Tin = r.Tin?.Trim().ToUpperInvariant(); c.Address = r.Address;
        c.CreditLimit = r.CreditLimit; c.PaymentTermsDays = r.PaymentTermsDays; c.DefaultRatePlanId = r.DefaultRatePlanId; c.IsActive = r.IsActive; c.Notes = r.Notes;
        await _db.SaveChangesAsync(ct);
        return ToDto(c);
    }

    // ---------- guests ----------
    public async Task<IReadOnlyList<GuestDto>> GuestsAsync(string? search, int take, CancellationToken ct)
    {
        var q = _db.Guests.AsNoTracking().Where(g => g.CompanyId == CompanyId);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var like = $"%{search.Trim()}%";
            q = q.Where(g => EF.Functions.ILike(g.FullName, like) || (g.Phone != null && EF.Functions.ILike(g.Phone, like)) || (g.Email != null && EF.Functions.ILike(g.Email, like)));
        }
        var guests = await q.OrderBy(g => g.FullName).Take(Math.Clamp(take, 1, 200)).ToListAsync(ct);
        var ids = guests.Select(g => g.Id).ToList();
        var stays = await _db.Reservations.AsNoTracking().Where(r => ids.Contains(r.GuestId) && r.Status == ReservationStatus.CheckedOut)
            .GroupBy(r => r.GuestId).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N, ct);
        return guests.Select(g => ToDto(g, stays.GetValueOrDefault(g.Id))).ToList();
    }

    public async Task<Result<GuestDto>> SaveGuestAsync(Guid? id, SaveGuestRequest r, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(r.FullName)) return Error.Validation("The guest's name is required.");
        var g = id is null ? new Guest { CompanyId = CompanyId } : await _db.Guests.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == CompanyId, ct);
        if (g is null) return Error.NotFound("Guest");
        if (id is null) _db.Guests.Add(g);
        g.FullName = r.FullName.Trim(); g.Phone = r.Phone?.Trim(); g.Email = r.Email?.Trim(); g.Nationality = r.Nationality; g.Address = r.Address; g.CorporateAccountId = r.CorporateAccountId;
        g.IsVip = r.IsVip; g.Notes = r.Notes;
        // ID documents are captured by staff who check guests in; others cannot see or change them.
        if (_user.Has(Permissions.CheckIn)) { g.IdType = r.IdType; g.IdNumber = r.IdNumber?.Trim(); }
        await _db.SaveChangesAsync(ct);
        return ToDto(g, 0);
    }

    // ---------- mapping ----------
    public static RoomTypeDto ToDto(RoomType t, int rooms) => new(t.Id, t.Code, t.Name, t.Description, t.BedType, t.BaseOccupancy, t.MaxAdults, t.MaxChildren, t.MaxOccupancy, t.Amenities, t.SortOrder, t.IsActive, rooms, t.Photos);

    /// <summary>A picture uploaded to the server (served from /api/public/images/…) or an https address.</summary>
    internal static bool IsPictureAddress(string s) =>
        s.StartsWith("/api/public/images/", StringComparison.Ordinal) || (Uri.TryCreate(s, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps);
    public static RoomBlockDto ToDto(RoomBlock b) => new(b.Id, b.RoomId, b.Kind, b.From, b.To, b.Reason);
    public static RoomDto ToDto(Room r, RoomBlock? block) => new(r.Id, r.Number, r.RoomTypeId, r.RoomType?.Name ?? "", r.Floor, r.Building, r.Features, r.Housekeeping, r.IsOccupied, r.IsActive, r.SortOrder, r.Notes,
        block is null ? null : ToDto(block));
    public static RatePlanDto ToDto(RatePlan p) => new(p.Id, p.Code, p.Name, p.Kind, p.Description, p.PricesIncludeTax, p.IncludesBreakfast, p.CorporateAccountId, p.MinNights, p.ValidFrom, p.ValidTo,
        p.DepositPercent, p.FreeCancellationHours, p.CancellationFeePercent, p.NoShowNights, p.IsActive, p.SortOrder,
        p.Prices.Select(x => new RatePlanPriceDto(x.RoomTypeId, x.Rate, x.WeekendRate, x.ExtraAdult, x.ExtraChild)).ToList(),
        p.Seasons.OrderBy(s => s.From).Select(s => new RateSeasonDto(s.Id, s.Name, s.From, s.To, s.RoomTypeId, s.AdjustPercent, s.FixedRate)).ToList(), p.IsOnline);
    public static CorporateDto ToDto(CorporateAccount c) => new(c.Id, c.Code, c.Name, c.ContactName, c.Phone, c.Email, c.Tin, c.Address, c.CreditLimit, c.PaymentTermsDays, c.DefaultRatePlanId, c.IsActive, c.Notes);
    public GuestDto ToDto(Guest g, int stays) => new(g.Id, g.FullName, g.Phone, g.Email, g.Nationality, g.IdType, MaskId(g.IdNumber), g.Address, g.CorporateAccountId, g.IsVip, g.Notes, stays);

    private string? MaskId(string? id) =>
        id is null || _user.Has(Permissions.CheckIn) ? id : id.Length <= 4 ? "••••" : new string('•', id.Length - 4) + id[^4..];
}
