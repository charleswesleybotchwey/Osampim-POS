using Microsoft.EntityFrameworkCore;
using Osampim.Modules.Organisation.Contracts;
using Osampim.Modules.Sales.Domain;
using Osampim.Modules.Sales.Dtos;
using Osampim.Modules.Sales.Events;
using Osampim.Modules.Sales.Persistence;
using Osampim.Shared.Abstractions;
using Osampim.Shared.Results;
using Osampim.Shared.Security;

namespace Osampim.Modules.Sales.Services;

public sealed class CashSessionService
{
    private readonly SalesDbContext _db;
    private readonly INumberSequences _numbers;
    private readonly ISettingsReader _settings;
    private readonly ITerminalDirectory _terminals;
    private readonly ICurrentUser _user;
    private readonly IClock _clock;
    private readonly IBranchDirectory _branches;

    public CashSessionService(SalesDbContext db, INumberSequences numbers, ISettingsReader settings, ITerminalDirectory terminals, ICurrentUser user, IClock clock, IBranchDirectory branches, IOutletScope scope)
    {
        _scope = scope;
        _db = db; _numbers = numbers; _settings = settings; _terminals = terminals; _user = user; _clock = clock; _branches = branches;
    }

    private readonly IOutletScope _scope;

    private Guid CompanyId => _user.CompanyId ?? throw new InvalidOperationException("No tenant in token.");

    /// <summary>The open session this user may take cash into: the terminal's open session, else the cashier's own open session.</summary>
    public async Task<CashSession?> FindOpenAsync(bool tracking, CancellationToken ct)
    {
        var q = _db.CashSessions.Include(s => s.Movements).Where(s => s.CompanyId == CompanyId && s.Status == CashSessionStatus.Open);
        if (!tracking) q = q.AsNoTracking();
        if (_user.TerminalId is not null)
        {
            var byTerminal = await q.FirstOrDefaultAsync(s => s.TerminalId == _user.TerminalId, ct);
            if (byTerminal is not null) return byTerminal;
        }
        return await q.FirstOrDefaultAsync(s => s.CashierId == _user.UserId && s.TerminalId == null, ct);
    }

    public async Task<bool> IsRequiredAsync(Guid branchId, CancellationToken ct) =>
        !string.Equals(await _settings.GetAsync(branchId, "pos.require_cash_session", ct), "false", StringComparison.OrdinalIgnoreCase);

    public async Task<Result<CashSessionDto>> OpenAsync(OpenCashSessionRequest req, CancellationToken ct)
    {
        if (req.OpeningFloat < 0) return Error.Validation("Opening float cannot be negative.");
        var existing = await _db.CashSessions.AsNoTracking().FirstOrDefaultAsync(s => s.Id == req.Id, ct);
        if (existing is not null) return ToDto(existing); // replay
        var open = await FindOpenAsync(false, ct);
        if (open is not null) return Error.Conflict($"Session {open.Number} is still open on this terminal. Close it first.");

        var outletId = req.OutletId ?? _user.OutletId;
        if (outletId is null && await _scope.RestrictedToAsync(ct) is { Count: 1 } single) outletId = single.First();
        if (outletId is null) return Error.Validation("An outlet is required.");
        if (await _scope.RestrictedToAsync(ct) is { } only && !only.Contains(outletId.Value)) return Error.Forbidden("You can open a drawer only in your own outlet.");
        var branchId = _user.BranchId ?? (_user.TerminalId is null ? null : (await _terminals.FindByIdAsync(_user.TerminalId.Value, ct))?.BranchId)
            ?? (await _branches.ListOutletsAsync(null, ct)).FirstOrDefault(o => o.OutletId == outletId)?.BranchId;
        if (branchId is null) return Error.Validation("No branch in session.");

        var session = new CashSession(req.Id)
        {
            CompanyId = CompanyId, BranchId = branchId.Value, OutletId = outletId.Value, TerminalId = _user.TerminalId,
            Number = await _numbers.NextAsync(branchId.Value, "CSH", "CSH", ct), CashierId = _user.UserId!.Value, CashierName = _user.Username ?? string.Empty,
            OpeningFloat = OrderCalculator.R2(req.OpeningFloat), OpenedAt = _clock.UtcNow, Notes = req.Notes
        };
        _db.CashSessions.Add(session);
        await _db.SaveChangesAsync(ct);
        return ToDto(session);
    }

    public async Task<Result<CashSessionDto>> AddMovementAsync(Guid sessionId, CashMovementRequest req, CancellationToken ct)
    {
        var session = await _db.CashSessions.Include(s => s.Movements).FirstOrDefaultAsync(s => s.Id == sessionId && s.CompanyId == CompanyId, ct);
        if (session is null) return Error.NotFound("Cash session");
        if (session.Status != CashSessionStatus.Open) return Error.Conflict("The session is closed.");
        if (session.Movements.Any(m => m.Id == req.Id)) return ToDto(session); // replay
        if (req.Amount <= 0) return Error.Validation("Amount must be positive.");
        if (string.IsNullOrWhiteSpace(req.Reason)) return Error.Validation("A reason is required.");
        if (req.Kind == CashMovementKind.PayOut && !_user.Has(Permissions.PosOpenDrawer)) return Error.Forbidden("You are not allowed to take cash out of the drawer.");
        session.Movements.Add(new CashMovement(req.Id) { CashSession = session, CashSessionId = session.Id, Kind = req.Kind, Amount = OrderCalculator.R2(req.Amount), Reason = req.Reason.Trim(), By = _user.UserId, At = _clock.UtcNow });
        await _db.SaveChangesAsync(ct);
        return ToDto(session);
    }

    public async Task<Result<CashSessionReportDto>> CloseAsync(Guid sessionId, CloseCashSessionRequest req, CancellationToken ct)
    {
        var session = await _db.CashSessions.Include(s => s.Movements).FirstOrDefaultAsync(s => s.Id == sessionId && s.CompanyId == CompanyId, ct);
        if (session is null) return Error.NotFound("Cash session");
        if (session.Status == CashSessionStatus.Closed) return await ReportAsync(sessionId, ct); // replay
        if (session.CashierId != _user.UserId && !_user.Has(Permissions.CashSessionViewAll)) return Error.Forbidden("Only the cashier or a supervisor can close this session.");
        if (req.CountedCash < 0) return Error.Validation("Counted cash cannot be negative.");

        var totals = await ComputeTotalsAsync(session, ct);
        session.CashSales = totals.cashSales; session.CashRefunds = totals.cashRefunds;
        session.PayIns = session.Movements.Where(m => m.Kind == CashMovementKind.PayIn).Sum(m => m.Amount);
        session.PayOuts = session.Movements.Where(m => m.Kind == CashMovementKind.PayOut).Sum(m => m.Amount);
        session.ExpectedCash = OrderCalculator.R2(session.OpeningFloat + session.CashSales - session.CashRefunds + session.PayIns - session.PayOuts);
        session.CountedCash = OrderCalculator.R2(req.CountedCash);
        session.Variance = OrderCalculator.R2(session.CountedCash.Value - session.ExpectedCash);

        var threshold = decimal.TryParse(await _settings.GetAsync(session.BranchId, "pos.cash_variance_alert", ct), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var t) ? t : 5m;
        if (Math.Abs(session.Variance) > threshold && string.IsNullOrWhiteSpace(req.VarianceReason))
            return Error.Validation($"Variance of {session.Variance:N2} exceeds {threshold:N2}; a reason is required.");
        session.VarianceReason = req.VarianceReason; session.Notes = req.Notes ?? session.Notes;
        session.Status = CashSessionStatus.Closed; session.ClosedAt = _clock.UtcNow; session.ClosedBy = _user.UserId;
        if (Math.Abs(session.Variance) > threshold) session.VarianceApprovedBy = _user.UserId;
        session.Raise(new CashSessionClosed(session.Id, session.CompanyId, session.BranchId, session.OutletId, session.Number, session.ExpectedCash, session.CountedCash.Value, session.Variance));
        await _db.SaveChangesAsync(ct);
        return await ReportAsync(sessionId, ct);
    }

    public async Task<Result<CashSessionReportDto>> ReportAsync(Guid sessionId, CancellationToken ct)
    {
        var session = await _db.CashSessions.AsNoTracking().Include(s => s.Movements).FirstOrDefaultAsync(s => s.Id == sessionId && s.CompanyId == CompanyId, ct);
        if (session is null) return Error.NotFound("Cash session");
        if (session.CashierId != _user.UserId && !_user.Has(Permissions.CashSessionViewAll)) return Error.Forbidden();

        var payments = await _db.Payments.AsNoTracking().Where(p => p.CashSessionId == sessionId).ToListAsync(ct);
        var orderIds = payments.Select(p => p.OrderId).Distinct().ToList();
        var orders = await _db.Orders.AsNoTracking().Include(o => o.Lines).Where(o => orderIds.Contains(o.Id)).ToListAsync(ct);
        var closedHere = orders.Where(o => o.Status == OrderStatus.Closed).ToList();
        var voids = await _db.Orders.AsNoTracking().Where(o => o.Status == OrderStatus.Void && o.OutletId == session.OutletId && o.ClosedAt >= session.OpenedAt && (session.ClosedAt == null || o.ClosedAt <= session.ClosedAt)
            && (session.TerminalId == null ? o.CashierId == session.CashierId || o.WaiterId == session.CashierId : o.TerminalId == session.TerminalId)).ToListAsync(ct);

        var sales = payments.Where(p => p.Status == PaymentStatus.Confirmed && p.RefundId == null && p.ReversalOfId == null);
        var byMethod = sales.GroupBy(p => p.Method).Select(g => new MethodTotalDto(g.Key, g.Count(), OrderCalculator.R2(g.Sum(p => p.Amount)))).OrderBy(m => m.Method).ToList();
        var refunds = payments.Where(p => p.RefundId != null).ToList();
        var reversals = payments.Where(p => p.ReversalOfId != null && p.RefundId == null).ToList();
        var totals = await ComputeTotalsAsync(session, ct);
        var expected = session.Status == CashSessionStatus.Closed ? session.ExpectedCash
            : OrderCalculator.R2(session.OpeningFloat + totals.cashSales - totals.cashRefunds + session.Movements.Where(m => m.Kind == CashMovementKind.PayIn).Sum(m => m.Amount) - session.Movements.Where(m => m.Kind == CashMovementKind.PayOut).Sum(m => m.Amount));

        return new CashSessionReportDto(ToDto(session), byMethod, closedHere.Count, OrderCalculator.R2(closedHere.Sum(o => o.Total)), OrderCalculator.R2(closedHere.Sum(o => o.DiscountAmount + o.Lines.Sum(l => l.DiscountAmount))),
            OrderCalculator.R2(closedHere.Sum(o => o.ServiceChargeAmount)), OrderCalculator.R2(closedHere.Sum(o => o.TaxTotal)),
            refunds.Count, OrderCalculator.R2(-refunds.Sum(p => p.Amount)), reversals.Count, OrderCalculator.R2(-reversals.Sum(p => p.Amount)), voids.Count, OrderCalculator.R2(voids.Sum(o => o.Total)),
            expected, session.CountedCash, session.Variance);
    }

    public async Task<PagedResult<CashSessionDto>> ListAsync(Guid? outletId, CashSessionStatus? status, DateTimeOffset? from, DateTimeOffset? to, PageRequest pr, CancellationToken ct)
    {
        var q = _db.CashSessions.AsNoTracking().Include(s => s.Movements).Where(s => s.CompanyId == CompanyId);
        if (!_user.Has(Permissions.CashSessionViewAll)) q = q.Where(s => s.CashierId == _user.UserId);
        if (outletId is not null) q = q.Where(s => s.OutletId == outletId);
        if (await _scope.RestrictedToAsync(ct) is { } only) { var mine = only.ToList(); q = q.Where(s => mine.Contains(s.OutletId)); }
        if (status is not null) q = q.Where(s => s.Status == status);
        if (from is not null) q = q.Where(s => s.OpenedAt >= from);
        if (to is not null) q = q.Where(s => s.OpenedAt <= to);
        var total = await q.LongCountAsync(ct);
        var items = await q.OrderByDescending(s => s.OpenedAt).Skip(pr.Skip).Take(pr.Take).ToListAsync(ct);
        return new PagedResult<CashSessionDto>(items.Select(ToDto).ToList(), pr.Page, pr.Take, total);
    }

    private async Task<(decimal cashSales, decimal cashRefunds)> ComputeTotalsAsync(CashSession session, CancellationToken ct)
    {
        var cash = await _db.Payments.AsNoTracking().Where(p => p.CashSessionId == session.Id && p.Method == PaymentMethod.Cash).ToListAsync(ct);
        // Reversed originals have status Reversed (excluded); the negative reversal rows are ledger entries and are not summed again.
        // Cash tips go into the drawer with the bill; paying them out to staff is a pay-out.
        var sales = cash.Where(p => p.Status == PaymentStatus.Confirmed && p.RefundId == null && p.ReversalOfId == null).Sum(p => p.Amount + p.Tip);
        var refunds = -cash.Where(p => p.RefundId != null).Sum(p => p.Amount);
        return (OrderCalculator.R2(sales), OrderCalculator.R2(refunds));
    }

    public static CashSessionDto ToDto(CashSession s) => new(s.Id, s.Number, s.BranchId, s.OutletId, s.TerminalId, s.CashierId, s.CashierName, s.Status, s.OpeningFloat, s.OpenedAt, s.ClosedAt, s.ClosedBy,
        s.CashSales, s.CashRefunds, s.PayIns, s.PayOuts, s.ExpectedCash, s.CountedCash, s.Variance, s.VarianceReason, s.Notes,
        s.Movements.OrderBy(m => m.At).Select(m => new CashMovementDto(m.Id, m.Kind, m.Amount, m.Reason, m.By, m.At)).ToList());
}
