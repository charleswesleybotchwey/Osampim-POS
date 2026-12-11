using Microsoft.EntityFrameworkCore;
using Osampim.Modules.Accounting.Domain;
using Osampim.Modules.Accounting.Dtos;
using Osampim.Modules.Accounting.Persistence;
using Osampim.Shared.Results;

namespace Osampim.Modules.Accounting.Services;

/// <summary>Cost centres and monthly budgets.</summary>
public sealed class BudgetService
{
    private readonly AccountingDbContext _db;
    private readonly LedgerService _ledger;
    public BudgetService(AccountingDbContext db, LedgerService ledger) { _db = db; _ledger = ledger; }
    private Guid CompanyId => _ledger.CompanyId;

    private static CostCentreDto Dto(CostCentre c) => new(c.Id, c.Code, c.Name, c.OutletId, StatementService.Split(c.Sources), c.IsActive, c.Notes);

    public async Task<IReadOnlyList<CostCentreDto>> CentresAsync(CancellationToken ct) =>
        (await _db.CostCentres.AsNoTracking().Where(c => c.CompanyId == CompanyId).OrderBy(c => c.Code).ToListAsync(ct)).Select(Dto).ToList();

    public async Task<Result<CostCentreDto>> SaveCentreAsync(Guid? id, SaveCostCentreRequest r, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(r.Name)) return Error.Validation("Name the cost centre.");
        var code = await Osampim.Shared.Codes.PickAsync(r.Code, r.Name, c => _db.CostCentres.AnyAsync(x => x.CompanyId == CompanyId && x.Code == c && x.Id != (id ?? Guid.Empty), ct));
        if (await _db.CostCentres.AnyAsync(c => c.CompanyId == CompanyId && c.Code == code && c.Id != (id ?? Guid.Empty), ct)) return Error.Conflict($"Cost centre {code} exists.");
        var others = await _db.CostCentres.AsNoTracking().Where(c => c.CompanyId == CompanyId && c.Id != (id ?? Guid.Empty) && c.IsActive).ToListAsync(ct);
        if (r.OutletId is { } o && others.FirstOrDefault(c => c.OutletId == o) is { } taken) return Error.Conflict($"That outlet already feeds {taken.Code} {taken.Name}.");
        var sources = (r.Sources ?? Array.Empty<string>()).Select(s => s.Trim()).Where(s => s.Length > 0).Distinct().ToList();
        if (sources.FirstOrDefault(s => others.Any(c => StatementService.Split(c.Sources).Contains(s))) is { } dup) return Error.Conflict($"Journals from {dup} already go to another cost centre.");
        CostCentre? c = id is { } cid ? await _db.CostCentres.FirstOrDefaultAsync(x => x.Id == cid && x.CompanyId == CompanyId, ct) : null;
        if (id is not null && c is null) return Error.NotFound("Cost centre");
        if (c is null) { c = new CostCentre { CompanyId = CompanyId }; _db.CostCentres.Add(c); }
        c.Code = code; c.Name = r.Name.Trim(); c.OutletId = r.OutletId; c.Sources = sources.Count == 0 ? null : string.Join(",", sources); c.IsActive = r.IsActive; c.Notes = r.Notes?.Trim();
        if (c.Sources?.Length > 256) return Error.Validation("Too many journal sources.");
        await _db.SaveChangesAsync(ct);
        return Dto(c);
    }

    public async Task<BudgetDto> BudgetAsync(int year, Guid? centre, CancellationToken ct)
    {
        var accounts = await _db.Accounts.AsNoTracking().Where(a => a.CompanyId == CompanyId && !a.IsGroup && (a.Type == AccountType.Revenue || a.Type == AccountType.Expense))
            .OrderBy(a => a.Code).ToListAsync(ct);
        var budget = await _db.Budgets.AsNoTracking().Where(b => b.CompanyId == CompanyId && b.Year == year && b.CostCentreId == centre).ToListAsync(ct);
        var statements = new StatementService(_db, _ledger);
        var last = await statements.IncomeStatementAsync(new DateOnly(year - 1, 1, 1), new DateOnly(year - 1, 12, 31), null, centre, false, ct);
        var lastByAccount = last.Revenue.Lines.Concat(last.CostOfSales.Lines).Concat(last.Expenses.Lines).Where(l => l.AccountId is not null).ToDictionary(l => l.AccountId!.Value, l => l.Amount);
        return new BudgetDto(year, centre, accounts.Where(a => a.IsActive || budget.Any(b => b.AccountId == a.Id)).Select(a =>
        {
            var months = Enumerable.Range(1, 12).Select(m => budget.Where(b => b.AccountId == a.Id && b.Month == m).Sum(b => b.Amount)).ToList();
            return new BudgetRow(a.Id, a.Code, a.Name, a.Type, months, months.Sum(), lastByAccount.GetValueOrDefault(a.Id));
        }).ToList());
    }

    /// <summary>Replaces the year's budget (for the cost centre, or the whole company) for the accounts sent.</summary>
    public async Task<Result<BudgetDto>> SaveBudgetAsync(SaveBudgetRequest r, CancellationToken ct)
    {
        if (r.Year is < 2000 or > 2100) return Error.Validation("Choose the year.");
        if (r.Lines.Any(l => l.Months is null || l.Months.Count != 12)) return Error.Validation("Give twelve months for each account.");
        if (r.Lines.Any(l => l.Months.Any(m => m < 0))) return Error.Validation("Budgets are entered as positive amounts (income earned, costs spent).");
        var ids = r.Lines.Select(l => l.AccountId).Distinct().ToList();
        var accounts = await _db.Accounts.AsNoTracking().Where(a => a.CompanyId == CompanyId && ids.Contains(a.Id)).ToListAsync(ct);
        if (accounts.Count != ids.Count || accounts.Any(a => a.IsGroup || a.Type is not (AccountType.Revenue or AccountType.Expense)))
            return Error.Validation("Budgets are for income and expense accounts.");
        if (r.CostCentreId is { } c && !await _db.CostCentres.AnyAsync(x => x.Id == c && x.CompanyId == CompanyId, ct)) return Error.NotFound("Cost centre");
        _db.Budgets.RemoveRange(await _db.Budgets.Where(b => b.CompanyId == CompanyId && b.Year == r.Year && b.CostCentreId == r.CostCentreId && ids.Contains(b.AccountId)).ToListAsync(ct));
        foreach (var l in r.Lines)
            for (var m = 0; m < 12; m++)
                if (l.Months[m] != 0) _db.Budgets.Add(new Budget { CompanyId = CompanyId, Year = r.Year, Month = m + 1, AccountId = l.AccountId, CostCentreId = r.CostCentreId, Amount = AccountingMath.R2(l.Months[m]) });
        await _db.SaveChangesAsync(ct);
        return await BudgetAsync(r.Year, r.CostCentreId, ct);
    }

    /// <summary>Starts a budget from another year's actual results, month by month, with an uplift.</summary>
    public async Task<Result<BudgetDto>> SeedAsync(SeedBudgetRequest r, CancellationToken ct)
    {
        if (r.UpliftPercent is < -100 or > 1000) return Error.Validation("The uplift is a percentage.");
        var statements = new StatementService(_db, _ledger);
        var lines = new Dictionary<Guid, decimal[]>();
        for (var m = 1; m <= 12; m++)
        {
            var from = new DateOnly(r.FromYear, m, 1);
            var s = await statements.IncomeStatementAsync(from, from.AddMonths(1).AddDays(-1), null, r.CostCentreId, false, ct);
            foreach (var l in s.Revenue.Lines.Concat(s.CostOfSales.Lines).Concat(s.Expenses.Lines).Where(l => l.AccountId is not null && l.Amount > 0))
            {
                if (!lines.TryGetValue(l.AccountId!.Value, out var arr)) lines[l.AccountId.Value] = arr = new decimal[12];
                arr[m - 1] = AccountingMath.R2(l.Amount * (1 + r.UpliftPercent / 100m));
            }
        }
        if (lines.Count == 0) return Error.Validation($"There are no results in {r.FromYear} to start from.");
        return await SaveBudgetAsync(new SaveBudgetRequest(r.Year, r.CostCentreId, lines.Select(kv => new BudgetLineRequest(kv.Key, kv.Value)).ToList()), ct);
    }
}
