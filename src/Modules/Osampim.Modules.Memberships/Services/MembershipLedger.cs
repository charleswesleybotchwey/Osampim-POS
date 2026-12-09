using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Osampim.Modules.Accounting.Contracts;
using Osampim.Modules.Crm.Contracts;
using Osampim.Modules.Memberships.Domain;
using Osampim.Modules.Memberships.Persistence;
using Osampim.Modules.Organisation.Contracts;
using Osampim.Modules.Payments.Contracts;
using Osampim.Shared.Abstractions;
using Osampim.Shared.Domain;
using Osampim.Shared.Results;

namespace Osampim.Modules.Memberships.Services;

/// <summary>
/// The parts of memberships that also run without anyone signed in (gateway confirmations, the daily renewal run): invoices, payments into the
/// ledger, standing, and webhooks. Every method is given the company and branch; nothing reads the current user.
/// </summary>
public sealed class MembershipLedger
{
    private readonly MembershipsDbContext _db;
    private readonly IClock _clock;
    private readonly INumberSequences _numbers;
    private readonly IJournalPoster _journals;
    private readonly IGatewayCharges _gateway;
    private readonly ISettingsReader _settings;
    private readonly IEnumerable<IWebhookPublisher> _webhooks;

    public MembershipLedger(MembershipsDbContext db, IClock clock, INumberSequences numbers, IJournalPoster journals, IGatewayCharges gateway, ISettingsReader settings,
        IEnumerable<IWebhookPublisher> webhooks)
    {
        _db = db; _clock = clock; _numbers = numbers; _journals = journals; _gateway = gateway; _settings = settings; _webhooks = webhooks;
    }

    public DateOnly Today => DateOnly.FromDateTime(_clock.Now.DateTime);
    public Task<string> NextNumberAsync(Guid branchId, string kind, string prefix, CancellationToken ct) => _numbers.NextAsync(branchId, kind, prefix, ct);

    public async Task<int> GraceDaysAsync(Guid branchId, CancellationToken ct) =>
        int.TryParse(await _settings.GetAsync(branchId, "memberships.grace_days", ct), out var d) && d is >= 0 and <= 60 ? d : MembershipMath.DefaultGraceDays;
    public async Task<int> RemindDaysAsync(Guid branchId, CancellationToken ct) =>
        int.TryParse(await _settings.GetAsync(branchId, "memberships.remind_days", ct), out var d) && d is >= 1 and <= 30 ? d : MembershipMath.DefaultRemindDays;

    /// <summary>Adds (does not save) the invoice for the period starting on <paramref name="from"/>.</summary>
    public async Task<MembershipInvoice> NewInvoiceAsync(Member m, MembershipPlan plan, DateOnly from, decimal joiningFee, string byName, CancellationToken ct)
    {
        var i = new MembershipInvoice(Guid.NewGuid())
        {
            CompanyId = m.CompanyId, BranchId = m.BranchId, MemberId = m.Id, Number = await _numbers.NextAsync(m.BranchId, "MBI", "MBI", ct), PlanId = plan.Id,
            PeriodFrom = from, PeriodTo = MembershipMath.PeriodEnd(from, plan.PeriodMonths), Amount = plan.Price, JoiningFee = joiningFee,
            Total = MembershipMath.R2(plan.Price + joiningFee), DueOn = from, CreatedAt = _clock.UtcNow, CreatedByName = byName
        };
        _db.Invoices.Add(i);
        return i;
    }

    /// <summary>Visits in the period paid for now.</summary>
    public Task<int> VisitsUsedAsync(Member m, CancellationToken ct)
    {
        if (m.PeriodFrom is not { } from) return Task.FromResult(0);
        var start = Osampim.Shared.Reporting.ReportPeriod.StartOf(from, _clock.TimeZone);
        return _db.Visits.AsNoTracking().CountAsync(v => v.MemberId == m.Id && v.At >= start, ct);
    }

    /// <summary>Brings the member's standing up to today (not saved). True when it changed.</summary>
    public async Task<bool> RefreshAsync(Member m, CancellationToken ct)
    {
        if (m.Status == MemberStatus.Cancelled) return false;
        var s = MembershipMath.StatusOn(m.PaidThrough, Today, await GraceDaysAsync(m.BranchId, ct));
        if (s == m.Status) return false;
        m.Status = s;
        return true;
    }

    /// <summary>
    /// Records money against an invoice and, once it is fully paid, extends the membership to the end of its period (a lapsed member's period
    /// starts on the day they pay). Posts Dr money (or gateway clearing) / Cr membership fees.
    /// </summary>
    public async Task<Result> ApplyPaymentAsync(MembershipInvoice i, Guid paymentId, Guid branchId, decimal amount, DateOnly date, string method, Guid? accountId, string? reference,
        Guid? chargeId, string byName, CancellationToken ct)
    {
        if (i.Status != InvoiceStatus.Open) return Result.Failure(Error.Conflict($"Invoice {i.Number} is {i.Status.ToString().ToLowerInvariant()}."));
        var owed = i.Total - i.Paid;
        if (amount <= 0) return Result.Failure(Error.Validation("Enter the amount."));
        if (amount > owed + 0.004m) return Result.Failure(Error.Validation($"Only {owed:N2} is due on {i.Number}."));
        var m = await _db.Members.FirstAsync(x => x.Id == i.MemberId, ct);
        if (m.Status == MemberStatus.Cancelled) return Result.Failure(Error.Conflict("The membership is cancelled. Renew it first."));
        var p = new MembershipPayment(paymentId)
        {
            CompanyId = i.CompanyId, BranchId = branchId, MemberId = m.Id, InvoiceId = i.Id, Number = await _numbers.NextAsync(branchId, "MBP", "MBP", ct), Date = date, Amount = amount,
            Method = method, AccountId = accountId, Reference = reference, GatewayChargeId = chargeId, RecordedAt = _clock.UtcNow, RecordedByName = byName
        };
        p.JournalId = await _journals.PostAsync(new JournalPostRequest(i.CompanyId, branchId, date, "MembershipPayment", p.Id.ToString(), $"Membership {i.Number} {m.FullName}", new[]
        {
            accountId is { } a ? new JournalPostLine(null, a, amount, 0, $"{m.Number} {m.FullName}") : new JournalPostLine("pay.Gateway", null, amount, 0, $"{m.Number} {m.FullName}"),
            new JournalPostLine("revenue.memberships", null, 0, amount, $"Membership {i.Number}", null, "Customer", m.Id, m.FullName),
        }, reference ?? p.Number), ct);
        _db.Payments.Add(p);
        i.Paid = MembershipMath.R2(i.Paid + amount);
        var before = m.Status;
        if (i.Paid >= i.Total - 0.004m)
        {
            i.Status = InvoiceStatus.Paid;
            var grace = await GraceDaysAsync(m.BranchId, ct);
            if ((MembershipMath.StatusOn(m.PaidThrough, Today, grace) == MemberStatus.Lapsed && i.PeriodFrom < Today) || (m.PaidThrough is null && i.PeriodFrom.AddDays(grace) < Today))
            {
                // Paying late after a lapse (or a first invoice paid late): the period runs from today, not from a past date.
                var months = (await _db.Plans.AsNoTracking().FirstAsync(x => x.Id == i.PlanId, ct)).PeriodMonths;
                i.PeriodFrom = Today; i.PeriodTo = MembershipMath.PeriodEnd(Today, months);
            }
            if (m.PaidThrough is null || i.PeriodTo > m.PaidThrough)
            {
                if (m.PaidThrough is null || i.PeriodFrom > m.PaidThrough) m.PeriodFrom = i.PeriodFrom;
                m.PaidThrough = i.PeriodTo;
            }
            m.Status = MembershipMath.StatusOn(m.PaidThrough, Today, grace);
            if (m.Status == MemberStatus.Pending) m.Status = MemberStatus.Active;
        }
        await _db.SaveChangesAsync(ct);
        await PublishAsync(m.CompanyId, "membership.payment", new { memberId = m.Id, m.Number, invoiceId = i.Id, invoice = i.Number, paymentId = p.Id, p.Amount, p.Method, invoicePaid = i.Status == InvoiceStatus.Paid, m.PaidThrough }, ct);
        if (before != m.Status) await PublishChangedAsync(m, null, ct);
        return Result.Success();
    }

    /// <summary>A gateway charge for an invoice went through: record it (once).</summary>
    public async Task ApplyGatewayAsync(Guid companyId, Guid branchId, Guid invoiceId, Guid chargeId, CancellationToken ct)
    {
        if (await _db.Payments.AsNoTracking().AnyAsync(p => p.GatewayChargeId == chargeId, ct)) return;
        var i = await _db.Invoices.FirstOrDefaultAsync(x => x.Id == invoiceId && x.CompanyId == companyId, ct);
        if (i is null || i.Status != InvoiceStatus.Open) return;   // left unclaimed: staff can refund it from Payments
        var charge = await _gateway.GetAsync(companyId, chargeId, ct);
        if (charge is null || charge.Amount > i.Total - i.Paid + 0.004m) return;
        var claim = await _gateway.ClaimAsync(companyId, chargeId, ChargePurposes.Membership, i.Id, charge.Amount, chargeId, ct);
        if (!claim.IsSuccess) return;
        try
        {
            var r = await ApplyPaymentAsync(i, chargeId, branchId, claim.Value.Amount, Today, "Gateway", null, claim.Value.Reference, chargeId, $"{claim.Value.Provider} (online)", ct);
            if (!r.IsSuccess) await _gateway.ReleaseAsync(companyId, chargeId, chargeId, ct);
        }
        catch (DbUpdateException) { /* recorded at the same moment by the other path (same payment id) */ }
    }

    public async Task PublishChangedAsync(Member m, MembershipPlan? plan, CancellationToken ct)
    {
        plan ??= await _db.Plans.AsNoTracking().FirstOrDefaultAsync(p => p.Id == m.PlanId, ct);
        await PublishAsync(m.CompanyId, "membership.changed", new { memberId = m.Id, m.Number, m.FullName, status = m.Status.ToString(), plan = plan?.Code, m.PaidThrough, m.AutoRenew, m.BranchId }, ct);
    }

    private async Task PublishAsync(Guid companyId, string evt, object data, CancellationToken ct)
    {
        foreach (var w in _webhooks)
            try { await w.PublishAsync(companyId, evt, data, ct); } catch (Exception) when (!ct.IsCancellationRequested) { /* webhooks never stop the payment */ }
    }
}

/// <summary>
/// The daily membership run: raises renewal invoices ahead of time, reminds members by SMS (with a payment link when a gateway is set up),
/// and moves unpaid memberships to past due and then lapsed.
/// </summary>
public sealed class MembershipUpkeep
{
    private readonly MembershipsDbContext _db;
    private readonly MembershipLedger _ledger;
    private readonly IGatewayCharges _gateway;
    private readonly ITransactionalMessages _messages;
    private readonly IBranchDirectory _branches;

    public MembershipUpkeep(MembershipsDbContext db, MembershipLedger ledger, IGatewayCharges gateway, ITransactionalMessages messages, IBranchDirectory branches)
    {
        _db = db; _ledger = ledger; _gateway = gateway; _messages = messages; _branches = branches;
    }

    public sealed record RunResult(int Invoiced, int Reminded, int Changed);

    public async Task<RunResult> RunAsync(Guid? companyId, CancellationToken ct)
    {
        var today = _ledger.Today;
        int invoiced = 0, reminded = 0, changed = 0;

        // 1. Renewal invoices, a few days before the paid period ends.
        var renewing = await _db.Members.Where(m => (companyId == null || m.CompanyId == companyId) && m.AutoRenew && m.PaidThrough != null
                && (m.Status == MemberStatus.Active || m.Status == MemberStatus.PastDue) && m.PaidThrough <= today.AddDays(30)
                && !_db.Invoices.Any(i => i.MemberId == m.Id && i.Status == InvoiceStatus.Open)).ToListAsync(ct);
        foreach (var m in renewing)
        {
            if (m.PaidThrough!.Value > today.AddDays(await _ledger.RemindDaysAsync(m.BranchId, ct))) continue;
            var plan = await _db.Plans.FirstAsync(p => p.Id == m.PlanId, ct);
            if (!plan.IsActive) continue;
            await _ledger.NewInvoiceAsync(m, plan, MembershipMath.NextPeriodStart(m.PaidThrough, today, await _ledger.GraceDaysAsync(m.BranchId, ct)), 0, "System", ct);
            invoiced++;
        }
        await _db.SaveChangesAsync(ct);

        // 2. One reminder per invoice, by SMS (or e-mail when there is no phone).
        var due = await _db.Invoices.Where(i => (companyId == null || i.CompanyId == companyId) && i.Status == InvoiceStatus.Open && i.ReminderSentAt == null && i.DueOn <= today.AddDays(30))
            .ToListAsync(ct);
        foreach (var i in due)
        {
            if (i.DueOn > today.AddDays(await _ledger.RemindDaysAsync(i.BranchId, ct))) continue;
            var m = await _db.Members.FirstAsync(x => x.Id == i.MemberId, ct);
            if (m.Status == MemberStatus.Cancelled || (m.Phone is null && m.Email is null)) { i.ReminderSentAt = DateTimeOffset.UtcNow; continue; }
            var plan = await _db.Plans.AsNoTracking().FirstAsync(p => p.Id == i.PlanId, ct);
            var place = (await _branches.FindAsync(i.BranchId, ct))?.Name ?? "us";
            string? link = null;
            var info = await _gateway.InfoAsync(i.CompanyId, ct);
            if (info.Enabled && info.PaymentLinks)
            {
                var c = await _gateway.StartAsync(new StartCharge(Guid.NewGuid(), i.CompanyId, i.BranchId, ChargePurposes.Membership, i.Id, i.Number, i.Total - i.Paid, "Link", null, null, m.Email,
                    m.FullName, null, "System"), ct);
                if (c.IsSuccess) link = c.Value.CheckoutUrl;
            }
            var body = $"{place}: {m.FullName}, your {plan.Name} membership {(i.DueOn < today ? "was due" : "renews")} on {i.DueOn:d MMM}. Amount {i.Total - i.Paid:N2} (invoice {i.Number})."
                + (link is null ? " Pay at reception." : $" Pay here: {link}");
            var sent = m.Phone is not null && await _messages.QueueAsync(new TransactionalMessage(i.CompanyId, m.GuestId, "Sms", m.Phone, null, body, $"membership-renewal-{i.Id}"), ct);
            if (!sent && m.Email is not null)
                await _messages.QueueAsync(new TransactionalMessage(i.CompanyId, m.GuestId, "Email", m.Email, $"Your {plan.Name} membership", body, $"membership-renewal-mail-{i.Id}"), ct);
            i.ReminderSentAt = DateTimeOffset.UtcNow;
            reminded++;
        }
        await _db.SaveChangesAsync(ct);

        // 3. Standing: active → past due → lapsed.
        var open = await _db.Members.Where(m => (companyId == null || m.CompanyId == companyId) && m.PaidThrough != null
            && (m.Status == MemberStatus.Active || m.Status == MemberStatus.PastDue) && m.PaidThrough < today).ToListAsync(ct);
        var moved = new List<Member>();
        foreach (var m in open) if (await _ledger.RefreshAsync(m, ct)) moved.Add(m);
        await _db.SaveChangesAsync(ct);
        foreach (var m in moved) await _ledger.PublishChangedAsync(m, null, ct);
        changed = moved.Count;
        return new RunResult(invoiced, reminded, changed);
    }
}

public sealed class MembershipWorker : BackgroundService
{
    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<MembershipWorker> _log;
    public MembershipWorker(IServiceScopeFactory scopes, ILogger<MembershipWorker> log) { _scopes = scopes; _log = log; }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Delay(TimeSpan.FromMinutes(2), stoppingToken);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = _scopes.CreateScope();
                await scope.ServiceProvider.GetRequiredService<MembershipUpkeep>().RunAsync(null, stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { _log.LogError(ex, "Membership renewals failed"); }
            await Task.Delay(TimeSpan.FromHours(1), stoppingToken);
        }
    }
}

/// <summary>Records membership invoices paid through the gateway (prompt or the link in the reminder).</summary>
public sealed class MembershipPaymentHandler : IDomainEventHandler<GatewayChargeSucceeded>
{
    private readonly MembershipLedger _ledger;
    public MembershipPaymentHandler(MembershipLedger ledger) { _ledger = ledger; }

    public Task HandleAsync(GatewayChargeSucceeded e, CancellationToken ct) =>
        e.Purpose == ChargePurposes.Membership ? _ledger.ApplyGatewayAsync(e.CompanyId, e.BranchId, e.PurposeId, e.ChargeId, ct) : Task.CompletedTask;
}

/// <summary>Members' standing for the public API.</summary>
public sealed class MemberLookup : IMemberLookup
{
    private readonly MembershipsDbContext _db;
    private readonly MembershipLedger _ledger;
    public MemberLookup(MembershipsDbContext db, MembershipLedger ledger) { _db = db; _ledger = ledger; }

    public async Task<MemberStanding?> FindAsync(Guid companyId, string codeOrNumber, CancellationToken ct)
    {
        var key = MembershipMath.CleanCode(codeOrNumber);
        var raw = (codeOrNumber ?? "").Trim().ToUpperInvariant();
        if (key.Length == 0) return null;
        var m = await _db.Members.AsNoTracking().FirstOrDefaultAsync(x => x.CompanyId == companyId && (x.Code == key || x.Number == raw), ct);
        if (m is null) return null;
        var plan = await _db.Plans.AsNoTracking().FirstAsync(p => p.Id == m.PlanId, ct);
        await _ledger.RefreshAsync(m, ct);   // on the untracked copy: today's standing, nothing saved
        var left = MembershipMath.VisitsLeft(plan.VisitsPerPeriod, await _ledger.VisitsUsedAsync(m, ct));
        return new MemberStanding(m.Id, m.Number, m.Code, m.FullName, plan.Name, m.Status.ToString(), m.PaidThrough, left, MembershipMath.MayEnter(m.Status, left) is null);
    }
}

public sealed class MembershipSiteMetrics : ISiteMetricsSource
{
    private readonly MembershipsDbContext _db;
    public MembershipSiteMetrics(MembershipsDbContext db) { _db = db; }

    public async Task CollectAsync(SiteMetricsRequest r, SiteMetricsResult into, CancellationToken ct)
    {
        var paid = await _db.Payments.AsNoTracking().Where(p => p.CompanyId == r.CompanyId && p.BranchId == r.BranchId && p.Date == r.Date).Select(p => p.Amount).ToListAsync(ct);
        if (paid.Count > 0) into.Set("memberships.received", paid.Sum());
        var visits = await _db.Visits.AsNoTracking().CountAsync(v => v.CompanyId == r.CompanyId && v.BranchId == r.BranchId && v.At >= r.FromUtc && v.At < r.ToUtc, ct);
        if (visits > 0) into.Set("memberships.visits", visits);
        if (r.IsToday)
            into.Set("now.members_active", await _db.Members.AsNoTracking().CountAsync(m => m.CompanyId == r.CompanyId && m.BranchId == r.BranchId && m.Status == MemberStatus.Active, ct));
    }
}
