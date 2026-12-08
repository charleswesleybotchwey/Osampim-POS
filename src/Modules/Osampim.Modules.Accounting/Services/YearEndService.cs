using Microsoft.EntityFrameworkCore;
using Osampim.Modules.Accounting.Contracts;
using Osampim.Modules.Accounting.Domain;
using Osampim.Modules.Accounting.Dtos;
using Osampim.Modules.Accounting.Persistence;
using Osampim.Shared.Abstractions;
using Osampim.Shared.Results;

namespace Osampim.Modules.Accounting.Services;

/// <summary>Year-end closing: income and expense for the year moved to retained earnings (per branch), the twelve months locked; reopening reverses it.</summary>
public sealed class YearEndService
{
    private readonly AccountingDbContext _db;
    private readonly LedgerService _ledger;
    private readonly IClock _clock;
    private readonly IUserDirectory _users;
    private readonly ICurrentUser _user;

    public YearEndService(AccountingDbContext db, LedgerService ledger, IClock clock, IUserDirectory users, ICurrentUser user) { _db = db; _ledger = ledger; _clock = clock; _users = users; _user = user; }
    private Guid CompanyId => _ledger.CompanyId;

    private async Task<string> NameAsync(CancellationToken ct) =>
        _user.UserId is { } id && (await _users.GetNamesAsync(new[] { id }, ct)).TryGetValue(id, out var n) ? n : _user.Username ?? "System";

    private static YearClosingDto Dto(YearClosing y) => new(y.Id, y.Year, y.Status, y.NetProfit, y.ClosedAt, y.ClosedByName, y.ReopenedAt, y.ReopenedByName, y.ReopenReason);

    public async Task<IReadOnlyList<YearStatusDto>> YearsAsync(CancellationToken ct)
    {
        var accounts = await _db.Accounts.AsNoTracking().Where(a => a.CompanyId == CompanyId).ToDictionaryAsync(a => a.Id, ct);
        var sums = await _db.JournalLines.AsNoTracking().Where(l => l.Entry.CompanyId == CompanyId && l.Entry.Status != JournalStatus.Draft && l.Entry.Source != "YearEnd" && l.Entry.Source != "YearEndReopen")
            .GroupBy(l => new { l.Entry.Date.Year, l.AccountId }).Select(g => new { g.Key.Year, g.Key.AccountId, D = g.Sum(l => l.Debit), C = g.Sum(l => l.Credit) }).ToListAsync(ct);
        var closings = await _db.YearClosings.AsNoTracking().Where(y => y.CompanyId == CompanyId).OrderByDescending(y => y.ClosedAt).ToListAsync(ct);
        var drafts = (await _db.Journals.AsNoTracking().Where(j => j.CompanyId == CompanyId && j.Status == JournalStatus.Draft).Select(j => j.Date.Year).ToListAsync(ct)).GroupBy(y => y).ToDictionary(g => g.Key, g => g.Count());
        var locked = (await _db.Periods.AsNoTracking().Where(p => p.CompanyId == CompanyId && p.Status == PeriodStatus.Locked).Select(p => p.Year).ToListAsync(ct)).GroupBy(y => y).ToDictionary(g => g.Key, g => g.Count());
        var today = DateOnly.FromDateTime(_clock.Now.DateTime);
        var years = sums.Select(s => s.Year).Concat(closings.Select(c => c.Year)).Append(today.Year).Distinct().OrderByDescending(y => y).ToList();
        bool IsClosed(int y) => closings.Any(c => c.Year == y && c.Status == ClosingStatus.Closed);
        return years.Select(y =>
        {
            decimal Part(AccountType t) => sums.Where(s => s.Year == y && accounts.TryGetValue(s.AccountId, out var a) && a.Type == t).Sum(s => AccountingMath.Balance(t, s.D, s.C));
            var rev = Part(AccountType.Revenue); var exp = Part(AccountType.Expense);
            var last = closings.FirstOrDefault(c => c.Year == y && c.Status == ClosingStatus.Closed);
            string? blocker = IsClosed(y) ? "Closed." : y >= today.Year ? "The year has not ended." : drafts.GetValueOrDefault(y) > 0 ? $"{drafts[y]} draft journal(s) dated in {y}."
                : years.Any(e => e < y && !IsClosed(e) && sums.Any(s => s.Year == e)) ? "Close the earlier years first." : null;
            return new YearStatusDto(y, IsClosed(y), AccountingMath.R2(rev), AccountingMath.R2(exp), AccountingMath.R2(rev - exp), locked.GetValueOrDefault(y), drafts.GetValueOrDefault(y),
                last?.ClosedAt, last?.ClosedByName, blocker is null, blocker, closings.Where(c => c.Year == y).Select(Dto).ToList());
        }).ToList();
    }

    public async Task<Result<YearStatusDto>> CloseAsync(int year, CancellationToken ct)
    {
        var status = (await YearsAsync(ct)).FirstOrDefault(y => y.Year == year);
        if (status is null) return Error.NotFound("Year");
        if (!status.CanClose) return Error.Conflict(status.Blocker!);
        var resolver = await _ledger.ResolverAsync(CompanyId, ct);
        var retained = resolver.Find("retained_earnings");
        if (retained is null) return Error.Validation("Map retained earnings in the posting map first.");
        var types = await _db.Accounts.AsNoTracking().Where(a => a.CompanyId == CompanyId && (a.Type == AccountType.Revenue || a.Type == AccountType.Expense)).Select(a => a.Id).ToListAsync(ct);
        var from = new DateOnly(year, 1, 1); var to = new DateOnly(year, 12, 31);
        var rows = await _db.JournalLines.AsNoTracking().Where(l => l.Entry.CompanyId == CompanyId && l.Entry.Status != JournalStatus.Draft && l.Entry.Date >= from && l.Entry.Date <= to && types.Contains(l.AccountId))
            .GroupBy(l => new { l.Entry.BranchId, l.AccountId }).Select(g => new { g.Key.BranchId, g.Key.AccountId, D = g.Sum(l => l.Debit), C = g.Sum(l => l.Credit) }).ToListAsync(ct);
        var closing = new YearClosing(Guid.NewGuid()) { CompanyId = CompanyId, Year = year, ClosedAt = _clock.UtcNow, ClosedByName = await NameAsync(ct) };
        decimal total = 0;
        foreach (var b in rows.GroupBy(r => r.BranchId))
        {
            var (lines, net) = StatementsMath.Closing(b.Select(r => (r.AccountId, r.D, r.C)), retained.Value);
            if (lines.Count == 0) continue;
            total += net;
            await _ledger.PostCoreAsync(new JournalPostRequest(CompanyId, b.Key, to, "YearEnd", $"{b.Key:N}-{year}-{closing.Id:N}", $"Year-end close {year}: income and expenses to retained earnings",
                lines.Select(l => new JournalPostLine(null, l.AccountId, l.Debit, l.Credit, $"Close {year}")).ToList(), $"YE{year}"), true, ct);
        }
        closing.NetProfit = AccountingMath.R2(total);
        for (var m = 1; m <= 12; m++)
        {
            var p = await _db.Periods.FirstOrDefaultAsync(x => x.CompanyId == CompanyId && x.Year == year && x.Month == m, ct);
            if (p is null) { p = new FiscalPeriod { CompanyId = CompanyId, Year = year, Month = m }; _db.Periods.Add(p); }
            if (p.Status != PeriodStatus.Locked) { p.Status = PeriodStatus.Locked; p.LockedAt = _clock.UtcNow; p.LockedBy = _user.UserId; p.Note = $"Year {year} closed"; }
        }
        _db.YearClosings.Add(closing);
        await _db.SaveChangesAsync(ct);
        return (await YearsAsync(ct)).First(y => y.Year == year);
    }

    /// <summary>Reverses the closing journals (dated the last day of the year) and reopens December; the later years must still be open.</summary>
    public async Task<Result<YearStatusDto>> ReopenAsync(int year, ReopenYearRequest r, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(r.Reason)) return Error.Validation("Say why the year is reopened.");
        var closing = await _db.YearClosings.FirstOrDefaultAsync(y => y.CompanyId == CompanyId && y.Year == year && y.Status == ClosingStatus.Closed, ct);
        if (closing is null) return Error.Conflict($"{year} is not closed.");
        if (await _db.YearClosings.AnyAsync(y => y.CompanyId == CompanyId && y.Year > year && y.Status == ClosingStatus.Closed, ct)) return Error.Conflict("Reopen the later years first.");
        var journals = await _db.Journals.Include(j => j.Lines).Where(j => j.CompanyId == CompanyId && j.Source == "YearEnd" && j.Status == JournalStatus.Posted && j.SourceKey!.EndsWith($"-{year}-{closing.Id:N}")).ToListAsync(ct);
        foreach (var j in journals)
        {
            var revId = await _ledger.PostCoreAsync(new JournalPostRequest(CompanyId, j.BranchId, j.Date, "YearEndReopen", j.Id.ToString(), $"Reopening {year}: {r.Reason.Trim()}",
                j.Lines.Select(l => new JournalPostLine(null, l.AccountId, l.Credit, l.Debit, $"Reopen {year}")).ToList(), j.Number), true, ct);
            j.Status = JournalStatus.Reversed; j.ReversedById = revId;
        }
        closing.Status = ClosingStatus.Reopened; closing.ReopenedAt = _clock.UtcNow; closing.ReopenedByName = await NameAsync(ct); closing.ReopenReason = r.Reason.Trim();
        var dec = await _db.Periods.FirstOrDefaultAsync(p => p.CompanyId == CompanyId && p.Year == year && p.Month == 12, ct);
        if (dec is not null) { dec.Status = PeriodStatus.Open; dec.Note = $"Reopened: {r.Reason.Trim()}"; }
        await _db.SaveChangesAsync(ct);
        return (await YearsAsync(ct)).First(y => y.Year == year);
    }
}
