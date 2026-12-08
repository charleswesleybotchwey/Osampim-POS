using Microsoft.EntityFrameworkCore;
using Osampim.Modules.Inventory.Contracts;
using Osampim.Modules.Procurement.Domain;
using Osampim.Modules.Procurement.Dtos;
using Osampim.Modules.Procurement.Persistence;
using Osampim.Shared.Results;
using Osampim.Shared.Security;

namespace Osampim.Modules.Procurement.Services;

/// <summary>Purchase requisitions: drafted by a department, submitted, approved or rejected by someone else (with the department budget shown), then quoted or ordered.</summary>
public sealed class RequisitionService
{
    private readonly ProcurementDbContext _db;
    private readonly ProcurementContext _ctx;
    private readonly IPurchaseStock _stock;

    public RequisitionService(ProcurementDbContext db, ProcurementContext ctx, IPurchaseStock stock) { _db = db; _ctx = ctx; _stock = stock; }

    public async Task<IReadOnlyList<RequisitionDto>> ListAsync(RequisitionStatus? status, string? department, bool mine, CancellationToken ct)
    {
        var q = _db.Requisitions.AsNoTracking().Include(r => r.Lines).Where(r => r.CompanyId == _ctx.CompanyId);
        if (status is not null) q = q.Where(r => r.Status == status);
        if (!string.IsNullOrWhiteSpace(department)) q = q.Where(r => r.Department == department);
        if (mine) q = q.Where(r => r.RequestedBy == _ctx.UserId);
        var list = await q.OrderByDescending(r => r.CreatedAt).Take(300).ToListAsync(ct);
        return list.Select(r => ToDto(r, null, Array.Empty<DocRef>(), Array.Empty<DocRef>())).ToList();
    }

    public async Task<Result<RequisitionDto>> GetAsync(Guid id, CancellationToken ct)
    {
        var r = await _db.Requisitions.AsNoTracking().Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == _ctx.CompanyId, ct);
        if (r is null) return Error.NotFound("Requisition");
        return await FullAsync(r, ct);
    }

    private async Task<RequisitionDto> FullAsync(Requisition r, CancellationToken ct)
    {
        var budget = r.Status is RequisitionStatus.Draft or RequisitionStatus.Submitted
            ? await _ctx.BudgetCheckAsync(r.Department, _ctx.LocalDate(r.SubmittedAt ?? _ctx.Now), r.EstimatedTotal, r.Id, null, ct) : null;
        var rfqs = await _db.Rfqs.AsNoTracking().Where(x => x.RequisitionId == r.Id).Select(x => new DocRef(x.Id, x.Number, x.Status.ToString())).ToListAsync(ct);
        var orders = await _db.Orders.AsNoTracking().Where(x => x.RequisitionId == r.Id).Select(x => new DocRef(x.Id, x.Number, x.Status.ToString())).ToListAsync(ct);
        return ToDto(r, budget, rfqs, orders);
    }

    private static RequisitionDto ToDto(Requisition r, BudgetCheckDto? budget, IReadOnlyList<DocRef> rfqs, IReadOnlyList<DocRef> orders) =>
        new(r.Id, r.Number, r.Department, r.Purpose, r.NeededBy, r.DeliverToLocationId, r.Status, r.EstimatedTotal, r.RequestedBy, r.RequestedByName, r.CreatedAt, r.SubmittedAt,
            r.DecidedByName, r.DecidedAt, r.DecisionNote,
            r.Lines.OrderBy(l => l.SortOrder).Select(l => new RequisitionLineDto(l.Id, l.ItemId, l.Description, l.Unit, l.Qty, l.EstimatedUnitCost, l.AccountId, ProcurementMath.R2(l.Qty * l.EstimatedUnitCost))).ToList(),
            budget, rfqs, orders);

    /// <summary>Creates or updates a draft (or a rejected one, which goes back to draft).</summary>
    public async Task<Result<RequisitionDto>> SaveAsync(SaveRequisitionRequest req, CancellationToken ct)
    {
        var settings = await _ctx.SettingsAsync(ct);
        if (string.IsNullOrWhiteSpace(req.Department) || !settings.Departments.Contains(req.Department.Trim(), StringComparer.OrdinalIgnoreCase))
            return Error.Validation("Choose the department the purchase is for.");
        if (string.IsNullOrWhiteSpace(req.Purpose)) return Error.Validation("Say what it is needed for.");
        if (req.Lines is null || req.Lines.Count == 0) return Error.Validation("Add at least one line.");
        if (req.Lines.Any(l => l.Qty <= 0 || l.EstimatedUnitCost < 0)) return Error.Validation("Each line needs a quantity, and costs cannot be negative.");
        var items = await _stock.ItemsAsync(req.Lines.Where(l => l.ItemId is not null).Select(l => l.ItemId!.Value), ct);
        foreach (var l in req.Lines)
        {
            if (l.ItemId is { } iid && !items.ContainsKey(iid)) return Error.Validation("A stock item on the list was not found.");
            if (l.ItemId is null && string.IsNullOrWhiteSpace(l.Description)) return Error.Validation("Describe each line that is not a stock item.");
        }
        if (req.DeliverToLocationId is { } loc && await _stock.LocationAsync(loc, ct) is null) return Error.Validation("The delivery store was not found.");

        var r = await _db.Requisitions.Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == req.Id, ct);
        if (r is not null && r.CompanyId != _ctx.CompanyId) return Error.NotFound("Requisition");
        if (r is null)
        {
            var branch = await _ctx.BranchAsync(ct);
            r = new Requisition(req.Id) { CompanyId = _ctx.CompanyId, BranchId = branch, Number = await _ctx.Numbers.NextAsync(branch, "REQ", "REQ", ct),
                RequestedBy = _ctx.UserId, RequestedByName = await _ctx.UserNameAsync(ct) };
            _db.Requisitions.Add(r);
        }
        else
        {
            if (r.Status is not (RequisitionStatus.Draft or RequisitionStatus.Rejected)) return Error.Conflict($"{r.Number} is {r.Status.ToString().ToLowerInvariant()}; it can no longer be changed.");
            if (r.RequestedBy != _ctx.UserId && !_ctx.Has(Permissions.RequisitionApprove)) return Error.Forbidden("Only the requester can change this requisition.");
            _db.RequisitionLines.RemoveRange(r.Lines); r.Lines.Clear();
            r.Status = RequisitionStatus.Draft; r.DecidedBy = null; r.DecidedByName = null; r.DecidedAt = null;
        }
        r.Department = settings.Departments.First(d => string.Equals(d, req.Department.Trim(), StringComparison.OrdinalIgnoreCase));
        r.Purpose = req.Purpose.Trim(); r.NeededBy = req.NeededBy; r.DeliverToLocationId = req.DeliverToLocationId;
        var i = 0;
        foreach (var l in req.Lines)
        {
            var item = l.ItemId is { } id ? items[id] : null;
            var line = new RequisitionLine { Requisition = r, RequisitionId = r.Id, ItemId = l.ItemId, Description = item?.Name ?? l.Description.Trim(),
                Unit = item?.BaseUnit ?? (string.IsNullOrWhiteSpace(l.Unit) ? "each" : l.Unit.Trim()), Qty = l.Qty,
                EstimatedUnitCost = l.EstimatedUnitCost > 0 ? l.EstimatedUnitCost : item?.LastCost ?? 0, AccountId = item is null ? l.AccountId : null, SortOrder = i++ };
            r.Lines.Add(line); _db.RequisitionLines.Add(line);
        }
        r.EstimatedTotal = ProcurementMath.R2(r.Lines.Sum(l => ProcurementMath.R2(l.Qty * l.EstimatedUnitCost)));
        await _db.SaveChangesAsync(ct);
        return await FullAsync(r, ct);
    }

    public async Task<Result<RequisitionDto>> SubmitAsync(Guid id, CancellationToken ct)
    {
        var r = await _db.Requisitions.Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == _ctx.CompanyId, ct);
        if (r is null) return Error.NotFound("Requisition");
        if (r.Status == RequisitionStatus.Submitted) return await FullAsync(r, ct);
        if (r.Status != RequisitionStatus.Draft) return Error.Conflict($"{r.Number} is {r.Status.ToString().ToLowerInvariant()}.");
        var settings = await _ctx.SettingsAsync(ct);
        var budget = await _ctx.BudgetCheckAsync(r.Department, _ctx.Today, r.EstimatedTotal, r.Id, null, ct);
        if (budget is { Over: true } && settings.BudgetControl == "block")
            return Error.Conflict($"{r.Department}'s budget has {budget.Remaining + budget.ThisDocument:N2} left; this request is {r.EstimatedTotal:N2}.");
        r.Status = RequisitionStatus.Submitted; r.SubmittedAt = _ctx.Now;
        await _db.SaveChangesAsync(ct);
        return await FullAsync(r, ct);
    }

    public async Task<Result<RequisitionDto>> DecideAsync(Guid id, DecisionRequest d, CancellationToken ct)
    {
        var r = await _db.Requisitions.Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == _ctx.CompanyId, ct);
        if (r is null) return Error.NotFound("Requisition");
        if (r.Status != RequisitionStatus.Submitted) return Error.Conflict($"{r.Number} is not waiting for approval.");
        if (r.RequestedBy is not null && r.RequestedBy == _ctx.UserId) return Error.Forbidden("Someone other than the requester must approve it.");
        if (!d.Approve && string.IsNullOrWhiteSpace(d.Note)) return Error.Validation("Say why it is rejected.");
        if (d.Approve)
        {
            var settings = await _ctx.SettingsAsync(ct);
            var budget = await _ctx.BudgetCheckAsync(r.Department, _ctx.LocalDate(r.SubmittedAt ?? _ctx.Now), r.EstimatedTotal, r.Id, null, ct);
            if (budget is { Over: true } && settings.BudgetControl == "block")
                return Error.Conflict($"Approving would take {r.Department} over its budget ({budget.Budget:N2}).");
        }
        r.Status = d.Approve ? RequisitionStatus.Approved : RequisitionStatus.Rejected;
        r.DecidedBy = _ctx.UserId; r.DecidedByName = await _ctx.UserNameAsync(ct); r.DecidedAt = _ctx.Now; r.DecisionNote = d.Note?.Trim();
        await _db.SaveChangesAsync(ct);
        return await FullAsync(r, ct);
    }

    public async Task<Result<RequisitionDto>> CancelAsync(Guid id, ReasonRequest req, CancellationToken ct)
    {
        var r = await _db.Requisitions.Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == _ctx.CompanyId, ct);
        if (r is null) return Error.NotFound("Requisition");
        if (r.Status is RequisitionStatus.Ordered or RequisitionStatus.Cancelled) return Error.Conflict($"{r.Number} is {r.Status.ToString().ToLowerInvariant()}.");
        if (await _db.Orders.AnyAsync(o => o.RequisitionId == id && o.Status != PurchaseOrderStatus.Cancelled && o.Status != PurchaseOrderStatus.Rejected, ct))
            return Error.Conflict("An order was raised from it; cancel the order first.");
        if (string.IsNullOrWhiteSpace(req.Reason)) return Error.Validation("Say why it is cancelled.");
        r.Status = RequisitionStatus.Cancelled; r.DecisionNote = req.Reason.Trim(); r.DecidedAt = _ctx.Now; r.DecidedBy = _ctx.UserId; r.DecidedByName = await _ctx.UserNameAsync(ct);
        await _db.SaveChangesAsync(ct);
        return await FullAsync(r, ct);
    }
}
