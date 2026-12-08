using Microsoft.EntityFrameworkCore;
using Osampim.Modules.Accounting.Contracts;
using Osampim.Modules.Accounting.Domain;
using Osampim.Modules.Accounting.Dtos;
using Osampim.Modules.Accounting.Persistence;
using Osampim.Modules.Organisation.Contracts;
using Osampim.Shared.Abstractions;
using Osampim.Shared.Results;

namespace Osampim.Modules.Accounting.Services;

/// <summary>Petty cash (imprest vouchers approved then posted, top-ups) and bank reconciliation (statement import, matching, adjustments, sign-off).</summary>
public sealed class TreasuryService
{
    private readonly AccountingDbContext _db;
    private readonly LedgerService _ledger;
    private readonly ICurrentUser _user;
    private readonly IClock _clock;
    private readonly INumberSequences _numbers;
    private readonly IUserDirectory _users;

    public TreasuryService(AccountingDbContext db, LedgerService ledger, ICurrentUser user, IClock clock, INumberSequences numbers, IUserDirectory users)
    {
        _db = db; _ledger = ledger; _user = user; _clock = clock; _numbers = numbers; _users = users;
    }

    private Guid CompanyId => _ledger.CompanyId;
    private IQueryable<JournalLine> Posted() => _db.JournalLines.AsNoTracking().Where(l => l.Entry.CompanyId == CompanyId && l.Entry.Status != JournalStatus.Draft);

    private async Task<decimal> BalanceAsync(Guid accountId, DateOnly? upTo, CancellationToken ct)
    {
        var q = Posted().Where(l => l.AccountId == accountId);
        if (upTo is not null) q = q.Where(l => l.Entry.Date <= upTo);
        return AccountingMath.R2((await q.SumAsync(l => (decimal?)l.Debit, ct) ?? 0m) - (await q.SumAsync(l => (decimal?)l.Credit, ct) ?? 0m));
    }

    // ================= petty cash =================

    public async Task<IReadOnlyList<FundDto>> FundsAsync(CancellationToken ct)
    {
        var funds = await _db.Accounts.AsNoTracking().Where(a => a.CompanyId == CompanyId && a.SubType == AccountSubType.PettyCash && a.IsActive && !a.IsGroup).OrderBy(a => a.Code).ToListAsync(ct);
        var pending = await _db.Vouchers.AsNoTracking().Where(v => v.CompanyId == CompanyId && v.Status == VoucherStatus.Pending)
            .GroupBy(v => v.FundAccountId).Select(g => new { g.Key, Sum = g.Sum(v => v.Amount), N = g.Count() }).ToDictionaryAsync(x => x.Key, ct);
        var list = new List<FundDto>();
        foreach (var f in funds)
            list.Add(new FundDto(f.Id, f.Code, f.Name, await BalanceAsync(f.Id, null, ct), pending.GetValueOrDefault(f.Id)?.Sum ?? 0, pending.GetValueOrDefault(f.Id)?.N ?? 0));
        return list;
    }

    public async Task<IReadOnlyList<VoucherDto>> VouchersAsync(Guid? fundId, VoucherStatus? status, CancellationToken ct)
    {
        var q = _db.Vouchers.AsNoTracking().Where(v => v.CompanyId == CompanyId);
        if (fundId is not null) q = q.Where(v => v.FundAccountId == fundId);
        if (status is not null) q = q.Where(v => v.Status == status);
        var list = await q.OrderByDescending(v => v.RequestedAt).Take(300).ToListAsync(ct);
        var ids = list.SelectMany(v => new[] { v.FundAccountId, v.ExpenseAccountId }).Distinct().ToList();
        var acc = await _db.Accounts.AsNoTracking().Where(a => ids.Contains(a.Id)).ToDictionaryAsync(a => a.Id, ct);
        var names = await _users.GetNamesAsync(list.SelectMany(v => new[] { v.RequestedBy, v.DecidedBy }).Where(x => x != null).Select(x => x!.Value).Distinct(), ct);
        return list.Select(v => new VoucherDto(v.Id, v.Number, v.FundAccountId, acc.GetValueOrDefault(v.FundAccountId)?.Name ?? "?", v.Date, v.Payee, v.Description, v.ExpenseAccountId,
            acc.TryGetValue(v.ExpenseAccountId, out var e) ? $"{e.Code} {e.Name}" : "?", v.Amount, v.ReceiptRef, v.Status,
            v.RequestedBy is { } r ? names.GetValueOrDefault(r) : null, v.DecidedBy is { } d ? names.GetValueOrDefault(d) : null, v.RejectReason, v.JournalId)).ToList();
    }

    public async Task<Result<VoucherDto>> CreateVoucherAsync(CreateVoucherRequest r, CancellationToken ct)
    {
        if (await _db.Vouchers.AnyAsync(v => v.Id == r.Id, ct)) return (await VouchersAsync(null, null, ct)).First(v => v.Id == r.Id);
        if (r.Amount <= 0) return Error.Validation("Enter the amount spent.");
        if (string.IsNullOrWhiteSpace(r.Payee) || string.IsNullOrWhiteSpace(r.Description)) return Error.Validation("Who was paid, and for what?");
        var fund = await _db.Accounts.AsNoTracking().FirstOrDefaultAsync(a => a.Id == r.FundAccountId && a.CompanyId == CompanyId && a.SubType == AccountSubType.PettyCash, ct);
        if (fund is null) return Error.Validation("Choose a petty cash fund.");
        var exp = await _db.Accounts.AsNoTracking().FirstOrDefaultAsync(a => a.Id == r.ExpenseAccountId && a.CompanyId == CompanyId && !a.IsGroup && a.IsActive, ct);
        if (exp is null || exp.Type != AccountType.Expense && exp.Type != AccountType.Asset) return Error.Validation("Charge it to an expense (or prepayment) account.");
        var branch = await _ledger.BranchAsync(ct);
        var v = new PettyCashVoucher(r.Id)
        {
            CompanyId = CompanyId, BranchId = branch, Number = await _numbers.NextAsync(branch, "PCV", "PCV", ct), FundAccountId = fund.Id, Date = r.Date ?? _ledger.Today,
            Payee = r.Payee.Trim(), Description = r.Description.Trim(), ExpenseAccountId = exp.Id, Amount = AccountingMath.R2(r.Amount), ReceiptRef = r.ReceiptRef?.Trim(),
            RequestedAt = _clock.UtcNow, RequestedBy = _user.UserId
        };
        _db.Vouchers.Add(v);
        await _db.SaveChangesAsync(ct);
        return (await VouchersAsync(null, null, ct)).First(x => x.Id == v.Id);
    }

    /// <summary>Approval posts the voucher (expense against the fund); the fund cannot go below zero. The requester cannot approve their own.</summary>
    public async Task<Result<VoucherDto>> DecideAsync(Guid id, DecideVoucherRequest r, CancellationToken ct)
    {
        var v = await _db.Vouchers.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == CompanyId, ct);
        if (v is null) return Error.NotFound("Voucher");
        if (v.Status != VoucherStatus.Pending) return Error.Conflict($"{v.Number} is already {v.Status.ToString().ToLowerInvariant()}.");
        if (v.RequestedBy == _user.UserId) return Error.Forbidden("Someone else must approve your own voucher.");
        if (!r.Approve)
        {
            if (string.IsNullOrWhiteSpace(r.Reason)) return Error.Validation("Say why it is rejected.");
            v.Status = VoucherStatus.Rejected; v.RejectReason = r.Reason.Trim();
        }
        else
        {
            if (await _ledger.IsLockedAsync(v.Date, ct)) return Error.Conflict($"{v.Date:MMMM yyyy} is locked.");
            var balance = await BalanceAsync(v.FundAccountId, null, ct);
            if (v.Amount > balance + 0.004m) return Error.Conflict($"The fund holds only {balance:N2}. Top it up first.");
            v.JournalId = await _ledger.PostAsync(new JournalPostRequest(CompanyId, v.BranchId, v.Date, "PettyCash", v.Id.ToString(), $"{v.Number} · {v.Payee} · {v.Description}", new[]
            {
                new JournalPostLine(null, v.ExpenseAccountId, v.Amount, 0, v.Description),
                new JournalPostLine(null, v.FundAccountId, 0, v.Amount, v.Payee),
            }, v.ReceiptRef), ct);
            v.Status = VoucherStatus.Approved;
        }
        v.DecidedAt = _clock.UtcNow; v.DecidedBy = _user.UserId;
        await _db.SaveChangesAsync(ct);
        return (await VouchersAsync(null, null, ct)).First(x => x.Id == v.Id);
    }

    public async Task<Result<FundDto>> TopUpAsync(TopUpRequest r, CancellationToken ct)
    {
        if (r.Amount <= 0) return Error.Validation("Enter the amount.");
        var accounts = await _db.Accounts.AsNoTracking().Where(a => a.CompanyId == CompanyId && (a.Id == r.FundAccountId || a.Id == r.FromAccountId)).ToDictionaryAsync(a => a.Id, ct);
        if (!accounts.TryGetValue(r.FundAccountId, out var fund) || fund.SubType != AccountSubType.PettyCash) return Error.Validation("Choose a petty cash fund.");
        if (!accounts.TryGetValue(r.FromAccountId, out var from) || from.SubType is not (AccountSubType.Bank or AccountSubType.Cash or AccountSubType.MobileMoney)) return Error.Validation("Top up from cash, bank or mobile money.");
        var date = r.Date ?? _ledger.Today;
        if (await _ledger.IsLockedAsync(date, ct)) return Error.Conflict($"{date:MMMM yyyy} is locked.");
        await _ledger.PostAsync(new JournalPostRequest(CompanyId, await _ledger.BranchAsync(ct), date, "PettyCashTopUp", r.Id.ToString(), $"Top-up of {fund.Name} from {from.Name}", new[]
        {
            new JournalPostLine(null, fund.Id, AccountingMath.R2(r.Amount), 0, "Top-up"),
            new JournalPostLine(null, from.Id, 0, AccountingMath.R2(r.Amount), fund.Name),
        }, r.Reference), ct);
        return (await FundsAsync(ct)).First(f => f.AccountId == fund.Id);
    }

    // ================= bank reconciliation =================

    private async Task<Account?> BankAccountAsync(Guid id, CancellationToken ct) =>
        await _db.Accounts.AsNoTracking().FirstOrDefaultAsync(a => a.Id == id && a.CompanyId == CompanyId && !a.IsGroup && a.SubType != AccountSubType.None, ct);

    public async Task<Result<BankWorkspaceDto>> WorkspaceAsync(Guid accountId, CancellationToken ct)
    {
        var account = await BankAccountAsync(accountId, ct);
        if (account is null) return Error.NotFound("Bank account");
        var statement = await _db.StatementLines.AsNoTracking().Where(s => s.AccountId == accountId && s.ReconciliationId == null).OrderBy(s => s.Date).ToListAsync(ct);
        var reconciledLineIds = await _db.StatementLines.AsNoTracking().Where(s => s.AccountId == accountId && s.ReconciliationId != null).Select(s => s.Id).ToListAsync(ct);
        var book = await Posted().Where(l => l.AccountId == accountId && (l.BankLineId == null || !reconciledLineIds.Contains(l.BankLineId.Value)))
            .OrderBy(l => l.Entry.Date).Select(l => new BookLineDto(l.Id, l.EntryId, l.Entry.Number, l.Entry.Date, l.Description ?? l.Entry.Description, l.Debit - l.Credit, l.BankLineId)).Take(2000).ToListAsync(ct);
        var last = await _db.Reconciliations.AsNoTracking().Where(r => r.AccountId == accountId).OrderByDescending(r => r.StatementDate).FirstOrDefaultAsync(ct);
        return new BankWorkspaceDto(account.Id, $"{account.Code} {account.Name}", await BalanceAsync(accountId, null, ct),
            statement.Select(s => new StatementLineDto(s.Id, s.Date, s.Description, s.Reference, s.Amount, s.Matched, book.Where(b => b.BankLineId == s.Id).Select(b => b.Id).ToList())).ToList(),
            book, last?.StatementDate, last?.StatementBalance);
    }

    public async Task<Result<int>> ImportAsync(Guid accountId, ImportStatementRequest r, CancellationToken ct)
    {
        if (await BankAccountAsync(accountId, ct) is null) return Error.NotFound("Bank account");
        if (r.Lines.Count == 0) return Error.Validation("No statement lines.");
        if (r.Lines.Any(l => l.Amount == 0 || string.IsNullOrWhiteSpace(l.Description))) return Error.Validation("Every line needs a description and a non-zero amount.");
        // Lines already imported (same date, amount, description and reference) are skipped, so a statement can be pasted twice.
        var existing = (await _db.StatementLines.AsNoTracking().Where(s => s.AccountId == accountId).Select(s => new { s.Date, s.Amount, s.Description, s.Reference }).ToListAsync(ct))
            .Select(s => (s.Date, s.Amount, s.Description, s.Reference ?? "")).ToHashSet();
        var added = 0;
        foreach (var l in r.Lines)
        {
            var key = (l.Date, AccountingMath.R2(l.Amount), l.Description.Trim(), l.Reference?.Trim() ?? "");
            if (!existing.Add(key)) continue;
            _db.StatementLines.Add(new BankStatementLine { CompanyId = CompanyId, AccountId = accountId, Date = l.Date, Description = key.Item3.Length > 256 ? key.Item3[..256] : key.Item3,
                Reference = l.Reference?.Trim(), Amount = key.Item2, ImportedAt = _clock.UtcNow, ImportedBy = _user.UserId });
            added++;
        }
        await _db.SaveChangesAsync(ct);
        return added;
    }

    public async Task<Result<BankWorkspaceDto>> MatchAsync(Guid accountId, MatchRequest r, CancellationToken ct)
    {
        var s = await _db.StatementLines.FirstOrDefaultAsync(x => x.Id == r.StatementLineId && x.AccountId == accountId && x.CompanyId == CompanyId, ct);
        if (s is null) return Error.NotFound("Statement line");
        if (s.ReconciliationId is not null) return Error.Conflict("That line is in a finished reconciliation.");
        if (s.Matched) return Error.Conflict("That line is already matched; unmatch it first.");
        var lines = await _db.JournalLines.Include(l => l.Entry).Where(l => r.BookLineIds.Contains(l.Id) && l.AccountId == accountId && l.Entry.Status != JournalStatus.Draft).ToListAsync(ct);
        if (lines.Count != r.BookLineIds.Distinct().Count()) return Error.Validation("Pick book lines on this account.");
        if (lines.Any(l => l.BankLineId != null)) return Error.Conflict("A book line is already matched.");
        if (AccountingMath.R2(lines.Sum(l => l.Debit - l.Credit)) != s.Amount) return Error.Validation($"The book lines add up to {lines.Sum(l => l.Debit - l.Credit):N2}, not {s.Amount:N2}.");
        foreach (var l in lines) l.BankLineId = s.Id;
        s.Matched = true;
        await _db.SaveChangesAsync(ct);
        return await WorkspaceAsync(accountId, ct);
    }

    public async Task<Result<BankWorkspaceDto>> UnmatchAsync(Guid accountId, Guid statementLineId, CancellationToken ct)
    {
        var s = await _db.StatementLines.FirstOrDefaultAsync(x => x.Id == statementLineId && x.AccountId == accountId && x.CompanyId == CompanyId, ct);
        if (s is null) return Error.NotFound("Statement line");
        if (s.ReconciliationId is not null) return Error.Conflict("That line is in a finished reconciliation.");
        foreach (var l in await _db.JournalLines.Where(l => l.BankLineId == s.Id).ToListAsync(ct)) l.BankLineId = null;
        s.Matched = false;
        await _db.SaveChangesAsync(ct);
        return await WorkspaceAsync(accountId, ct);
    }

    public async Task<Result<int>> AutoMatchAsync(Guid accountId, CancellationToken ct)
    {
        var ws = await WorkspaceAsync(accountId, ct);
        if (ws.IsFailure) return ws.Error;
        var pairs = AccountingMath.AutoMatch(ws.Value.Statement.Where(s => !s.Matched).Select(s => new AccountingMath.BankItem(s.Id, s.Date, s.Amount)).ToList(),
            ws.Value.Book.Where(b => b.BankLineId == null).Select(b => new AccountingMath.BankItem(b.Id, b.Date, b.Amount)).ToList());
        if (pairs.Count == 0) return 0;
        var sIds = pairs.Select(p => p.StatementId).ToList(); var bIds = pairs.Select(p => p.BookId).ToList();
        var statement = await _db.StatementLines.Where(s => sIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id, ct);
        var book = await _db.JournalLines.Where(l => bIds.Contains(l.Id)).ToDictionaryAsync(l => l.Id, ct);
        foreach (var (sid, bid) in pairs) { statement[sid].Matched = true; book[bid].BankLineId = sid; }
        await _db.SaveChangesAsync(ct);
        return pairs.Count;
    }

    /// <summary>A statement line with nothing in the books (bank charges, interest, MoMo fees): post it against an account and match it.</summary>
    public async Task<Result<BankWorkspaceDto>> PostStatementLineAsync(Guid accountId, Guid statementLineId, PostStatementLineRequest r, CancellationToken ct)
    {
        var s = await _db.StatementLines.FirstOrDefaultAsync(x => x.Id == statementLineId && x.AccountId == accountId && x.CompanyId == CompanyId, ct);
        if (s is null) return Error.NotFound("Statement line");
        if (s.Matched) return Error.Conflict("That line is already matched.");
        var counter = await _db.Accounts.AsNoTracking().FirstOrDefaultAsync(a => a.Id == r.CounterAccountId && a.CompanyId == CompanyId && !a.IsGroup && a.IsActive, ct);
        if (counter is null || counter.Id == accountId) return Error.Validation("Choose the other account (e.g. bank charges).");
        if (await _ledger.IsLockedAsync(s.Date, ct)) return Error.Conflict($"{s.Date:MMMM yyyy} is locked; post it in an open month by hand.");
        var amount = Math.Abs(s.Amount);
        var desc = string.IsNullOrWhiteSpace(r.Description) ? s.Description : r.Description.Trim();
        var jid = await _ledger.PostAsync(new JournalPostRequest(CompanyId, await _ledger.BranchAsync(ct), s.Date, "Bank", s.Id.ToString(), desc, new[]
        {
            new JournalPostLine(null, accountId, s.Amount > 0 ? amount : 0, s.Amount < 0 ? amount : 0, desc),
            new JournalPostLine(null, counter.Id, s.Amount < 0 ? amount : 0, s.Amount > 0 ? amount : 0, desc),
        }, s.Reference), ct);
        var line = await _db.JournalLines.FirstAsync(l => l.EntryId == jid && l.AccountId == accountId, ct);
        line.BankLineId = s.Id; s.Matched = true;
        await _db.SaveChangesAsync(ct);
        return await WorkspaceAsync(accountId, ct);
    }

    /// <summary>
    /// Signs off the statement: book balance at the statement date, adjusted for book lines the bank has not shown yet, must equal the statement balance.
    /// Matched lines up to that date are locked into the reconciliation.
    /// </summary>
    public async Task<Result<ReconciliationDto>> ReconcileAsync(Guid accountId, ReconcileRequest r, CancellationToken ct)
    {
        if (await BankAccountAsync(accountId, ct) is null) return Error.NotFound("Bank account");
        var last = await _db.Reconciliations.AsNoTracking().Where(x => x.AccountId == accountId).OrderByDescending(x => x.StatementDate).FirstOrDefaultAsync(ct);
        if (last is not null && r.StatementDate <= last.StatementDate) return Error.Conflict($"Already reconciled to {last.StatementDate:d MMM yyyy}.");
        if (await _db.StatementLines.AnyAsync(s => s.AccountId == accountId && s.ReconciliationId == null && !s.Matched && s.Date <= r.StatementDate, ct))
            return Error.Conflict("Some statement lines up to that date are not matched. Match them or post them first.");
        var book = await BalanceAsync(accountId, r.StatementDate, ct);
        // Cleared: book lines matched to a statement line dated on or before the statement date. Everything else in the books up to that date is outstanding.
        var cleared = (await _db.StatementLines.AsNoTracking().Where(x => x.AccountId == accountId && x.Matched && x.Date <= r.StatementDate).Select(x => x.Id).ToListAsync(ct)).ToHashSet();
        var bookLines = await Posted().Where(l => l.AccountId == accountId && l.Entry.Date <= r.StatementDate).Select(l => new { l.BankLineId, Amount = l.Debit - l.Credit }).ToListAsync(ct);
        var outstanding = bookLines.Where(l => l.BankLineId is null || !cleared.Contains(l.BankLineId.Value)).Select(l => l.Amount).ToList();
        var uncredited = outstanding.Where(x => x > 0).Sum();     // receipts in the books, not yet on the statement
        var unpresented = -outstanding.Where(x => x < 0).Sum();   // payments in the books, not yet through the bank
        var expected = AccountingMath.R2(book - uncredited + unpresented);
        if (expected != AccountingMath.R2(r.StatementBalance))
            return Error.Conflict($"Books {book:N2} − uncredited receipts {uncredited:N2} + unpresented payments {unpresented:N2} = {expected:N2}, but the statement says {r.StatementBalance:N2}. Difference {r.StatementBalance - expected:N2}.");
        var rec = new BankReconciliation { CompanyId = CompanyId, AccountId = accountId, StatementDate = r.StatementDate, StatementBalance = AccountingMath.R2(r.StatementBalance), BookBalance = book,
            UnpresentedPayments = unpresented, UncreditedReceipts = uncredited, CompletedAt = _clock.UtcNow, CompletedBy = _user.UserId };
        _db.Reconciliations.Add(rec);
        foreach (var s in await _db.StatementLines.Where(s => s.AccountId == accountId && s.ReconciliationId == null && s.Matched && s.Date <= r.StatementDate).ToListAsync(ct)) s.ReconciliationId = rec.Id;
        await _db.SaveChangesAsync(ct);
        return (await ReconciliationsAsync(accountId, ct)).First(x => x.Id == rec.Id);
    }

    public async Task<IReadOnlyList<ReconciliationDto>> ReconciliationsAsync(Guid accountId, CancellationToken ct)
    {
        var list = await _db.Reconciliations.AsNoTracking().Where(r => r.AccountId == accountId && r.CompanyId == CompanyId).OrderByDescending(r => r.StatementDate).ToListAsync(ct);
        var names = await _users.GetNamesAsync(list.Where(r => r.CompletedBy != null).Select(r => r.CompletedBy!.Value).Distinct(), ct);
        return list.Select(r => new ReconciliationDto(r.Id, r.StatementDate, r.StatementBalance, r.BookBalance, r.UnpresentedPayments, r.UncreditedReceipts, r.CompletedAt,
            r.CompletedBy is { } u ? names.GetValueOrDefault(u) : null)).ToList();
    }
}
