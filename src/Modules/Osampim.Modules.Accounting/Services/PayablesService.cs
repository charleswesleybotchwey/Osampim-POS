using Microsoft.EntityFrameworkCore;
using Osampim.Modules.Accounting.Contracts;
using Osampim.Modules.Accounting.Domain;
using Osampim.Modules.Accounting.Dtos;
using Osampim.Modules.Accounting.Persistence;
using Osampim.Modules.Organisation.Contracts;
using Osampim.Shared.Abstractions;
using Osampim.Shared.Results;

namespace Osampim.Modules.Accounting.Services;

/// <summary>Suppliers, their bills (expense + input tax against accounts payable) and payments out of cash, bank or MoMo.</summary>
public sealed class PayablesService
{
    private readonly AccountingDbContext _db;
    private readonly LedgerService _ledger;
    private readonly ICurrentUser _user;
    private readonly IClock _clock;
    private readonly INumberSequences _numbers;

    public PayablesService(AccountingDbContext db, LedgerService ledger, ICurrentUser user, IClock clock, INumberSequences numbers)
    {
        _db = db; _ledger = ledger; _user = user; _clock = clock; _numbers = numbers;
    }

    private Guid CompanyId => _ledger.CompanyId;

    // ================= suppliers =================

    public async Task<IReadOnlyList<SupplierDto>> SuppliersAsync(CancellationToken ct)
    {
        var balances = await _db.Bills.AsNoTracking().Where(b => b.CompanyId == CompanyId && (b.Status == BillStatus.Open || b.Status == BillStatus.PartPaid))
            .GroupBy(b => b.SupplierId).Select(g => new { g.Key, Due = g.Sum(b => b.Total - b.AmountPaid) }).ToDictionaryAsync(x => x.Key, x => x.Due, ct);
        return (await _db.Suppliers.AsNoTracking().Where(s => s.CompanyId == CompanyId).OrderBy(s => s.Name).ToListAsync(ct))
            .Select(s => ToDto(s, balances.GetValueOrDefault(s.Id))).ToList();
    }

    private static SupplierDto ToDto(Supplier s, decimal balance) => new(s.Id, s.Code, s.Name, s.Tin, s.ContactName, s.Phone, s.Email, s.Address, s.MomoNumber, s.BankDetails,
        s.PaymentTermsDays, s.DefaultExpenseAccountId, s.IsActive, s.Notes, balance);

    public async Task<Result<SupplierDto>> SaveSupplierAsync(Guid? id, SaveSupplierRequest r, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(r.Code) || string.IsNullOrWhiteSpace(r.Name)) return Error.Validation("Code and name are required.");
        if (r.PaymentTermsDays is < 0 or > 365) return Error.Validation("Payment terms are 0–365 days.");
        var code = r.Code.Trim().ToUpperInvariant();
        if (await _db.Suppliers.AnyAsync(s => s.CompanyId == CompanyId && s.Code == code && s.Id != id, ct)) return Error.Conflict($"Code {code} is already used.");
        if (r.DefaultExpenseAccountId is { } ea && !await _db.Accounts.AnyAsync(a => a.Id == ea && a.CompanyId == CompanyId && !a.IsGroup, ct)) return Error.Validation("Unknown expense account.");
        Supplier? s;
        if (id is null) { s = new Supplier { CompanyId = CompanyId }; _db.Suppliers.Add(s); }
        else if ((s = await _db.Suppliers.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == CompanyId, ct)) is null) return Error.NotFound("Supplier");
        s.Code = code; s.Name = r.Name.Trim(); s.Tin = r.Tin?.Trim(); s.ContactName = r.ContactName?.Trim(); s.Phone = r.Phone?.Trim(); s.Email = r.Email?.Trim();
        s.Address = r.Address?.Trim(); s.MomoNumber = r.MomoNumber?.Trim(); s.BankDetails = r.BankDetails?.Trim(); s.PaymentTermsDays = r.PaymentTermsDays;
        s.DefaultExpenseAccountId = r.DefaultExpenseAccountId; s.IsActive = r.IsActive; s.Notes = r.Notes?.Trim();
        await _db.SaveChangesAsync(ct);
        return (await SuppliersAsync(ct)).First(x => x.Id == s.Id);
    }

    // ================= bills =================

    private async Task<BillDto> ToDtoAsync(SupplierBill b, CancellationToken ct)
    {
        var ids = b.Lines.Select(l => l.AccountId).Concat(b.Payments.Select(p => p.PaidFromAccountId)).Distinct().ToList();
        var acc = await _db.Accounts.AsNoTracking().Where(a => ids.Contains(a.Id)).ToDictionaryAsync(a => a.Id, ct);
        return new BillDto(b.Id, b.Number, b.SupplierId, b.SupplierName, b.SupplierRef, b.BillDate, b.DueDate, b.Subtotal, b.TaxTotal, b.Total, b.AmountPaid, b.Total - b.AmountPaid, b.Status,
            b.JournalId, b.Notes, b.Status is BillStatus.Open or BillStatus.PartPaid && b.DueDate < _ledger.Today,
            b.Lines.Select(l => new BillLineDto(l.Id, l.AccountId, acc.GetValueOrDefault(l.AccountId)?.Code ?? "?", acc.GetValueOrDefault(l.AccountId)?.Name ?? "?", l.Description, l.Amount, l.TaxAmount)).ToList(),
            b.Payments.OrderBy(p => p.PaidAt).Select(p => new BillPaymentDto(p.Id, p.Date, p.Amount, p.PaidFromAccountId, acc.GetValueOrDefault(p.PaidFromAccountId)?.Name ?? "?", p.Reference, p.JournalId)).ToList());
    }

    public async Task<IReadOnlyList<BillDto>> BillsAsync(Guid? supplierId, bool openOnly, CancellationToken ct)
    {
        var q = _db.Bills.AsNoTracking().Include(b => b.Lines).Include(b => b.Payments).Where(b => b.CompanyId == CompanyId);
        if (supplierId is not null) q = q.Where(b => b.SupplierId == supplierId);
        if (openOnly) q = q.Where(b => b.Status == BillStatus.Open || b.Status == BillStatus.PartPaid);
        var list = await q.OrderByDescending(b => b.BillDate).ThenByDescending(b => b.Number).Take(500).ToListAsync(ct);
        var result = new List<BillDto>();
        foreach (var b in list) result.Add(await ToDtoAsync(b, ct));
        return result;
    }

    public async Task<Result<BillDto>> CreateBillAsync(CreateBillRequest r, CancellationToken ct)
    {
        var dup = await _db.Bills.AsNoTracking().Include(b => b.Lines).Include(b => b.Payments).FirstOrDefaultAsync(b => b.Id == r.Id, ct);
        if (dup is not null) return await ToDtoAsync(dup, ct);
        var supplier = await _db.Suppliers.AsNoTracking().FirstOrDefaultAsync(s => s.Id == r.SupplierId && s.CompanyId == CompanyId, ct);
        if (supplier is null) return Error.NotFound("Supplier");
        if (r.Lines.Count == 0 || r.Lines.Any(l => l.Amount <= 0 || l.TaxAmount < 0 || string.IsNullOrWhiteSpace(l.Description))) return Error.Validation("Each line needs a description and an amount.");
        if (!string.IsNullOrWhiteSpace(r.SupplierRef) && await _db.Bills.AnyAsync(b => b.SupplierId == supplier.Id && b.SupplierRef == r.SupplierRef.Trim() && b.Status != BillStatus.Void, ct))
            return Error.Conflict($"{supplier.Name}'s invoice {r.SupplierRef} is already entered.");
        var ids = r.Lines.Select(l => l.AccountId).Distinct().ToList();
        var accounts = await _db.Accounts.AsNoTracking().Where(a => a.CompanyId == CompanyId && ids.Contains(a.Id) && !a.IsGroup && a.IsActive).CountAsync(ct);
        if (accounts != ids.Count) return Error.Validation("Choose active accounts for every line.");
        if (await _ledger.IsLockedAsync(r.BillDate, ct)) return Error.Conflict($"{r.BillDate:MMMM yyyy} is locked.");
        var branch = await _ledger.BranchAsync(ct);
        var bill = new SupplierBill(r.Id)
        {
            CompanyId = CompanyId, BranchId = branch, Number = await _numbers.NextAsync(branch, "BILL", "BILL", ct), SupplierId = supplier.Id, SupplierName = supplier.Name,
            SupplierRef = r.SupplierRef?.Trim(), BillDate = r.BillDate, DueDate = r.DueDate ?? r.BillDate.AddDays(supplier.PaymentTermsDays), Notes = r.Notes?.Trim()
        };
        if (bill.DueDate < bill.BillDate) return Error.Validation("The due date is before the bill date.");
        foreach (var l in r.Lines)
            bill.Lines.Add(new SupplierBillLine { Bill = bill, BillId = bill.Id, AccountId = l.AccountId, Description = l.Description.Trim(), Amount = AccountingMath.R2(l.Amount), TaxAmount = AccountingMath.R2(l.TaxAmount) });
        bill.Subtotal = bill.Lines.Sum(l => l.Amount); bill.TaxTotal = bill.Lines.Sum(l => l.TaxAmount); bill.Total = bill.Subtotal + bill.TaxTotal;
        _db.Bills.Add(bill);
        await _db.SaveChangesAsync(ct);

        var lines = bill.Lines.Select(l => new JournalPostLine(null, l.AccountId, l.Amount, 0, l.Description)).ToList();
        if (bill.TaxTotal > 0) lines.Add(new JournalPostLine("tax.input", null, bill.TaxTotal, 0, "Input tax"));
        lines.Add(new JournalPostLine("ap", null, 0, bill.Total, $"{supplier.Name} {bill.SupplierRef}".Trim(), null, "Supplier", supplier.Id, supplier.Name));
        bill.JournalId = await _ledger.PostAsync(new JournalPostRequest(CompanyId, branch, bill.BillDate, "Bill", bill.Id.ToString(), $"Bill {bill.Number} · {supplier.Name}", lines, bill.SupplierRef), ct);
        await _db.SaveChangesAsync(ct);
        return await ToDtoAsync(bill, ct);
    }

    public async Task<Result<BillDto>> PayAsync(Guid billId, PayBillRequest r, CancellationToken ct)
    {
        var bill = await _db.Bills.Include(b => b.Lines).Include(b => b.Payments).FirstOrDefaultAsync(b => b.Id == billId && b.CompanyId == CompanyId, ct);
        if (bill is null) return Error.NotFound("Bill");
        if (bill.Payments.Any(p => p.Id == r.Id)) return await ToDtoAsync(bill, ct);
        if (bill.Status is BillStatus.Void or BillStatus.Paid) return Error.Conflict($"{bill.Number} is {bill.Status.ToString().ToLowerInvariant()}.");
        if (r.Amount <= 0) return Error.Validation("Enter the amount paid.");
        if (r.Amount > bill.Total - bill.AmountPaid + 0.004m) return Error.Validation($"Only {bill.Total - bill.AmountPaid:N2} is due on {bill.Number}.");
        var from = await _db.Accounts.AsNoTracking().FirstOrDefaultAsync(a => a.Id == r.PaidFromAccountId && a.CompanyId == CompanyId, ct);
        if (from is null || from.IsGroup || !from.IsActive || from.SubType is not (AccountSubType.Cash or AccountSubType.Bank or AccountSubType.MobileMoney or AccountSubType.PettyCash))
            return Error.Validation("Pay from a cash, bank or mobile money account.");
        var date = r.Date ?? _ledger.Today;
        if (await _ledger.IsLockedAsync(date, ct)) return Error.Conflict($"{date:MMMM yyyy} is locked.");
        var pay = new BillPayment { Id = r.Id, Bill = bill, BillId = bill.Id, Date = date, Amount = AccountingMath.R2(r.Amount), PaidFromAccountId = from.Id, Reference = r.Reference?.Trim(),
            PaidAt = _clock.UtcNow, PaidBy = _user.UserId };
        pay.JournalId = await _ledger.PostAsync(new JournalPostRequest(CompanyId, bill.BranchId, date, "BillPayment", pay.Id.ToString(), $"Payment of {bill.Number} · {bill.SupplierName}", new[]
        {
            new JournalPostLine("ap", null, pay.Amount, 0, bill.Number, null, "Supplier", bill.SupplierId, bill.SupplierName),
            new JournalPostLine(null, from.Id, 0, pay.Amount, $"{bill.SupplierName} {pay.Reference}".Trim()),
        }, pay.Reference), ct);
        bill.Payments.Add(pay); _db.BillPayments.Add(pay);
        bill.AmountPaid = AccountingMath.R2(bill.AmountPaid + pay.Amount);
        bill.Status = bill.AmountPaid >= bill.Total - 0.004m ? BillStatus.Paid : BillStatus.PartPaid;
        await _db.SaveChangesAsync(ct);
        return await ToDtoAsync(bill, ct);
    }

    /// <summary>Cancels an unpaid bill by reversing its journal.</summary>
    public async Task<Result<BillDto>> VoidAsync(Guid billId, VoidBillRequest r, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(r.Reason)) return Error.Validation("Say why the bill is voided.");
        var bill = await _db.Bills.Include(b => b.Lines).Include(b => b.Payments).FirstOrDefaultAsync(b => b.Id == billId && b.CompanyId == CompanyId, ct);
        if (bill is null) return Error.NotFound("Bill");
        if (bill.Status == BillStatus.Void) return await ToDtoAsync(bill, ct);
        if (bill.Payments.Count > 0) return Error.Conflict("The bill has payments; it cannot be voided.");
        if (bill.JournalId is { } jid)
        {
            var original = await _db.Journals.AsNoTracking().Include(j => j.Lines).FirstAsync(j => j.Id == jid, ct);
            await _ledger.PostAsync(new JournalPostRequest(CompanyId, bill.BranchId, _ledger.Today, "BillVoid", bill.Id.ToString(), $"Void of {bill.Number}: {r.Reason.Trim()}",
                original.Lines.Select(l => new JournalPostLine(null, l.AccountId, l.Credit, l.Debit, l.Description, l.OutletId, l.PartyType, l.PartyId, l.PartyName)).ToList(), bill.Number), ct);
        }
        bill.Status = BillStatus.Void; bill.VoidReason = r.Reason.Trim();
        await _db.SaveChangesAsync(ct);
        return await ToDtoAsync(bill, ct);
    }
}
