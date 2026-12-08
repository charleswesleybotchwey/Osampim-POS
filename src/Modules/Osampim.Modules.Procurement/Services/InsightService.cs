using Microsoft.EntityFrameworkCore;
using Osampim.Modules.Accounting.Contracts;
using Osampim.Modules.Procurement.Domain;
using Osampim.Modules.Procurement.Dtos;
using Osampim.Modules.Procurement.Persistence;
using Osampim.Shared.Results;

namespace Osampim.Modules.Procurement.Services;

/// <summary>Department budgets with their use, supplier profiles with delivery performance, purchase price history and the procurement dashboard.</summary>
public sealed class InsightService
{
    private readonly ProcurementDbContext _db;
    private readonly ProcurementContext _ctx;
    private readonly IPayablesGateway _payables;

    public InsightService(ProcurementDbContext db, ProcurementContext ctx, IPayablesGateway payables) { _db = db; _ctx = ctx; _payables = payables; }

    // ================= budgets =================

    public async Task<IReadOnlyList<BudgetDto>> BudgetsAsync(int year, CancellationToken ct)
    {
        var list = await _db.Budgets.AsNoTracking().Where(b => b.CompanyId == _ctx.CompanyId && b.Year == year).OrderBy(b => b.Department).ThenBy(b => b.Month).ToListAsync(ct);
        var result = new List<BudgetDto>();
        foreach (var b in list) result.Add(await ToDtoAsync(b, ct));
        return result;
    }

    private async Task<BudgetDto> ToDtoAsync(Budget b, CancellationToken ct)
    {
        var (committed, spent) = await _ctx.UseAsync(b, null, null, ct);
        var use = ProcurementMath.Use(b.Amount, committed, spent);
        return new BudgetDto(b.Id, b.Department, b.Year, b.Month, b.Amount, b.Notes, use.Committed, use.Spent, use.Remaining, use.UsedPercent, use.Over);
    }

    public async Task<Result<BudgetDto>> SaveBudgetAsync(Guid? id, SaveBudgetRequest req, CancellationToken ct)
    {
        var settings = await _ctx.SettingsAsync(ct);
        if (string.IsNullOrWhiteSpace(req.Department) || !settings.Departments.Contains(req.Department.Trim(), StringComparer.OrdinalIgnoreCase)) return Error.Validation("Choose the department.");
        if (req.Year is < 2000 or > 2100 || req.Month is < 1 or > 12) return Error.Validation("Choose the year, and a month from 1 to 12 or none for the whole year.");
        if (req.Amount <= 0) return Error.Validation("Enter the budget amount.");
        var dept = settings.Departments.First(d => string.Equals(d, req.Department.Trim(), StringComparison.OrdinalIgnoreCase));
        Budget? b = id is { } bid ? await _db.Budgets.FirstOrDefaultAsync(x => x.Id == bid && x.CompanyId == _ctx.CompanyId, ct) : null;
        if (id is not null && b is null) return Error.NotFound("Budget");
        if (await _db.Budgets.AnyAsync(x => x.CompanyId == _ctx.CompanyId && x.Department == dept && x.Year == req.Year && x.Month == req.Month && x.Id != (b == null ? Guid.Empty : b.Id), ct))
            return Error.Conflict($"{dept} already has a budget for {(req.Month is { } m ? new DateTime(req.Year, m, 1).ToString("MMMM yyyy") : req.Year.ToString())}.");
        if (b is null) { b = new Budget { CompanyId = _ctx.CompanyId }; _db.Budgets.Add(b); }
        b.Department = dept; b.Year = req.Year; b.Month = req.Month; b.Amount = ProcurementMath.R2(req.Amount); b.Notes = req.Notes?.Trim();
        await _db.SaveChangesAsync(ct);
        return await ToDtoAsync(b, ct);
    }

    public async Task<Result> DeleteBudgetAsync(Guid id, CancellationToken ct)
    {
        var b = await _db.Budgets.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == _ctx.CompanyId, ct);
        if (b is null) return Result.Failure(Error.NotFound("Budget"));
        _db.Budgets.Remove(b);
        await _db.SaveChangesAsync(ct);
        return Result.Success();
    }

    // ================= suppliers =================

    public async Task<IReadOnlyList<SupplierProfileDto>> SuppliersAsync(CancellationToken ct)
    {
        var suppliers = await _payables.SuppliersAsync(ct);
        var profiles = await _db.Profiles.AsNoTracking().Where(p => p.CompanyId == _ctx.CompanyId).ToDictionaryAsync(p => p.SupplierId, ct);
        var yearStart = new DateOnly(_ctx.Today.Year, 1, 1);
        var live = new[] { PurchaseOrderStatus.Approved, PurchaseOrderStatus.PartReceived, PurchaseOrderStatus.Received, PurchaseOrderStatus.Closed };
        var orders = await _db.Orders.AsNoTracking().Where(o => o.CompanyId == _ctx.CompanyId && live.Contains(o.Status))
            .Select(o => new { o.SupplierId, o.OrderDate, o.ExpectedDate, o.ApprovedAt, o.FirstReceivedAt, o.FullyReceivedAt }).ToListAsync(ct);
        var spend = await _db.Invoices.AsNoTracking().Where(i => i.CompanyId == _ctx.CompanyId && i.Status == InvoiceStatus.Posted && i.InvoiceDate >= yearStart)
            .GroupBy(i => i.SupplierId).Select(g => new { g.Key, Sum = g.Sum(i => i.Subtotal) }).ToDictionaryAsync(x => x.Key, x => x.Sum, ct);
        var received = await _db.Receipts.AsNoTracking().Where(r => r.CompanyId == _ctx.CompanyId).GroupBy(r => r.SupplierId)
            .Select(g => new { g.Key, Sum = g.Sum(r => r.Value) }).ToDictionaryAsync(x => x.Key, x => x.Sum, ct);
        var returned = await _db.Returns.AsNoTracking().Where(r => r.CompanyId == _ctx.CompanyId).GroupBy(r => r.SupplierId)
            .Select(g => new { g.Key, Sum = g.Sum(r => r.Value) }).ToDictionaryAsync(x => x.Key, x => x.Sum, ct);
        var bySupplier = orders.GroupBy(o => o.SupplierId).ToDictionary(g => g.Key, g => g.ToList());
        return suppliers.Select(s =>
        {
            var p = profiles.GetValueOrDefault(s.Id);
            var os = bySupplier.GetValueOrDefault(s.Id) ?? new();
            var timed = os.Where(o => o.ExpectedDate is not null && o.FullyReceivedAt is not null).ToList();
            decimal? onTime = timed.Count == 0 ? null : Math.Round(100m * timed.Count(o => _ctx.LocalDate(o.FullyReceivedAt!.Value) <= o.ExpectedDate!.Value) / timed.Count, 1);
            var lead = os.Where(o => o.ApprovedAt is not null && o.FirstReceivedAt is not null).Select(o => (decimal)(o.FirstReceivedAt!.Value - o.ApprovedAt!.Value).TotalDays).ToList();
            var recv = received.GetValueOrDefault(s.Id);
            return new SupplierProfileDto(s.Id, s.Code, s.Name, s.ContactName, s.Phone, s.Email, s.PaymentTermsDays, s.IsActive, s.Balance, p?.Categories, p?.LeadTimeDays ?? 0, p?.Rating ?? 0,
                p?.IsPreferred ?? false, p?.IsBlocked ?? false, p?.BlockReason, p?.Notes, os.Count, spend.GetValueOrDefault(s.Id), onTime,
                lead.Count == 0 ? null : Math.Round(lead.Average(), 1), recv > 0 ? Math.Round(100m * returned.GetValueOrDefault(s.Id) / recv, 1) : null,
                os.Count == 0 ? null : os.Max(o => o.OrderDate));
        }).ToList();
    }

    public async Task<Result<SupplierProfileDto>> SaveProfileAsync(Guid supplierId, SaveProfileRequest req, CancellationToken ct)
    {
        if (await _payables.SupplierAsync(supplierId, ct) is null) return Error.NotFound("Supplier");
        if (req.Rating is < 0 or > 5 || req.LeadTimeDays < 0) return Error.Validation("Rating is 0–5 and lead time cannot be negative.");
        if (req.IsBlocked && string.IsNullOrWhiteSpace(req.BlockReason)) return Error.Validation("Say why the supplier is blocked.");
        var p = await _db.Profiles.FirstOrDefaultAsync(x => x.CompanyId == _ctx.CompanyId && x.SupplierId == supplierId, ct);
        if (p is null) { p = new SupplierProfile { CompanyId = _ctx.CompanyId, SupplierId = supplierId }; _db.Profiles.Add(p); }
        p.Categories = req.Categories?.Trim(); p.LeadTimeDays = req.LeadTimeDays; p.Rating = req.Rating; p.IsPreferred = req.IsPreferred && !req.IsBlocked;
        p.IsBlocked = req.IsBlocked; p.BlockReason = req.IsBlocked ? req.BlockReason!.Trim() : null; p.Notes = req.Notes?.Trim();
        await _db.SaveChangesAsync(ct);
        return (await SuppliersAsync(ct)).First(s => s.SupplierId == supplierId);
    }

    // ================= price history =================

    /// <summary>Prices paid and offered for an item (or by a supplier): approved order lines, posted invoice lines and quotations, newest first.</summary>
    public async Task<IReadOnlyList<PricePointDto>> PriceHistoryAsync(Guid? itemId, Guid? supplierId, string? search, CancellationToken ct)
    {
        if (itemId is null && supplierId is null && string.IsNullOrWhiteSpace(search)) return Array.Empty<PricePointDto>();
        var like = string.IsNullOrWhiteSpace(search) ? null : $"%{search.Trim()}%";
        var live = new[] { PurchaseOrderStatus.Approved, PurchaseOrderStatus.PartReceived, PurchaseOrderStatus.Received, PurchaseOrderStatus.Closed };
        var poq = from l in _db.OrderLines.AsNoTracking()
                  join o in _db.Orders.AsNoTracking() on l.OrderId equals o.Id
                  where o.CompanyId == _ctx.CompanyId && live.Contains(o.Status)
                  select new { l, o };
        if (itemId is not null) poq = poq.Where(x => x.l.ItemId == itemId);
        if (supplierId is not null) poq = poq.Where(x => x.o.SupplierId == supplierId);
        if (like is not null) poq = poq.Where(x => EF.Functions.ILike(x.l.Description, like));
        var po = await poq.OrderByDescending(x => x.o.OrderDate).Take(200)
            .Select(x => new PricePointDto(x.o.OrderDate, "Order", x.o.Number, x.o.SupplierId, x.o.SupplierName, x.l.ItemId, x.l.Description, x.l.Unit, x.l.UnitPrice)).ToListAsync(ct);

        var invq = from il in _db.InvoiceLines.AsNoTracking()
                   join i in _db.Invoices.AsNoTracking() on il.InvoiceId equals i.Id
                   join l in _db.OrderLines.AsNoTracking() on il.OrderLineId equals l.Id
                   where i.CompanyId == _ctx.CompanyId && i.Status == InvoiceStatus.Posted
                   select new { il, i, l };
        if (itemId is not null) invq = invq.Where(x => x.l.ItemId == itemId);
        if (supplierId is not null) invq = invq.Where(x => x.i.SupplierId == supplierId);
        if (like is not null) invq = invq.Where(x => EF.Functions.ILike(x.l.Description, like));
        var inv = await invq.OrderByDescending(x => x.i.InvoiceDate).Take(200)
            .Select(x => new PricePointDto(x.i.InvoiceDate, "Invoice", x.i.SupplierRef, x.i.SupplierId, x.i.SupplierName, x.l.ItemId, x.l.Description, x.l.Unit, x.il.UnitPrice)).ToListAsync(ct);

        var qq = from ql in _db.QuoteLines.AsNoTracking()
                 join q in _db.Quotes.AsNoTracking() on ql.QuoteId equals q.Id
                 join rl in _db.RfqLines.AsNoTracking() on ql.RfqLineId equals rl.Id
                 join r in _db.Rfqs.AsNoTracking() on q.RfqId equals r.Id
                 where r.CompanyId == _ctx.CompanyId && ql.UnitPrice != null
                 select new { ql, q, rl, r };
        if (itemId is not null) qq = qq.Where(x => x.rl.ItemId == itemId);
        if (supplierId is not null) qq = qq.Where(x => x.q.SupplierId == supplierId);
        if (like is not null) qq = qq.Where(x => EF.Functions.ILike(x.rl.Description, like));
        var quotes = (await qq.OrderByDescending(x => x.q.ReceivedAt).Take(200)
            .Select(x => new { x.q.ReceivedAt, x.r.Number, x.q.SupplierId, x.q.SupplierName, x.rl.ItemId, x.rl.Description, x.rl.Unit, Price = x.ql.UnitPrice!.Value }).ToListAsync(ct))
            .Select(x => new PricePointDto(_ctx.LocalDate(x.ReceivedAt), "Quote", x.Number, x.SupplierId, x.SupplierName, x.ItemId, x.Description, x.Unit, x.Price));

        return po.Concat(inv).Concat(quotes).OrderByDescending(p => p.Date).ThenBy(p => p.Source).Take(300).ToList();
    }

    // ================= dashboard =================

    public async Task<DashboardDto> DashboardAsync(CancellationToken ct)
    {
        var c = _ctx.CompanyId;
        var open = new[] { PurchaseOrderStatus.Approved, PurchaseOrderStatus.PartReceived };
        var awaiting = await _db.OrderLines.AsNoTracking().Where(l => l.Order.CompanyId == c && l.Order.Status != PurchaseOrderStatus.Cancelled)
            .SumAsync(l => l.ReceivedValue - l.InvoicedValue, ct);
        return new DashboardDto(
            await _db.Requisitions.CountAsync(r => r.CompanyId == c && r.Status == RequisitionStatus.Submitted, ct),
            await _db.Requisitions.CountAsync(r => r.CompanyId == c && r.Status == RequisitionStatus.Approved, ct),
            await _db.Rfqs.CountAsync(r => r.CompanyId == c && r.Status == RfqStatus.Open, ct),
            await _db.Orders.CountAsync(o => o.CompanyId == c && o.Status == PurchaseOrderStatus.PendingApproval, ct),
            await _db.Orders.CountAsync(o => o.CompanyId == c && open.Contains(o.Status), ct),
            await _db.Invoices.CountAsync(i => i.CompanyId == c && i.Status == InvoiceStatus.OnHold, ct),
            await _db.PaymentRequests.CountAsync(p => p.CompanyId == c && p.Status == PaymentRequestStatus.Pending, ct),
            ProcurementMath.R2(awaiting),
            ProcurementMath.R2(await _db.Orders.AsNoTracking().Where(o => o.CompanyId == c && open.Contains(o.Status)).SumAsync(o => o.Total, ct)));
    }
}
