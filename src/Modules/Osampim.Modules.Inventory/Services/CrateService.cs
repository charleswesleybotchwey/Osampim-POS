using Microsoft.EntityFrameworkCore;
using Osampim.Modules.Inventory.Domain;
using Osampim.Modules.Inventory.Dtos;
using Osampim.Modules.Inventory.Persistence;
using Osampim.Shared.Abstractions;
using Osampim.Shared.Results;

namespace Osampim.Modules.Inventory.Services;

/// <summary>The sums behind returnable bottles and crates (no database).</summary>
public static class ContainerMath
{
    public sealed record Move(string Supplier, Guid ContainerId, string Kind, int Quantity, decimal DepositAmount);

    public static string Key(string supplier) => supplier.Trim().ToUpperInvariant();

    public static int Holding(IEnumerable<Move> moves, string supplier, Guid container) =>
        moves.Where(m => m.ContainerId == container && Key(m.Supplier) == Key(supplier)).Sum(m => m.Kind == ContainerKinds.Received ? m.Quantity : -m.Quantity);

    public static List<ContainerBalanceDto> Balances(IEnumerable<Move> moves, IReadOnlyDictionary<Guid, (string Name, decimal Deposit)> containers) =>
        moves.GroupBy(m => (Supplier: Key(m.Supplier), m.ContainerId)).Select(g =>
        {
            var c = containers.GetValueOrDefault(g.Key.ContainerId);
            int Sum(string kind) => g.Where(m => m.Kind == kind).Sum(m => m.Quantity);
            decimal Money(string kind) => g.Where(m => m.Kind == kind).Sum(m => m.DepositAmount);
            int received = Sum(ContainerKinds.Received), returned = Sum(ContainerKinds.Returned), lost = Sum(ContainerKinds.Lost), holding = received - returned - lost;
            decimal paid = Money(ContainerKinds.Received), refunded = Money(ContainerKinds.Returned), with = paid - refunded, forHolding = holding * c.Deposit;
            return new ContainerBalanceDto(g.First().Supplier.Trim(), g.Key.ContainerId, c.Name ?? "?", c.Deposit, received, returned, lost, holding, paid, refunded, with, forHolding, lost * c.Deposit, with - forHolding);
        }).OrderBy(b => b.Supplier).ThenBy(b => b.ContainerName).ToList();

    /// <summary>Null when the movement can be recorded; otherwise what to fix.</summary>
    public static string? Problem(string kind, int quantity, decimal deposit, int holding, string containerName, string supplier)
    {
        if (!ContainerKinds.All.Contains(kind)) return "Choose received, returned or lost.";
        if (quantity is <= 0 or > 100_000) return "Enter how many.";
        if (deposit < 0) return "The deposit cannot be negative.";
        if (kind == ContainerKinds.Lost && deposit != 0) return "No deposit moves when returnables are lost; the supplier keeps what was paid.";
        if (kind != ContainerKinds.Received && quantity > holding)
            return holding <= 0 ? $"There is no {containerName} from {supplier} here." : $"Only {holding:N0} {containerName} from {supplier} {(holding == 1 ? "is" : "are")} here.";
        return null;
    }
}

/// <summary>
/// Sprint 5.6 — returnable bottles, crates, kegs and cylinders: what each supplier has lent, what went back, what was broken or lost,
/// and the deposit money sitting with each supplier. A register beside the stock ledger (the drinks themselves are ordinary stock).
/// </summary>
public sealed class CrateService
{
    private readonly InventoryDbContext _db;
    private readonly ICurrentUser _user;
    private readonly IClock _clock;
    public CrateService(InventoryDbContext db, ICurrentUser user, IClock clock) { _db = db; _user = user; _clock = clock; }

    private Guid CompanyId => _user.CompanyId ?? throw new InvalidOperationException("No tenant in token.");
    private DateOnly Today => DateOnly.FromDateTime(_clock.UtcNow.UtcDateTime);

    private IQueryable<ContainerMovement> Mine() =>
        _db.ContainerMovements.Where(m => m.CompanyId == CompanyId && (_user.BranchId == null || m.BranchId == null || m.BranchId == _user.BranchId));

    public async Task<ContainerBoardDto> BoardAsync(CancellationToken ct)
    {
        var containers = await _db.ReturnableContainers.AsNoTracking().Where(c => c.CompanyId == CompanyId).OrderBy(c => c.SortOrder).ThenBy(c => c.Name).ToListAsync(ct);
        var live = await Mine().AsNoTracking().Where(m => m.VoidedAt == null).Select(m => new ContainerMath.Move(m.Supplier, m.ContainerId, m.Kind, m.Quantity, m.DepositAmount)).ToListAsync(ct);
        var map = containers.ToDictionary(c => c.Id, c => (c.Name, c.DepositValue));
        var balances = ContainerMath.Balances(live, map);
        var recent = await Mine().AsNoTracking().OrderByDescending(m => m.At).Take(100).ToListAsync(ct);
        return new ContainerBoardDto(
            containers.Select(c => new ContainerDto(c.Id, c.Code, c.Name, c.DepositValue, c.IsActive, c.SortOrder, balances.Where(b => b.ContainerId == c.Id).Sum(b => b.Holding))).ToList(),
            balances.Where(b => b.Holding != 0 || b.DepositWithSupplier != 0 || b.Lost != 0).ToList(),
            recent.Select(m => Dto(m, map.GetValueOrDefault(m.ContainerId).Name ?? "?")).ToList(),
            balances.Select(b => b.Supplier).Distinct().OrderBy(s => s).ToList(),
            balances.Sum(b => b.Holding), balances.Sum(b => b.DepositWithSupplier), balances.Sum(b => b.LostValue));
    }

    public async Task<Result<ContainerDto>> SaveContainerAsync(Guid? id, SaveContainerRequest r, CancellationToken ct)
    {
        var name = (r.Name ?? "").Trim();
        if (name.Length is 0 or > 64) return Error.Validation("Name the returnable, e.g. Crate of 24 (Guinness).");
        var code = await Osampim.Shared.Codes.PickAsync(r.Code, name, c => _db.ReturnableContainers.IgnoreQueryFilters().AnyAsync(x => x.CompanyId == CompanyId && x.Code == c && x.Id != id, ct));
        if (code.Length > 16) return Error.Validation("A returnable's code is at most 16 characters.");
        if (r.DepositValue is < 0 or > 1_000_000) return Error.Validation("Enter the deposit for one.");
        if (await _db.ReturnableContainers.AnyAsync(c => c.CompanyId == CompanyId && c.Code == code && c.Id != id, ct)) return Error.Conflict($"Code {code} is taken.");
        ReturnableContainer? c;
        if (id is null) { c = new ReturnableContainer { CompanyId = CompanyId }; _db.ReturnableContainers.Add(c); }
        else if ((c = await _db.ReturnableContainers.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == CompanyId, ct)) is null) return Error.NotFound("Returnable");
        c.Code = code; c.Name = name; c.DepositValue = r.DepositValue; c.IsActive = r.IsActive; c.SortOrder = r.SortOrder;
        await _db.SaveChangesAsync(ct);
        return new ContainerDto(c.Id, c.Code, c.Name, c.DepositValue, c.IsActive, c.SortOrder, 0);
    }

    public async Task<Result<ContainerMoveDto>> RecordAsync(RecordContainerMoveRequest r, CancellationToken ct)
    {
        if (await _db.ContainerMovements.AsNoTracking().FirstOrDefaultAsync(m => m.Id == r.Id && m.CompanyId == CompanyId, ct) is { } done)
            return Dto(done, (await _db.ReturnableContainers.AsNoTracking().FirstOrDefaultAsync(c => c.Id == done.ContainerId, ct))?.Name ?? "?");
        var c = await _db.ReturnableContainers.AsNoTracking().FirstOrDefaultAsync(x => x.Id == r.ContainerId && x.CompanyId == CompanyId, ct);
        if (c is null) return Error.NotFound("Returnable");
        if (!c.IsActive) return Error.Conflict($"{c.Name} is switched off.");
        var supplier = (r.Supplier ?? "").Trim();
        if (supplier.Length is 0 or > 128) return Error.Validation("Say which supplier.");
        var date = r.Date ?? Today;
        if (date > Today.AddDays(1) || date < Today.AddYears(-2)) return Error.Validation("Check the date.");
        var live = await Mine().AsNoTracking().Where(m => m.VoidedAt == null && m.ContainerId == c.Id).Select(m => new ContainerMath.Move(m.Supplier, m.ContainerId, m.Kind, m.Quantity, m.DepositAmount)).ToListAsync(ct);
        var kind = ContainerKinds.All.FirstOrDefault(k => string.Equals(k, r.Kind, StringComparison.OrdinalIgnoreCase)) ?? "";
        if (ContainerMath.Problem(kind, r.Quantity, r.DepositAmount, ContainerMath.Holding(live, supplier, c.Id), c.Name, supplier) is { } problem) return Error.Validation(problem);
        // One spelling per supplier, as first typed.
        supplier = live.Select(m => m.Supplier).FirstOrDefault(s => ContainerMath.Key(s) == ContainerMath.Key(supplier))?.Trim() ?? supplier;
        var m = new ContainerMovement(r.Id)
        {
            CompanyId = CompanyId, BranchId = _user.BranchId, ContainerId = c.Id, Supplier = supplier, Kind = kind, Quantity = r.Quantity, DepositAmount = Math.Round(r.DepositAmount, 2),
            Date = date, Reference = Clean(r.Reference, 64), Note = Clean(r.Note, 256), ByName = _user.Username ?? "system", At = _clock.UtcNow,
        };
        _db.ContainerMovements.Add(m);
        await _db.SaveChangesAsync(ct);
        return Dto(m, c.Name);
    }

    /// <summary>Takes back an entry made by mistake, unless that would leave more returned than ever came in.</summary>
    public async Task<Result<ContainerMoveDto>> VoidAsync(Guid id, CancellationToken ct)
    {
        var m = await Mine().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (m is null) return Error.NotFound("Entry");
        var name = (await _db.ReturnableContainers.AsNoTracking().FirstOrDefaultAsync(c => c.Id == m.ContainerId, ct))?.Name ?? "?";
        if (m.VoidedAt is not null) return Dto(m, name);
        if (m.Kind == ContainerKinds.Received)
        {
            var rest = await Mine().AsNoTracking().Where(x => x.VoidedAt == null && x.ContainerId == m.ContainerId && x.Id != m.Id)
                .Select(x => new ContainerMath.Move(x.Supplier, x.ContainerId, x.Kind, x.Quantity, x.DepositAmount)).ToListAsync(ct);
            if (ContainerMath.Holding(rest, m.Supplier, m.ContainerId) < 0) return Error.Conflict("Some of these have already gone back or been lost; take those entries back first.");
        }
        m.VoidedAt = _clock.UtcNow;
        await _db.SaveChangesAsync(ct);
        return Dto(m, name);
    }

    private static string? Clean(string? s, int max) => string.IsNullOrWhiteSpace(s) ? null : s.Trim()[..Math.Min(s.Trim().Length, max)];
    private static ContainerMoveDto Dto(ContainerMovement m, string container) =>
        new(m.Id, m.ContainerId, container, m.Supplier, m.Kind, m.Quantity, m.DepositAmount, m.Date, m.Reference, m.Note, m.ByName, m.At, m.VoidedAt is not null);
}
