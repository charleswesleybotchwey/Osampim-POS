using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Osampim.Modules.Accounting.Contracts;
using Osampim.Modules.Accounting.Domain;
using Osampim.Modules.Accounting.Dtos;
using Osampim.Modules.Accounting.Persistence;
using Osampim.Modules.Organisation.Contracts;
using Osampim.Shared.Abstractions;
using Osampim.Shared.Results;
using Osampim.Shared.Security;

namespace Osampim.Modules.Accounting.Services;

/// <summary>
/// The general ledger: posting (balanced, into open periods, numbered, idempotent for automatic sources), manual journals with draft → post,
/// reversals, periods and locking. Every other accounting feature posts through here.
/// </summary>
public sealed class LedgerService : IJournalPoster
{
    private readonly AccountingDbContext _db;
    private readonly ICurrentUser _user;
    private readonly IClock _clock;
    private readonly INumberSequences _numbers;
    private readonly IBranchDirectory _branches;
    private readonly IUserDirectory _users;
    private readonly ILogger<LedgerService> _log;

    public LedgerService(AccountingDbContext db, ICurrentUser user, IClock clock, INumberSequences numbers, IBranchDirectory branches, IUserDirectory users, ILogger<LedgerService> log)
    {
        _db = db; _user = user; _clock = clock; _numbers = numbers; _branches = branches; _users = users; _log = log;
    }

    public Guid CompanyId => _user.CompanyId ?? throw new InvalidOperationException("No tenant in token.");
    public DateOnly Today => DateOnly.FromDateTime(_clock.Now.DateTime);

    public async Task<Guid> BranchAsync(CancellationToken ct) =>
        _user.BranchId ?? (await _branches.GetDefaultAsync(ct))?.BranchId ?? throw new InvalidOperationException("No branch is set up.");

    // ================= account resolution =================

    /// <summary>Mapping key → account, falling back from specific to general (revenue.category.x → revenue.sales, tax.X → tax.default) and finally to suspense.</summary>
    internal sealed class Resolver
    {
        private readonly Dictionary<string, Guid> _map;
        private readonly Dictionary<Guid, Account> _accounts;
        public readonly List<string> Missing = new();
        public Resolver(Dictionary<string, Guid> map, Dictionary<Guid, Account> accounts) { _map = map; _accounts = accounts; }
        public Account? Account(Guid id) => _accounts.GetValueOrDefault(id);

        public Guid? Find(string key)
        {
            foreach (var k in Chain(key)) if (_map.TryGetValue(k, out var id) && _accounts.TryGetValue(id, out var a) && a.IsActive && !a.IsGroup) return id;
            return null;
        }

        public Guid Resolve(string key)
        {
            if (Find(key) is { } id) return id;
            Missing.Add(key);
            return Find("suspense") ?? throw new InvalidOperationException($"No account for '{key}' and no suspense account.");
        }

        private static IEnumerable<string> Chain(string key)
        {
            yield return key;
            if (key.StartsWith("revenue.category.")) yield return "revenue.sales";
            else if (key.StartsWith("tax.") && key != "tax.input") yield return "tax.default";
            else if (key.StartsWith("revenue.") && key is not ("revenue.rooms" or "revenue.sales")) yield return "revenue.folio_other";
            else if (key.StartsWith("pay.")) yield return "pay.Cash";
        }
    }

    internal async Task<Resolver> ResolverAsync(Guid companyId, CancellationToken ct)
    {
        var accounts = await _db.Accounts.AsNoTracking().Where(a => a.CompanyId == companyId).ToDictionaryAsync(a => a.Id, ct);
        var map = await _db.Mappings.AsNoTracking().Where(m => m.CompanyId == companyId).ToDictionaryAsync(m => m.Key, m => m.AccountId, ct);
        return new Resolver(map, accounts);
    }

    private async Task<HashSet<(int, int)>> LockedAsync(Guid companyId, CancellationToken ct) =>
        (await _db.Periods.AsNoTracking().Where(p => p.CompanyId == companyId && p.Status == PeriodStatus.Locked).Select(p => new { p.Year, p.Month }).ToListAsync(ct))
            .Select(p => (p.Year, p.Month)).ToHashSet();

    public async Task<bool> IsLockedAsync(DateOnly date, CancellationToken ct) =>
        await _db.Periods.AsNoTracking().AnyAsync(p => p.CompanyId == CompanyId && p.Year == date.Year && p.Month == date.Month && p.Status == PeriodStatus.Locked, ct);

    // ================= automatic / system posting =================

    /// <summary>Posts a journal from another module or an automatic source; returns the existing one if this source was posted before.</summary>
    public Task<Guid> PostAsync(JournalPostRequest r, CancellationToken ct) => PostCoreAsync(r, false, ct);

    /// <summary>Year-end closing posts into its own (locked) date; everything else moves to the first open period.</summary>
    internal async Task<Guid> PostCoreAsync(JournalPostRequest r, bool keepDate, CancellationToken ct)
    {
        var existing = await _db.Journals.AsNoTracking().Where(j => j.CompanyId == r.CompanyId && j.Source == r.Source && j.SourceKey == r.SourceKey).Select(j => (Guid?)j.Id).FirstOrDefaultAsync(ct);
        if (existing is { } id) return id;
        if (r.Lines.Count == 0) throw new InvalidOperationException("A journal needs lines.");
        var resolver = await ResolverAsync(r.CompanyId, ct);
        var entry = new JournalEntry
        {
            CompanyId = r.CompanyId, BranchId = r.BranchId, Source = r.Source, SourceKey = r.SourceKey, Description = Cut(r.Description, 256) ?? string.Empty, Reference = r.Reference,
            Status = JournalStatus.Posted, CreatedAt = _clock.UtcNow, CreatedBy = _user.UserId, PostedAt = _clock.UtcNow, PostedBy = _user.UserId
        };
        var i = 0;
        foreach (var l in r.Lines)
        {
            var account = l.AccountId ?? resolver.Resolve(l.AccountKey ?? "suspense");
            entry.Lines.Add(new JournalLine { Entry = entry, EntryId = entry.Id, AccountId = account, Debit = AccountingMath.R2(l.Debit), Credit = AccountingMath.R2(l.Credit),
                Description = l.AccountKey is { } k && resolver.Missing.Contains(k) ? Cut($"[unmapped {k}] {l.Description}", 256) : Cut(l.Description, 256),
                OutletId = l.OutletId, PartyType = l.PartyType, PartyId = l.PartyId, PartyName = Cut(l.PartyName, 128), SortOrder = i++ });
        }
        Merge(entry);
        if (!AccountingMath.IsBalanced(entry.Lines.Select(l => (l.Debit, l.Credit))))
            throw new InvalidOperationException($"Journal from {r.Source} {r.SourceKey} does not balance.");
        var date = keepDate ? r.Date : AccountingMath.EffectiveDate(r.Date, await LockedAsync(r.CompanyId, ct));
        entry.Date = date; if (date != r.Date) entry.OriginalDate = r.Date;
        entry.Total = entry.Lines.Sum(l => l.Debit);
        entry.Number = await _numbers.NextAsync(r.BranchId, "JV", "JV", ct);
        if (resolver.Missing.Count > 0) _log.LogWarning("Journal {Source} {Key} used suspense for unmapped {Keys}", r.Source, r.SourceKey, string.Join(", ", resolver.Missing.Distinct()));
        _db.Journals.Add(entry);
        try { await _db.SaveChangesAsync(ct); }
        catch (DbUpdateException) when (r.SourceKey is not null)
        {
            // Posted by another worker at the same moment: use that one.
            _db.ChangeTracker.Clear();
            var other = await _db.Journals.AsNoTracking().Where(j => j.CompanyId == r.CompanyId && j.Source == r.Source && j.SourceKey == r.SourceKey).Select(j => (Guid?)j.Id).FirstOrDefaultAsync(ct);
            if (other is { } o) return o;
            throw;
        }
        return entry.Id;
    }

    /// <summary>Collapses lines on the same account, side, outlet and party (keeps journals short), and nets a debit against a credit on the same account.</summary>
    private static void Merge(JournalEntry e)
    {
        var groups = e.Lines.GroupBy(l => (l.AccountId, l.OutletId, l.PartyType, l.PartyId, l.PartyName, l.Description)).ToList();
        var merged = new List<JournalLine>();
        var i = 0;
        foreach (var g in groups)
        {
            var net = AccountingMath.R2(g.Sum(l => l.Debit - l.Credit));
            if (net == 0) continue;
            var f = g.First();
            merged.Add(new JournalLine { Entry = e, EntryId = e.Id, AccountId = f.AccountId, Debit = net > 0 ? net : 0, Credit = net < 0 ? -net : 0, Description = f.Description,
                OutletId = f.OutletId, PartyType = f.PartyType, PartyId = f.PartyId, PartyName = f.PartyName, SortOrder = i++ });
        }
        e.Lines.Clear(); e.Lines.AddRange(merged);
    }

    private static string? Cut(string? s, int max) => s is null ? null : s.Length > max ? s[..max] : s;

    // ================= manual journals =================

    private async Task<Error?> ValidateLinesAsync(List<ManualLineRequest> lines, CancellationToken ct)
    {
        if (lines.Count < 2) return Error.Validation("A journal needs at least two lines.");
        if (lines.Any(l => l.Debit < 0 || l.Credit < 0 || (l.Debit == 0) == (l.Credit == 0))) return Error.Validation("Each line is either a debit or a credit, not both and not zero.");
        if (AccountingMath.R2(lines.Sum(l => l.Debit)) != AccountingMath.R2(lines.Sum(l => l.Credit)))
            return Error.Validation($"Debits ({lines.Sum(l => l.Debit):N2}) and credits ({lines.Sum(l => l.Credit):N2}) must be equal.");
        var ids = lines.Select(l => l.AccountId).Distinct().ToList();
        var accounts = await _db.Accounts.AsNoTracking().Where(a => a.CompanyId == CompanyId && ids.Contains(a.Id)).ToListAsync(ct);
        if (accounts.Count != ids.Count) return Error.Validation("Unknown account.");
        if (accounts.FirstOrDefault(a => a.IsGroup || !a.IsActive) is { } bad) return Error.Validation($"{bad.Code} {bad.Name} is a heading or inactive; post to an account under it.");
        var centres = lines.Where(l => l.CostCentreId is not null).Select(l => l.CostCentreId!.Value).Distinct().ToList();
        if (centres.Count > 0 && await _db.CostCentres.CountAsync(c => c.CompanyId == CompanyId && c.IsActive && centres.Contains(c.Id), ct) != centres.Count) return Error.Validation("Unknown or inactive cost centre.");
        return null;
    }

    public async Task<Result<JournalDto>> SaveDraftAsync(Guid? id, SaveJournalRequest r, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(r.Description)) return Error.Validation("Describe the journal.");
        if (await ValidateLinesAsync(r.Lines, ct) is { } err) return err;
        if (await IsLockedAsync(r.Date, ct)) return Error.Conflict($"{r.Date:MMMM yyyy} is locked.");
        JournalEntry? e;
        if (id is null)
        {
            var branch = await BranchAsync(ct);
            e = new JournalEntry { CompanyId = CompanyId, BranchId = branch, Number = await _numbers.NextAsync(branch, "JV", "JV", ct), Source = "Manual", CreatedAt = _clock.UtcNow, CreatedBy = _user.UserId };
            _db.Journals.Add(e);
        }
        else
        {
            e = await _db.Journals.Include(j => j.Lines).FirstOrDefaultAsync(j => j.Id == id && j.CompanyId == CompanyId, ct);
            if (e is null) return Error.NotFound("Journal");
            if (e.Status != JournalStatus.Draft) return Error.Conflict("Only drafts can be changed; reverse a posted journal instead.");
            foreach (var l in e.Lines.ToList()) { e.Lines.Remove(l); _db.JournalLines.Remove(l); }
        }
        e.Date = r.Date; e.Description = r.Description.Trim(); e.Reference = r.Reference?.Trim();
        var i = 0;
        foreach (var l in r.Lines)
        {
            var line = new JournalLine { Entry = e, EntryId = e.Id, AccountId = l.AccountId, Debit = AccountingMath.R2(l.Debit), Credit = AccountingMath.R2(l.Credit), Description = Cut(l.Description?.Trim(), 256),
                PartyType = l.PartyType, PartyId = l.PartyId, PartyName = Cut(l.PartyName, 128), CostCentreId = l.CostCentreId, SortOrder = i++ };
            e.Lines.Add(line);
            if (id is not null) _db.JournalLines.Add(line);
        }
        e.Total = e.Lines.Sum(l => l.Debit);
        await _db.SaveChangesAsync(ct);
        return (await GetAsync(e.Id, ct))!;
    }

    public async Task<Result<JournalDto>> PostDraftAsync(Guid id, CancellationToken ct)
    {
        var e = await _db.Journals.Include(j => j.Lines).FirstOrDefaultAsync(j => j.Id == id && j.CompanyId == CompanyId, ct);
        if (e is null) return Error.NotFound("Journal");
        if (e.Status != JournalStatus.Draft) return Error.Conflict($"{e.Number} is already posted.");
        if (await IsLockedAsync(e.Date, ct)) return Error.Conflict($"{e.Date:MMMM yyyy} is locked.");
        if (!AccountingMath.IsBalanced(e.Lines.Select(l => (l.Debit, l.Credit)))) return Error.Validation("The journal does not balance.");
        e.Status = JournalStatus.Posted; e.PostedAt = _clock.UtcNow; e.PostedBy = _user.UserId;
        await _db.SaveChangesAsync(ct);
        return (await GetAsync(e.Id, ct))!;
    }

    public async Task<Result> DeleteDraftAsync(Guid id, CancellationToken ct)
    {
        var e = await _db.Journals.FirstOrDefaultAsync(j => j.Id == id && j.CompanyId == CompanyId, ct);
        if (e is null) return Result.Failure(Error.NotFound("Journal"));
        if (e.Status != JournalStatus.Draft) return Result.Failure(Error.Conflict("Posted journals are reversed, not deleted."));
        _db.Journals.Remove(e);
        await _db.SaveChangesAsync(ct);
        return Result.Success();
    }

    /// <summary>Posts the mirror image of a journal (on the given date, default today) and marks the original reversed.</summary>
    public async Task<Result<JournalDto>> ReverseAsync(Guid id, ReverseRequest r, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(r.Reason)) return Error.Validation("Say why it is reversed.");
        var e = await _db.Journals.Include(j => j.Lines).FirstOrDefaultAsync(j => j.Id == id && j.CompanyId == CompanyId, ct);
        if (e is null) return Error.NotFound("Journal");
        if (e.Status != JournalStatus.Posted) return Error.Conflict(e.Status == JournalStatus.Draft ? "Delete a draft instead." : $"{e.Number} is already reversed.");
        if (e.ReversalOfId is not null) return Error.Conflict("A reversal cannot be reversed; post a new journal.");
        if (e.Source is "Bill" or "BillPayment" or "PettyCash") return Error.Conflict("Void the bill or voucher it came from instead.");
        var date = r.Date ?? Today;
        if (await IsLockedAsync(date, ct)) return Error.Conflict($"{date:MMMM yyyy} is locked.");
        var rev = new JournalEntry
        {
            CompanyId = e.CompanyId, BranchId = e.BranchId, Number = await _numbers.NextAsync(e.BranchId, "JV", "JV", ct), Date = date, Source = "Reversal", SourceKey = e.Id.ToString(),
            Description = Cut($"Reversal of {e.Number}: {r.Reason.Trim()}", 256)!, Reference = e.Number, Status = JournalStatus.Posted, Total = e.Total, ReversalOfId = e.Id,
            CreatedAt = _clock.UtcNow, CreatedBy = _user.UserId, PostedAt = _clock.UtcNow, PostedBy = _user.UserId
        };
        foreach (var l in e.Lines)
            rev.Lines.Add(new JournalLine { Entry = rev, EntryId = rev.Id, AccountId = l.AccountId, Debit = l.Credit, Credit = l.Debit, Description = l.Description, OutletId = l.OutletId,
                PartyType = l.PartyType, PartyId = l.PartyId, PartyName = l.PartyName, CostCentreId = l.CostCentreId, SortOrder = l.SortOrder });
        _db.Journals.Add(rev);
        e.Status = JournalStatus.Reversed; e.ReversedById = rev.Id;
        await _db.SaveChangesAsync(ct);
        return (await GetAsync(rev.Id, ct))!;
    }

    /// <summary>
    /// Takes back an automatic journal (mirror lines, Source "Reversal", idempotent by the original) dated <paramref name="date"/> or the first
    /// open period after it. Used when the document behind it changed after it was posted.
    /// </summary>
    internal async Task<Guid?> ReverseSystemAsync(Guid journalId, DateOnly date, string reason, CancellationToken ct)
    {
        var e = await _db.Journals.Include(j => j.Lines).FirstOrDefaultAsync(j => j.Id == journalId, ct);
        if (e is null || e.Status != JournalStatus.Posted || e.ReversalOfId is not null) return e?.ReversedById;
        var when = AccountingMath.EffectiveDate(date, await LockedAsync(e.CompanyId, ct));
        var rev = new JournalEntry
        {
            CompanyId = e.CompanyId, BranchId = e.BranchId, Number = await _numbers.NextAsync(e.BranchId, "JV", "JV", ct), Date = when, OriginalDate = when != date ? date : null,
            Source = "Reversal", SourceKey = e.Id.ToString(), Description = Cut($"Reversal of {e.Number}: {reason}", 256)!, Reference = e.Number, Status = JournalStatus.Posted,
            Total = e.Total, ReversalOfId = e.Id, CreatedAt = _clock.UtcNow, CreatedBy = _user.UserId, PostedAt = _clock.UtcNow, PostedBy = _user.UserId
        };
        foreach (var l in e.Lines)
            rev.Lines.Add(new JournalLine { Entry = rev, EntryId = rev.Id, AccountId = l.AccountId, Debit = l.Credit, Credit = l.Debit, Description = l.Description, OutletId = l.OutletId,
                PartyType = l.PartyType, PartyId = l.PartyId, PartyName = l.PartyName, CostCentreId = l.CostCentreId, SortOrder = l.SortOrder });
        _db.Journals.Add(rev);
        e.Status = JournalStatus.Reversed; e.ReversedById = rev.Id;
        await _db.SaveChangesAsync(ct);
        return rev.Id;
    }

    // ================= reads =================

    public async Task<JournalDto?> GetAsync(Guid id, CancellationToken ct)
    {
        var e = await _db.Journals.AsNoTracking().Include(j => j.Lines).FirstOrDefaultAsync(j => j.Id == id && j.CompanyId == CompanyId, ct);
        if (e is null) return null;
        var ids = e.Lines.Select(l => l.AccountId).Distinct().ToList();
        var accounts = await _db.Accounts.AsNoTracking().Where(a => ids.Contains(a.Id)).ToDictionaryAsync(a => a.Id, ct);
        var names = await _users.GetNamesAsync(new[] { e.CreatedBy, e.PostedBy }.Where(x => x != null).Select(x => x!.Value).Distinct(), ct);
        return new JournalDto(e.Id, e.Number, e.Date, e.OriginalDate, e.Source, e.SourceKey, e.Description, e.Reference, e.Status, e.Total, e.CreatedAt,
            e.CreatedBy is { } c ? names.GetValueOrDefault(c) : "System", e.PostedAt, e.PostedBy is { } p ? names.GetValueOrDefault(p) : e.PostedAt is null ? null : "System",
            e.ReversalOfId, e.ReversedById,
            e.Lines.OrderBy(l => l.SortOrder).Select(l => new JournalLineDto(l.Id, l.AccountId, accounts.GetValueOrDefault(l.AccountId)?.Code ?? "?", accounts.GetValueOrDefault(l.AccountId)?.Name ?? "?",
                l.Debit, l.Credit, l.Description, l.OutletId, l.PartyType, l.PartyId, l.PartyName, l.BankLineId != null, l.CostCentreId)).ToList());
    }

    public async Task<Paged<JournalSummaryDto>> ListAsync(DateOnly? from, DateOnly? to, string? source, JournalStatus? status, string? search, int page, int pageSize, CancellationToken ct)
    {
        var q = _db.Journals.AsNoTracking().Where(j => j.CompanyId == CompanyId);
        if (from is not null) q = q.Where(j => j.Date >= from);
        if (to is not null) q = q.Where(j => j.Date <= to);
        if (!string.IsNullOrWhiteSpace(source)) q = q.Where(j => j.Source == source);
        if (status is not null) q = q.Where(j => j.Status == status);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = $"%{search.Trim()}%";
            q = q.Where(j => EF.Functions.ILike(j.Number, s) || EF.Functions.ILike(j.Description, s) || (j.Reference != null && EF.Functions.ILike(j.Reference, s)));
        }
        pageSize = Math.Clamp(pageSize, 1, 200); page = Math.Max(1, page);
        var total = await q.CountAsync(ct);
        var items = await q.OrderByDescending(j => j.Date).ThenByDescending(j => j.CreatedAt).Skip((page - 1) * pageSize).Take(pageSize)
            .Select(j => new JournalSummaryDto(j.Id, j.Number, j.Date, j.Source, j.Description, j.Reference, j.Status, j.Total, j.CreatedAt)).ToListAsync(ct);
        return new Paged<JournalSummaryDto>(items, total, page, pageSize);
    }

    // ================= periods =================

    public async Task<IReadOnlyList<PeriodDto>> PeriodsAsync(CancellationToken ct)
    {
        var saved = await _db.Periods.AsNoTracking().Where(p => p.CompanyId == CompanyId).ToListAsync(ct);
        var counts = (await _db.Journals.AsNoTracking().Where(j => j.CompanyId == CompanyId && j.Status != JournalStatus.Draft).GroupBy(j => new { j.Date.Year, j.Date.Month })
            .Select(g => new { g.Key.Year, g.Key.Month, N = g.Count() }).ToListAsync(ct)).ToDictionary(x => (x.Year, x.Month), x => x.N);
        var names = await _users.GetNamesAsync(saved.Where(p => p.LockedBy != null).Select(p => p.LockedBy!.Value).Distinct(), ct);
        var first = counts.Keys.Concat(saved.Select(p => (p.Year, p.Month))).DefaultIfEmpty((Today.Year, Today.Month)).Min();
        var list = new List<PeriodDto>();
        for (var d = new DateOnly(first.Item1, first.Item2, 1); d <= new DateOnly(Today.Year, Today.Month, 1).AddMonths(2); d = d.AddMonths(1))
        {
            var p = saved.FirstOrDefault(x => x.Year == d.Year && x.Month == d.Month);
            list.Add(new PeriodDto(d.Year, d.Month, p?.Status ?? PeriodStatus.Open, p?.LockedAt, p?.LockedBy is { } u ? names.GetValueOrDefault(u) : null, p?.Note, counts.GetValueOrDefault((d.Year, d.Month))));
        }
        return list.OrderByDescending(p => p.Year).ThenByDescending(p => p.Month).ToList();
    }

    public async Task<Result<PeriodDto>> SetLockAsync(int year, int month, LockPeriodRequest r, CancellationToken ct)
    {
        if (month is < 1 or > 12) return Error.Validation("Month must be 1–12.");
        if (!r.Locked && string.IsNullOrWhiteSpace(r.Note)) return Error.Validation("Say why the period is reopened.");
        var p = await _db.Periods.FirstOrDefaultAsync(x => x.CompanyId == CompanyId && x.Year == year && x.Month == month, ct);
        if (p is null) { p = new FiscalPeriod { CompanyId = CompanyId, Year = year, Month = month }; _db.Periods.Add(p); }
        if (r.Locked)
        {
            if (await _db.Journals.AnyAsync(j => j.CompanyId == CompanyId && j.Status == JournalStatus.Draft && j.Date.Year == year && j.Date.Month == month, ct))
                return Error.Conflict("Post or delete the draft journals in this month first.");
            p.Status = PeriodStatus.Locked; p.LockedAt = _clock.UtcNow; p.LockedBy = _user.UserId; p.Note = r.Note?.Trim();
        }
        else { p.Status = PeriodStatus.Open; p.Note = $"Reopened: {r.Note!.Trim()}"; }
        await _db.SaveChangesAsync(ct);
        return (await PeriodsAsync(ct)).First(x => x.Year == year && x.Month == month);
    }
}
