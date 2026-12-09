using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Osampim.Modules.Accounting.Contracts;
using Osampim.Modules.Accounting.Domain;
using Osampim.Modules.Accounting.Persistence;
using Osampim.Modules.FrontDesk.Contracts;
using Osampim.Modules.Inventory.Contracts;
using Osampim.Modules.Organisation.Contracts;
using Osampim.Modules.Sales.Events;
using Osampim.Shared.Abstractions;
using Osampim.Shared.Domain;

namespace Osampim.Modules.Accounting.Services;

/// <summary>
/// Journals that write themselves: every closed bill, refund and drawer variance (as the events arrive), and on a timer the stock movements
/// (window by window) and each night-audited business date of the front office.
/// </summary>
public sealed class AutoPostService : IDomainEventHandler<OrderClosed>, IDomainEventHandler<OrderRefunded>, IDomainEventHandler<CashSessionClosed>, IDomainEventHandler<OrderPaymentReversed>
{
    private readonly AccountingDbContext _db;
    private readonly LedgerService _ledger;
    private readonly ISalesLedger _sales;
    private readonly IStockLedger _stock;
    private readonly IFrontOfficeLedger _frontOffice;
    private readonly IBranchDirectory _branches;
    private readonly ITaxDirectory _taxes;
    private readonly IClock _clock;
    private readonly AutoPostOptions _options;
    private readonly IOutletScope _outlets;
    private readonly ILogger<AutoPostService> _log;

    public AutoPostService(AccountingDbContext db, LedgerService ledger, ISalesLedger sales, IStockLedger stock, IFrontOfficeLedger frontOffice, IBranchDirectory branches,
        ITaxDirectory taxes, IClock clock, ILogger<AutoPostService> log, AutoPostOptions options, IOutletScope outlets)
    {
        _outlets = outlets; _db = db; _ledger = ledger; _sales = sales; _stock = stock; _frontOffice = frontOffice; _branches = branches; _taxes = taxes; _clock = clock; _log = log; _options = options;
    }

    private DateOnly LocalDate(DateTimeOffset at) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(at, _clock.TimeZone).DateTime);

    private async Task<bool> ReadyAsync(Guid companyId, CancellationToken ct) => await _db.Accounts.AsNoTracking().AnyAsync(a => a.CompanyId == companyId, ct);

    /// <summary>The bill's sales journals: the first under its id, later ones (after a payment was reversed on the closed bill) under id:…</summary>
    private Task<List<JournalEntry>> SalesJournalsAsync(Guid companyId, Guid orderId, CancellationToken ct)
    {
        var key = orderId.ToString();
        var prefix = key + ":";
        return _db.Journals.Where(j => j.CompanyId == companyId && j.Source == "Sales" && (j.SourceKey == key || j.SourceKey!.StartsWith(prefix))).ToListAsync(ct);
    }

    public async Task HandleAsync(OrderClosed e, CancellationToken ct)
    {
        if (!await ReadyAsync(e.CompanyId, ct)) return;
        var journals = await SalesJournalsAsync(e.CompanyId, e.OrderId, ct);
        if (journals.Any(j => j.Status == JournalStatus.Posted)) return;   // already in the ledger as it stands
        // First close: keyed by the bill. Closed again after a reversal took the earlier journal back: keyed by this closing.
        await PostSaleAsync(e.CompanyId, e.BranchId, e.OrderId, journals.Count == 0 ? e.OrderId.ToString() : $"{e.OrderId}:{e.ClosedAt.UtcTicks}", ct);
    }

    private async Task PostSaleAsync(Guid companyId, Guid branchId, Guid orderId, string key, CancellationToken ct)
    {
        var data = await _sales.OrderAsync(orderId, ct);
        if (data is null || data.Total == 0 && data.Payments.Count == 0) return;
        await _ledger.PostAsync(new JournalPostRequest(companyId, branchId, LocalDate(data.ClosedAt), "Sales", key, $"Sale {data.Number}",
            AccountingMath.ForVendor(AccountingMath.Sale(data), await _outlets.VendorForOutletAsync(data.OutletId, ct)), data.Number), ct);
    }

    /// <summary>
    /// A payment reversed after the bill was posted: the sales journal is taken back (dated today), and posted again from the bill as it now
    /// stands — at once if it is still fully paid, otherwise when it closes again.
    /// </summary>
    public async Task HandleAsync(OrderPaymentReversed e, CancellationToken ct)
    {
        if (!await ReadyAsync(e.CompanyId, ct)) return;
        foreach (var j in (await SalesJournalsAsync(e.CompanyId, e.OrderId, ct)).Where(j => j.Status == JournalStatus.Posted))
            await _ledger.ReverseSystemAsync(j.Id, LocalDate(_clock.UtcNow), $"payment reversed on {e.Number}", ct);
        if (e.StillClosed) await PostSaleAsync(e.CompanyId, e.BranchId, e.OrderId, $"{e.OrderId}:rev:{e.ReversalId}", ct);
    }

    public async Task HandleAsync(OrderRefunded e, CancellationToken ct)
    {
        if (!await ReadyAsync(e.CompanyId, ct)) return;
        var data = await _sales.RefundAsync(e.RefundId, ct);
        if (data is null || data.Amount == 0) return;
        await _ledger.PostAsync(new JournalPostRequest(e.CompanyId, e.BranchId, LocalDate(data.RefundedAt), "Refund", e.RefundId.ToString(), $"Refund {data.Number} on {data.OrderNumber}",
            AccountingMath.ForVendor(AccountingMath.Refund(data), await _outlets.VendorForOutletAsync(data.OutletId, ct)), data.Number), ct);
    }

    public async Task HandleAsync(CashSessionClosed e, CancellationToken ct)
    {
        if (e.Variance == 0 || !await ReadyAsync(e.CompanyId, ct)) return;
        await _ledger.PostAsync(new JournalPostRequest(e.CompanyId, e.BranchId, LocalDate(_clock.UtcNow), "CashSession", e.SessionId.ToString(),
            $"Drawer {e.Number}: {(e.Variance > 0 ? "over" : "short")} by {Math.Abs(e.Variance):N2}", AccountingMath.CashVariance(e.Variance, e.OutletId, e.Number), e.Number), ct);
    }

    /// <summary>Catches up stock and front-office journals for every branch. Safe to run at any time and repeatedly.</summary>
    public async Task<(int Journals, List<string> Notes)> RunAsync(CancellationToken ct)
    {
        var count = 0; var notes = new List<string>();
        foreach (var b in await _branches.ListAsync(ct))
        {
            if (!await ReadyAsync(b.CompanyId, ct)) continue;
            try { count += await StockAsync(b, notes, ct); }
            catch (Exception ex) { _log.LogError(ex, "Stock journal for {Branch} failed", b.Code); notes.Add($"{b.Code}: stock journal failed ({ex.Message})"); }
            try { count += await FrontOfficeAsync(b, notes, ct); }
            catch (Exception ex) { _log.LogError(ex, "Front-office journal for {Branch} failed", b.Code); notes.Add($"{b.Code}: front-office journal failed ({ex.Message})"); }
        }
        return (count, notes);
    }

    private async Task<AutoPostState> StateAsync(string key, Func<Task<DateTimeOffset?>> start, CancellationToken ct)
    {
        var s = await _db.AutoPostStates.FirstOrDefaultAsync(x => x.Key == key, ct);
        if (s is not null) return s;
        s = new AutoPostState { Key = key, Watermark = await start() ?? _clock.UtcNow };
        _db.AutoPostStates.Add(s);
        await _db.SaveChangesAsync(ct);
        return s;
    }

    /// <summary>Stock value moved, posted per local day up to a short lag ago (two minutes by default) (a later run picks up the rest of the day as its own window).</summary>
    private async Task<int> StockAsync(BranchInfo b, List<string> notes, CancellationToken ct)
    {
        var state = await StateAsync($"stock:{b.BranchId}", async () =>
        {
            var first = await _stock.FirstMovementAsync(b.CompanyId, b.BranchId, ct);
            if (first is null) return null;
            var local = TimeZoneInfo.ConvertTime(first.Value, _clock.TimeZone);
            return new DateTimeOffset(local.Date, local.Offset);   // start of that day
        }, ct);
        var end = _clock.UtcNow - _options.StockLag;
        var posted = 0;
        for (var i = 0; i < 400 && state.Watermark < end; i++)
        {
            var local = TimeZoneInfo.ConvertTime(state.Watermark, _clock.TimeZone);
            var nextDay = new DateTimeOffset(local.Date.AddDays(1), _clock.TimeZone.GetUtcOffset(local.Date.AddDays(1)));
            var to = nextDay < end ? nextDay : end;
            var values = await _stock.ValuesAsync(b.CompanyId, b.BranchId, state.Watermark, to, ct);
            var lines = AccountingMath.Stock(values.Select(v => new AccountingMath.StockValueByKindLite(v.Kind, v.Value)).ToList());
            if (lines.Count > 0)
            {
                await _ledger.PostAsync(new JournalPostRequest(b.CompanyId, b.BranchId, DateOnly.FromDateTime(local.Date), "Stock", $"{b.BranchId}:{state.Watermark.UtcTicks}",
                    $"Stock movements {local:d MMM yyyy}{(to < nextDay ? $" to {TimeZoneInfo.ConvertTime(to, _clock.TimeZone):HH:mm}" : "")}", lines), ct);
                posted++;
            }
            state.Watermark = to;
            await _db.SaveChangesAsync(ct);
        }
        if (posted > 0) notes.Add($"{b.Code}: {posted} stock journal{(posted == 1 ? "" : "s")}");
        return posted;
    }

    private async Task<int> FrontOfficeAsync(BranchInfo b, List<string> notes, CancellationToken ct)
    {
        var state = await StateAsync($"fo:{b.BranchId}", () => Task.FromResult<DateTimeOffset?>(null), ct);
        var audits = await _frontOffice.AuditsAsync(b.BranchId, state.LastDate, ct);
        if (audits.Count == 0) return 0;
        var taxes = (await _taxes.GetActiveAsync(b.CompanyId, ct)).Select(t => (t.Code, t.Rate)).ToList();
        var posted = 0;
        foreach (var day in audits)
        {
            var rows = await _frontOffice.DayAsync(day, ct);
            var lines = AccountingMath.FrontOffice(rows, taxes);
            if (lines.Count > 0)
            {
                await _ledger.PostAsync(new JournalPostRequest(b.CompanyId, b.BranchId, day.BusinessDate, "FrontOffice", day.AuditId.ToString(),
                    $"Front office {day.BusinessDate:d MMM yyyy} (night audit)", lines), ct);
                posted++;
            }
            state.LastDate = day.BusinessDate;
            await _db.SaveChangesAsync(ct);
        }
        if (posted > 0) notes.Add($"{b.Code}: {posted} front-office journal{(posted == 1 ? "" : "s")}");
        return posted;
    }
}

/// <summary>Runs the automatic poster every ten minutes (stock windows and audited days).</summary>
public sealed class AutoPostWorker : BackgroundService
{
    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<AutoPostWorker> _log;
    public AutoPostWorker(IServiceScopeFactory scopes, ILogger<AutoPostWorker> log) { _scopes = scopes; _log = log; }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = _scopes.CreateScope();
                await scope.ServiceProvider.GetRequiredService<AutoPostService>().RunAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { _log.LogError(ex, "Automatic journals failed"); }
            await Task.Delay(TimeSpan.FromMinutes(10), stoppingToken);
        }
    }
}

/// <summary>How far behind "now" the stock poster stays, so movements still being saved are not skipped (Accounting:StockLagSeconds, default 120).</summary>
public sealed record AutoPostOptions(TimeSpan StockLag);
