using Microsoft.EntityFrameworkCore;
using Osampim.Modules.Accounting.Contracts;
using Osampim.Modules.Sales.Events;
using Osampim.Modules.Vendors.Domain;
using Osampim.Modules.Vendors.Dtos;
using Osampim.Modules.Vendors.Persistence;
using Osampim.Shared.Results;

namespace Osampim.Modules.Vendors.Services;

/// <summary>Vendor statements (prepare → issue → settle), the vendor portal and vendor performance.</summary>
public sealed class StatementService
{
    private readonly VendorsDbContext _db;
    private readonly VendorContext _ctx;
    private readonly ISalesLedger _sales;
    private readonly IJournalPoster _journals;
    private readonly IPayablesGateway _accounts;
    private readonly VendorService _vendors;

    public StatementService(VendorsDbContext db, VendorContext ctx, ISalesLedger sales, IJournalPoster journals, IPayablesGateway accounts, VendorService vendors)
    {
        _db = db; _ctx = ctx; _sales = sales; _journals = journals; _accounts = accounts; _vendors = vendors;
    }

    private IQueryable<VendorStatement> Full => _db.Statements.AsNoTracking().Include(s => s.Lines);

    public async Task<IReadOnlyList<StatementDto>> ListAsync(Guid? vendorId, StatementStatus? status, CancellationToken ct)
    {
        var q = Full.Where(s => s.CompanyId == _ctx.CompanyId);
        if (vendorId is not null) q = q.Where(s => s.VendorId == vendorId);
        if (status is not null) q = q.Where(s => s.Status == status);
        return await DtosAsync(await q.OrderByDescending(s => s.PeriodTo).ThenBy(s => s.VendorName).Take(300).ToListAsync(ct), ct);
    }

    public async Task<Result<StatementDto>> GetAsync(Guid id, CancellationToken ct)
    {
        var s = await Full.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == _ctx.CompanyId, ct);
        return s is null ? Error.NotFound("Statement") : (await DtosAsync(new[] { s }, ct))[0];
    }

    private async Task<IReadOnlyList<StatementDto>> DtosAsync(IReadOnlyList<VendorStatement> list, CancellationToken ct)
    {
        var ids = list.Select(s => s.Id).ToList();
        var settlements = await _db.Settlements.AsNoTracking().Where(x => ids.Contains(x.StatementId)).OrderBy(x => x.Date).ToListAsync(ct);
        return list.Select(s => new StatementDto(s.Id, s.Number, s.VendorId, s.VendorName, s.PeriodFrom, s.PeriodTo, s.Bills, s.Sales, s.Refunds, s.Taxes, s.CommissionBase, s.CommissionPercent,
            s.Commission, s.Rent, s.Utilities, s.OtherCharges, s.Net, s.Settled, s.Status == StatementStatus.Issued ? s.Net - s.Settled : 0, s.Status, s.PreparedAt, s.PreparedByName, s.IssuedAt,
            s.IssuedByName, s.Lines.OrderBy(l => l.SortOrder).Select(l => new StatementLineDto(l.Kind, l.Description, l.Amount)).ToList(),
            settlements.Where(x => x.StatementId == s.Id).Select(x => new SettlementDto(x.Id, x.Number, x.Date, x.Amount, x.AccountId, x.Reference, x.RecordedByName)).ToList())).ToList();
    }

    /// <summary>
    /// Prepares (or recalculates) the vendor's draft statement for a period: sales collected in the vendor's outlets, commission under the contract in force,
    /// rent for the months covered, unbilled meter readings up to the period end plus fixed meter charges, and unbilled charges and credits.
    /// </summary>
    public async Task<Result<StatementDto>> PrepareAsync(PrepareStatementRequest r, CancellationToken ct)
    {
        if (r.PeriodTo < r.PeriodFrom) return Error.Validation("The period ends before it starts.");
        if (r.PeriodTo.DayNumber - r.PeriodFrom.DayNumber > 366) return Error.Validation("A statement covers at most a year.");
        var v = await _db.Vendors.AsNoTracking().FirstOrDefaultAsync(x => x.Id == r.VendorId && x.CompanyId == _ctx.CompanyId, ct);
        if (v is null) return Error.NotFound("Vendor");
        if (await _db.Statements.AnyAsync(s => s.VendorId == v.Id && (s.Status == StatementStatus.Issued || s.Status == StatementStatus.Settled) && s.PeriodFrom <= r.PeriodTo && s.PeriodTo >= r.PeriodFrom, ct))
            return Error.Conflict("An issued statement already covers part of that period.");
        var contract = await _db.Contracts.AsNoTracking().Where(c => c.VendorId == v.Id && c.StartDate <= r.PeriodTo && (c.EndDate == null || c.EndDate >= r.PeriodFrom))
            .OrderByDescending(c => c.StartDate).FirstOrDefaultAsync(ct);
        var outletIds = await _db.Outlets.AsNoTracking().Where(o => o.VendorId == v.Id).Select(o => o.OutletId).ToListAsync(ct);
        var outlets = await _ctx.OutletsAsync(ct);
        var days = await _sales.OutletSalesAsync(outletIds, r.PeriodFrom, r.PeriodTo, ct);
        var meters = await _db.Meters.AsNoTracking().Where(m => m.VendorId == v.Id).ToListAsync(ct);
        var readings = await _db.Readings.AsNoTracking().Where(x => x.VendorId == v.Id && x.StatementId == null && x.Date <= r.PeriodTo).OrderBy(x => x.Date).ToListAsync(ct);
        var charges = await _db.Charges.AsNoTracking().Where(x => x.VendorId == v.Id && x.StatementId == null && x.Date <= r.PeriodTo).OrderBy(x => x.Date).ToListAsync(ct);

        var months = contract is null ? 0 : VendorMath.CoveredMonths(r.PeriodFrom, r.PeriodTo, contract.StartDate, contract.EndDate);
        var calendarMonths = VendorMath.CoveredMonths(r.PeriodFrom, r.PeriodTo, r.PeriodFrom, r.PeriodTo);
        var fixedCharges = meters.Where(m => m.IsActive && m.FixedCharge > 0).Select(m => (m, Amount: VendorMath.R2(m.FixedCharge * calendarMonths))).ToList();
        var utilities = readings.Sum(x => x.Amount) + fixedCharges.Sum(x => x.Amount);
        var other = charges.Sum(x => x.Amount);
        var f = VendorMath.Compute(days.Sum(d => d.Total), days.Sum(d => d.TaxTotal), days.Sum(d => d.Refunds), days.Sum(d => d.RefundedTax), contract?.RevenueSharePercent ?? 0,
            contract?.MinimumMonthlyCommission ?? 0, contract?.CommissionOnNetSales ?? true, contract is null ? 0 : VendorMath.MonthlyRent(contract.Rent, contract.RentPeriod), months, utilities, other);

        var s = await _db.Statements.Include(x => x.Lines).FirstOrDefaultAsync(x => x.VendorId == v.Id && x.Status == StatementStatus.Draft && x.PeriodFrom == r.PeriodFrom && x.PeriodTo == r.PeriodTo, ct);
        if (s is null)
        {
            var branch = await _ctx.BranchAsync(ct);
            s = new VendorStatement(Guid.NewGuid()) { CompanyId = _ctx.CompanyId, BranchId = branch, Number = await _ctx.Numbers.NextAsync(branch, "VST", "VST", ct), VendorId = v.Id,
                PeriodFrom = r.PeriodFrom, PeriodTo = r.PeriodTo };
            _db.Statements.Add(s);
        }
        else { _db.StatementLines.RemoveRange(s.Lines); s.Lines.Clear(); }
        s.VendorName = v.Name; s.ContractId = contract?.Id; s.Bills = days.Sum(d => d.Bills); s.Sales = days.Sum(d => d.Total); s.Refunds = days.Sum(d => d.Refunds);
        s.Taxes = days.Sum(d => d.TaxTotal) - days.Sum(d => d.RefundedTax); s.CommissionBase = f.CommissionBase; s.CommissionPercent = contract?.RevenueSharePercent ?? 0;
        s.Commission = f.Commission; s.Rent = f.Rent; s.Utilities = VendorMath.R2(utilities); s.OtherCharges = VendorMath.R2(other); s.Net = f.Net;
        s.PreparedAt = _ctx.Now; s.PreparedByName = await _ctx.UserNameAsync(ct);
        var i = 0;
        void Line(string kind, string text, decimal amount) { var l = new StatementLine { Statement = s, StatementId = s.Id, Kind = kind, Description = text.Length > 256 ? text[..256] : text, Amount = amount, SortOrder = i++ }; s.Lines.Add(l); _db.StatementLines.Add(l); }
        foreach (var g in days.GroupBy(d => d.OutletId))
            Line("Sales", $"Sales at {outlets.GetValueOrDefault(g.Key)?.Name ?? "outlet"} ({g.Sum(d => d.Bills)} bills)", g.Sum(d => d.Total));
        if (s.Refunds != 0) Line("Refunds", "Refunds", -s.Refunds);
        if (s.Commission != 0)
            Line("Commission", f.Commission > VendorMath.R2(f.CommissionBase * s.CommissionPercent / 100m)
                ? $"Minimum commission ({contract!.MinimumMonthlyCommission:N2} a month)" : $"Commission {s.CommissionPercent:0.##}% of {f.CommissionBase:N2}", -s.Commission);
        if (s.Rent != 0) Line("Rent", $"Rent {contract!.Rent:N2} {contract.RentPeriod.ToString().ToLowerInvariant()} × {months:0.##} month(s)", -s.Rent);
        foreach (var x in readings)
        {
            var m = meters.FirstOrDefault(mm => mm.Id == x.MeterId);
            Line("Utility", $"{m?.Kind} {m?.Serial}: {x.Previous:0.##} → {x.Reading:0.##} = {x.Units:0.##} {m?.Unit} × {x.Rate:N4} ({x.Date:d MMM})", -x.Amount);
        }
        foreach (var (m, amount) in fixedCharges) Line("Utility", $"{m.Kind} {m.Serial} fixed charge", -amount);
        foreach (var c in charges) Line("Charge", $"{c.Description} ({c.Date:d MMM})", -c.Amount);
        await _db.SaveChangesAsync(ct);
        return await GetAsync(s.Id, ct);
    }

    /// <summary>
    /// Issues a draft: its readings and charges are marked billed and the journal posts — Dr vendor sales held; Cr commission, rent, utility recoveries and other charges;
    /// the difference Cr due to the vendor (or Dr due from the vendor when they owe).
    /// </summary>
    public async Task<Result<StatementDto>> IssueAsync(Guid id, CancellationToken ct)
    {
        var s = await _db.Statements.Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == _ctx.CompanyId, ct);
        if (s is null) return Error.NotFound("Statement");
        if (s.Status != StatementStatus.Draft) return Error.Conflict($"{s.Number} is already {s.Status.ToString().ToLowerInvariant()}.");
        if (s.PeriodTo >= _ctx.Today) return Error.Conflict("Issue the statement after the period has ended.");
        var fresh = await PrepareAsync(new PrepareStatementRequest(s.VendorId, s.PeriodFrom, s.PeriodTo), ct);   // figures as of now
        if (!fresh.IsSuccess) return fresh.Error;
        s = await _db.Statements.Include(x => x.Lines).FirstAsync(x => x.Id == id, ct);
        var readings = await _db.Readings.Where(x => x.VendorId == s.VendorId && x.StatementId == null && x.Date <= s.PeriodTo).ToListAsync(ct);
        var charges = await _db.Charges.Where(x => x.VendorId == s.VendorId && x.StatementId == null && x.Date <= s.PeriodTo).ToListAsync(ct);
        foreach (var x in readings) x.StatementId = s.Id;
        foreach (var x in charges) x.StatementId = s.Id;
        var collected = s.Sales - s.Refunds;
        var lines = new List<JournalPostLine>();
        if (collected != 0) lines.Add(collected > 0 ? new("vendor_sales", null, collected, 0, $"Sales collected for {s.VendorName}", null, "Vendor", s.VendorId, s.VendorName)
                                                   : new("vendor_sales", null, 0, -collected, $"Net refunds for {s.VendorName}", null, "Vendor", s.VendorId, s.VendorName));
        void Cr(string key, decimal amount, string text) { if (amount > 0) lines.Add(new(key, null, 0, amount, text)); else if (amount < 0) lines.Add(new(key, null, -amount, 0, text)); }
        Cr("vendor_commission", s.Commission, "Commission");
        Cr("vendor_rent", s.Rent, "Rent");
        Cr("vendor_utilities", s.Utilities, "Utilities");
        Cr("vendor_charges", s.OtherCharges, "Other charges");
        if (s.Net > 0) lines.Add(new("vendor_payable", null, 0, s.Net, $"Due to {s.VendorName}", null, "Vendor", s.VendorId, s.VendorName));
        else if (s.Net < 0) lines.Add(new("vendor_receivable", null, -s.Net, 0, $"Due from {s.VendorName}", null, "Vendor", s.VendorId, s.VendorName));
        if (lines.Count > 0)
            s.JournalId = await _journals.PostAsync(new JournalPostRequest(s.CompanyId, s.BranchId, s.PeriodTo, "VendorStatement", s.Id.ToString(),
                $"Statement {s.Number} · {s.VendorName} {s.PeriodFrom:d MMM}–{s.PeriodTo:d MMM yyyy}", lines, s.Number), ct);
        s.Status = s.Net == 0 ? StatementStatus.Settled : StatementStatus.Issued;
        s.IssuedAt = _ctx.Now; s.IssuedByName = await _ctx.UserNameAsync(ct);
        await _db.SaveChangesAsync(ct);
        return await GetAsync(s.Id, ct);
    }

    public async Task<Result> DeleteDraftAsync(Guid id, CancellationToken ct)
    {
        var s = await _db.Statements.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == _ctx.CompanyId, ct);
        if (s is null) return Result.Failure(Error.NotFound("Statement"));
        if (s.Status != StatementStatus.Draft) return Result.Failure(Error.Conflict("Only drafts can be deleted."));
        _db.Statements.Remove(s);
        await _db.SaveChangesAsync(ct);
        return Result.Success();
    }

    /// <summary>Pays what is due to the vendor (Dr due to vendors / Cr money account) or receives what the vendor owes (Dr money account / Cr due from vendors).</summary>
    public async Task<Result<StatementDto>> SettleAsync(Guid id, SettleRequest r, CancellationToken ct)
    {
        if (await _db.Settlements.AsNoTracking().AnyAsync(x => x.Id == r.Id, ct)) return await GetAsync(id, ct);
        var s = await _db.Statements.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == _ctx.CompanyId, ct);
        if (s is null) return Error.NotFound("Statement");
        if (s.Status != StatementStatus.Issued) return Error.Conflict($"{s.Number} is {s.Status.ToString().ToLowerInvariant()}; only issued statements are settled.");
        var account = (await _accounts.AccountsAsync(ct)).FirstOrDefault(a => a.Id == r.AccountId && a.SubType is "Cash" or "Bank" or "MobileMoney" or "PettyCash");
        if (account is null) return Error.Validation("Choose a cash, bank or mobile money account.");
        var outstanding = s.Net - s.Settled;
        var amount = VendorMath.R2(Math.Abs(r.Amount)) * Math.Sign(outstanding);
        if (amount == 0) return Error.Validation("Enter the amount.");
        if (Math.Abs(amount) > Math.Abs(outstanding) + 0.004m) return Error.Validation($"Only {Math.Abs(outstanding):N2} is outstanding on {s.Number}.");
        var date = r.Date ?? _ctx.Today;
        var set = new Settlement(r.Id) { CompanyId = s.CompanyId, BranchId = s.BranchId, Number = await _ctx.Numbers.NextAsync(s.BranchId, "VSET", "VSET", ct), VendorId = s.VendorId,
            StatementId = s.Id, Date = date, Amount = amount, AccountId = account.Id, Reference = r.Reference?.Trim(), RecordedAt = _ctx.Now, RecordedByName = await _ctx.UserNameAsync(ct) };
        var lines = amount > 0
            ? new[] { new JournalPostLine("vendor_payable", null, amount, 0, $"Paid {s.VendorName}", null, "Vendor", s.VendorId, s.VendorName), new JournalPostLine(null, account.Id, 0, amount, $"{s.Number} {s.VendorName}") }
            : new[] { new JournalPostLine(null, account.Id, -amount, 0, $"{s.Number} {s.VendorName}"), new JournalPostLine("vendor_receivable", null, 0, -amount, $"Received from {s.VendorName}", null, "Vendor", s.VendorId, s.VendorName) };
        set.JournalId = await _journals.PostAsync(new JournalPostRequest(s.CompanyId, s.BranchId, date, "VendorSettlement", set.Id.ToString(),
            $"{(amount > 0 ? "Paid to" : "Received from")} {s.VendorName} on {s.Number}", lines, set.Reference ?? s.Number), ct);
        _db.Settlements.Add(set);
        s.Settled = VendorMath.R2(s.Settled + amount);
        if (Math.Abs(s.Net - s.Settled) < 0.005m) s.Status = StatementStatus.Settled;
        await _db.SaveChangesAsync(ct);
        return await GetAsync(s.Id, ct);
    }

    // ================= portal and performance =================

    public async Task<Result<VendorPortalDto>> PortalAsync(DateOnly? from, DateOnly? to, CancellationToken ct)
    {
        var vendorId = _ctx.UserId is { } uid ? await _db.Users.AsNoTracking().Where(u => u.UserId == uid).Select(u => (Guid?)u.VendorId).FirstOrDefaultAsync(ct) : null;
        if (vendorId is null) return Error.NotFound("Your vendor account (ask the hotel to link your login)");
        var v = await _db.Vendors.AsNoTracking().FirstAsync(x => x.Id == vendorId, ct);
        var end = to ?? _ctx.Today; var start = from ?? new DateOnly(end.Year, end.Month, 1);
        var outletIds = await _db.Outlets.AsNoTracking().Where(o => o.VendorId == v.Id).Select(o => o.OutletId).ToListAsync(ct);
        var outlets = await _ctx.OutletsAsync(ct);
        var days = await _sales.OutletSalesAsync(outletIds, start, end, ct);
        var statements = (await ListAsync(v.Id, null, ct)).Where(s => s.Status != StatementStatus.Draft && s.Status != StatementStatus.Cancelled).ToList();
        return new VendorPortalDto(await _vendors.ToDtoAsync(v, ct),
            days.Select(d => new SalesDayDto(d.Date, d.OutletId, outlets.GetValueOrDefault(d.OutletId)?.Name ?? "?", d.Bills, d.Total, d.Refunds)).OrderByDescending(d => d.Date).ToList(),
            statements, await _vendors.ReadingsAsync(v.Id, start.AddMonths(-3), end, ct), await _vendors.ChargesAsync(v.Id, false, ct));
    }

    public async Task<IReadOnlyList<PerformanceDto>> PerformanceAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        var vendors = await _db.Vendors.AsNoTracking().Where(v => v.CompanyId == _ctx.CompanyId).OrderBy(v => v.Name).ToListAsync(ct);
        var links = await _db.Outlets.AsNoTracking().Where(o => o.CompanyId == _ctx.CompanyId).ToListAsync(ct);
        var length = to.DayNumber - from.DayNumber + 1;
        var now = await _sales.OutletSalesAsync(links.Select(l => l.OutletId).ToList(), from, to, ct);
        var before = await _sales.OutletSalesAsync(links.Select(l => l.OutletId).ToList(), from.AddDays(-length), from.AddDays(-1), ct);
        var statements = await _db.Statements.AsNoTracking().Where(s => s.CompanyId == _ctx.CompanyId && (s.Status == StatementStatus.Issued || s.Status == StatementStatus.Settled)
            && s.PeriodFrom >= from && s.PeriodTo <= to).ToListAsync(ct);
        var balances = await _vendors.BalancesAsync(ct);
        return vendors.Select(v =>
        {
            var outlets = links.Where(l => l.VendorId == v.Id).Select(l => l.OutletId).ToHashSet();
            var mine = now.Where(d => outlets.Contains(d.OutletId)).ToList();
            var sales = mine.Sum(d => d.Total - d.Refunds); var bills = mine.Sum(d => d.Bills);
            var prev = before.Where(d => outlets.Contains(d.OutletId)).Sum(d => d.Total - d.Refunds);
            var st = statements.Where(s => s.VendorId == v.Id).ToList();
            var commission = st.Sum(s => s.Commission); var rent = st.Sum(s => s.Rent); var util = st.Sum(s => s.Utilities);
            return new PerformanceDto(v.Id, v.Code, v.Name, v.BusinessType, bills, sales, bills == 0 ? 0 : VendorMath.R2(sales / bills), commission, rent, util,
                commission + rent + util + st.Sum(s => s.OtherCharges), prev, prev == 0 ? null : Math.Round((sales - prev) / prev * 100m, 1), balances.GetValueOrDefault(v.Id));
        }).ToList();
    }
}
