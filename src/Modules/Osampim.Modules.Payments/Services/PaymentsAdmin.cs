using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Osampim.Modules.Accounting.Contracts;
using Osampim.Modules.Organisation.Contracts;
using Osampim.Modules.Payments.Contracts;
using Osampim.Modules.Payments.Domain;
using Osampim.Modules.Payments.Dtos;
using Osampim.Modules.Payments.Persistence;
using Osampim.Shared.Abstractions;
using Osampim.Shared.Results;

namespace Osampim.Modules.Payments.Services;

/// <summary>The signed-in staff member's company, branch and name.</summary>
public sealed class PaymentsContext
{
    private readonly ICurrentUser _user;
    private readonly IClock _clock;
    private readonly IBranchDirectory _branches;
    private readonly IUserDirectory _users;
    private string? _name;

    public PaymentsContext(ICurrentUser user, IClock clock, IBranchDirectory branches, IUserDirectory users) { _user = user; _clock = clock; _branches = branches; _users = users; }

    public Guid CompanyId => _user.CompanyId ?? throw new InvalidOperationException("No tenant in token.");
    public Guid? UserId => _user.UserId;
    public bool Has(string permission) => _user.Has(permission);
    public DateTimeOffset Now => _clock.UtcNow;
    public TimeZoneInfo TimeZone => _clock.TimeZone;
    public DateOnly Today => DateOnly.FromDateTime(_clock.Now.DateTime);

    public async Task<Guid> BranchAsync(Guid? requested, CancellationToken ct)
    {
        if (requested is { } r && (_user.BranchId is null || _user.BranchId == r)) return r;
        return _user.BranchId ?? (await _branches.GetDefaultAsync(ct))?.BranchId ?? throw new InvalidOperationException("No branch is set up.");
    }

    public async Task<string> UserNameAsync(CancellationToken ct)
    {
        if (_name is not null) return _name;
        if (_user.UserId is { } id && (await _users.GetNamesAsync(new[] { id }, ct)).TryGetValue(id, out var n)) return _name = n;
        return _name = _user.Username ?? "System";
    }
}

/// <summary>Payments → charges, unapplied money, refunds, settlements, callbacks and E-VAT invoices.</summary>
public sealed class PaymentsAdmin
{
    private readonly PaymentsDbContext _db;
    private readonly PaymentsContext _ctx;
    private readonly IJournalPoster _journals;
    private readonly ProviderRegistry _providers;
    private readonly EInvoiceService _invoices;

    public PaymentsAdmin(PaymentsDbContext db, PaymentsContext ctx, IJournalPoster journals, ProviderRegistry providers, EInvoiceService invoices)
    {
        _db = db; _ctx = ctx; _journals = journals; _providers = providers; _invoices = invoices;
    }

    private DateTimeOffset Utc(DateOnly d)
    {
        var local = d.ToDateTime(TimeOnly.MinValue);
        return new DateTimeOffset(local, _ctx.TimeZone.GetUtcOffset(local)).ToUniversalTime();
    }

    public async Task<PaymentsOverviewDto> OverviewAsync(Guid? branchId, CancellationToken ct)
    {
        var branch = await _ctx.BranchAsync(branchId, ct);
        var company = _ctx.CompanyId;
        var today = Utc(_ctx.Today);
        var unapplied = _db.Charges.AsNoTracking().Where(c => c.CompanyId == company && c.BranchId == branch && c.ClaimedBy == null && c.Status == ChargeStatus.Succeeded);
        var collected = await _db.Charges.AsNoTracking().Where(c => c.CompanyId == company && c.BranchId == branch && c.PaidAt >= today
            && (c.Status == ChargeStatus.Succeeded || c.Status == ChargeStatus.PartRefunded || c.Status == ChargeStatus.Refunded)).Select(c => new { c.Amount, c.Refunded }).ToListAsync(ct);
        var unsettled = await Unsettled(company, branch, null).Select(c => new { c.Amount, c.Refunded, c.Fee }).ToListAsync(ct);
        var p = _providers.Active;
        return new PaymentsOverviewDto(p?.Name, p?.Refunds ?? false, await _invoices.ModeAsync(branch, ct),
            collected.Count, collected.Sum(c => c.Amount - c.Refunded),
            await _db.Charges.CountAsync(c => c.CompanyId == company && c.BranchId == branch && c.Status == ChargeStatus.Pending, ct),
            await unapplied.CountAsync(ct), await unapplied.SumAsync(c => c.Amount, ct),
            await _db.Refunds.CountAsync(r => r.CompanyId == company && (r.Status == RefundStatus.Manual || r.Status == RefundStatus.Pending || r.Status == RefundStatus.Failed), ct),
            unsettled.Count, unsettled.Sum(c => c.Amount - c.Refunded), unsettled.Sum(c => c.Fee),
            await _db.EInvoices.CountAsync(e => e.CompanyId == company && e.BranchId == branch && (e.Status == InvoiceStatus.Pending || e.Status == InvoiceStatus.Failed), ct),
            await _db.EInvoices.CountAsync(e => e.CompanyId == company && e.BranchId == branch && e.Status == InvoiceStatus.Signed && e.SignedAt >= today, ct));
    }

    public async Task<IReadOnlyList<ChargeView>> ChargesAsync(Guid? branchId, string? status, DateOnly? from, DateOnly? to, string? search, CancellationToken ct)
    {
        var branch = await _ctx.BranchAsync(branchId, ct);
        var company = _ctx.CompanyId;
        var q = _db.Charges.AsNoTracking().Where(c => c.CompanyId == company && c.BranchId == branch);
        if (status == "Unapplied") q = q.Where(c => c.Status == ChargeStatus.Succeeded && c.ClaimedBy == null);
        else if (Enum.TryParse<ChargeStatus>(status, true, out var s)) q = q.Where(c => c.Status == s);
        if (from is { } f) { var start = Utc(f); q = q.Where(c => c.CreatedAt >= start); }
        if (to is { } t) { var end = Utc(t.AddDays(1)); q = q.Where(c => c.CreatedAt < end); }
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            var digits = new string(term.Where(char.IsDigit).ToArray());
            var phone = PaymentsMath.LocalPhone(digits);
            q = q.Where(c => c.Reference == term.ToUpper() || c.PurposeRef == term || c.ProviderTransactionId == term || (phone != null && c.Phone == phone));
        }
        return (await q.OrderByDescending(c => c.CreatedAt).Take(300).ToListAsync(ct)).Select(GatewayService.View).ToList();
    }

    public async Task<IReadOnlyList<RefundDto>> RefundsAsync(string? status, CancellationToken ct)
    {
        var company = _ctx.CompanyId;
        var q = _db.Refunds.AsNoTracking().Where(r => r.CompanyId == company);
        if (Enum.TryParse<RefundStatus>(status, true, out var s)) q = q.Where(r => r.Status == s);
        var list = await q.OrderByDescending(r => r.CreatedAt).Take(300).ToListAsync(ct);
        var ids = list.Select(r => r.ChargeId).Distinct().ToList();
        var charges = await _db.Charges.AsNoTracking().Where(c => ids.Contains(c.Id)).ToDictionaryAsync(c => c.Id, ct);
        return list.Select(r =>
        {
            charges.TryGetValue(r.ChargeId, out var c);
            return new RefundDto(r.Id, r.ChargeId, c?.Provider ?? "", c?.PurposeRef ?? "", c is null ? null : PaymentsMath.MaskPhone(c.Phone), c?.Network, r.Amount, r.Reason, r.Status.ToString(),
                r.ProviderReference, r.Message, r.RequestedByName, r.CreatedAt, r.CompletedAt);
        }).ToList();
    }

    /// <summary>Charges verified and recorded but not yet paid out by the provider into the bank (fully refunded ones go too, so they clear).</summary>
    private IQueryable<GatewayCharge> Unsettled(Guid company, Guid branch, DateTimeOffset? before) =>
        _db.Charges.AsNoTracking().Where(c => c.CompanyId == company && c.BranchId == branch && c.SettlementId == null && c.ClaimedBy != null && c.PaidAt != null
            && (c.Status == ChargeStatus.Succeeded || c.Status == ChargeStatus.PartRefunded || c.Status == ChargeStatus.Refunded)
            && (before == null || c.PaidAt < before));

    public async Task<SettlementPreviewDto> PreviewAsync(Guid? branchId, string? provider, DateOnly upTo, CancellationToken ct)
    {
        var branch = await _ctx.BranchAsync(branchId, ct);
        var name = provider ?? _providers.Active?.Name ?? "";
        var list = await Unsettled(_ctx.CompanyId, branch, Utc(upTo.AddDays(1))).Where(c => c.Provider == name).OrderBy(c => c.PaidAt).ToListAsync(ct);
        var gross = list.Sum(c => c.Amount - c.Refunded);
        var fees = list.Sum(c => c.Fee);
        return new SettlementPreviewDto(name, upTo, list.Count, gross, fees, gross - fees, list.Select(GatewayService.View).ToList());
    }

    /// <summary>
    /// The provider paid collected money into the bank: posts Dr bank (net), Dr processing fees, Cr payment gateway clearing (gross) and
    /// marks the charges settled. When the amount received differs from gross − fees, the difference is taken as fees (the bank statement wins).
    /// </summary>
    public async Task<Result<SettlementDto>> RecordAsync(RecordSettlementRequest r, CancellationToken ct)
    {
        var branch = await _ctx.BranchAsync(r.BranchId, ct);
        var company = _ctx.CompanyId;
        var name = r.Provider ?? _providers.Active?.Name;
        if (string.IsNullOrWhiteSpace(name)) return Error.Validation("Choose the gateway that paid out.");
        if (r.BankAccountId == Guid.Empty) return Error.Validation("Choose the bank account the money went into.");
        if (r.Date > _ctx.Today) return Error.Validation("The payout date cannot be in the future.");
        var charges = await _db.Charges.Where(c => c.CompanyId == company && c.BranchId == branch && c.SettlementId == null && c.ClaimedBy != null && c.PaidAt != null && c.Provider == name
            && (c.Status == ChargeStatus.Succeeded || c.Status == ChargeStatus.PartRefunded || c.Status == ChargeStatus.Refunded)).ToListAsync(ct);
        var end = Utc(r.UpTo.AddDays(1));
        charges = r.ChargeIds is { Count: > 0 } ids ? charges.Where(c => ids.Contains(c.Id)).ToList() : charges.Where(c => c.PaidAt < end).ToList();
        if (charges.Count == 0) return Error.Validation("No unsettled payments match.");
        var gross = charges.Sum(c => c.Amount - c.Refunded);
        var fees = charges.Sum(c => c.Fee);
        var net = r.NetReceived ?? gross - fees;
        if (net < 0 || net > gross) return Error.Validation($"The amount received must be between 0.00 and {gross:N2}.");
        fees = gross - net;

        var s = new Settlement
        {
            CompanyId = company, BranchId = branch, Provider = name, Date = r.Date, Gross = gross, Fees = fees, Net = net, Charges = charges.Count, BankAccountId = r.BankAccountId,
            Reference = string.IsNullOrWhiteSpace(r.Reference) ? null : r.Reference.Trim(), RecordedAt = _ctx.Now, RecordedByName = await _ctx.UserNameAsync(ct)
        };
        var lines = new List<JournalPostLine> { new(null, r.BankAccountId, net, 0, $"{name} payout") };
        if (fees > 0) lines.Add(new("gateway_fees", null, fees, 0, $"{name} fees"));
        lines.Add(new("pay.Gateway", null, 0, gross, $"{name} payments settled ({charges.Count})"));
        s.JournalId = await _journals.PostAsync(new JournalPostRequest(company, branch, r.Date, "Settlement", s.Id.ToString(), $"{name} settlement {r.Date:dd MMM yyyy}", lines, s.Reference), ct);
        _db.Settlements.Add(s);
        foreach (var c in charges) c.SettlementId = s.Id;
        await _db.SaveChangesAsync(ct);
        return Dto(s);
    }

    private static SettlementDto Dto(Settlement s) => new(s.Id, s.Provider, s.Date, s.Gross, s.Fees, s.Net, s.Charges, s.BankAccountId, s.Reference, s.JournalId, s.RecordedAt, s.RecordedByName);

    public async Task<IReadOnlyList<SettlementDto>> SettlementsAsync(Guid? branchId, CancellationToken ct)
    {
        var branch = await _ctx.BranchAsync(branchId, ct);
        var company = _ctx.CompanyId;
        return (await _db.Settlements.AsNoTracking().Where(s => s.CompanyId == company && s.BranchId == branch).OrderByDescending(s => s.Date).Take(200).ToListAsync(ct)).Select(Dto).ToList();
    }

    public async Task<IReadOnlyList<CallbackDto>> CallbacksAsync(CancellationToken ct) =>
        (await _db.Events.AsNoTracking().OrderByDescending(e => e.ReceivedAt).Take(100).ToListAsync(ct))
            .Select(e => new CallbackDto(e.Id, e.Provider, e.EventType, e.Reference, e.SignatureValid, e.Outcome, e.ReceivedAt)).ToList();

    public async Task<IReadOnlyList<EInvoiceDto>> EInvoicesAsync(Guid? branchId, string? status, CancellationToken ct)
    {
        var branch = await _ctx.BranchAsync(branchId, ct);
        var company = _ctx.CompanyId;
        var q = _db.EInvoices.AsNoTracking().Where(e => e.CompanyId == company && e.BranchId == branch);
        if (Enum.TryParse<InvoiceStatus>(status, true, out var s)) q = q.Where(e => e.Status == s);
        return (await q.OrderByDescending(e => e.CreatedAt).Take(300).ToListAsync(ct))
            .Select(e => new EInvoiceDto(e.Id, e.SourceType, e.SourceId, e.Number, e.Total, e.Status.ToString(), e.Attempts, e.SdcId, e.ReceiptNumber, e.Signature, e.QrText, e.SignedAt, e.Error, e.CreatedAt))
            .ToList();
    }

    public async Task<EInvoiceDetailDto?> EInvoiceAsync(Guid id, CancellationToken ct)
    {
        var company = _ctx.CompanyId;
        var e = await _db.EInvoices.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == company, ct);
        return e is null ? null : new EInvoiceDetailDto(e.Id, e.Number, e.Status.ToString(), e.RequestJson, e.ResponseJson, e.Error);
    }
}

public sealed class PaymentsWorker : BackgroundService
{
    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<PaymentsWorker> _log;
    public PaymentsWorker(IServiceScopeFactory scopes, ILogger<PaymentsWorker> log) { _scopes = scopes; _log = log; }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Delay(TimeSpan.FromSeconds(20), stoppingToken);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = _scopes.CreateScope();
                await scope.ServiceProvider.GetRequiredService<GatewayService>().PollAsync(stoppingToken);
                await scope.ServiceProvider.GetRequiredService<EInvoiceService>().ProcessDueAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex) { _log.LogError(ex, "Payments worker pass failed"); }
            await Task.Delay(TimeSpan.FromSeconds(10), stoppingToken);
        }
    }
}
