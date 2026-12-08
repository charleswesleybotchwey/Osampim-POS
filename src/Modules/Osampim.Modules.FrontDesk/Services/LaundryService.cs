using Microsoft.EntityFrameworkCore;
using Osampim.Modules.FrontDesk.Domain;
using Osampim.Modules.FrontDesk.Dtos;
using Osampim.Modules.FrontDesk.Persistence;
using Osampim.Modules.Organisation.Contracts;
using Osampim.Shared.Abstractions;
using Osampim.Shared.Results;

namespace Osampim.Modules.FrontDesk.Services;

/// <summary>
/// Guest laundry (price list, orders charged to the folio when received, express surcharge, due times, reversal on cancel)
/// and the house linen flow (store → floors → laundry → store, discards) against par levels.
/// </summary>
public sealed class GuestLaundryService
{
    private readonly FrontDeskDbContext _db;
    private readonly FrontDeskScope _scope;
    private readonly FrontOfficeService _office;
    private readonly ICurrentUser _user;
    private readonly IClock _clock;
    private readonly ISettingsReader _settings;
    private readonly INumberSequences _numbers;
    private readonly IUserDirectory _users;

    public GuestLaundryService(FrontDeskDbContext db, FrontDeskScope scope, FrontOfficeService office, ICurrentUser user, IClock clock, ISettingsReader settings,
        INumberSequences numbers, IUserDirectory users)
    {
        _db = db; _scope = scope; _office = office; _user = user; _clock = clock; _settings = settings; _numbers = numbers; _users = users;
    }

    private Guid CompanyId => _scope.CompanyId;

    private async Task<decimal> NumberSettingAsync(Guid branch, string key, decimal fallback, CancellationToken ct) =>
        decimal.TryParse(await _settings.GetAsync(branch, key, ct), System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var v) && v >= 0 ? v : fallback;

    // ================= price list =================

    public async Task<IReadOnlyList<LaundryPriceDto>> PricesAsync(CancellationToken ct) =>
        (await _db.LaundryPrices.AsNoTracking().Where(p => p.CompanyId == CompanyId).OrderBy(p => p.SortOrder).ThenBy(p => p.Name).ToListAsync(ct))
        .Select(p => new LaundryPriceDto(p.Id, p.Name, p.WashPrice, p.DryCleanPrice, p.PressPrice, p.SortOrder, p.IsActive)).ToList();

    public async Task<Result<LaundryPriceDto>> SavePriceAsync(Guid? id, SaveLaundryPriceRequest r, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(r.Name)) return Error.Validation("Name the garment.");
        if (r.WashPrice is null && r.DryCleanPrice is null && r.PressPrice is null) return Error.Validation("Give at least one price.");
        if (new[] { r.WashPrice, r.DryCleanPrice, r.PressPrice }.Any(p => p is <= 0)) return Error.Validation("Prices must be more than zero.");
        LaundryPrice? p;
        if (id is null) { p = new LaundryPrice { CompanyId = CompanyId }; _db.LaundryPrices.Add(p); }
        else if ((p = await _db.LaundryPrices.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == CompanyId, ct)) is null) return Error.NotFound("Price");
        p.Name = r.Name.Trim(); p.WashPrice = r.WashPrice; p.DryCleanPrice = r.DryCleanPrice; p.PressPrice = r.PressPrice; p.SortOrder = r.SortOrder; p.IsActive = r.IsActive;
        await _db.SaveChangesAsync(ct);
        return new LaundryPriceDto(p.Id, p.Name, p.WashPrice, p.DryCleanPrice, p.PressPrice, p.SortOrder, p.IsActive);
    }

    // ================= orders =================

    private LaundryOrderDto ToDto(LaundryOrder o) => new(o.Id, o.Number, o.RoomId, o.RoomNumber, o.StayId, o.FolioId, o.GuestName, o.Status, o.Express, o.ReceivedAt, o.DueAt,
        o.ReadyAt, o.DeliveredAt, o.Subtotal, o.ExpressCharge, o.Total, o.Notes,
        o.Status is LaundryStatus.Received or LaundryStatus.Processing && o.DueAt < _clock.UtcNow,
        o.Lines.Select(l => new LaundryLineDto(l.Id, l.ItemName, l.Service, l.Qty, l.UnitPrice, l.Amount, l.Note)).ToList());

    public async Task<IReadOnlyList<LaundryOrderDto>> OrdersAsync(bool active, CancellationToken ct)
    {
        var branch = await _scope.BranchIdAsync(ct);
        var q = _db.LaundryOrders.AsNoTracking().Include(o => o.Lines).Where(o => o.BranchId == branch);
        q = active ? q.Where(o => o.Status == LaundryStatus.Received || o.Status == LaundryStatus.Processing || o.Status == LaundryStatus.Ready)
                   : q.Where(o => o.ReceivedAt >= _clock.UtcNow.AddDays(-30));
        return (await q.OrderBy(o => o.DueAt).Take(500).ToListAsync(ct)).Select(ToDto).ToList();
    }

    /// <summary>Logs a guest's laundry bag and charges it to the room's folio straight away (so it is on the bill even if the guest leaves first).</summary>
    public async Task<Result<LaundryOrderDto>> CreateOrderAsync(CreateLaundryOrderRequest r, CancellationToken ct)
    {
        var branch = await _scope.BranchIdAsync(ct);
        var existing = await _db.LaundryOrders.AsNoTracking().Include(o => o.Lines).FirstOrDefaultAsync(o => o.Id == r.Id, ct);
        if (existing is not null) return ToDto(existing);
        if (r.Lines.Count == 0) return Error.Validation("List the items in the bag.");
        if (r.Lines.Any(l => l.Qty <= 0 || l.UnitPrice <= 0 || string.IsNullOrWhiteSpace(l.ItemName))) return Error.Validation("Every line needs an item, a quantity and a price.");
        var room = await _db.Rooms.AsNoTracking().FirstOrDefaultAsync(x => x.Id == r.RoomId && x.BranchId == branch, ct);
        if (room is null) return Error.NotFound("Room");
        var stay = await _db.Stays.AsNoTracking().FirstOrDefaultAsync(s => s.RoomId == room.Id && s.Status == StayStatus.InHouse, ct);
        if (stay is null) return Error.Conflict($"No guest is checked in to room {room.Number}.");
        if (!stay.AllowCharges) return Error.Conflict($"Charges to room {room.Number} are turned off at the front desk; the guest pays at the desk.");

        var pct = await NumberSettingAsync(branch, "laundry.express_percent", 50m, ct);
        var hours = await NumberSettingAsync(branch, r.Express ? "laundry.express_hours" : "laundry.turnaround_hours", r.Express ? 6m : 24m, ct);
        var (sub, express, total) = HousekeepingMath.LaundryTotal(r.Lines.Select(l => (l.Qty, l.UnitPrice)), r.Express, pct);
        var now = _clock.UtcNow;
        var order = new LaundryOrder(r.Id)
        {
            CompanyId = CompanyId, BranchId = branch, Number = await _numbers.NextAsync(branch, "LDR", "LDR", ct), RoomId = room.Id, RoomNumber = room.Number,
            StayId = stay.Id, FolioId = stay.FolioId, GuestName = stay.GuestName, Express = r.Express, ReceivedAt = now, DueAt = now.AddHours((double)hours),
            Subtotal = sub, ExpressCharge = express, Total = total, Notes = r.Notes?.Trim()
        };
        foreach (var l in r.Lines)
            order.Lines.Add(new LaundryOrderLine { Order = order, OrderId = order.Id, ItemName = l.ItemName.Trim(), Service = l.Service, Qty = l.Qty,
                UnitPrice = HousekeepingMath.R2(l.UnitPrice), Amount = HousekeepingMath.R2(l.Qty * l.UnitPrice), Note = l.Note?.Trim() });
        _db.LaundryOrders.Add(order);
        var pieces = order.Lines.Sum(l => l.Qty);
        var posted = await _office.PostChargeAsync(stay.FolioId, new PostChargeRequest(order.Id, PostingKind.Extra,
            $"Laundry {order.Number} · {pieces} piece{(pieces == 1 ? "" : "s")}{(order.Express ? " · express" : "")}", 1, total, true, order.Number), "laundry", order.Id, ct);
        if (posted.IsFailure) { _db.ChangeTracker.Clear(); return posted.Error; }
        return ToDto(order);
    }

    public async Task<Result<LaundryOrderDto>> SetStatusAsync(Guid id, LaundryStatus status, CancellationToken ct)
    {
        var branch = await _scope.BranchIdAsync(ct);
        var o = await _db.LaundryOrders.Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && x.BranchId == branch, ct);
        if (o is null) return Error.NotFound("Laundry order");
        if (o.Status == status) return ToDto(o);
        if (!HousekeepingMath.CanMove(o.Status, status)) return Error.Conflict($"{o.Number} is {o.Status.ToString().ToLowerInvariant()}; it cannot go to {status.ToString().ToLowerInvariant()}.");
        var now = _clock.UtcNow;
        if (status == LaundryStatus.Cancelled)
        {
            // Take the charge back off the folio (the guest is still here: cancel happens before the clothes come back).
            var reversed = await _office.ReverseAsync(o.FolioId, o.Id, new ReversePostingRequest(Guid.NewGuid(), $"Laundry {o.Number} cancelled"), ct);
            if (reversed.IsFailure) return Error.Conflict($"The charge could not be reversed: {reversed.Error.Message}");
        }
        o.Status = status;
        if (status == LaundryStatus.Ready) o.ReadyAt = now;
        if (status == LaundryStatus.Processing) o.ReadyAt = null;
        if (status == LaundryStatus.Delivered) o.DeliveredAt = now;
        await _db.SaveChangesAsync(ct);
        return ToDto(o);
    }

    // ================= linen =================

    public async Task<IReadOnlyList<LinenTypeDto>> LinenTypesAsync(CancellationToken ct) =>
        (await _db.LinenTypes.AsNoTracking().Where(t => t.CompanyId == CompanyId).OrderBy(t => t.SortOrder).ThenBy(t => t.Name).ToListAsync(ct))
        .Select(t => new LinenTypeDto(t.Id, t.Name, t.ParPerRoom, t.SortOrder, t.IsActive)).ToList();

    public async Task<Result<LinenTypeDto>> SaveLinenTypeAsync(Guid? id, SaveLinenTypeRequest r, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(r.Name)) return Error.Validation("Name the linen (e.g. King sheet, Bath towel).");
        if (r.ParPerRoom < 0) return Error.Validation("Par cannot be negative.");
        LinenType? t;
        if (id is null) { t = new LinenType { CompanyId = CompanyId }; _db.LinenTypes.Add(t); }
        else if ((t = await _db.LinenTypes.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == CompanyId, ct)) is null) return Error.NotFound("Linen type");
        t.Name = r.Name.Trim(); t.ParPerRoom = r.ParPerRoom; t.SortOrder = r.SortOrder; t.IsActive = r.IsActive;
        await _db.SaveChangesAsync(ct);
        return new LinenTypeDto(t.Id, t.Name, t.ParPerRoom, t.SortOrder, t.IsActive);
    }

    /// <summary>Stock of each linen type by where it is, against par: par per room × active rooms × 3 (bed, laundry, store).</summary>
    public async Task<IReadOnlyList<LinenSummaryDto>> LinenSummaryAsync(CancellationToken ct)
    {
        var branch = await _scope.BranchIdAsync(ct);
        var types = await _db.LinenTypes.AsNoTracking().Where(t => t.CompanyId == CompanyId && t.IsActive).OrderBy(t => t.SortOrder).ThenBy(t => t.Name).ToListAsync(ct);
        var moves = await _db.LinenMovements.AsNoTracking().Where(m => m.BranchId == branch).Select(m => new { m.LinenTypeId, m.Kind, m.FromState, m.Qty }).ToListAsync(ct);
        var rooms = await _db.Rooms.CountAsync(r => r.BranchId == branch && r.IsActive, ct);
        return types.Select(t =>
        {
            var b = HousekeepingMath.Linen(moves.Where(m => m.LinenTypeId == t.Id).Select(m => (m.Kind, m.FromState, m.Qty)));
            var required = (int)Math.Ceiling(t.ParPerRoom * rooms * 3);
            return new LinenSummaryDto(t.Id, t.Name, t.ParPerRoom, b.Store, b.Floors, b.Laundry, b.Discarded, b.InCirculation, required, Math.Max(0, required - b.InCirculation));
        }).ToList();
    }

    public async Task<Result<LinenSummaryDto>> MoveLinenAsync(LinenMoveRequest r, CancellationToken ct)
    {
        var branch = await _scope.BranchIdAsync(ct);
        if (!await _db.LinenMovements.AsNoTracking().AnyAsync(m => m.Id == r.Id, ct))
        {
            if (r.Qty <= 0) return Error.Validation("Enter how many pieces.");
            var type = await _db.LinenTypes.AsNoTracking().FirstOrDefaultAsync(t => t.Id == r.LinenTypeId && t.CompanyId == CompanyId, ct);
            if (type is null) return Error.NotFound("Linen type");
            if (r.Kind == LinenMoveKind.Discard && string.IsNullOrWhiteSpace(r.Note)) return Error.Validation("Say why it is written off (torn, stained, lost…).");
            if (HousekeepingMath.Source(r.Kind, r.FromState) is { } from)
            {
                var moves = await _db.LinenMovements.AsNoTracking().Where(m => m.BranchId == branch && m.LinenTypeId == type.Id).Select(m => new { m.Kind, m.FromState, m.Qty }).ToListAsync(ct);
                var have = HousekeepingMath.Available(HousekeepingMath.Linen(moves.Select(m => (m.Kind, m.FromState, m.Qty))), from);
                if (r.Qty > have) return Error.Conflict($"Only {have} {type.Name} {(from == LinenState.Floors ? "on the floors" : from == LinenState.Laundry ? "at the laundry" : "in the store")}.");
            }
            var me = _user.UserId is { } u ? (await _users.GetNamesAsync(new[] { u }, ct)).GetValueOrDefault(u) : null;
            _db.LinenMovements.Add(new LinenMovement
            {
                Id = r.Id, CompanyId = CompanyId, BranchId = branch, LinenTypeId = type.Id, Kind = r.Kind, FromState = r.Kind == LinenMoveKind.Discard ? (r.FromState ?? LinenState.Store) : null,
                Qty = r.Qty, Note = r.Note?.Trim(), At = _clock.UtcNow, By = _user.UserId, ByName = me ?? _user.Username
            });
            await _db.SaveChangesAsync(ct);
        }
        return (await LinenSummaryAsync(ct)).First(s => s.LinenTypeId == r.LinenTypeId);
    }

    public async Task<IReadOnlyList<LinenMovementDto>> LinenMovementsAsync(Guid? typeId, CancellationToken ct)
    {
        var branch = await _scope.BranchIdAsync(ct);
        var names = await _db.LinenTypes.AsNoTracking().Where(t => t.CompanyId == CompanyId).ToDictionaryAsync(t => t.Id, t => t.Name, ct);
        var q = _db.LinenMovements.AsNoTracking().Where(m => m.BranchId == branch);
        if (typeId is not null) q = q.Where(m => m.LinenTypeId == typeId);
        return (await q.OrderByDescending(m => m.At).Take(200).ToListAsync(ct))
            .Select(m => new LinenMovementDto(m.Id, m.LinenTypeId, names.GetValueOrDefault(m.LinenTypeId, "?"), m.Kind, m.FromState, m.Qty, m.Note, m.At, m.ByName)).ToList();
    }
}
