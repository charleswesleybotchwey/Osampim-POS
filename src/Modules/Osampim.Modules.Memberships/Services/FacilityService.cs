using Microsoft.EntityFrameworkCore;
using Osampim.Modules.Accounting.Contracts;
using Osampim.Modules.Memberships.Domain;
using Osampim.Modules.Memberships.Persistence;
using Osampim.Modules.Organisation.Contracts;
using Osampim.Shared.Abstractions;
using Osampim.Shared.Results;
using Osampim.Shared.Security;

namespace Osampim.Modules.Memberships.Services;

public sealed record FacilityDto(Guid Id, string Code, string Name, string? Description, bool DayPassEnabled, decimal DayPassPrice, bool IsActive, int SortOrder,
    IReadOnlyList<Guid> StaffIds, int VisitsToday);
public sealed record SaveFacilityRequest(string Code, string Name, string? Description, bool DayPassEnabled, decimal DayPassPrice, bool IsActive, int SortOrder, List<Guid>? StaffIds);
public sealed record StaffOption(Guid Id, string Name);
public sealed record DayPassDto(Guid Id, string Number, string Code, Guid FacilityId, string FacilityName, string FullName, string? Phone, DateOnly ValidOn, decimal Price, string Method,
    string? Reference, DateTimeOffset SoldAt, string SoldByName, DateTimeOffset? UsedAt, string? UsedByName, DateTimeOffset? VoidedAt, string? VoidReason);
public sealed record SellDayPassRequest(Guid Id, Guid FacilityId, string FullName, string? Phone, DateOnly? ValidOn, Guid AccountId, string? Reference);
public sealed record VoidDayPassRequest(string Reason);
/// <summary>What the person at a facility desk works with: the facilities they may use and the money accounts they may take payment into.</summary>
public sealed record DeskInfo(IReadOnlyList<FacilityDto> Facilities, bool Restricted, IReadOnlyList<PayableAccountInfo> Accounts, bool CanSell, bool CanManage);

/// <summary>
/// Sprint 5.5 — facilities (gym, pool, spa…): which plans cover them, who works at them, and day passes for people who are not members.
/// </summary>
public sealed class FacilityService
{
    private readonly MembershipsDbContext _db;
    private readonly MembershipLedger _ledger;
    private readonly ICurrentUser _user;
    private readonly IClock _clock;
    private readonly IBranchDirectory _branches;
    private readonly IUserDirectory _users;
    private readonly IPayablesGateway _accounts;
    private readonly IJournalPoster _journals;
    private readonly ISettingsReader _settings;

    public FacilityService(MembershipsDbContext db, MembershipLedger ledger, ICurrentUser user, IClock clock, IBranchDirectory branches, IUserDirectory users, IPayablesGateway accounts,
        IJournalPoster journals, ISettingsReader settings)
    {
        _db = db; _ledger = ledger; _user = user; _clock = clock; _branches = branches; _users = users; _accounts = accounts; _journals = journals; _settings = settings;
    }

    private Guid CompanyId => _user.CompanyId ?? throw new InvalidOperationException("No tenant in token.");
    private DateOnly Today => DateOnly.FromDateTime(_clock.Now.DateTime);
    private async Task<Guid> BranchAsync(CancellationToken ct) =>
        _user.BranchId ?? (await _branches.GetDefaultAsync(ct))?.BranchId ?? throw new InvalidOperationException("No branch is set up.");
    private async Task<string> NameAsync(CancellationToken ct) =>
        _user.UserId is { } id && (await _users.GetNamesAsync(new[] { id }, ct)).TryGetValue(id, out var n) ? n : _user.Username ?? "System";
    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    // ================= facilities =================

    public async Task<IReadOnlyList<FacilityDto>> ListAsync(bool activeOnly, CancellationToken ct)
    {
        var q = _db.Facilities.AsNoTracking().Where(f => f.CompanyId == CompanyId);
        if (activeOnly) q = q.Where(f => f.IsActive);
        var list = await q.OrderBy(f => f.SortOrder).ThenBy(f => f.Name).ToListAsync(ct);
        var ids = list.Select(f => f.Id).ToList();
        var staff = (await _db.FacilityStaff.AsNoTracking().Where(s => ids.Contains(s.FacilityId)).ToListAsync(ct)).ToLookup(s => s.FacilityId, s => s.UserId);
        var dayStart = Osampim.Shared.Reporting.ReportPeriod.StartOf(Today, _clock.TimeZone);
        var visits = await _db.Visits.AsNoTracking().Where(v => v.CompanyId == CompanyId && v.At >= dayStart && v.FacilityId != null)
            .GroupBy(v => v.FacilityId!.Value).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N, ct);
        var passes = await _db.DayPasses.AsNoTracking().Where(p => p.CompanyId == CompanyId && p.UsedAt >= dayStart)
            .GroupBy(p => p.FacilityId).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N, ct);
        return list.Select(f => new FacilityDto(f.Id, f.Code, f.Name, f.Description, f.DayPassEnabled, f.DayPassPrice, f.IsActive, f.SortOrder, staff[f.Id].ToList(),
            visits.GetValueOrDefault(f.Id) + passes.GetValueOrDefault(f.Id))).ToList();
    }

    public async Task<Result<FacilityDto>> SaveAsync(Guid? id, SaveFacilityRequest r, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(r.Name) || r.Name.Trim().Length > 64) return Error.Validation("Name the facility, e.g. Gym or Swimming pool.");
        var code = await Osampim.Shared.Codes.PickAsync(r.Code, r.Name, c => _db.Facilities.AnyAsync(x => x.CompanyId == CompanyId && x.Code == c && x.Id != id, ct));
        if (code.Length > 16) return Error.Validation("A facility's code is at most 16 characters.");
        if (string.IsNullOrWhiteSpace(r.Name) || r.Name.Trim().Length > 64) return Error.Validation("Name the facility, e.g. Gym or Swimming pool.");
        if (r.DayPassPrice < 0 || (r.DayPassEnabled && r.DayPassPrice <= 0)) return Error.Validation("Set the day pass price, or turn day passes off.");
        if (await _db.Facilities.AnyAsync(f => f.CompanyId == CompanyId && f.Code == code && f.Id != id, ct)) return Error.Conflict($"Another facility uses the code {code}.");
        var f = id is null ? null : await _db.Facilities.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == CompanyId, ct);
        if (id is not null && f is null) return Error.NotFound("Facility");
        if (f is null) { f = new Facility { CompanyId = CompanyId }; _db.Facilities.Add(f); }
        f.Code = code; f.Name = r.Name.Trim(); f.Description = Clean(r.Description); f.DayPassEnabled = r.DayPassEnabled; f.DayPassPrice = MembershipMath.R2(r.DayPassPrice);
        f.IsActive = r.IsActive; f.SortOrder = r.SortOrder;
        if (r.StaffIds is { } wanted)
        {
            var current = await _db.FacilityStaff.Where(s => s.FacilityId == f.Id).ToListAsync(ct);
            _db.FacilityStaff.RemoveRange(current.Where(s => !wanted.Contains(s.UserId)));
            foreach (var u in wanted.Distinct().Where(u => current.All(s => s.UserId != u)))
                _db.FacilityStaff.Add(new FacilityStaff { CompanyId = CompanyId, FacilityId = f.Id, UserId = u });
        }
        await _db.SaveChangesAsync(ct);
        return (await ListAsync(false, ct)).First(x => x.Id == f.Id);
    }

    /// <summary>People who can be put at a facility: everyone allowed to check members in.</summary>
    public async Task<IReadOnlyList<StaffOption>> StaffOptionsAsync(CancellationToken ct) =>
        (await _users.WithPermissionAsync(Permissions.MembershipsCheckIn, null, ct)).Select(u => new StaffOption(u.Id, u.Name)).OrderBy(u => u.Name).ToList();

    /// <summary>
    /// The facilities this person may work at: the ones they are put at, or all of them when they are put at none (managers, front desk).
    /// </summary>
    public async Task<(IReadOnlyList<Facility> Facilities, bool Restricted)> MineAsync(CancellationToken ct)
    {
        var all = await _db.Facilities.AsNoTracking().Where(f => f.CompanyId == CompanyId && f.IsActive).OrderBy(f => f.SortOrder).ThenBy(f => f.Name).ToListAsync(ct);
        if (_user.UserId is not { } uid) return (all, false);
        var mine = await _db.FacilityStaff.AsNoTracking().Where(s => s.UserId == uid).Select(s => s.FacilityId).ToListAsync(ct);
        return MembershipMath.FacilitiesFor(all, mine);
    }

    public async Task<DeskInfo> DeskAsync(CancellationToken ct)
    {
        var (mine, restricted) = await MineAsync(ct);
        var ids = mine.Select(f => f.Id).ToHashSet();
        var dtos = (await ListAsync(true, ct)).Where(f => ids.Contains(f.Id)).ToList();
        var canSell = _user.Has(Permissions.MembershipsDayPass);
        return new DeskInfo(dtos, restricted, canSell ? await MoneyAccountsAsync(ct) : Array.Empty<PayableAccountInfo>(), canSell, _user.Has(Permissions.MembershipsManage));
    }

    private async Task<IReadOnlyList<PayableAccountInfo>> MoneyAccountsAsync(CancellationToken ct) =>
        (await _accounts.AccountsAsync(ct)).Where(a => a.SubType is "Cash" or "Bank" or "MobileMoney").ToList();

    // ================= day passes =================

    public async Task<IReadOnlyList<DayPassDto>> PassesAsync(DateOnly? on, CancellationToken ct)
    {
        var day = on ?? Today;
        var (mine, restricted) = await MineAsync(ct);
        var ids = mine.Select(f => f.Id).ToList();
        var q = _db.DayPasses.AsNoTracking().Where(p => p.CompanyId == CompanyId && p.ValidOn == day);
        if (restricted) q = q.Where(p => ids.Contains(p.FacilityId));
        var rows = await q.OrderByDescending(p => p.SoldAt).ToListAsync(ct);
        return await DtosAsync(rows, ct);
    }

    private async Task<List<DayPassDto>> DtosAsync(List<DayPass> rows, CancellationToken ct)
    {
        var names = await _db.Facilities.AsNoTracking().Where(f => f.CompanyId == CompanyId).ToDictionaryAsync(f => f.Id, f => f.Name, ct);
        return rows.Select(p => Dto(p, names.GetValueOrDefault(p.FacilityId) ?? "?")).ToList();
    }

    public static DayPassDto Dto(DayPass p, string facility) => new(p.Id, p.Number, p.Code, p.FacilityId, facility, p.FullName, p.Phone, p.ValidOn, p.Price, p.Method, p.Reference,
        p.SoldAt, p.SoldByName, p.UsedAt, p.UsedByName, p.VoidedAt, p.VoidReason);

    /// <summary>Sells a pass for one facility on one day, paid at the desk (Dr the money account, Cr membership fees).</summary>
    public async Task<Result<DayPassDto>> SellAsync(SellDayPassRequest r, CancellationToken ct)
    {
        if (await _db.DayPasses.AsNoTracking().FirstOrDefaultAsync(p => p.Id == r.Id, ct) is { } done) return (await DtosAsync(new() { done }, ct))[0];
        var (mine, _) = await MineAsync(ct);
        var f = mine.FirstOrDefault(x => x.Id == r.FacilityId);
        if (f is null) return Error.Forbidden("You do not work at that facility.");
        if (!f.DayPassEnabled || f.DayPassPrice <= 0) return Error.Validation($"{f.Name} does not sell day passes. Turn them on under Memberships → Facilities.");
        if (string.IsNullOrWhiteSpace(r.FullName) || r.FullName.Trim().Length > 128) return Error.Validation("Enter the visitor's name.");
        var day = r.ValidOn ?? Today;
        if (day < Today || day > Today.AddDays(60)) return Error.Validation("A day pass is for today or a day in the next 60 days.");
        var account = (await MoneyAccountsAsync(ct)).FirstOrDefault(a => a.Id == r.AccountId);
        if (account is null) return Error.Validation("Choose where the money went: a cash, bank or mobile money account.");
        var branch = await BranchAsync(ct);
        if (account.SubType == "MobileMoney" && !_user.Has(Permissions.PaymentsManualVerify)
            && string.Equals(await _settings.GetAsync(branch, "payments.require_gateway_momo", ct), "true", StringComparison.OrdinalIgnoreCase))
            return Error.Forbidden("Mobile money is taken with the payment prompt here. Recording it by hand needs a supervisor (payments.manual_verify).");
        string code;
        do code = MembershipMath.NewCode(); while (await _db.DayPasses.AnyAsync(p => p.Code == code, ct) || await _db.Members.AnyAsync(m => m.Code == code, ct));
        var by = await NameAsync(ct);
        var p = new DayPass(r.Id)
        {
            CompanyId = CompanyId, BranchId = branch, Number = await _ledger.NextNumberAsync(branch, "MDP", "DP", ct), Code = code, FacilityId = f.Id, FullName = r.FullName.Trim(),
            Phone = Clean(r.Phone), ValidOn = day, Price = f.DayPassPrice, Method = account.SubType, AccountId = account.Id, Reference = Clean(r.Reference), SoldAt = _clock.UtcNow, SoldByName = by,
        };
        p.JournalId = await _journals.PostAsync(new JournalPostRequest(CompanyId, branch, Today, "DayPass", p.Id.ToString(), $"Day pass {p.Number} {f.Name}", new[]
        {
            new JournalPostLine(null, account.Id, p.Price, 0, $"{p.Number} {p.FullName}"),
            new JournalPostLine("revenue.memberships", null, 0, p.Price, $"Day pass {f.Name}"),
        }, p.Reference ?? p.Number), ct);
        _db.DayPasses.Add(p);
        await _db.SaveChangesAsync(ct);
        return Dto(p, f.Name);
    }

    /// <summary>Cancels an unused pass (the money is given back outside the system); the takings are reversed.</summary>
    public async Task<Result<DayPassDto>> VoidAsync(Guid id, VoidDayPassRequest r, CancellationToken ct)
    {
        var p = await _db.DayPasses.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == CompanyId, ct);
        if (p is null) return Error.NotFound("Day pass");
        if (p.VoidedAt is not null) return (await DtosAsync(new() { p }, ct))[0];
        if (p.UsedAt is not null) return Error.Conflict("The pass has been used.");
        if (string.IsNullOrWhiteSpace(r.Reason)) return Error.Validation("Say why the pass is cancelled.");
        p.VoidedAt = _clock.UtcNow; p.VoidReason = r.Reason.Trim()[..Math.Min(r.Reason.Trim().Length, 256)];
        if (p.AccountId is { } a)
            await _journals.PostAsync(new JournalPostRequest(CompanyId, p.BranchId, Today, "DayPassVoid", p.Id.ToString(), $"Day pass {p.Number} cancelled", new[]
            {
                new JournalPostLine("revenue.memberships", null, p.Price, 0, $"Day pass {p.Number} cancelled"),
                new JournalPostLine(null, a, 0, p.Price, $"{p.Number} {p.FullName} refunded"),
            }, p.Number), ct);
        await _db.SaveChangesAsync(ct);
        return (await DtosAsync(new() { p }, ct))[0];
    }
}
