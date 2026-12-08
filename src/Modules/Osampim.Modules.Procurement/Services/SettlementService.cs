using Microsoft.EntityFrameworkCore;
using Osampim.Modules.Accounting.Contracts;
using Osampim.Modules.Procurement.Domain;
using Osampim.Modules.Procurement.Dtos;
using Osampim.Modules.Procurement.Persistence;
using Osampim.Shared.Results;

namespace Osampim.Modules.Procurement.Services;

/// <summary>Supplier invoices matched three ways (order, receipt, invoice) into payables bills, and payment requests approved by a second person.</summary>
public sealed class SettlementService
{
    private readonly ProcurementDbContext _db;
    private readonly ProcurementContext _ctx;
    private readonly IPayablesGateway _payables;

    public SettlementService(ProcurementDbContext db, ProcurementContext ctx, IPayablesGateway payables) { _db = db; _ctx = ctx; _payables = payables; }

    // ================= invoices =================

    public async Task<IReadOnlyList<InvoiceDto>> InvoicesAsync(InvoiceStatus? status, Guid? orderId, CancellationToken ct)
    {
        var q = _db.Invoices.AsNoTracking().Include(i => i.Lines).Where(i => i.CompanyId == _ctx.CompanyId);
        if (status is not null) q = q.Where(i => i.Status == status);
        if (orderId is not null) q = q.Where(i => i.OrderId == orderId);
        return await DtosAsync(await q.OrderByDescending(i => i.CreatedAt).Take(300).ToListAsync(ct), ct);
    }

    public async Task<Result<InvoiceDto>> InvoiceAsync(Guid id, CancellationToken ct)
    {
        var i = await _db.Invoices.AsNoTracking().Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == _ctx.CompanyId, ct);
        return i is null ? Error.NotFound("Supplier invoice") : (await DtosAsync(new[] { i }, ct))[0];
    }

    private async Task<IReadOnlyList<InvoiceDto>> DtosAsync(IReadOnlyList<SupplierInvoice> list, CancellationToken ct)
    {
        var ids = list.SelectMany(i => i.Lines.Select(l => l.OrderLineId)).Distinct().ToList();
        var names = await _db.OrderLines.AsNoTracking().Where(l => ids.Contains(l.Id)).ToDictionaryAsync(l => l.Id, l => l.Description, ct);
        return list.Select(i => new InvoiceDto(i.Id, i.Number, i.OrderId, i.OrderNumber, i.SupplierId, i.SupplierName, i.SupplierRef, i.InvoiceDate, i.DueDate, i.Subtotal, i.TaxTotal, i.Total,
            i.MatchedValue, i.Variance, i.Status, (i.HoldReasons ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries), i.BillId, i.BillNumber, i.VerifiedByName, i.VerifiedBy,
            i.ReleasedByName, i.ReleasedAt, i.ReleaseNote, i.CreatedAt,
            i.Lines.Select(l => new InvoiceLineDto(l.Id, l.OrderLineId, names.GetValueOrDefault(l.OrderLineId) ?? "?", l.Qty, l.UnitPrice, l.OrderPrice, l.TaxAmount, l.MatchedValue)).ToList())).ToList();
    }

    /// <summary>
    /// Matches a supplier's invoice to the order and what arrived. Quantities may not exceed what was received (less returns and earlier invoices).
    /// Prices and tax within tolerance post a bill at once: Dr GRNI at the received value, the price difference to purchase price variance, input tax; Cr AP.
    /// Anything outside tolerance puts the invoice on hold until someone other than the verifier releases or rejects it.
    /// </summary>
    public async Task<Result<InvoiceDto>> VerifyAsync(VerifyInvoiceRequest req, CancellationToken ct)
    {
        if (await _db.Invoices.AsNoTracking().AnyAsync(i => i.Id == req.Id, ct)) return await InvoiceAsync(req.Id, ct);
        if (string.IsNullOrWhiteSpace(req.SupplierRef)) return Error.Validation("Enter the supplier's invoice number.");
        var o = await _db.Orders.Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == req.OrderId && x.CompanyId == _ctx.CompanyId, ct);
        if (o is null) return Error.NotFound("Purchase order");
        if (o.Status is not (PurchaseOrderStatus.PartReceived or PurchaseOrderStatus.Received or PurchaseOrderStatus.Closed))
            return Error.Conflict($"Nothing has been received on {o.Number} yet; invoices are matched to goods received.");
        var supplierRef = req.SupplierRef.Trim();
        if (await _db.Invoices.AnyAsync(i => i.SupplierId == o.SupplierId && i.SupplierRef == supplierRef && i.Status != InvoiceStatus.Rejected, ct))
            return Error.Conflict($"{o.SupplierName}'s invoice {supplierRef} is already entered.");
        if (req.DueDate is { } due && due < req.InvoiceDate) return Error.Validation("The due date is before the invoice date.");
        var lines = (req.Lines ?? new()).Where(l => l.Qty != 0).ToList();
        if (lines.Count == 0) return Error.Validation("Enter the invoiced quantities.");
        var settings = await _ctx.SettingsAsync(ct);
        var inv = new SupplierInvoice(req.Id)
        {
            CompanyId = o.CompanyId, BranchId = o.BranchId, Number = await _ctx.Numbers.NextAsync(o.BranchId, "PINV", "PINV", ct), OrderId = o.Id, OrderNumber = o.Number,
            SupplierId = o.SupplierId, SupplierName = o.SupplierName, SupplierRef = supplierRef, InvoiceDate = req.InvoiceDate, DueDate = req.DueDate,
            VerifiedBy = _ctx.UserId, VerifiedByName = await _ctx.UserNameAsync(ct)
        };
        var match = new List<ProcurementMath.MatchLine>();
        foreach (var l in lines.GroupBy(l => l.OrderLineId))
        {
            if (l.Count() > 1) return Error.Validation("Enter each order line once.");
            var r = l.Single();
            var line = o.Lines.FirstOrDefault(x => x.Id == r.OrderLineId);
            if (line is null) return Error.Validation("A line is not on this order.");
            if (r.Qty < 0 || r.UnitPrice < 0 || r.TaxAmount < 0) return Error.Validation("Quantities, prices and tax cannot be negative.");
            var available = ProcurementMath.Invoiceable(line);
            if (r.Qty > available + 0.0001m)
                return Error.Validation($"{line.Description}: {r.Qty:0.###} invoiced but only {available:0.###} {line.Unit} received and not yet invoiced.");
            var matched = ProcurementMath.R2(r.Qty * line.UnitPrice);
            inv.Lines.Add(new SupplierInvoiceLine { Invoice = inv, InvoiceId = inv.Id, OrderLineId = line.Id, Qty = r.Qty, UnitPrice = r.UnitPrice, TaxAmount = ProcurementMath.R2(r.TaxAmount),
                OrderPrice = line.UnitPrice, MatchedValue = matched });
            match.Add(new ProcurementMath.MatchLine(line.Description, r.Qty, r.UnitPrice, ProcurementMath.R2(r.TaxAmount), line.UnitPrice, line.TaxRate));
            line.QtyInvoiced += r.Qty;
            line.InvoicedValue = ProcurementMath.R2(line.InvoicedValue + matched);
        }
        inv.Subtotal = inv.Lines.Sum(l => ProcurementMath.R2(l.Qty * l.UnitPrice));
        inv.TaxTotal = inv.Lines.Sum(l => l.TaxAmount);
        inv.Total = inv.Subtotal + inv.TaxTotal;
        inv.MatchedValue = inv.Lines.Sum(l => l.MatchedValue);
        inv.Variance = inv.Subtotal - inv.MatchedValue;
        if (inv.Total <= 0) return Error.Validation("The invoice total must be more than zero.");
        var reasons = ProcurementMath.HoldReasons(match, settings.TolerancePercent);
        inv.HoldReasons = reasons.Count == 0 ? null : string.Join('\n', reasons);
        _db.Invoices.Add(inv);
        if (reasons.Count == 0)
        {
            var posted = await PostAsync(inv, o, ct);
            if (posted is not null) return posted;
        }
        await _db.SaveChangesAsync(ct);
        return await InvoiceAsync(inv.Id, ct);
    }

    /// <summary>Raises the payables bill for a matched invoice. Returns an error (and leaves nothing saved) when payables refuses it.</summary>
    private async Task<Error?> PostAsync(SupplierInvoice inv, PurchaseOrder o, CancellationToken ct)
    {
        var lines = new List<PayableBillLine>();
        var byLine = o.Lines.ToDictionary(l => l.Id);
        foreach (var l in inv.Lines)
            lines.Add(new PayableBillLine("grni", null, $"{l.Qty:0.###} {byLine[l.OrderLineId].Unit} {byLine[l.OrderLineId].Description}", l.MatchedValue, l.TaxAmount));
        if (inv.Variance != 0) lines.Add(new PayableBillLine("purchase_variance", null, $"Price difference on {o.Number}", inv.Variance));
        var bill = await _payables.CreateBillAsync(new PayableBillRequest(inv.Id, inv.SupplierId, inv.SupplierRef, inv.InvoiceDate,
            inv.DueDate ?? inv.InvoiceDate.AddDays(o.PaymentTermsDays), lines, $"{inv.Number} against {o.Number}"), ct);
        if (!bill.IsSuccess) return bill.Error;
        inv.Status = InvoiceStatus.Posted; inv.BillId = bill.Value.Id; inv.BillNumber = bill.Value.Number;
        if (o.Status == PurchaseOrderStatus.Received && o.Lines.All(l => l.QtyInvoiced >= ProcurementMath.NetReceived(l))) o.Status = PurchaseOrderStatus.Closed;
        return null;
    }

    public async Task<Result<InvoiceDto>> ReleaseAsync(Guid id, ReleaseRequest req, CancellationToken ct)
    {
        var inv = await _db.Invoices.Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == _ctx.CompanyId, ct);
        if (inv is null) return Error.NotFound("Supplier invoice");
        if (inv.Status != InvoiceStatus.OnHold) return Error.Conflict($"{inv.Number} is not on hold.");
        if (inv.VerifiedBy == _ctx.UserId) return Error.Forbidden("Someone other than whoever entered the invoice must release it.");
        if (string.IsNullOrWhiteSpace(req.Note)) return Error.Validation("Say why the difference is accepted.");
        var o = await _db.Orders.Include(x => x.Lines).FirstAsync(x => x.Id == inv.OrderId, ct);
        inv.ReleasedBy = _ctx.UserId; inv.ReleasedByName = await _ctx.UserNameAsync(ct); inv.ReleasedAt = _ctx.Now; inv.ReleaseNote = req.Note.Trim();
        if (await PostAsync(inv, o, ct) is { } err) return err;
        await _db.SaveChangesAsync(ct);
        return await InvoiceAsync(inv.Id, ct);
    }

    /// <summary>Rejects a held invoice (it goes back to the supplier); its quantities can be invoiced again.</summary>
    public async Task<Result<InvoiceDto>> RejectAsync(Guid id, ReasonRequest req, CancellationToken ct)
    {
        var inv = await _db.Invoices.Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == _ctx.CompanyId, ct);
        if (inv is null) return Error.NotFound("Supplier invoice");
        if (inv.Status != InvoiceStatus.OnHold) return Error.Conflict($"{inv.Number} is {inv.Status}; only held invoices can be rejected.");
        if (string.IsNullOrWhiteSpace(req.Reason)) return Error.Validation("Say why the invoice is rejected.");
        var o = await _db.Orders.Include(x => x.Lines).FirstAsync(x => x.Id == inv.OrderId, ct);
        foreach (var l in inv.Lines)
            if (o.Lines.FirstOrDefault(x => x.Id == l.OrderLineId) is { } line) { line.QtyInvoiced -= l.Qty; line.InvoicedValue = ProcurementMath.R2(line.InvoicedValue - l.MatchedValue); }
        inv.Status = InvoiceStatus.Rejected; inv.ReleaseNote = req.Reason.Trim(); inv.ReleasedBy = _ctx.UserId; inv.ReleasedByName = await _ctx.UserNameAsync(ct); inv.ReleasedAt = _ctx.Now;
        await _db.SaveChangesAsync(ct);
        return await InvoiceAsync(inv.Id, ct);
    }

    // ================= payments =================

    public Task<IReadOnlyList<PayableBillInfo>> PayablesAsync(Guid? supplierId, CancellationToken ct) => _payables.BillsAsync(supplierId, true, ct);

    public async Task<IReadOnlyList<PaymentRequestDto>> RequestsAsync(PaymentRequestStatus? status, CancellationToken ct)
    {
        var q = _db.PaymentRequests.AsNoTracking().Where(p => p.CompanyId == _ctx.CompanyId);
        if (status is not null) q = q.Where(p => p.Status == status);
        return (await q.OrderByDescending(p => p.RequestedAt).Take(300).ToListAsync(ct)).Select(ToDto).ToList();
    }

    private static PaymentRequestDto ToDto(PaymentRequest p) => new(p.Id, p.Number, p.BillId, p.BillNumber, p.SupplierId, p.SupplierName, p.Amount, p.PaidFromAccountId, p.Reference, p.Note,
        p.Status, p.RequestedAt, p.RequestedBy, p.RequestedByName, p.DecidedAt, p.DecidedByName, p.RejectReason);

    public async Task<Result<PaymentRequestDto>> RequestAsync(CreatePaymentRequest req, CancellationToken ct)
    {
        if (await _db.PaymentRequests.AsNoTracking().FirstOrDefaultAsync(p => p.Id == req.Id, ct) is { } done) return ToDto(done);
        var bill = await _payables.BillAsync(req.BillId, ct);
        if (bill is null) return Error.NotFound("Bill");
        if (bill.IsDebitNote) return Error.Conflict($"{bill.Number} is a debit note; set it off against a bill instead.");
        if (bill.Status is not ("Open" or "PartPaid")) return Error.Conflict($"{bill.Number} is {bill.Status.ToLowerInvariant()}.");
        if (req.Amount <= 0) return Error.Validation("Enter the amount to pay.");
        var pending = await _db.PaymentRequests.Where(p => p.BillId == bill.Id && p.Status == PaymentRequestStatus.Pending).SumAsync(p => p.Amount, ct);
        if (req.Amount > bill.Balance - pending + 0.004m)
            return Error.Validation($"Only {bill.Balance - pending:N2} of {bill.Number} is unpaid and not already requested.");
        var branch = await _ctx.BranchAsync(ct);
        var p = new PaymentRequest(req.Id)
        {
            CompanyId = _ctx.CompanyId, BranchId = branch, Number = await _ctx.Numbers.NextAsync(branch, "PRQ", "PRQ", ct), BillId = bill.Id, BillNumber = bill.Number, SupplierId = bill.SupplierId,
            SupplierName = bill.SupplierName, Amount = ProcurementMath.R2(req.Amount), PaidFromAccountId = req.PaidFromAccountId, Reference = req.Reference?.Trim(), Note = req.Note?.Trim(),
            RequestedAt = _ctx.Now, RequestedBy = _ctx.UserId, RequestedByName = await _ctx.UserNameAsync(ct)
        };
        _db.PaymentRequests.Add(p);
        await _db.SaveChangesAsync(ct);
        return ToDto(p);
    }

    /// <summary>Approving pays the bill from the chosen account (through payables); the requester cannot approve their own request.</summary>
    public async Task<Result<PaymentRequestDto>> DecideAsync(Guid id, DecisionRequest d, CancellationToken ct)
    {
        var p = await _db.PaymentRequests.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == _ctx.CompanyId, ct);
        if (p is null) return Error.NotFound("Payment request");
        if (p.Status != PaymentRequestStatus.Pending) return Error.Conflict($"{p.Number} is {p.Status.ToString().ToLowerInvariant()}.");
        if (p.RequestedBy == _ctx.UserId) return Error.Forbidden("Someone other than the requester must approve the payment.");
        if (!d.Approve && string.IsNullOrWhiteSpace(d.Note)) return Error.Validation("Say why the payment is rejected.");
        if (d.Approve)
        {
            var paid = await _payables.PayAsync(p.BillId, p.Id, null, p.Amount, p.PaidFromAccountId, p.Reference ?? p.Number, ct);
            if (!paid.IsSuccess) return paid.Error;
            p.Status = PaymentRequestStatus.Paid;
        }
        else { p.Status = PaymentRequestStatus.Rejected; p.RejectReason = d.Note!.Trim(); }
        p.DecidedAt = _ctx.Now; p.DecidedBy = _ctx.UserId; p.DecidedByName = await _ctx.UserNameAsync(ct);
        await _db.SaveChangesAsync(ct);
        return ToDto(p);
    }

    public Task<Result<PayableBillInfo>> ApplyDebitNoteAsync(ApplyDebitNoteRequest req, CancellationToken ct) => _payables.ApplyDebitNoteAsync(req.DebitNoteId, req.BillId, req.Amount, ct);
}
