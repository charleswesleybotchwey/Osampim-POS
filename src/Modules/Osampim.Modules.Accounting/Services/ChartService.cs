using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Osampim.Modules.Accounting.Domain;
using Osampim.Modules.Accounting.Dtos;
using Osampim.Modules.Accounting.Persistence;
using Osampim.Modules.FrontDesk.Contracts;
using Osampim.Shared.Results;

namespace Osampim.Modules.Accounting.Services;

/// <summary>Chart of accounts, posting map, and the ledger reports (trial balance, account ledger, receivable and payable ageing).</summary>
public sealed class ChartService
{
    private readonly AccountingDbContext _db;
    private readonly LedgerService _ledger;
    private readonly IFrontOfficeLedger _frontOffice;

    public ChartService(AccountingDbContext db, LedgerService ledger, IFrontOfficeLedger frontOffice) { _db = db; _ledger = ledger; _frontOffice = frontOffice; }

    private Guid CompanyId => _ledger.CompanyId;

    /// <summary>Lines that count: posted journals and reversed ones (their reversal is posted too).</summary>
    private IQueryable<JournalLine> Posted() => _db.JournalLines.AsNoTracking().Where(l => l.Entry.CompanyId == CompanyId && l.Entry.Status != JournalStatus.Draft);

    // ================= accounts =================

    public async Task<IReadOnlyList<AccountDto>> AccountsAsync(CancellationToken ct)
    {
        var accounts = await _db.Accounts.AsNoTracking().Where(a => a.CompanyId == CompanyId).OrderBy(a => a.Code).ToListAsync(ct);
        var sums = await Posted().GroupBy(l => l.AccountId).Select(g => new { g.Key, D = g.Sum(l => l.Debit), C = g.Sum(l => l.Credit) }).ToDictionaryAsync(x => x.Key, ct);
        decimal Own(Account a) => sums.TryGetValue(a.Id, out var s) ? AccountingMath.Balance(a.Type, s.D, s.C) : 0m;
        decimal Total(Account a) => Own(a) + accounts.Where(c => c.ParentId == a.Id).Sum(Total);
        return accounts.Select(a => new AccountDto(a.Id, a.Code, a.Name, a.Type, a.SubType, a.ParentId, a.IsGroup, a.IsActive, a.IsSystem, a.Description, Total(a))).ToList();
    }

    public async Task<Result<AccountDto>> SaveAccountAsync(Guid? id, SaveAccountRequest r, CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(r.Code) && !Regex.IsMatch(r.Code.Trim(), "^[0-9A-Za-z.-]{1,16}$")) return Error.Validation("Use a code of up to 16 letters or digits, e.g. 6025.");
        if (string.IsNullOrWhiteSpace(r.Name)) return Error.Validation("Name the account.");
        var code = (r.Code ?? "").Trim();
        if (code.Length == 0)
        {
            // No number typed: ten after the highest under the same heading (or of the same type), so the chart keeps its order with room between.
            var all = await _db.Accounts.IgnoreQueryFilters().AsNoTracking().Where(x => x.CompanyId == CompanyId).Select(x => new { x.Id, x.Code, x.ParentId, x.Type }).ToListAsync(ct);
            int? Num(string c) => int.TryParse(c, out var n) ? n : null;
            var near = all.Where(x => r.ParentId is { } p ? x.ParentId == p || x.Id == p : x.Type == r.Type).Select(x => Num(x.Code)).Where(n => n is not null).Select(n => n!.Value).DefaultIfEmpty(990).Max();
            code = Osampim.Shared.Codes.NextNumber(all.Select(x => x.Code), near + 10);
        }
        if (await _db.Accounts.AnyAsync(a => a.CompanyId == CompanyId && a.Code == code && a.Id != id, ct)) return Error.Conflict($"Code {code} is already used.");
        Account? parent = null;
        if (r.ParentId is { } pid)
        {
            parent = await _db.Accounts.FirstOrDefaultAsync(a => a.Id == pid && a.CompanyId == CompanyId, ct);
            if (parent is null || !parent.IsGroup) return Error.Validation("The parent must be a heading account.");
            if (parent.Type != r.Type) return Error.Validation($"Under {parent.Name} the type must be {parent.Type}.");
        }
        Account? a;
        if (id is null) { a = new Account { CompanyId = CompanyId }; _db.Accounts.Add(a); }
        else
        {
            a = await _db.Accounts.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == CompanyId, ct);
            if (a is null) return Error.NotFound("Account");
            var used = await _db.JournalLines.AnyAsync(l => l.AccountId == a.Id, ct);
            if (used && a.Type != r.Type) return Error.Conflict("The account has postings; its type cannot change.");
            if (used && r.IsGroup && !a.IsGroup) return Error.Conflict("The account has postings; it cannot become a heading.");
            if (a.IsGroup && !r.IsGroup && await _db.Accounts.AnyAsync(c => c.ParentId == a.Id, ct)) return Error.Conflict("Move the accounts under this heading first.");
            if (!r.IsActive && a.IsActive && await _db.Mappings.AnyAsync(m => m.AccountId == a.Id, ct)) return Error.Conflict("Automatic postings use this account; change the posting map first.");
            if (pid_is_descendant(a.Id, r.ParentId)) return Error.Validation("An account cannot sit under itself.");
        }
        a.Code = code; a.Name = r.Name.Trim(); a.Type = r.Type; a.SubType = r.SubType; a.ParentId = r.ParentId; a.IsGroup = r.IsGroup; a.IsActive = r.IsActive; a.Description = r.Description?.Trim();
        await _db.SaveChangesAsync(ct);
        return (await AccountsAsync(ct)).First(x => x.Id == a.Id);

        bool pid_is_descendant(Guid self, Guid? parentId) => parentId == self;
    }

    // ================= posting map =================

    internal static readonly (string Key, string Label, string Group)[] Keys =
    {
        ("pay.Cash", "Cash", "Money received"), ("pay.MobileMoney", "Mobile money", "Money received"), ("pay.Card", "Card", "Money received"),
        ("pay.BankTransfer", "Bank transfer", "Money received"), ("pay.RoomCharge", "Charged to a room", "Money received"), ("pay.Voucher", "Gift voucher", "Money received"),
        ("pay.CustomerCredit", "Customer account", "Money received"), ("pay.Complimentary", "Complimentary (on the house)", "Money received"), ("pay.Points", "Loyalty points", "Money received"),
        ("pay.Gateway", "Payment gateway (Paystack, Hubtel) until paid out", "Money received"), ("gateway_fees", "Payment gateway fees", "Money received"),
        ("revenue.sales", "Outlet sales (default)", "Revenue"), ("revenue.rooms", "Room nights", "Revenue"), ("revenue.minibar", "Minibar", "Revenue"), ("revenue.laundry", "Guest laundry", "Revenue"),
        ("revenue.folio_other", "Other folio charges", "Revenue"), ("revenue.fees", "Cancellation and no-show fees", "Revenue"), ("revenue.allowances", "Allowances and corrections", "Revenue"),
        ("tax.default", "Taxes without their own account", "Taxes"), ("tax.input", "Input tax on supplier bills", "Taxes"),
        ("service_charge", "Service charge", "Liabilities"), ("tips", "Tips payable", "Liabilities"), ("deposits", "Advance deposits", "Liabilities"), ("ap", "Supplier payables", "Liabilities"),
        ("grni", "Goods received not invoiced", "Liabilities"), ("purchase_variance", "Purchase price variance", "Cost of sales"),
        ("salaries", "Salaries and wages", "Payroll"), ("ssnit_employer", "Employer SSNIT", "Payroll"), ("salaries_payable", "Net pay owed to staff", "Payroll"),
        ("ssnit_payable", "SSNIT payable", "Payroll"), ("paye_payable", "PAYE payable", "Payroll"), ("payroll_deductions", "Other payroll deductions (welfare, union)", "Payroll"),
        ("staff_loans", "Staff loans and advances", "Payroll"), ("staff_meals", "Staff meals recovered from pay", "Payroll"),
        ("vendor_sales", "Vendor outlet sales held for the vendor", "Vendors"), ("vendor_payable", "Settlements due to vendors", "Vendors"), ("vendor_receivable", "Amounts vendors owe the hotel", "Vendors"),
        ("vendor_commission", "Commission on vendor sales", "Vendors"), ("vendor_rent", "Rent from tenants", "Vendors"), ("vendor_utilities", "Utilities recharged to tenants", "Vendors"), ("vendor_charges", "Other charges to vendors", "Vendors"),
        ("fixed_assets", "Fixed assets at cost", "Assets"), ("accumulated_depreciation", "Accumulated depreciation", "Assets"), ("depreciation", "Depreciation expense", "Assets"), ("asset_disposal", "Gain or loss on disposal", "Assets"),
        ("repairs", "Repairs and maintenance", "Maintenance"), ("fuel", "Fuel and generator", "Maintenance"), ("utilities", "Electricity and water", "Maintenance"),
        ("revenue.events", "Events and banquets revenue", "Events"), ("event_deposits", "Event deposits received", "Events"), ("event_receivable", "Event receivables", "Events"), ("event_costs", "Event direct costs", "Events"), ("guest_ledger", "Guest ledger (folios)", "Receivables"), ("ar_city", "Company accounts (city ledger)", "Receivables"),
        ("loyalty_liability", "Loyalty points outstanding", "CRM"), ("loyalty_cost", "Loyalty points and promotional vouchers", "CRM"), ("revenue.breakage", "Expired gift vouchers", "CRM"),
        ("inventory", "Inventory", "Stock"), ("cogs", "Cost of goods sold", "Stock"), ("stock_loss", "Wastage and breakage", "Stock"), ("stock_variance", "Count variances and adjustments", "Stock"),
        ("stock_issues", "Stores issued to departments", "Stock"), ("opening_equity", "Opening balances", "Other"), ("cash_over_short", "Cash over and short", "Other"),
        ("bank_charges", "Bank charges", "Other"), ("rounding", "Rounding", "Other"), ("retained_earnings", "Retained earnings", "Other"), ("suspense", "Suspense (anything unmapped)", "Other"),
    };

    private static bool KeyAllowed(string key) =>
        Keys.Any(k => k.Key == key) || Regex.IsMatch(key, "^tax\\.[A-Za-z0-9_]{1,16}$") || Regex.IsMatch(key, "^revenue\\.category\\.[0-9a-fA-F-]{36}$")
        || Regex.IsMatch(key, "^(salaries|salaries_payable|ssnit_payable|ssnit_employer|paye_payable)$");

    public async Task<IReadOnlyList<MappingDto>> MappingsAsync(CancellationToken ct)
    {
        var maps = await _db.Mappings.AsNoTracking().Where(m => m.CompanyId == CompanyId).ToListAsync(ct);
        var accounts = await _db.Accounts.AsNoTracking().Where(a => a.CompanyId == CompanyId).ToDictionaryAsync(a => a.Id, ct);
        MappingDto Row(string key, string label, string group)
        {
            var m = maps.FirstOrDefault(x => x.Key == key);
            var a = m is null ? null : accounts.GetValueOrDefault(m.AccountId);
            return new MappingDto(key, label, group, a?.Id, a?.Code, a?.Name);
        }
        var list = Keys.Select(k => Row(k.Key, k.Label, k.Group)).ToList();
        list.AddRange(maps.Where(m => Keys.All(k => k.Key != m.Key)).Select(m => Row(m.Key,
            m.Key.StartsWith("tax.") ? $"Tax {m.Key[4..]}" : m.Key.StartsWith("revenue.category.") ? "Category" : m.Key,
            m.Key.StartsWith("tax.") ? "Taxes" : m.Key.StartsWith("revenue.") ? "Revenue" : "Payroll")));
        return list;
    }

    public async Task<Result<IReadOnlyList<MappingDto>>> SaveMappingsAsync(SaveMappingsRequest r, CancellationToken ct)
    {
        var accounts = await _db.Accounts.AsNoTracking().Where(a => a.CompanyId == CompanyId).ToDictionaryAsync(a => a.Id, ct);
        foreach (var (key, accountId) in r.Mappings)
        {
            if (!KeyAllowed(key)) return Error.Validation($"Unknown posting '{key}'.");
            if (accountId is { } aid && (!accounts.TryGetValue(aid, out var a) || a.IsGroup || !a.IsActive)) return Error.Validation($"Choose an active, postable account for '{key}'.");
            if (accountId is null && Keys.Any(k => k.Key == key) && key is "suspense" or "rounding") return Error.Validation($"'{key}' must always have an account.");
        }
        var existing = await _db.Mappings.Where(m => m.CompanyId == CompanyId).ToListAsync(ct);
        foreach (var (key, accountId) in r.Mappings)
        {
            var m = existing.FirstOrDefault(x => x.Key == key);
            if (accountId is null) { if (m is not null) _db.Mappings.Remove(m); continue; }
            if (m is null) _db.Mappings.Add(new AccountMapping { CompanyId = CompanyId, Key = key, AccountId = accountId.Value });
            else m.AccountId = accountId.Value;
        }
        await _db.SaveChangesAsync(ct);
        return Result.Success(await MappingsAsync(ct));
    }

    // ================= reports =================

    /// <summary>Balances at the end of the range per account (movements in the range when from is given and the account is revenue/expense).</summary>
    /// <summary>
    /// Sprint 5.6 — the month's taxes from the books, for the GRA VAT and levies return and the Tourism Authority levy: for each tax account
    /// what was owed at the start, charged in the month, cleared (paid over or reversed) and owed at the end; input taxes to claim; and the month's revenue.
    /// </summary>
    public async Task<TaxReturnDto> TaxReturnAsync(int year, int month, CancellationToken ct)
    {
        var from = new DateOnly(year, month, 1); var to = from.AddMonths(1).AddDays(-1);
        var accounts = await _db.Accounts.AsNoTracking().Where(a => a.CompanyId == CompanyId && !a.IsGroup && (a.SubType == AccountSubType.Tax || a.Type == AccountType.Revenue)).ToDictionaryAsync(a => a.Id, ct);
        var ids = accounts.Keys.ToList();
        var sums = await Posted().Where(l => l.Entry.Date <= to && ids.Contains(l.AccountId))
            .GroupBy(l => new { l.AccountId, InMonth = l.Entry.Date >= from })
            .Select(g => new { g.Key.AccountId, g.Key.InMonth, D = g.Sum(l => l.Debit), C = g.Sum(l => l.Credit) }).ToListAsync(ct);
        var lines = sums.Select(x => new TaxMovement(x.AccountId, x.InMonth, x.D, x.C)).ToList();
        var rows = accounts.Values.Where(a => a.SubType == AccountSubType.Tax).OrderBy(a => a.Code)
            .Select(a => AccountingMath.TaxLine(a.Id, a.Code, a.Name, a.Type == AccountType.Asset, lines)).Where(r => r.Opening != 0 || r.Charged != 0 || r.Cleared != 0).ToList();
        var revenue = AccountingMath.R2(sums.Where(x => x.InMonth && accounts[x.AccountId].Type == AccountType.Revenue).Sum(x => x.C - x.D));
        var output = rows.Where(r => !r.Input).ToList(); var input = rows.Where(r => r.Input).ToList();
        return new TaxReturnDto(year, month, from, to, revenue, output, input, AccountingMath.R2(output.Sum(r => r.Charged)), AccountingMath.R2(input.Sum(r => r.Charged)),
            AccountingMath.R2(output.Sum(r => r.Closing) - input.Sum(r => r.Closing)));
    }

    public async Task<TrialBalanceDto> TrialBalanceAsync(DateOnly? from, DateOnly to, CancellationToken ct)
    {
        var start = from ?? DateOnly.MinValue;
        var accounts = await _db.Accounts.AsNoTracking().Where(a => a.CompanyId == CompanyId && !a.IsGroup).ToDictionaryAsync(a => a.Id, ct);
        var rows = await Posted().Where(l => l.Entry.Date <= to)
            .GroupBy(l => new { l.AccountId, InRange = l.Entry.Date >= start })
            .Select(g => new { g.Key.AccountId, g.Key.InRange, D = g.Sum(l => l.Debit), C = g.Sum(l => l.Credit) }).ToListAsync(ct);
        var list = new List<TrialBalanceRow>();
        foreach (var id in rows.Select(r => r.AccountId).Distinct())
        {
            if (!accounts.TryGetValue(id, out var a)) continue;
            // Balance-sheet accounts carry their history; income and expense show the period only.
            var used = rows.Where(r => r.AccountId == id && (r.InRange || a.Type is AccountType.Asset or AccountType.Liability or AccountType.Equity)).ToList();
            var net = AccountingMath.R2(used.Sum(r => r.D - r.C));
            if (net == 0) continue;
            list.Add(new TrialBalanceRow(id, a.Code, a.Name, a.Type, net > 0 ? net : 0, net < 0 ? -net : 0));
        }
        // Earlier years' profit sits in the retained earnings line when a start date is given.
        if (from is not null)
        {
            var earlier = rows.Where(r => !r.InRange && accounts.TryGetValue(r.AccountId, out var a) && a.Type is AccountType.Revenue or AccountType.Expense).Sum(r => r.D - r.C);
            earlier = AccountingMath.R2(earlier);
            if (earlier != 0)
            {
                var re = (await _ledger.ResolverAsync(CompanyId, ct)).Find("retained_earnings");
                var name = re is { } rid && accounts.TryGetValue(rid, out var ra) ? (ra.Code, ra.Name) : ("3020", "Retained earnings");
                list.Add(new TrialBalanceRow(re ?? Guid.Empty, name.Item1, $"{name.Item2} (earlier results)", AccountType.Equity, earlier > 0 ? earlier : 0, earlier < 0 ? -earlier : 0));
            }
        }
        list = list.OrderBy(r => r.Code).ToList();
        return new TrialBalanceDto(start == DateOnly.MinValue ? new DateOnly(2000, 1, 1) : start, to, list, list.Sum(r => r.Debit), list.Sum(r => r.Credit));
    }

    public async Task<Result<LedgerDto>> AccountLedgerAsync(Guid accountId, DateOnly from, DateOnly to, CancellationToken ct)
    {
        var a = await _db.Accounts.AsNoTracking().FirstOrDefaultAsync(x => x.Id == accountId && x.CompanyId == CompanyId, ct);
        if (a is null) return Error.NotFound("Account");
        var ids = a.IsGroup ? await DescendantsAsync(a.Id, ct) : new List<Guid> { a.Id };
        var earlier = Posted().Where(l => ids.Contains(l.AccountId) && l.Entry.Date < from);
        var opening = AccountingMath.Balance(a.Type, await earlier.SumAsync(l => (decimal?)l.Debit, ct) ?? 0m, await earlier.SumAsync(l => (decimal?)l.Credit, ct) ?? 0m);
        var lines = await Posted().Where(l => ids.Contains(l.AccountId) && l.Entry.Date >= from && l.Entry.Date <= to)
            .OrderBy(l => l.Entry.Date).ThenBy(l => l.Entry.CreatedAt).ThenBy(l => l.SortOrder)
            .Select(l => new { l.EntryId, l.Entry.Number, l.Entry.Date, l.Entry.Source, l.Entry.Description, LineDescription = l.Description, l.PartyName, l.Debit, l.Credit }).Take(5000).ToListAsync(ct);
        var running = opening;
        var rows = lines.Select(l => { running += AccountingMath.Balance(a.Type, l.Debit, l.Credit); return new LedgerRow(l.EntryId, l.Number, l.Date, l.Source, l.Description, l.LineDescription, l.PartyName, l.Debit, l.Credit, running); }).ToList();
        return new LedgerDto(a.Id, a.Code, a.Name, a.Type, from, to, opening, rows, running);
    }

    private async Task<List<Guid>> DescendantsAsync(Guid id, CancellationToken ct)
    {
        var all = await _db.Accounts.AsNoTracking().Where(a => a.CompanyId == CompanyId).Select(a => new { a.Id, a.ParentId }).ToListAsync(ct);
        var result = new List<Guid> { id };
        for (var i = 0; i < result.Count; i++) result.AddRange(all.Where(a => a.ParentId == result[i]).Select(a => a.Id));
        return result;
    }

    /// <summary>Company accounts (city ledger) by age of their unpaid invoices.</summary>
    public async Task<IReadOnlyList<AgingRow>> ReceivablesAsync(DateOnly? asOf, CancellationToken ct)
    {
        var at = asOf ?? _ledger.Today;
        var open = await _frontOffice.OpenInvoicesAsync(CompanyId, ct);
        return Aging(open.Select(i => (i.CorporateAccountId, i.CorporateName, new AgingDoc(i.InvoiceId, i.Number, i.IssueDate, i.DueDate, i.Total, i.Paid, i.Total - i.Paid, AccountingMath.AgeBucket(i.DueDate, at)))));
    }

    /// <summary>Unpaid supplier bills by age.</summary>
    public async Task<IReadOnlyList<AgingRow>> PayablesAsync(DateOnly? asOf, CancellationToken ct)
    {
        var at = asOf ?? _ledger.Today;
        var bills = await _db.Bills.AsNoTracking().Where(b => b.CompanyId == CompanyId && (b.Status == BillStatus.Open || b.Status == BillStatus.PartPaid)).ToListAsync(ct);
        return Aging(bills.Select(b => (b.SupplierId, b.SupplierName, new AgingDoc(b.Id, b.Number, b.BillDate, b.DueDate, b.Total, b.AmountPaid, b.Total - b.AmountPaid, AccountingMath.AgeBucket(b.DueDate, at)))));
    }

    private static IReadOnlyList<AgingRow> Aging(IEnumerable<(Guid PartyId, string Name, AgingDoc Doc)> docs) =>
        docs.Where(d => d.Doc.Balance > 0.004m).GroupBy(d => (d.PartyId, d.Name)).Select(g =>
        {
            decimal B(string bucket) => g.Where(x => x.Doc.Bucket == bucket).Sum(x => x.Doc.Balance);
            return new AgingRow(g.Key.PartyId, g.Key.Name, B("Current"), B("1–30"), B("31–60"), B("61–90"), B("90+"), g.Sum(x => x.Doc.Balance), g.Select(x => x.Doc).OrderBy(d => d.Due).ToList());
        }).OrderByDescending(r => r.Total).ToList();
}
