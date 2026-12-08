using Microsoft.EntityFrameworkCore;
using Osampim.Modules.Accounting.Domain;
using Osampim.Modules.Accounting.Dtos;
using Osampim.Modules.Accounting.Persistence;
using Osampim.Modules.Organisation.Contracts;
using Osampim.Shared.Results;

namespace Osampim.Modules.Accounting.Services;

/// <summary>Income statement (with comparison, budget and cost-centre filter), balance sheet, direct-method cash flow and departmental results.</summary>
public sealed class StatementService
{
    private readonly AccountingDbContext _db;
    private readonly LedgerService _ledger;

    public StatementService(AccountingDbContext db, LedgerService ledger) { _db = db; _ledger = ledger; }

    private Guid CompanyId => _ledger.CompanyId;

    private sealed record Row(Guid AccountId, Guid? CostCentreId, Guid? OutletId, string Source, decimal D, decimal C);

    /// <summary>Posted movements between two dates, grouped finely enough for attribution.</summary>
    private async Task<List<Row>> MovementsAsync(DateOnly from, DateOnly to, CancellationToken ct) =>
        (await _db.JournalLines.AsNoTracking().Where(l => l.Entry.CompanyId == CompanyId && l.Entry.Status != JournalStatus.Draft && l.Entry.Date >= from && l.Entry.Date <= to)
            .GroupBy(l => new { l.AccountId, l.CostCentreId, l.OutletId, l.Entry.Source })
            .Select(g => new { g.Key.AccountId, g.Key.CostCentreId, g.Key.OutletId, g.Key.Source, D = g.Sum(l => l.Debit), C = g.Sum(l => l.Credit) }).ToListAsync(ct))
        .Select(x => new Row(x.AccountId, x.CostCentreId, x.OutletId, x.Source, x.D, x.C)).ToList();

    private async Task<Dictionary<Guid, decimal>> BalancesAsync(DateOnly asOf, CancellationToken ct) =>
        await _db.JournalLines.AsNoTracking().Where(l => l.Entry.CompanyId == CompanyId && l.Entry.Status != JournalStatus.Draft && l.Entry.Date <= asOf)
            .GroupBy(l => l.AccountId).Select(g => new { g.Key, N = g.Sum(l => l.Debit - l.Credit) }).ToDictionaryAsync(x => x.Key, x => x.N, ct);

    private async Task<(Dictionary<Guid, Guid> ByOutlet, Dictionary<string, Guid> BySource, List<CostCentre> All)> CentresAsync(CancellationToken ct)
    {
        var all = await _db.CostCentres.AsNoTracking().Where(c => c.CompanyId == CompanyId).OrderBy(c => c.Code).ToListAsync(ct);
        var byOutlet = all.Where(c => c.OutletId is not null).GroupBy(c => c.OutletId!.Value).ToDictionary(g => g.Key, g => g.First().Id);
        var bySource = all.SelectMany(c => Split(c.Sources).Select(s => (s, c.Id))).GroupBy(x => x.s).ToDictionary(g => g.Key, g => g.First().Id);
        return (byOutlet, bySource, all);
    }

    internal static IReadOnlyList<string> Split(string? sources) => (sources ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private Task<Dictionary<Guid, Account>> AccountsAsync(CancellationToken ct) => _db.Accounts.AsNoTracking().Where(a => a.CompanyId == CompanyId).ToDictionaryAsync(a => a.Id, ct);

    // ================= income statement =================

    public async Task<IncomeStatementDto> IncomeStatementAsync(DateOnly from, DateOnly to, string? compare, Guid? costCentreId, bool withBudget, CancellationToken ct)
    {
        var accounts = await AccountsAsync(ct);
        var (byOutlet, bySource, centres) = await CentresAsync(ct);
        Dictionary<Guid, decimal> Sum(List<Row> rows) => rows
            .Where(r => accounts.TryGetValue(r.AccountId, out var a) && a.Type is AccountType.Revenue or AccountType.Expense
                && (costCentreId is null || StatementsMath.Attribute(r.CostCentreId, r.OutletId, r.Source, byOutlet, bySource) == costCentreId) && r.Source != "YearEnd" && r.Source != "YearEndReopen")
            .GroupBy(r => r.AccountId).ToDictionary(g => g.Key, g => AccountingMath.Balance(accounts[g.Key].Type, g.Sum(r => r.D), g.Sum(r => r.C)));
        var now = Sum(await MovementsAsync(from, to, ct));
        var cmpPeriod = StatementsMath.Compare(from, to, compare);
        var before = cmpPeriod is { } cp ? Sum(await MovementsAsync(cp.From, cp.To, ct)) : null;
        Dictionary<Guid, decimal>? budget = null;
        if (withBudget)
        {
            var rows = await _db.Budgets.AsNoTracking().Where(b => b.CompanyId == CompanyId && b.Year >= from.Year && b.Year <= to.Year && b.CostCentreId == costCentreId).ToListAsync(ct);
            budget = rows.GroupBy(b => b.AccountId).ToDictionary(g => g.Key, g => StatementsMath.BudgetFor(g.Select(b => (b.Year, b.Month, b.Amount)), from, to));
        }
        StatementSection Section(string key, string title, Func<Account, bool> pick)
        {
            var ids = now.Keys.Concat(before?.Keys ?? Enumerable.Empty<Guid>()).Concat(budget?.Keys ?? Enumerable.Empty<Guid>()).Distinct()
                .Where(id => accounts.TryGetValue(id, out var a) && pick(a)).OrderBy(id => accounts[id].Code).ToList();
            var lines = ids.Select(id => new StatementLine(id, accounts[id].Code, accounts[id].Name, AccountingMath.R2(now.GetValueOrDefault(id)),
                    before is null ? null : AccountingMath.R2(before.GetValueOrDefault(id)), budget is null ? null : budget.GetValueOrDefault(id)))
                .Where(l => l.Amount != 0 || (l.Compare ?? 0) != 0 || (l.Budget ?? 0) != 0).ToList();
            return new StatementSection(key, title, lines, lines.Sum(l => l.Amount), before is null ? null : lines.Sum(l => l.Compare ?? 0), budget is null ? null : lines.Sum(l => l.Budget ?? 0));
        }
        var revenue = Section("revenue", "Revenue", a => a.Type == AccountType.Revenue);
        var cogs = Section("cost_of_sales", "Cost of sales", a => a.Type == AccountType.Expense && a.SubType == AccountSubType.CostOfSales);
        var expenses = Section("expenses", "Operating expenses", a => a.Type == AccountType.Expense && a.SubType != AccountSubType.CostOfSales);
        decimal? Opt(decimal? a, decimal? b) => a is null || b is null ? null : a - b;
        var gross = revenue.Total - cogs.Total; var net = gross - expenses.Total;
        var grossC = Opt(revenue.CompareTotal, cogs.CompareTotal); var netC = Opt(grossC, expenses.CompareTotal);
        var grossB = Opt(revenue.BudgetTotal, cogs.BudgetTotal); var netB = Opt(grossB, expenses.BudgetTotal);
        var centre = costCentreId is { } cid ? centres.FirstOrDefault(c => c.Id == cid) : null;
        return new IncomeStatementDto(from, to, cmpPeriod?.From, cmpPeriod?.To, costCentreId, centre is null ? null : $"{centre.Code} {centre.Name}", withBudget, revenue, cogs, expenses,
            gross, grossC, grossB, net, netC, netB, revenue.Total == 0 ? null : Math.Round(gross / revenue.Total * 100m, 1), revenue.Total == 0 ? null : Math.Round(net / revenue.Total * 100m, 1));
    }

    // ================= balance sheet =================

    public async Task<BalanceSheetDto> BalanceSheetAsync(DateOnly asOf, DateOnly? compareAsOf, CancellationToken ct)
    {
        var accounts = await AccountsAsync(ct);
        var resolver = await _ledger.ResolverAsync(CompanyId, ct);
        var nonCurrent = new[] { resolver.Find("fixed_assets"), resolver.Find("accumulated_depreciation") }.Where(x => x is not null).Select(x => x!.Value).ToHashSet();
        var retained = resolver.Find("retained_earnings");
        async Task<(Dictionary<Guid, decimal> Bal, decimal Earlier, decimal Year)> Load(DateOnly date)
        {
            var bal = await BalancesAsync(date, ct);
            var yearStart = new DateOnly(date.Year, 1, 1);
            var earlierPl = (await BalancesAsync(yearStart.AddDays(-1), ct)).Where(kv => accounts.TryGetValue(kv.Key, out var a) && a.Type is AccountType.Revenue or AccountType.Expense).Sum(kv => kv.Value);
            var allPl = bal.Where(kv => accounts.TryGetValue(kv.Key, out var a) && a.Type is AccountType.Revenue or AccountType.Expense).Sum(kv => kv.Value);
            // natural (credit) sign: profit is a credit balance
            return (bal, -earlierPl, -(allPl - earlierPl));
        }
        var now = await Load(asOf);
        var cmp = compareAsOf is { } c ? await Load(c) : default((Dictionary<Guid, decimal>, decimal, decimal)?);
        StatementSection Section(string key, string title, Func<Account, bool> pick, IEnumerable<StatementLine>? extra = null)
        {
            var ids = now.Bal.Keys.Concat(cmp?.Item1.Keys ?? Enumerable.Empty<Guid>()).Distinct().Where(id => accounts.TryGetValue(id, out var a) && pick(a)).OrderBy(id => accounts[id].Code);
            var lines = ids.Select(id => new StatementLine(id, accounts[id].Code, accounts[id].Name, AccountingMath.R2(AccountingMath.Balance(accounts[id].Type, Math.Max(now.Bal.GetValueOrDefault(id), 0), Math.Max(-now.Bal.GetValueOrDefault(id), 0))),
                    cmp is null ? null : AccountingMath.R2(AccountingMath.Balance(accounts[id].Type, Math.Max(cmp.Value.Item1.GetValueOrDefault(id), 0), Math.Max(-cmp.Value.Item1.GetValueOrDefault(id), 0))), null))
                .Where(l => l.Amount != 0 || (l.Compare ?? 0) != 0).Concat(extra ?? Enumerable.Empty<StatementLine>()).ToList();
            return new StatementSection(key, title, lines, lines.Sum(l => l.Amount), cmp is null ? null : lines.Sum(l => l.Compare ?? 0), null);
        }
        var current = Section("current_assets", "Current assets", a => a.Type == AccountType.Asset && !nonCurrent.Contains(a.Id));
        var fixedAssets = Section("non_current_assets", "Property, plant and equipment", a => a.Type == AccountType.Asset && nonCurrent.Contains(a.Id));
        var liabilities = Section("liabilities", "Liabilities", a => a.Type == AccountType.Liability);
        var results = new List<StatementLine>();
        if (now.Earlier != 0 || (cmp?.Item2 ?? 0) != 0)
            results.Add(new StatementLine(retained, "", "Results of earlier years not yet closed", AccountingMath.R2(now.Earlier), cmp is null ? null : AccountingMath.R2(cmp.Value.Item2), null));
        results.Add(new StatementLine(null, "", $"Profit for {asOf.Year} to date", AccountingMath.R2(now.Year), cmp is null ? null : AccountingMath.R2(cmp.Value.Item3), null));
        var equity = Section("equity", "Equity", a => a.Type == AccountType.Equity, results);
        var assets = current.Total + fixedAssets.Total; var le = liabilities.Total + equity.Total;
        return new BalanceSheetDto(asOf, compareAsOf, current, fixedAssets, liabilities, equity, assets, cmp is null ? null : current.CompareTotal + fixedAssets.CompareTotal, le,
            cmp is null ? null : liabilities.CompareTotal + equity.CompareTotal, Math.Abs(assets - le) < 0.01m);
    }

    // ================= cash flow =================

    /// <summary>Direct method: the net cash each posted journal moved, under the heading of its source. Closing cash = opening cash + the three sections, by construction.</summary>
    public async Task<CashFlowDto> CashFlowAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        var accounts = await AccountsAsync(ct);
        var cash = accounts.Values.Where(a => a.Type == AccountType.Asset && StatementsMath.IsCash(a.SubType)).Select(a => a.Id).ToHashSet();
        var resolver = await _ledger.ResolverAsync(CompanyId, ct);
        var fixedIds = new[] { resolver.Find("fixed_assets"), resolver.Find("accumulated_depreciation") }.Where(x => x is not null).Select(x => x!.Value).ToHashSet();
        var lines = await _db.JournalLines.AsNoTracking().Where(l => l.Entry.CompanyId == CompanyId && l.Entry.Status != JournalStatus.Draft && l.Entry.Date >= from && l.Entry.Date <= to)
            .Select(l => new { l.EntryId, l.Entry.Source, l.AccountId, l.Debit, l.Credit }).ToListAsync(ct);
        var buckets = new Dictionary<(StatementsMath.FlowSection, string), decimal>();
        foreach (var j in lines.GroupBy(l => l.EntryId))
        {
            var moved = j.Where(l => cash.Contains(l.AccountId)).Sum(l => l.Debit - l.Credit);
            if (moved == 0) continue;
            var others = j.Where(l => !cash.Contains(l.AccountId)).Select(l => l.AccountId).ToList();
            var key = StatementsMath.Classify(j.First().Source, others.Any(id => accounts.TryGetValue(id, out var a) && a.Type == AccountType.Equity), others.Any(fixedIds.Contains));
            buckets[key] = buckets.GetValueOrDefault(key) + moved;
        }
        StatementSection Section(StatementsMath.FlowSection s, string key, string title)
        {
            var l = buckets.Where(b => b.Key.Item1 == s && AccountingMath.R2(b.Value) != 0).OrderByDescending(b => b.Value)
                .Select(b => new StatementLine(null, "", b.Key.Item2, AccountingMath.R2(b.Value), null, null)).ToList();
            return new StatementSection(key, title, l, l.Sum(x => x.Amount), null, null);
        }
        var op = Section(StatementsMath.FlowSection.Operating, "operating", "Operating activities");
        var inv = Section(StatementsMath.FlowSection.Investing, "investing", "Investing activities");
        var fin = Section(StatementsMath.FlowSection.Financing, "financing", "Financing activities");
        var opening = await BalancesAsync(from.AddDays(-1), ct); var closing = await BalancesAsync(to, ct);
        var openCash = AccountingMath.R2(opening.Where(kv => cash.Contains(kv.Key)).Sum(kv => kv.Value));
        var closeCash = AccountingMath.R2(closing.Where(kv => cash.Contains(kv.Key)).Sum(kv => kv.Value));
        var perAccount = cash.Where(id => opening.GetValueOrDefault(id) != 0 || closing.GetValueOrDefault(id) != 0).OrderBy(id => accounts[id].Code)
            .Select(id => new StatementLine(id, accounts[id].Code, accounts[id].Name, AccountingMath.R2(closing.GetValueOrDefault(id)), AccountingMath.R2(opening.GetValueOrDefault(id)), null)).ToList();
        var income = await IncomeStatementAsync(from, to, null, null, false, ct);
        return new CashFlowDto(from, to, op, inv, fin, op.Total + inv.Total + fin.Total, openCash, closeCash, perAccount, income.NetProfit);
    }

    // ================= departments =================

    public async Task<DepartmentsDto> DepartmentsAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        var accounts = await AccountsAsync(ct);
        var (byOutlet, bySource, centres) = await CentresAsync(ct);
        var rows = (await MovementsAsync(from, to, ct)).Where(r => r.Source != "YearEnd" && r.Source != "YearEndReopen" && accounts.TryGetValue(r.AccountId, out var a) && a.Type is AccountType.Revenue or AccountType.Expense).ToList();
        var budgets = await _db.Budgets.AsNoTracking().Where(b => b.CompanyId == CompanyId && b.Year >= from.Year && b.Year <= to.Year && b.CostCentreId != null).ToListAsync(ct);
        var result = new List<DepartmentRow>();
        foreach (var g in rows.GroupBy(r => StatementsMath.Attribute(r.CostCentreId, r.OutletId, r.Source, byOutlet, bySource)))
        {
            decimal Part(Func<Account, bool> pick) => g.Where(r => pick(accounts[r.AccountId])).Sum(r => AccountingMath.Balance(accounts[r.AccountId].Type, r.D, r.C));
            var rev = Part(a => a.Type == AccountType.Revenue); var cogs = Part(a => a.Type == AccountType.Expense && a.SubType == AccountSubType.CostOfSales);
            var exp = Part(a => a.Type == AccountType.Expense && a.SubType != AccountSubType.CostOfSales);
            var c = g.Key is { } id ? centres.FirstOrDefault(x => x.Id == id) : null;
            decimal? budget = null;
            if (g.Key is { } bid)
            {
                var mine = budgets.Where(b => b.CostCentreId == bid).ToList();
                if (mine.Count > 0)
                    budget = mine.GroupBy(b => b.AccountId).Sum(x => StatementsMath.BudgetFor(x.Select(b => (b.Year, b.Month, b.Amount)), from, to)
                        * (accounts.TryGetValue(x.Key, out var a) && a.Type == AccountType.Revenue ? 1 : -1));
            }
            var profit = AccountingMath.R2(rev - cogs - exp);
            result.Add(new DepartmentRow(g.Key, c?.Code ?? "—", c?.Name ?? "Not assigned to a cost centre", AccountingMath.R2(rev), AccountingMath.R2(cogs), AccountingMath.R2(exp), profit, budget,
                rev == 0 ? null : Math.Round(profit / rev * 100m, 1)));
        }
        foreach (var c in centres.Where(c => c.IsActive && result.All(r => r.CostCentreId != c.Id)))
            result.Add(new DepartmentRow(c.Id, c.Code, c.Name, 0, 0, 0, 0, null, null));
        result = result.OrderBy(r => r.CostCentreId is null).ThenBy(r => r.Code).ToList();
        return new DepartmentsDto(from, to, result, result.Sum(r => r.Revenue), result.Sum(r => r.Profit));
    }
}
