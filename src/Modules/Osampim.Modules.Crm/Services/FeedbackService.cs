using Microsoft.EntityFrameworkCore;
using Osampim.Modules.Crm.Contracts;
using Osampim.Modules.Crm.Domain;
using Osampim.Modules.Crm.Persistence;
using Osampim.Shared.Results;
using Osampim.Shared.Security;

namespace Osampim.Modules.Crm.Services;

/// <summary>Compliments, complaints and suggestions from any department; complaints have a response deadline, an owner and a resolution (optionally a goodwill voucher).</summary>
public sealed class FeedbackService
{
    public static readonly string[] Departments = { "Front office", "Restaurant", "Bar", "Kitchen", "Housekeeping", "Maintenance", "Events", "Security", "Management", "Other" };
    private readonly CrmDbContext _db;
    private readonly CrmContext _ctx;
    private readonly VoucherService _vouchers;
    public FeedbackService(CrmDbContext db, CrmContext ctx, VoucherService vouchers) { _db = db; _ctx = ctx; _vouchers = vouchers; }
    private Guid CompanyId => _ctx.CompanyId;

    private static bool IsOpen(FeedbackStatus s) => s is FeedbackStatus.Open or FeedbackStatus.InProgress;
    public static FeedbackSummaryDto Summary(FeedbackItem f, DateTimeOffset now) => new(f.Id, f.Number, f.Kind, f.Channel, f.Department, f.Rating, f.Subject, f.Status, f.GuestId, f.GuestName,
        f.AssignedToName, f.ReportedAt, f.DueAt, IsOpen(f.Status) && f.DueAt is { } d && d < now);

    public async Task<IReadOnlyList<FeedbackSummaryDto>> ListAsync(FeedbackStatus? status, FeedbackKind? kind, string? department, bool openOnly, string? search, CancellationToken ct)
    {
        var q = _db.Feedback.AsNoTracking().Where(f => f.CompanyId == CompanyId);
        if (status is { } s) q = q.Where(f => f.Status == s);
        if (openOnly) q = q.Where(f => f.Status == FeedbackStatus.Open || f.Status == FeedbackStatus.InProgress);
        if (kind is { } k) q = q.Where(f => f.Kind == k);
        if (!string.IsNullOrWhiteSpace(department)) q = q.Where(f => f.Department == department);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var like = $"%{search.Trim()}%";
            q = q.Where(f => EF.Functions.ILike(f.Subject, like) || EF.Functions.ILike(f.Number, like) || (f.GuestName != null && EF.Functions.ILike(f.GuestName, like)));
        }
        // Staff who only log feedback see what they reported.
        if (!_ctx.Has(Permissions.CrmManage)) { var me = await _ctx.UserNameAsync(ct); q = q.Where(f => f.ReportedByName == me); }
        var now = _ctx.Now;
        return (await q.OrderByDescending(f => f.ReportedAt).Take(300).ToListAsync(ct)).Select(f => Summary(f, now)).ToList();
    }

    public async Task<Result<FeedbackDto>> GetAsync(Guid id, CancellationToken ct)
    {
        var f = await _db.Feedback.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == CompanyId, ct);
        if (f is null) return Error.NotFound("Feedback");
        if (!_ctx.Has(Permissions.CrmManage) && f.ReportedByName != await _ctx.UserNameAsync(ct)) return Error.NotFound("Feedback");
        VoucherDto? voucher = null;
        if (f.VoucherId is { } vid && (await _vouchers.GetAsync(vid, null, ct)) is { IsSuccess: true } v) voucher = v.Value;
        return new FeedbackDto(Summary(f, _ctx.Now), _ctx.SeesContacts ? f.Contact : CrmMath.Mask(f.Contact, f.Contact?.Contains('@') == true), f.Details, f.Reference, f.ResolvedAt, f.Resolution,
            f.AssignedTo, f.ReportedByName, voucher);
    }

    public async Task<Result<FeedbackDto>> LogAsync(LogFeedbackRequest r, CancellationToken ct)
    {
        if (await _db.Feedback.AnyAsync(f => f.Id == r.Id, ct)) return await GetAsync(r.Id, ct);
        if (string.IsNullOrWhiteSpace(r.Subject)) return Error.Validation("Give the feedback a short subject.");
        if (string.IsNullOrWhiteSpace(r.Department)) return Error.Validation("Choose the department it is about.");
        if (r.Rating is < 1 or > 5) return Error.Validation("The rating is 1 to 5.");
        string? name = string.IsNullOrWhiteSpace(r.GuestName) ? null : r.GuestName.Trim();
        if (r.GuestId is { } gid)
        {
            var g = (await _ctx.Guests.GetAsync(CompanyId, new[] { gid }, ct)).GetValueOrDefault(gid);
            if (g is null) return Error.Validation("Guest not found.");
            name = g.FullName;
        }
        var branch = await _ctx.BranchAsync(ct);
        var hours = int.TryParse(await _ctx.Settings.GetAsync(branch, "crm.feedback.response_hours", ct), out var h) ? h : 24;
        var now = _ctx.Now;
        var f = new FeedbackItem(r.Id)
        {
            CompanyId = CompanyId, BranchId = branch, Number = await _ctx.Numbers.NextAsync(branch, "FB", "FB", ct), GuestId = r.GuestId, GuestName = LoyaltyEngine.Cut(name, 128) is { Length: > 0 } n ? n : null,
            Contact = string.IsNullOrWhiteSpace(r.Contact) ? null : LoyaltyEngine.Cut(r.Contact.Trim(), 128), Kind = r.Kind, Channel = r.Channel, Department = LoyaltyEngine.Cut(r.Department.Trim(), 32),
            Rating = r.Rating, Subject = LoyaltyEngine.Cut(r.Subject.Trim(), 128), Details = string.IsNullOrWhiteSpace(r.Details) ? null : LoyaltyEngine.Cut(r.Details.Trim(), 2048),
            Reference = string.IsNullOrWhiteSpace(r.Reference) ? null : LoyaltyEngine.Cut(r.Reference.Trim(), 64), ReportedAt = now, ReportedByName = await _ctx.UserNameAsync(ct),
            // A compliment needs no follow-up; complaints must be answered within the response time.
            Status = r.Kind == FeedbackKind.Compliment ? FeedbackStatus.Closed : FeedbackStatus.Open,
            DueAt = r.Kind == FeedbackKind.Complaint ? now.AddHours(hours) : null, ResolvedAt = r.Kind == FeedbackKind.Compliment ? now : null,
        };
        _db.Feedback.Add(f);
        await _db.SaveChangesAsync(ct);
        return await GetAsync(f.Id, ct);
    }

    public async Task<Result<FeedbackDto>> AssignAsync(Guid id, AssignFeedbackRequest r, CancellationToken ct)
    {
        var f = await _db.Feedback.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == CompanyId, ct);
        if (f is null) return Error.NotFound("Feedback");
        if (!IsOpen(f.Status) && r.Status is not (FeedbackStatus.Open or FeedbackStatus.InProgress)) return Error.Conflict($"{f.Number} is {f.Status.ToString().ToLowerInvariant()}.");
        if (r.UserId is { } u)
        {
            var name = await _ctx.UserNameOfAsync(u, ct);
            if (name is null) return Error.Validation("User not found.");
            f.AssignedTo = u; f.AssignedToName = name;
            if (f.Status == FeedbackStatus.Open) f.Status = FeedbackStatus.InProgress;
        }
        if (r.Status is FeedbackStatus.Open or FeedbackStatus.InProgress)
        {
            // Reopening a resolved item clears the resolution.
            if (!IsOpen(f.Status)) { f.ResolvedAt = null; f.Resolution = null; }
            f.Status = r.Status.Value;
        }
        await _db.SaveChangesAsync(ct);
        return await GetAsync(id, ct);
    }

    public async Task<Result<FeedbackDto>> ResolveAsync(Guid id, ResolveFeedbackRequest r, CancellationToken ct)
    {
        var f = await _db.Feedback.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == CompanyId, ct);
        if (f is null) return Error.NotFound("Feedback");
        if (f.Status == FeedbackStatus.Closed) return Error.Conflict($"{f.Number} is closed.");
        if (string.IsNullOrWhiteSpace(r.Resolution)) return Error.Validation("Say how it was resolved.");
        if (r.GoodwillVoucher is > 0)
        {
            if (!_ctx.Has(Permissions.LoyaltyManage)) return Error.Forbidden("You are not allowed to give vouchers.");
            if (f.VoucherId is not null) return Error.Conflict("A goodwill voucher was already given for this feedback.");
            if (f.GuestId is null && f.GuestName is null) return Error.Validation("Record who the guest is before giving a voucher.");
            var v = await _vouchers.IssueAsync(new IssueVoucherRequest(Guid.NewGuid(), VoucherKind.Promotional, r.GoodwillVoucher.Value, 0, null, f.GuestId, f.GuestName,
                _ctx.Today.AddMonths(6), $"Goodwill for {f.Number}: {f.Subject}"), ct);
            if (!v.IsSuccess) return v.Error;
            f.VoucherId = v.Value.Id;
        }
        f.Resolution = LoyaltyEngine.Cut(r.Resolution.Trim(), 1024); f.ResolvedAt = _ctx.Now;
        f.Status = r.Close ? FeedbackStatus.Closed : FeedbackStatus.Resolved;
        await _db.SaveChangesAsync(ct);
        return await GetAsync(id, ct);
    }

    public async Task<FeedbackDashboardDto> DashboardAsync(CancellationToken ct)
    {
        var now = _ctx.Now; var since = now.AddDays(-30);
        var open = await _db.Feedback.AsNoTracking().Where(f => f.CompanyId == CompanyId && (f.Status == FeedbackStatus.Open || f.Status == FeedbackStatus.InProgress)).ToListAsync(ct);
        var recent = await _db.Feedback.AsNoTracking().Where(f => f.CompanyId == CompanyId && f.ReportedAt >= since).ToListAsync(ct);
        static decimal? Avg(IEnumerable<FeedbackItem> l) { var r = l.Where(x => x.Rating != null).Select(x => (decimal)x.Rating!.Value).ToList(); return r.Count == 0 ? null : Math.Round(r.Average(), 1); }
        var depts = recent.Select(f => f.Department).Concat(open.Select(f => f.Department)).Distinct().OrderBy(d => d)
            .Select(d => new DepartmentFeedback(d, recent.Count(f => f.Department == d && f.Kind == FeedbackKind.Complaint), recent.Count(f => f.Department == d && f.Kind == FeedbackKind.Compliment),
                Avg(recent.Where(f => f.Department == d)), open.Count(f => f.Department == d))).ToList();
        return new FeedbackDashboardDto(open.Count, open.Count(f => f.DueAt < now), recent.Count(f => f.Kind == FeedbackKind.Complaint), recent.Count(f => f.Kind == FeedbackKind.Compliment),
            Avg(recent), depts, open.OrderBy(f => f.DueAt ?? DateTimeOffset.MaxValue).ThenBy(f => f.ReportedAt).Take(20).Select(f => Summary(f, now)).ToList());
    }
}
