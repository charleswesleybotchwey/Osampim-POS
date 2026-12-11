using Microsoft.EntityFrameworkCore;
using Osampim.Modules.Accounting.Contracts;
using Osampim.Modules.Crm.Contracts;
using Osampim.Modules.FrontDesk.Contracts;
using Osampim.Modules.Memberships.Domain;
using Osampim.Modules.Memberships.Persistence;
using Osampim.Modules.Organisation.Contracts;
using Osampim.Modules.Payments.Contracts;
using Osampim.Shared.Abstractions;
using Osampim.Shared.Results;
using Osampim.Shared.Security;

namespace Osampim.Modules.Memberships.Services;

public sealed record PlanDto(Guid Id, string Code, string Name, string? Description, decimal Price, decimal JoiningFee, int PeriodMonths, int VisitsPerPeriod, IReadOnlyList<string> Benefits,
    bool IsActive, int SortOrder, int Members, IReadOnlyList<Guid> FacilityIds);
public sealed record SavePlanRequest(string Code, string Name, string? Description, decimal Price, decimal JoiningFee, int PeriodMonths, int VisitsPerPeriod, List<string>? Benefits, bool IsActive,
    int SortOrder, List<Guid>? FacilityIds = null);
public sealed record MemberRow(Guid Id, string Number, string Code, string FullName, string? Phone, string? Email, Guid PlanId, string PlanName, MemberStatus Status, DateOnly? PaidThrough,
    bool AutoRenew, Guid BranchId, decimal Balance);
public sealed record InvoiceDto(Guid Id, string Number, DateOnly PeriodFrom, DateOnly PeriodTo, decimal Amount, decimal JoiningFee, decimal Total, decimal Paid, InvoiceStatus Status, DateOnly DueOn,
    DateTimeOffset CreatedAt, DateTimeOffset? ReminderSentAt);
public sealed record PaymentDto(Guid Id, string Number, Guid InvoiceId, DateOnly Date, decimal Amount, string Method, string? Reference, DateTimeOffset RecordedAt, string RecordedByName);
public sealed record VisitDto(Guid Id, DateTimeOffset At, string? Facility, string ByName);
public sealed record MemberDto(MemberRow Member, Guid? GuestId, DateOnly JoinedOn, DateOnly? PeriodFrom, string? Notes, DateTimeOffset CreatedAt, string CreatedByName, DateTimeOffset? CancelledAt,
    string? CancelReason, int VisitsUsed, int? VisitsLeft, IReadOnlyList<InvoiceDto> Invoices, IReadOnlyList<PaymentDto> Payments, IReadOnlyList<VisitDto> Visits);
public sealed record JoinRequest(Guid Id, Guid PlanId, Guid? GuestId, string FullName, string? Phone, string? Email, DateOnly? StartOn, bool AutoRenew, string? Notes);
public sealed record UpdateMemberRequest(string FullName, string? Phone, string? Email, Guid PlanId, bool AutoRenew, string? Notes);
public sealed record CancelMemberRequest(string Reason);
public sealed record PayRequest(Guid Id, Guid InvoiceId, decimal Amount, Guid AccountId, string? Reference, DateOnly? Date);
public sealed record ChargeRequest(Guid Id, string Channel, string? Phone, string? Network, string? Email);
public sealed record CheckInRequest(string Code, string? Facility, Guid? FacilityId = null);
/// <summary>Sprint 5.5: <see cref="Member"/> is null when a day pass was scanned (then <see cref="DayPass"/> is set).</summary>
public sealed record CheckInResult(MemberRow? Member, string PlanName, bool Allowed, string? Reason, string? Warning, int? VisitsLeft, VisitDto? Visit, DayPassDto? DayPass = null,
    string? FacilityName = null);
public sealed record MembershipSummary(int Active, int PastDue, int Lapsed, int Pending, int Cancelled, int DueThisWeek, decimal Outstanding, decimal CollectedThisMonth, int VisitsToday);

/// <summary>Staff side of memberships: plans, members, invoices, payments and the door.</summary>
public sealed class MembershipService
{
    private readonly MembershipsDbContext _db;
    private readonly MembershipLedger _ledger;
    private readonly ICurrentUser _user;
    private readonly IClock _clock;
    private readonly IBranchDirectory _branches;
    private readonly IUserDirectory _users;
    private readonly IPayablesGateway _accounts;
    private readonly IGatewayCharges _gateway;
    private readonly IGuestDirectory _guests;
    private readonly ISettingsReader _settings;
    private string? _name;

    public MembershipService(MembershipsDbContext db, MembershipLedger ledger, ICurrentUser user, IClock clock, IBranchDirectory branches, IUserDirectory users, IPayablesGateway accounts,
        IGatewayCharges gateway, IGuestDirectory guests, ISettingsReader settings)
    {
        _db = db; _ledger = ledger; _user = user; _clock = clock; _branches = branches; _users = users; _accounts = accounts; _gateway = gateway; _guests = guests; _settings = settings;
    }

    private Guid CompanyId => _user.CompanyId ?? throw new InvalidOperationException("No tenant in token.");
    private DateOnly Today => DateOnly.FromDateTime(_clock.Now.DateTime);
    private async Task<Guid> BranchAsync(CancellationToken ct) =>
        _user.BranchId ?? (await _branches.GetDefaultAsync(ct))?.BranchId ?? throw new InvalidOperationException("No branch is set up.");
    private async Task<string> NameAsync(CancellationToken ct)
    {
        if (_name is not null) return _name;
        if (_user.UserId is { } id && (await _users.GetNamesAsync(new[] { id }, ct)).TryGetValue(id, out var n)) return _name = n;
        return _name = _user.Username ?? "System";
    }

    // ================= plans =================

    public async Task<IReadOnlyList<PlanDto>> PlansAsync(CancellationToken ct)
    {
        var plans = await _db.Plans.AsNoTracking().Where(p => p.CompanyId == CompanyId).OrderBy(p => p.SortOrder).ThenBy(p => p.Name).ToListAsync(ct);
        var counts = await _db.Members.AsNoTracking().Where(m => m.CompanyId == CompanyId && m.Status != MemberStatus.Cancelled && m.Status != MemberStatus.Lapsed)
            .GroupBy(m => m.PlanId).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N, ct);
        return plans.Select(p => new PlanDto(p.Id, p.Code, p.Name, p.Description, p.Price, p.JoiningFee, p.PeriodMonths, p.VisitsPerPeriod, p.Benefits, p.IsActive, p.SortOrder,
            counts.GetValueOrDefault(p.Id), p.FacilityIds.Select(Guid.Parse).ToList())).ToList();
    }

    public async Task<Result<PlanDto>> SavePlanAsync(Guid? id, SavePlanRequest r, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(r.Name) || r.Name.Trim().Length > 128) return Error.Validation("Name the plan.");
        var code = await Osampim.Shared.Codes.PickAsync(r.Code, r.Name, c => _db.Plans.AnyAsync(x => x.CompanyId == CompanyId && x.Code == c && x.Id != id, ct));
        if (code.Length > 16) return Error.Validation("A plan's code is at most 16 characters.");
        if (string.IsNullOrWhiteSpace(r.Name) || r.Name.Trim().Length > 128) return Error.Validation("Name the plan.");
        if (r.Price <= 0 || r.JoiningFee < 0) return Error.Validation("The price must be more than zero and the joining fee cannot be negative.");
        if (!MembershipMath.Periods.Contains(r.PeriodMonths)) return Error.Validation("A plan runs for 1, 3, 6 or 12 months.");
        if (r.VisitsPerPeriod < 0 || r.VisitsPerPeriod > 1000) return Error.Validation("Visits per period: 0 for unlimited, up to 1000.");
        var benefits = (r.Benefits ?? new()).Select(b => b.Trim()).Where(b => b.Length > 0).Select(b => b.Length > 128 ? b[..128] : b).Distinct().Take(20).ToList();
        if (await _db.Plans.AnyAsync(p => p.CompanyId == CompanyId && p.Code == code && p.Id != id, ct)) return Error.Conflict($"Another plan uses the code {code}.");
        var p = id is null ? null : await _db.Plans.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == CompanyId, ct);
        if (id is not null && p is null) return Error.NotFound("Plan");
        if (p is null) { p = new MembershipPlan { CompanyId = CompanyId }; _db.Plans.Add(p); }
        p.Code = code; p.Name = r.Name.Trim(); p.Description = string.IsNullOrWhiteSpace(r.Description) ? null : r.Description.Trim();
        p.Price = MembershipMath.R2(r.Price); p.JoiningFee = MembershipMath.R2(r.JoiningFee); p.PeriodMonths = r.PeriodMonths; p.VisitsPerPeriod = r.VisitsPerPeriod;
        p.Benefits = benefits; p.IsActive = r.IsActive; p.SortOrder = r.SortOrder;
        var wanted = (r.FacilityIds ?? new()).Distinct().ToList();
        var known = await _db.Facilities.Where(f => f.CompanyId == CompanyId && wanted.Contains(f.Id)).Select(f => f.Id).ToListAsync(ct);
        if (known.Count != wanted.Count) return Error.Validation("One of the chosen facilities no longer exists.");
        p.FacilityIds = wanted.Select(g => g.ToString()).ToList();
        await _db.SaveChangesAsync(ct);
        return (await PlansAsync(ct)).First(x => x.Id == p.Id);
    }

    // ================= members =================

    public async Task<IReadOnlyList<MemberRow>> ListAsync(string? search, MemberStatus? status, Guid? planId, CancellationToken ct)
    {
        var q = _db.Members.AsNoTracking().Where(m => m.CompanyId == CompanyId);
        if (status is { } s) q = q.Where(m => m.Status == s);
        if (planId is { } p) q = q.Where(m => m.PlanId == p);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var t = search.Trim().ToLower();
            var code = MembershipMath.CleanCode(search);
            q = q.Where(m => m.FullName.ToLower().Contains(t) || m.Number.ToLower().Contains(t) || m.Code == code || (m.Phone != null && m.Phone.Contains(t)) || (m.Email != null && m.Email.ToLower().Contains(t)));
        }
        var members = await q.OrderBy(m => m.FullName).Take(500).ToListAsync(ct);
        return await RowsAsync(members, ct);
    }

    private async Task<List<MemberRow>> RowsAsync(List<Member> members, CancellationToken ct)
    {
        var ids = members.Select(m => m.Id).ToList();
        var plans = await _db.Plans.AsNoTracking().Where(p => p.CompanyId == CompanyId).ToDictionaryAsync(p => p.Id, p => p.Name, ct);
        var owed = await _db.Invoices.AsNoTracking().Where(i => ids.Contains(i.MemberId) && i.Status == InvoiceStatus.Open)
            .GroupBy(i => i.MemberId).Select(g => new { g.Key, Owed = g.Sum(i => i.Total - i.Paid) }).ToDictionaryAsync(x => x.Key, x => x.Owed, ct);
        return members.Select(m => Row(m, plans.GetValueOrDefault(m.PlanId) ?? "?", owed.GetValueOrDefault(m.Id))).ToList();
    }

    private static MemberRow Row(Member m, string plan, decimal owed) =>
        new(m.Id, m.Number, m.Code, m.FullName, m.Phone, m.Email, m.PlanId, plan, m.Status, m.PaidThrough, m.AutoRenew, m.BranchId, owed);

    public async Task<MemberDto?> GetAsync(Guid id, CancellationToken ct)
    {
        var m = await _db.Members.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == CompanyId, ct);
        if (m is null) return null;
        var plan = await _db.Plans.AsNoTracking().FirstAsync(p => p.Id == m.PlanId, ct);
        var invoices = await _db.Invoices.AsNoTracking().Where(i => i.MemberId == id).OrderByDescending(i => i.PeriodFrom).ThenByDescending(i => i.CreatedAt).ToListAsync(ct);
        var payments = await _db.Payments.AsNoTracking().Where(p => p.MemberId == id).OrderByDescending(p => p.RecordedAt).ToListAsync(ct);
        var visits = await _db.Visits.AsNoTracking().Where(v => v.MemberId == id).OrderByDescending(v => v.At).Take(30).ToListAsync(ct);
        var used = await _ledger.VisitsUsedAsync(m, ct);
        var owed = invoices.Where(i => i.Status == InvoiceStatus.Open).Sum(i => i.Total - i.Paid);
        return new MemberDto(Row(m, plan.Name, owed), m.GuestId, m.JoinedOn, m.PeriodFrom, m.Notes, m.CreatedAt, m.CreatedByName, m.CancelledAt, m.CancelReason, used,
            MembershipMath.VisitsLeft(plan.VisitsPerPeriod, used),
            invoices.Select(i => new InvoiceDto(i.Id, i.Number, i.PeriodFrom, i.PeriodTo, i.Amount, i.JoiningFee, i.Total, i.Paid, i.Status, i.DueOn, i.CreatedAt, i.ReminderSentAt)).ToList(),
            payments.Select(p => new PaymentDto(p.Id, p.Number, p.InvoiceId, p.Date, p.Amount, p.Method, p.Reference, p.RecordedAt, p.RecordedByName)).ToList(),
            visits.Select(v => new VisitDto(v.Id, v.At, v.Facility, v.ByName)).ToList());
    }

    private static string? Contact(string fullName, string? phone, string? email)
    {
        if (string.IsNullOrWhiteSpace(fullName) || fullName.Trim().Length > 128) return "Enter the member's name.";
        if (phone is { Length: > 32 }) return "The phone number is too long.";
        if (email is { } e && (e.Trim().Length > 128 || (e.Trim().Length > 0 && !e.Contains('@')))) return "Check the e-mail address.";
        return null;
    }

    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    /// <summary>Signs a guest up: the member record, a card code and the first invoice (with the joining fee). The membership starts when it is paid.</summary>
    public async Task<Result<MemberDto>> JoinAsync(JoinRequest r, CancellationToken ct)
    {
        if (await _db.Members.AsNoTracking().AnyAsync(m => m.Id == r.Id, ct)) return (await GetAsync(r.Id, ct))!;
        if (Contact(r.FullName, r.Phone, r.Email) is { } why) return Error.Validation(why);
        var plan = await _db.Plans.FirstOrDefaultAsync(p => p.Id == r.PlanId && p.CompanyId == CompanyId && p.IsActive, ct);
        if (plan is null) return Error.Validation("Choose a plan that is on sale.");
        var start = r.StartOn ?? Today;
        if (start < Today.AddDays(-31) || start > Today.AddDays(90)) return Error.Validation("The start date must be within a month before or three months after today.");
        var branch = await BranchAsync(ct);
        // The member is also a guest in the shared guest list (CRM, front desk, POS).
        Guid? guestId = r.GuestId;
        if (guestId is { } gid)
        {
            if (!(await _guests.GetAsync(CompanyId, new[] { gid }, ct)).ContainsKey(gid)) return Error.Validation("That guest was not found.");
        }
        else
        {
            var match = (await _guests.MatchesAsync(CompanyId, Clean(r.Phone), Clean(r.Email), ct)).FirstOrDefault();
            if (match is not null) guestId = match.Id;
            else
            {
                var saved = await _guests.SaveAsync(CompanyId, null, new GuestBasics(r.FullName.Trim(), Clean(r.Phone), Clean(r.Email), null, null, null, null), ct);
                if (saved.IsSuccess) guestId = saved.Value.Id;
            }
        }
        string code;
        do code = MembershipMath.NewCode(); while (await _db.Members.AnyAsync(m => m.Code == code, ct));
        var name = await NameAsync(ct);
        var m = new Member(r.Id)
        {
            CompanyId = CompanyId, BranchId = branch, Number = await _ledger.NextNumberAsync(branch, "MEM", "MEM", ct), Code = code, GuestId = guestId, FullName = r.FullName.Trim(),
            Phone = Clean(r.Phone), Email = Clean(r.Email), PlanId = plan.Id, Status = MemberStatus.Pending, JoinedOn = start, AutoRenew = r.AutoRenew, Notes = Clean(r.Notes),
            CreatedAt = _clock.UtcNow, CreatedByName = name
        };
        _db.Members.Add(m);
        await _ledger.NewInvoiceAsync(m, plan, start, plan.JoiningFee, name, ct);
        await _db.SaveChangesAsync(ct);
        await _ledger.PublishChangedAsync(m, plan, ct);
        return (await GetAsync(m.Id, ct))!;
    }

    public async Task<Result<MemberDto>> UpdateAsync(Guid id, UpdateMemberRequest r, CancellationToken ct)
    {
        if (Contact(r.FullName, r.Phone, r.Email) is { } why) return Error.Validation(why);
        var m = await _db.Members.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == CompanyId, ct);
        if (m is null) return Error.NotFound("Member");
        if (r.PlanId != m.PlanId && !await _db.Plans.AnyAsync(p => p.Id == r.PlanId && p.CompanyId == CompanyId && p.IsActive, ct)) return Error.Validation("Choose a plan that is on sale.");
        m.FullName = r.FullName.Trim(); m.Phone = Clean(r.Phone); m.Email = Clean(r.Email); m.AutoRenew = r.AutoRenew; m.Notes = Clean(r.Notes);
        m.PlanId = r.PlanId;   // applies from the next invoice; the period already paid keeps its plan's terms
        await _db.SaveChangesAsync(ct);
        return (await GetAsync(id, ct))!;
    }

    /// <summary>Ends the membership now: unpaid invoices are voided; what was paid stays paid (refunds are a separate decision).</summary>
    public async Task<Result<MemberDto>> CancelAsync(Guid id, CancelMemberRequest r, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(r.Reason)) return Error.Validation("Give the reason.");
        var m = await _db.Members.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == CompanyId, ct);
        if (m is null) return Error.NotFound("Member");
        if (m.Status == MemberStatus.Cancelled) return (await GetAsync(id, ct))!;
        foreach (var i in await _db.Invoices.Where(i => i.MemberId == id && i.Status == InvoiceStatus.Open && i.Paid == 0).ToListAsync(ct)) i.Status = InvoiceStatus.Void;
        m.Status = MemberStatus.Cancelled; m.CancelledAt = _clock.UtcNow; m.CancelReason = r.Reason.Trim().Length > 256 ? r.Reason.Trim()[..256] : r.Reason.Trim(); m.AutoRenew = false;
        await _db.SaveChangesAsync(ct);
        await _ledger.PublishChangedAsync(m, null, ct);
        return (await GetAsync(id, ct))!;
    }

    /// <summary>Raises the next period's invoice now (renewing early, or bringing a lapsed or cancelled member back).</summary>
    public async Task<Result<MemberDto>> RenewAsync(Guid id, CancellationToken ct)
    {
        var m = await _db.Members.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == CompanyId, ct);
        if (m is null) return Error.NotFound("Member");
        if (await _db.Invoices.AnyAsync(i => i.MemberId == id && i.Status == InvoiceStatus.Open, ct)) return Error.Conflict("An invoice is already open; take that payment first.");
        var plan = await _db.Plans.FirstAsync(p => p.Id == m.PlanId, ct);
        if (!plan.IsActive) return Error.Validation($"{plan.Name} is no longer on sale. Move the member to another plan first.");
        var grace = await _ledger.GraceDaysAsync(m.BranchId, ct);
        if (m.Status == MemberStatus.Cancelled)
        {
            m.CancelledAt = null; m.CancelReason = null;
            m.Status = MembershipMath.StatusOn(m.PaidThrough, Today, grace);
        }
        var start = MembershipMath.NextPeriodStart(m.PaidThrough, Today, grace);
        // Someone who never paid (or lapsed) pays the joining fee again only if they never paid at all.
        var fee = m.PaidThrough is null && !await _db.Invoices.AnyAsync(i => i.MemberId == id && i.JoiningFee > 0 && i.Status != InvoiceStatus.Void, ct) ? plan.JoiningFee : 0;
        await _ledger.NewInvoiceAsync(m, plan, start, fee, await NameAsync(ct), ct);
        await _db.SaveChangesAsync(ct);
        return (await GetAsync(id, ct))!;
    }

    public async Task<Result<MemberDto>> VoidInvoiceAsync(Guid invoiceId, CancellationToken ct)
    {
        var i = await _db.Invoices.FirstOrDefaultAsync(x => x.Id == invoiceId && x.CompanyId == CompanyId, ct);
        if (i is null) return Error.NotFound("Invoice");
        if (i.Status != InvoiceStatus.Open || i.Paid != 0) return Error.Conflict("Only an unpaid open invoice can be voided.");
        i.Status = InvoiceStatus.Void;
        await _db.SaveChangesAsync(ct);
        return (await GetAsync(i.MemberId, ct))!;
    }

    // ================= money =================

    public async Task<IReadOnlyList<PayableAccountInfo>> MoneyAccountsAsync(CancellationToken ct) =>
        (await _accounts.AccountsAsync(ct)).Where(a => a.SubType is "Cash" or "Bank" or "MobileMoney").ToList();

    /// <summary>Money taken at the desk into a cash, bank or mobile money account (Dr that account, Cr membership fees).</summary>
    public async Task<Result<MemberDto>> PayAsync(PayRequest r, CancellationToken ct)
    {
        if (await _db.Payments.AsNoTracking().FirstOrDefaultAsync(p => p.Id == r.Id, ct) is { } done) return (await GetAsync(done.MemberId, ct))!;
        var i = await _db.Invoices.FirstOrDefaultAsync(x => x.Id == r.InvoiceId && x.CompanyId == CompanyId, ct);
        if (i is null) return Error.NotFound("Invoice");
        var account = (await MoneyAccountsAsync(ct)).FirstOrDefault(a => a.Id == r.AccountId);
        if (account is null) return Error.Validation("Choose a cash, bank or mobile money account.");
        var branch = await BranchAsync(ct);
        if (account.SubType == "MobileMoney" && !_user.Has(Permissions.PaymentsManualVerify)
            && string.Equals(await _settings.GetAsync(branch, "payments.require_gateway_momo", ct), "true", StringComparison.OrdinalIgnoreCase))
            return Error.Forbidden("Mobile money is taken with the payment prompt here. Recording it by hand needs a supervisor (payments.manual_verify).");
        var date = r.Date ?? Today;
        if (date > Today) return Error.Validation("The payment date is in the future.");
        var applied = await _ledger.ApplyPaymentAsync(i, r.Id, branch, MembershipMath.R2(r.Amount), date, account.SubType, account.Id, Clean(r.Reference), null, await NameAsync(ct), ct);
        if (!applied.IsSuccess) return applied.Error;
        return (await GetAsync(i.MemberId, ct))!;
    }

    /// <summary>Starts a mobile money prompt or a payment link for an invoice; the payment is recorded by itself once the provider confirms it.</summary>
    public async Task<Result<ChargeView>> ChargeAsync(Guid invoiceId, ChargeRequest r, CancellationToken ct)
    {
        var i = await _db.Invoices.AsNoTracking().FirstOrDefaultAsync(x => x.Id == invoiceId && x.CompanyId == CompanyId, ct);
        if (i is null) return Error.NotFound("Invoice");
        if (i.Status != InvoiceStatus.Open) return Error.Conflict("The invoice is not open.");
        var m = await _db.Members.AsNoTracking().FirstAsync(x => x.Id == i.MemberId, ct);
        return await _gateway.StartAsync(new StartCharge(r.Id, CompanyId, await BranchAsync(ct), ChargePurposes.Membership, i.Id, i.Number, i.Total - i.Paid, r.Channel,
            Clean(r.Phone) ?? m.Phone, r.Network, Clean(r.Email) ?? m.Email, m.FullName, _user.UserId, await NameAsync(ct)), ct);
    }

    public Task<IReadOnlyList<ChargeView>> ChargesAsync(Guid invoiceId, CancellationToken ct) => _gateway.ForPurposeAsync(CompanyId, ChargePurposes.Membership, invoiceId, ct);

    /// <summary>Asks the provider about a charge now; when it has gone through, the payment is recorded straight away.</summary>
    public async Task<Result<MemberDto>> CheckChargeAsync(Guid invoiceId, Guid chargeId, CancellationToken ct)
    {
        var i = await _db.Invoices.AsNoTracking().FirstOrDefaultAsync(x => x.Id == invoiceId && x.CompanyId == CompanyId, ct);
        if (i is null) return Error.NotFound("Invoice");
        var c = await _gateway.CheckAsync(CompanyId, chargeId, ct);
        if (c is null || c.Purpose != ChargePurposes.Membership || c.PurposeId != invoiceId) return Error.NotFound("Charge");
        if (c.Status == "Succeeded") await _ledger.ApplyGatewayAsync(CompanyId, await BranchAsync(ct), invoiceId, chargeId, ct);
        return (await GetAsync(i.MemberId, ct))!;
    }

    // ================= the door =================

    /// <summary>
    /// Scans a member card or a day pass at a facility: lets the person in (and records the visit) or says why not. Sprint 5.5: the plan must cover the
    /// facility, and staff put at facilities can only check people in there.
    /// </summary>
    public async Task<Result<CheckInResult>> CheckInAsync(CheckInRequest r, CancellationToken ct)
    {
        var key = MembershipMath.CleanCode(r.Code);
        if (key.Length == 0) return Error.Validation("Scan the card or pass, or type its code.");
        var raw = r.Code.Trim().ToUpperInvariant();

        // Which facility the desk is at.
        var all = await _db.Facilities.AsNoTracking().Where(f => f.CompanyId == CompanyId && f.IsActive).OrderBy(f => f.SortOrder).ThenBy(f => f.Name).ToListAsync(ct);
        var assigned = _user.UserId is { } uid ? await _db.FacilityStaff.AsNoTracking().Where(s => s.UserId == uid).Select(s => s.FacilityId).ToListAsync(ct) : new List<Guid>();
        var (mine, _) = MembershipMath.FacilitiesFor(all, assigned);
        Facility? facility = null;
        if (all.Count > 0)
        {
            facility = r.FacilityId is { } fid ? mine.FirstOrDefault(f => f.Id == fid) : mine.Count == 1 ? mine[0] : null;
            if (facility is null) return r.FacilityId is null ? Error.Validation("Choose the facility you are at.") : Error.Forbidden("You do not work at that facility.");
        }
        var here = facility?.Name ?? Clean(r.Facility);
        var now = _clock.UtcNow;

        var m = await _db.Members.FirstOrDefaultAsync(x => x.CompanyId == CompanyId && (x.Code == key || x.Number == raw), ct);
        if (m is null)
        {
            var pass = await _db.DayPasses.FirstOrDefaultAsync(x => x.CompanyId == CompanyId && (x.Code == key || x.Number == raw), ct);
            if (pass is null) return Error.NotFound("Member or day pass");
            var passFacility = all.FirstOrDefault(f => f.Id == pass.FacilityId)?.Name ?? (await _db.Facilities.AsNoTracking().Where(f => f.Id == pass.FacilityId).Select(f => f.Name).FirstOrDefaultAsync(ct)) ?? "?";
            if (pass.UsedAt is { } usedAt && now - usedAt < TimeSpan.FromMinutes(2) && pass.FacilityId == facility?.Id)
                return new CheckInResult(null, "Day pass", true, null, "Already checked in.", null, null, FacilityService.Dto(pass, passFacility), here);
            if (MembershipMath.PassProblem(pass, facility?.Id ?? pass.FacilityId, passFacility, Today) is { } bad)
                return new CheckInResult(null, "Day pass", false, bad, null, null, null, FacilityService.Dto(pass, passFacility), here);
            pass.UsedAt = now; pass.UsedByName = await NameAsync(ct);
            await _db.SaveChangesAsync(ct);
            return new CheckInResult(null, "Day pass", true, null, null, null, null, FacilityService.Dto(pass, passFacility), here);
        }

        var plan = await _db.Plans.AsNoTracking().FirstAsync(p => p.Id == m.PlanId, ct);
        await _ledger.RefreshAsync(m, ct);
        var used = await _ledger.VisitsUsedAsync(m, ct);
        var left = MembershipMath.VisitsLeft(plan.VisitsPerPeriod, used);
        var owed = await _db.Invoices.Where(i => i.MemberId == m.Id && i.Status == InvoiceStatus.Open).SumAsync(i => i.Total - i.Paid, ct);
        var row = Row(m, plan.Name, owed);
        // A second scan within two minutes is the same visit.
        var recent = await _db.Visits.AsNoTracking().Where(v => v.MemberId == m.Id && v.At > now.AddMinutes(-2)).OrderByDescending(v => v.At).FirstOrDefaultAsync(ct);
        if (recent is not null && recent.FacilityId == facility?.Id)
            return new CheckInResult(row, plan.Name, true, null, "Already checked in.", left, new VisitDto(recent.Id, recent.At, recent.Facility, recent.ByName), null, here);
        if (facility is not null && !MembershipMath.Covers(plan.FacilityIds, facility.Id))
        {
            var covered = all.Where(f => plan.FacilityIds.Contains(f.Id.ToString())).Select(f => f.Name).ToList();
            await _db.SaveChangesAsync(ct);
            return new CheckInResult(row, plan.Name, false, $"The {plan.Name} plan does not include the {facility.Name}" + (covered.Count > 0 ? $" (only {string.Join(", ", covered)})." : "."),
                null, left, null, null, here);
        }
        if (MembershipMath.MayEnter(m.Status, left) is { } no) { await _db.SaveChangesAsync(ct); return new CheckInResult(row, plan.Name, false, no, null, left, null, null, here); }
        var visit = new MemberVisit { CompanyId = CompanyId, BranchId = await BranchAsync(ct), MemberId = m.Id, At = now, Facility = here, FacilityId = facility?.Id, ByName = await NameAsync(ct) };
        if (visit.Facility is { Length: > 64 }) visit.Facility = visit.Facility[..64];
        _db.Visits.Add(visit);
        await _db.SaveChangesAsync(ct);
        string? warning = m.Status == MemberStatus.PastDue ? $"Renewal unpaid since {m.PaidThrough:d MMM}; {owed:N2} due." : left is 0 ? "That was the last visit this period." : null;
        return new CheckInResult(row, plan.Name, true, null, warning, left is { } l ? l - 1 : null, new VisitDto(visit.Id, visit.At, visit.Facility, visit.ByName), null, here);
    }

    public async Task<MembershipSummary> SummaryAsync(CancellationToken ct)
    {
        var counts = await _db.Members.AsNoTracking().Where(m => m.CompanyId == CompanyId).GroupBy(m => m.Status).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N, ct);
        var week = Today.AddDays(7);
        var dueSoon = await _db.Members.AsNoTracking().CountAsync(m => m.CompanyId == CompanyId && m.Status == MemberStatus.Active && m.PaidThrough != null && m.PaidThrough <= week, ct);
        var outstanding = await _db.Invoices.AsNoTracking().Where(i => i.CompanyId == CompanyId && i.Status == InvoiceStatus.Open).SumAsync(i => i.Total - i.Paid, ct);
        var monthStart = new DateOnly(Today.Year, Today.Month, 1);
        var collected = await _db.Payments.AsNoTracking().Where(p => p.CompanyId == CompanyId && p.Date >= monthStart).SumAsync(p => p.Amount, ct);
        var dayStart = Osampim.Shared.Reporting.ReportPeriod.StartOf(Today, _clock.TimeZone);
        var visits = await _db.Visits.AsNoTracking().CountAsync(v => v.CompanyId == CompanyId && v.At >= dayStart, ct);
        return new MembershipSummary(counts.GetValueOrDefault(MemberStatus.Active), counts.GetValueOrDefault(MemberStatus.PastDue), counts.GetValueOrDefault(MemberStatus.Lapsed),
            counts.GetValueOrDefault(MemberStatus.Pending), counts.GetValueOrDefault(MemberStatus.Cancelled), dueSoon, outstanding, collected, visits);
    }
}
