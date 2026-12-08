using Microsoft.EntityFrameworkCore;
using Osampim.Modules.Accounting.Contracts;
using Osampim.Modules.Inventory.Contracts;
using Osampim.Modules.Procurement.Domain;
using Osampim.Modules.Procurement.Dtos;
using Osampim.Modules.Procurement.Persistence;
using Osampim.Shared.Results;

namespace Osampim.Modules.Procurement.Services;

/// <summary>Requests for quotation: lines from an approved requisition (or typed in), priced by several suppliers, compared, and awarded to one as a draft order.</summary>
public sealed class SourcingService
{
    private readonly ProcurementDbContext _db;
    private readonly ProcurementContext _ctx;
    private readonly IPurchaseStock _stock;
    private readonly IPayablesGateway _payables;
    private readonly OrderService _orders;

    public SourcingService(ProcurementDbContext db, ProcurementContext ctx, IPurchaseStock stock, IPayablesGateway payables, OrderService orders)
    {
        _db = db; _ctx = ctx; _stock = stock; _payables = payables; _orders = orders;
    }

    private IQueryable<Rfq> Full => _db.Rfqs.AsNoTracking().Include(r => r.Lines).Include(r => r.Quotes).ThenInclude(q => q.Lines);

    public async Task<IReadOnlyList<RfqDto>> ListAsync(RfqStatus? status, CancellationToken ct)
    {
        var q = Full.Where(r => r.CompanyId == _ctx.CompanyId);
        if (status is not null) q = q.Where(r => r.Status == status);
        var list = await q.OrderByDescending(r => r.CreatedAt).Take(200).ToListAsync(ct);
        var result = new List<RfqDto>();
        foreach (var r in list) result.Add(await ToDtoAsync(r, ct));
        return result;
    }

    public async Task<Result<RfqDto>> GetAsync(Guid id, CancellationToken ct)
    {
        var r = await Full.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == _ctx.CompanyId, ct);
        return r is null ? Error.NotFound("Request for quotation") : await ToDtoAsync(r, ct);
    }

    private async Task<RfqDto> ToDtoAsync(Rfq r, CancellationToken ct)
    {
        var reqNo = r.RequisitionId is { } rid ? await _db.Requisitions.AsNoTracking().Where(x => x.Id == rid).Select(x => x.Number).FirstOrDefaultAsync(ct) : null;
        var poNo = r.OrderId is { } oid ? await _db.Orders.AsNoTracking().Where(x => x.Id == oid).Select(x => x.Number).FirstOrDefaultAsync(ct) : null;
        var count = r.Lines.Count;
        return new RfqDto(r.Id, r.Number, r.RequisitionId, reqNo, r.Title, r.Department, r.ClosesOn, r.DeliverToLocationId, r.Status, r.AwardedQuoteId, r.OrderId, poNo, r.AwardNote,
            ProcurementMath.Cheapest(r.Quotes, count), r.CreatedAt,
            r.Lines.OrderBy(l => l.SortOrder).Select(l => new RfqLineDto(l.Id, l.ItemId, l.Description, l.Unit, l.Qty, l.AccountId)).ToList(),
            r.Quotes.OrderBy(q => q.Subtotal).Select(q => new QuoteDto(q.Id, q.SupplierId, q.SupplierName, q.Reference, q.ValidUntil, q.DeliveryDays, q.TaxRate, q.Subtotal, q.Total, q.Notes,
                q.Lines.Count(l => l.UnitPrice is not null) == count, q.ReceivedAt, q.Lines.Select(l => new QuoteLineDto(l.RfqLineId, l.UnitPrice)).ToList())).ToList());
    }

    public async Task<Result<RfqDto>> CreateAsync(CreateRfqRequest req, CancellationToken ct)
    {
        if (await _db.Rfqs.AsNoTracking().AnyAsync(r => r.Id == req.Id, ct)) return await GetAsync(req.Id, ct);
        var settings = await _ctx.SettingsAsync(ct);
        var branch = await _ctx.BranchAsync(ct);
        var rfq = new Rfq(req.Id) { CompanyId = _ctx.CompanyId, BranchId = branch, ClosesOn = req.ClosesOn, DeliverToLocationId = req.DeliverToLocationId };
        if (req.RequisitionId is { } reqId)
        {
            var requisition = await _db.Requisitions.AsNoTracking().Include(r => r.Lines).FirstOrDefaultAsync(r => r.Id == reqId && r.CompanyId == _ctx.CompanyId, ct);
            if (requisition is null) return Error.NotFound("Requisition");
            if (requisition.Status != RequisitionStatus.Approved) return Error.Conflict($"{requisition.Number} must be approved (and not yet ordered) before asking for quotes.");
            if (await _db.Rfqs.AnyAsync(r => r.RequisitionId == reqId && r.Status == RfqStatus.Open, ct)) return Error.Conflict($"{requisition.Number} already has an open request for quotation.");
            rfq.RequisitionId = reqId; rfq.Department = requisition.Department; rfq.Title = string.IsNullOrWhiteSpace(req.Title) ? requisition.Purpose : req.Title.Trim();
            rfq.DeliverToLocationId ??= requisition.DeliverToLocationId;
            var i = 0;
            foreach (var l in requisition.Lines.OrderBy(l => l.SortOrder))
                rfq.Lines.Add(new RfqLine { Rfq = rfq, RfqId = rfq.Id, ItemId = l.ItemId, RequisitionLineId = l.Id, Description = l.Description, Unit = l.Unit, Qty = l.Qty, AccountId = l.AccountId, SortOrder = i++ });
        }
        else
        {
            if (string.IsNullOrWhiteSpace(req.Title)) return Error.Validation("Give the request a title.");
            if (string.IsNullOrWhiteSpace(req.Department) || !settings.Departments.Contains(req.Department.Trim(), StringComparer.OrdinalIgnoreCase)) return Error.Validation("Choose the department.");
            if (req.Lines is null || req.Lines.Count == 0 || req.Lines.Any(l => l.Qty <= 0)) return Error.Validation("Add the lines to be quoted, each with a quantity.");
            var items = await _stock.ItemsAsync(req.Lines.Where(l => l.ItemId is not null).Select(l => l.ItemId!.Value), ct);
            rfq.Title = req.Title.Trim(); rfq.Department = settings.Departments.First(d => string.Equals(d, req.Department.Trim(), StringComparison.OrdinalIgnoreCase));
            var i = 0;
            foreach (var l in req.Lines)
            {
                var item = l.ItemId is { } id ? items.GetValueOrDefault(id) : null;
                if (l.ItemId is not null && item is null) return Error.Validation("A stock item on the list was not found.");
                if (item is null && string.IsNullOrWhiteSpace(l.Description)) return Error.Validation("Describe each line that is not a stock item.");
                rfq.Lines.Add(new RfqLine { Rfq = rfq, RfqId = rfq.Id, ItemId = l.ItemId, Description = item?.Name ?? l.Description.Trim(), Unit = item?.BaseUnit ?? (string.IsNullOrWhiteSpace(l.Unit) ? "each" : l.Unit.Trim()),
                    Qty = l.Qty, AccountId = item is null ? l.AccountId : null, SortOrder = i++ });
            }
        }
        rfq.Number = await _ctx.Numbers.NextAsync(branch, "RFQ", "RFQ", ct);
        _db.Rfqs.Add(rfq);
        await _db.SaveChangesAsync(ct);
        return await GetAsync(rfq.Id, ct);
    }

    /// <summary>Enters or replaces one supplier's quotation (prices per line; a blank price means the supplier cannot supply that line).</summary>
    public async Task<Result<RfqDto>> SaveQuoteAsync(Guid rfqId, SaveQuoteRequest req, CancellationToken ct)
    {
        var rfq = await _db.Rfqs.Include(r => r.Lines).Include(r => r.Quotes).ThenInclude(q => q.Lines).FirstOrDefaultAsync(r => r.Id == rfqId && r.CompanyId == _ctx.CompanyId, ct);
        if (rfq is null) return Error.NotFound("Request for quotation");
        if (rfq.Status != RfqStatus.Open) return Error.Conflict($"{rfq.Number} is {rfq.Status.ToString().ToLowerInvariant()}.");
        var supplier = await _payables.SupplierAsync(req.SupplierId, ct);
        if (supplier is null) return Error.NotFound("Supplier");
        if (req.TaxRate is < 0 or > 100 || req.DeliveryDays < 0) return Error.Validation("Tax is 0–100% and delivery days cannot be negative.");
        var lineIds = rfq.Lines.Select(l => l.Id).ToHashSet();
        if (req.Lines is null || req.Lines.Any(l => !lineIds.Contains(l.RfqLineId) || l.UnitPrice < 0)) return Error.Validation("Prices must be for lines of this request and not negative.");
        if (req.Lines.All(l => l.UnitPrice is null)) return Error.Validation("Enter at least one price.");
        var quote = rfq.Quotes.FirstOrDefault(q => q.SupplierId == supplier.Id);
        if (quote is null)
        {
            quote = new SupplierQuote { Rfq = rfq, RfqId = rfq.Id, SupplierId = supplier.Id };
            rfq.Quotes.Add(quote); _db.Quotes.Add(quote);
        }
        else { _db.QuoteLines.RemoveRange(quote.Lines); quote.Lines.Clear(); }
        quote.SupplierName = supplier.Name; quote.Reference = req.Reference?.Trim(); quote.ValidUntil = req.ValidUntil; quote.DeliveryDays = req.DeliveryDays; quote.TaxRate = req.TaxRate;
        quote.Notes = req.Notes?.Trim(); quote.ReceivedAt = _ctx.Now;
        foreach (var l in req.Lines.GroupBy(l => l.RfqLineId).Select(g => g.Last()))
        {
            var ql = new SupplierQuoteLine { Quote = quote, QuoteId = quote.Id, RfqLineId = l.RfqLineId, UnitPrice = l.UnitPrice };
            quote.Lines.Add(ql); _db.QuoteLines.Add(ql);
        }
        ProcurementMath.QuoteTotals(quote, rfq.Lines.ToDictionary(l => l.Id, l => l.Qty));
        await _db.SaveChangesAsync(ct);
        return await GetAsync(rfq.Id, ct);
    }

    public async Task<Result<RfqDto>> RemoveQuoteAsync(Guid rfqId, Guid quoteId, CancellationToken ct)
    {
        var rfq = await _db.Rfqs.Include(r => r.Quotes).FirstOrDefaultAsync(r => r.Id == rfqId && r.CompanyId == _ctx.CompanyId, ct);
        if (rfq is null) return Error.NotFound("Request for quotation");
        if (rfq.Status != RfqStatus.Open) return Error.Conflict($"{rfq.Number} is {rfq.Status.ToString().ToLowerInvariant()}.");
        if (rfq.Quotes.FirstOrDefault(q => q.Id == quoteId) is { } q) _db.Quotes.Remove(q);
        await _db.SaveChangesAsync(ct);
        return await GetAsync(rfq.Id, ct);
    }

    /// <summary>
    /// Awards the request to one quotation: a draft order for that supplier at the quoted prices (lines the supplier did not price are left out).
    /// Choosing a dearer complete quote than the cheapest needs a note.
    /// </summary>
    public async Task<Result<RfqDto>> AwardAsync(Guid rfqId, AwardRequest req, CancellationToken ct)
    {
        var rfq = await _db.Rfqs.Include(r => r.Lines).Include(r => r.Quotes).ThenInclude(q => q.Lines).FirstOrDefaultAsync(r => r.Id == rfqId && r.CompanyId == _ctx.CompanyId, ct);
        if (rfq is null) return Error.NotFound("Request for quotation");
        if (rfq.Status == RfqStatus.Awarded && rfq.AwardedQuoteId == req.QuoteId) return await GetAsync(rfq.Id, ct);
        if (rfq.Status != RfqStatus.Open) return Error.Conflict($"{rfq.Number} is {rfq.Status.ToString().ToLowerInvariant()}.");
        var quote = rfq.Quotes.FirstOrDefault(q => q.Id == req.QuoteId);
        if (quote is null) return Error.NotFound("Quotation");
        if (quote.ValidUntil is { } until && until < _ctx.Today) return Error.Conflict($"{quote.SupplierName}'s quotation expired on {until:d MMM yyyy}.");
        var cheapest = ProcurementMath.Cheapest(rfq.Quotes, rfq.Lines.Count);
        if (cheapest is not null && cheapest != quote.Id && string.IsNullOrWhiteSpace(req.Note))
            return Error.Validation($"{rfq.Quotes.First(q => q.Id == cheapest).SupplierName} quoted less; say why {quote.SupplierName} is chosen.");
        var prices = quote.Lines.Where(l => l.UnitPrice is not null).ToDictionary(l => l.RfqLineId, l => l.UnitPrice!.Value);
        var order = new SaveOrderRequest(req.OrderId, quote.SupplierId, rfq.Department, rfq.RequisitionId, null,
            quote.DeliveryDays > 0 ? _ctx.Today.AddDays(quote.DeliveryDays) : null, rfq.DeliverToLocationId, null, $"From {rfq.Number}{(quote.Reference is null ? "" : $", quotation {quote.Reference}")}",
            rfq.Lines.Where(l => prices.ContainsKey(l.Id)).OrderBy(l => l.SortOrder)
                .Select(l => new OrderLineRequest(l.ItemId, l.RequisitionLineId, l.Description, l.Unit, l.Qty, prices[l.Id], quote.TaxRate, l.AccountId)).ToList());
        var po = await _orders.SaveAsync(order, ct, rfq.Id);
        if (!po.IsSuccess) return po.Error;
        rfq.Status = RfqStatus.Awarded; rfq.AwardedQuoteId = quote.Id; rfq.OrderId = po.Value.Id; rfq.AwardNote = req.Note?.Trim();
        await _db.SaveChangesAsync(ct);
        return await GetAsync(rfq.Id, ct);
    }

    public async Task<Result<RfqDto>> CancelAsync(Guid rfqId, ReasonRequest req, CancellationToken ct)
    {
        var rfq = await _db.Rfqs.FirstOrDefaultAsync(r => r.Id == rfqId && r.CompanyId == _ctx.CompanyId, ct);
        if (rfq is null) return Error.NotFound("Request for quotation");
        if (rfq.Status != RfqStatus.Open) return Error.Conflict($"{rfq.Number} is {rfq.Status.ToString().ToLowerInvariant()}.");
        if (string.IsNullOrWhiteSpace(req.Reason)) return Error.Validation("Say why it is cancelled.");
        rfq.Status = RfqStatus.Cancelled; rfq.AwardNote = req.Reason.Trim();
        await _db.SaveChangesAsync(ct);
        return await GetAsync(rfq.Id, ct);
    }
}
