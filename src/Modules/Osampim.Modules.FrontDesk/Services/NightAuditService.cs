using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Osampim.Modules.FrontDesk.Domain;
using Osampim.Modules.FrontDesk.Dtos;
using Osampim.Modules.FrontDesk.Persistence;
using Osampim.Modules.Organisation.Contracts;
using Osampim.Shared.Abstractions;
using Osampim.Shared.Results;

namespace Osampim.Modules.FrontDesk.Services;

/// <summary>
/// Closes a business date: arrivals that never came become no-shows (or block the audit), each in-house room is charged
/// the night (overstays roll on at the last rate), the day's statistics are frozen in an audit pack, and the business date moves on.
/// </summary>
public sealed class NightAuditService
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly FrontDeskDbContext _db;
    private readonly FrontDeskScope _scope;
    private readonly ReservationService _res;
    private readonly FrontOfficeService _office;
    private readonly ICurrentUser _user;
    private readonly IClock _clock;
    private readonly ISettingsReader _settings;
    private readonly IUserDirectory _users;

    public NightAuditService(FrontDeskDbContext db, FrontDeskScope scope, ReservationService res, FrontOfficeService office, ICurrentUser user, IClock clock,
        ISettingsReader settings, IUserDirectory users)
    {
        _db = db; _scope = scope; _res = res; _office = office; _user = user; _clock = clock; _settings = settings; _users = users;
    }

    private async Task<bool> AutoNoShowAsync(Guid branch, CancellationToken ct)
    {
        var v = await _settings.GetAsync(branch, "frontdesk.auto_no_show", ct);
        return v is null || string.Equals(v, "true", StringComparison.OrdinalIgnoreCase);
    }

    private IQueryable<Reservation> PendingArrivals(Guid branch, DateOnly date) =>
        _db.Reservations.Where(r => r.BranchId == branch && (r.Status == ReservationStatus.Tentative || r.Status == ReservationStatus.Confirmed) && r.Arrival <= date);

    public async Task<AuditPreviewDto> PreviewAsync(CancellationToken ct)
    {
        var branch = await _scope.BranchIdAsync(ct);
        var date = (await _office.BusinessDayAsync(branch, ct)).Date;
        var auto = await AutoNoShowAsync(branch, ct);
        var stays = await _db.Stays.AsNoTracking().Where(s => s.BranchId == branch && s.Status == StayStatus.InHouse).ToListAsync(ct);
        var pending = await PendingArrivals(branch, date).CountAsync(ct);
        var overstays = stays.Count(s => s.Departure <= date);
        var dueOut = stays.Count(s => s.Departure == date.AddDays(1));
        var warnings = new List<string>();
        string? blocker = null;
        if (date > _res.Today) blocker = $"The business date {date:ddd d MMM} has not started yet; the audit for it runs after midnight.";
        else if (pending > 0 && !auto) blocker = $"{pending} arrival(s) for {date:d MMM} or earlier are not checked in. Check them in, cancel them or mark them no-show first.";
        if (pending > 0 && auto) warnings.Add($"{pending} booking(s) that did not arrive will be marked no-show with their fee.");
        if (overstays > 0) warnings.Add($"{overstays} guest(s) were due to leave and are still in house; their stay will be extended a night at the last rate.");
        var open = await _db.Folios.AsNoTracking().Where(f => f.BranchId == branch && f.Status == FolioStatus.Open && f.StayId == null && f.Balance != 0).CountAsync(ct);
        if (open > 0) warnings.Add($"{open} non-room folio(s) carry a balance.");
        if (date == _res.Today && _clock.Now.Hour < 18) warnings.Add("It is still early on the business date; rooms are usually audited late at night.");
        return new AuditPreviewDto(date, blocker is null, blocker, stays.Count, stays.Count, pending, overstays, dueOut, auto, warnings);
    }

    public async Task<Result<NightAuditReportDto>> RunAsync(CancellationToken ct)
    {
        var branch = await _scope.BranchIdAsync(ct);
        var auto = await AutoNoShowAsync(branch, ct);
        var runBy = _user.UserId is { } uid ? (await _users.GetNamesAsync(new[] { uid }, ct)).GetValueOrDefault(uid) : null;

        return await _res.LockedAsync<NightAuditReportDto>(branch, async () =>
        {
            var day = await _office.BusinessDayAsync(branch, ct);
            var date = day.Date;
            if (date > _res.Today) return Error.Conflict($"The audit for {date.AddDays(-1):d MMM} has already run. The next one is for {date:ddd d MMM}, after midnight.");
            if (await _db.NightAudits.AnyAsync(a => a.BranchId == branch && a.BusinessDate == date, ct)) return Error.Conflict($"The audit for {date:d MMM} has already run.");
            var notes = new List<string>();

            // 1. Arrivals that never came.
            var pendingIds = await PendingArrivals(branch, date).Select(r => r.Id).ToListAsync(ct);
            if (pendingIds.Count > 0 && !auto) return Error.Conflict($"{pendingIds.Count} arrival(s) are not checked in. Check them in, cancel them or mark them no-show first.");
            var noShowNumbers = new List<string>();
            foreach (var id in pendingIds)
            {
                var r = (await _res.LoadAsync(id, tracking: true, ct))!;
                await _res.ApplyNoShowAsync(r, false, $"No-show (night audit {date:d MMM yyyy})", ct);
                noShowNumbers.Add($"{r.Number} · {r.Guest.FullName} · fee GH₵{r.NoShowFee:N2}");
            }

            // 2. Charge the night for each in-house room.
            // Guests who arrived after this business date (the audit is catching up) are not charged or counted for it.
            var stays = await _db.Stays.Where(s => s.BranchId == branch && s.Status == StayStatus.InHouse && s.Arrival <= date).ToListAsync(ct);
            var roomIds = stays.Select(s => s.RoomId).ToList();
            var rooms = await _db.Rooms.AsNoTracking().Where(r => roomIds.Contains(r.Id)).ToDictionaryAsync(r => r.Id, ct);
            var lineIds = stays.Select(s => s.ReservationRoomId).ToList();
            var lines = await _db.ReservationRooms.Include(l => l.Nights).Include(l => l.Reservation).Where(l => lineIds.Contains(l.Id)).ToDictionaryAsync(l => l.Id, ct);
            var folioIds = stays.Select(s => s.FolioId).ToList();
            var folios = await _db.Folios.Include(f => f.Postings).Where(f => folioIds.Contains(f.Id)).ToDictionaryAsync(f => f.Id, ct);
            var inHouse = new List<AuditRoomDto>();
            foreach (var s in stays)
            {
                var line = lines[s.ReservationRoomId];
                var roomNo = rooms.GetValueOrDefault(s.RoomId)?.Number ?? "?";
                if (s.Departure <= date)
                {
                    _office.ExtendAtLastRate(line, date.AddDays(1));
                    s.Departure = line.Departure;
                    // Load the whole booking (all rooms and deposits) before recomputing its totals.
                    var full = await _res.LoadAsync(line.ReservationId, tracking: true, ct);
                    ReservationService.Recalculate(full!); full!.Version++;
                    notes.Add($"Room {roomNo} ({s.GuestName}) stayed past departure; extended to {s.Departure:d MMM}.");
                }
                await _office.PostNightsAsync(folios[s.FolioId], line, roomNo, date.AddDays(1), date, ct);
                var folio = folios[s.FolioId];
                inHouse.Add(new AuditRoomDto(roomNo, s.GuestName, line.Reservation.Number, line.Nights.FirstOrDefault(n => n.Date == date)?.Rate ?? 0m, folio.Balance));
            }
            await _db.SaveChangesAsync(ct);

            // 3. Statistics for the date.
            var postings = await _db.FolioPostings.AsNoTracking().Where(p => p.BusinessDate == date && p.Folio.BranchId == branch).ToListAsync(ct);
            var totalRooms = await _db.Rooms.CountAsync(r => r.BranchId == branch && r.IsActive, ct);
            var ooo = await _db.RoomBlocks.CountAsync(b => b.BranchId == branch && b.Kind == BlockKind.OutOfOrder && b.From <= date && b.To > date, ct);
            var available = Math.Max(0, totalRooms - ooo);
            var sold = stays.Count;
            // Reversals and allowances count against revenue; reversed payments count against payments.
            var reversedIds = postings.Where(p => p.ReversalOfId != null).Select(p => p.ReversalOfId!.Value).ToList();
            var reversedKinds = await _db.FolioPostings.AsNoTracking().Where(p => reversedIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Kind, ct);
            PostingKind KindOf(FolioPosting p) => p.ReversalOfId is { } o && reversedKinds.TryGetValue(o, out var k) ? k : p.Kind;
            bool IsMoney(PostingKind k) => k is PostingKind.Payment or PostingKind.Refund;
            var charges = postings.Where(p => KindOf(p) is PostingKind.Room or PostingKind.Tax or PostingKind.Extra or PostingKind.Pos or PostingKind.Fee or PostingKind.Adjustment).ToList();
            var roomRevenue = StayMath.R2(charges.Where(p => KindOf(p) == PostingKind.Room).Sum(p => p.Amount));
            var taxTotal = StayMath.R2(charges.Sum(p => p.TaxAmount));
            var other = StayMath.R2(charges.Where(p => KindOf(p) is PostingKind.Extra or PostingKind.Pos or PostingKind.Fee or PostingKind.Adjustment).Sum(p => p.Amount));
            var revenueByKind = charges.GroupBy(p => p.ReversalOfId == null && p.Kind == PostingKind.Adjustment ? PostingKind.Adjustment : KindOf(p)).OrderBy(g => g.Key)
                .Select(g => new AuditLineDto(KindLabel(g.Key), $"{g.Count()} posting(s)", StayMath.R2(g.Sum(p => p.Amount)))).ToList();

            var (from, to) = LocalDay(date);
            var deposits = await _db.ReservationDeposits.AsNoTracking().Where(d => d.Reservation.BranchId == branch && d.ReceivedAt >= from && d.ReceivedAt < to).ToListAsync(ct);
            var invoicePays = await _db.InvoicePayments.AsNoTracking().Where(p => p.Invoice.BranchId == branch && p.ReceivedAt >= from && p.ReceivedAt < to).ToListAsync(ct);
            var money = postings.Where(p => IsMoney(KindOf(p)) && p.Method != null).Select(p => (Method: p.Method!.Value, Amount: -p.Amount))
                .Concat(deposits.Select(d => (d.Method, d.Amount))).Concat(invoicePays.Select(p => (p.Method, p.Amount))).ToList();
            var paymentsByMethod = money.GroupBy(m => m.Method).OrderBy(g => g.Key)
                .Select(g => new AuditLineDto(FrontOfficeService.Label(g.Key), $"{g.Count()} receipt(s)", StayMath.R2(g.Sum(x => x.Amount)))).ToList();
            var paymentsTotal = StayMath.R2(money.Sum(m => m.Amount));

            var arrivals = await _db.Stays.CountAsync(s => s.BranchId == branch && s.Arrival == date, ct);
            var departures = await _db.Stays.CountAsync(s => s.BranchId == branch && s.Status == StayStatus.CheckedOut && s.Departure == date, ct);
            var noShows = await _db.Reservations.CountAsync(r => r.BranchId == branch && r.Status == ReservationStatus.NoShow && (r.Arrival == date || pendingIds.Contains(r.Id)), ct);
            var (occ, adr, revpar) = AuditMath.Stats(available, sold, roomRevenue);

            var report = new NightAuditReportDto(date, _clock.UtcNow, runBy, available, sold, occ, adr, revpar, roomRevenue, taxTotal, other, paymentsTotal,
                arrivals, departures, noShows, ooo, revenueByKind, paymentsByMethod, inHouse.OrderBy(r => r.RoomNumber.Length).ThenBy(r => r.RoomNumber).ToList(), noShowNumbers, notes);
            _db.NightAudits.Add(new NightAudit
            {
                CompanyId = _scope.CompanyId, BranchId = branch, BusinessDate = date, RunAt = _clock.UtcNow, RunBy = _user.UserId, RunByName = runBy,
                RoomsAvailable = available, RoomsSold = sold, RoomRevenue = roomRevenue, TaxTotal = taxTotal, OtherRevenue = other, Payments = paymentsTotal,
                Arrivals = arrivals, Departures = departures, NoShows = noShows, Report = JsonSerializer.Serialize(report, Json)
            });
            day.Date = date.AddDays(1); day.UpdatedAt = _clock.UtcNow;
            await _db.SaveChangesAsync(ct);
            return report;
        }, ct);
    }

    private static string KindLabel(PostingKind k) => k switch
    {
        PostingKind.Room => "Rooms", PostingKind.Tax => "Taxes added to rates", PostingKind.Extra => "Extras", PostingKind.Pos => "Restaurant & bar charges",
        PostingKind.Fee => "Fees", PostingKind.Adjustment => "Allowances", _ => k.ToString()
    };

    private (DateTimeOffset From, DateTimeOffset To) LocalDay(DateOnly date)
    {
        var start = date.ToDateTime(TimeOnly.MinValue);
        var offset = _clock.TimeZone.GetUtcOffset(start);
        var from = new DateTimeOffset(start, offset);
        return (from.ToUniversalTime(), from.AddDays(1).ToUniversalTime());
    }

    public async Task<IReadOnlyList<NightAuditSummaryDto>> ListAsync(int take, CancellationToken ct)
    {
        var branch = await _scope.BranchIdAsync(ct);
        return await _db.NightAudits.AsNoTracking().Where(a => a.BranchId == branch).OrderByDescending(a => a.BusinessDate).Take(Math.Clamp(take, 1, 400))
            .Select(a => new NightAuditSummaryDto(a.Id, a.BusinessDate, a.RunAt, a.RunByName, a.RoomsSold, a.RoomsAvailable, a.RoomRevenue, a.OtherRevenue, a.Payments)).ToListAsync(ct);
    }

    public async Task<NightAuditReportDto?> GetAsync(DateOnly date, CancellationToken ct)
    {
        var branch = await _scope.BranchIdAsync(ct);
        var json = await _db.NightAudits.AsNoTracking().Where(a => a.BranchId == branch && a.BusinessDate == date).Select(a => a.Report).FirstOrDefaultAsync(ct);
        return json is null ? null : JsonSerializer.Deserialize<NightAuditReportDto>(json, Json);
    }

    /// <summary>Money taken by each user at the front office: folio payments and refunds, booking deposits, invoice payments.</summary>
    public async Task<CashierReportDto> CashierAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        var branch = await _scope.BranchIdAsync(ct);
        if (to < from) (from, to) = (to, from);
        var (start, _) = LocalDay(from);
        var (_, end) = LocalDay(to);
        var postings = await _db.FolioPostings.AsNoTracking()
            .Where(p => p.Folio.BranchId == branch && p.BusinessDate >= from && p.BusinessDate <= to && (p.Kind == PostingKind.Payment || p.Kind == PostingKind.Refund) && p.Method != null)
            .Select(p => new { p.PostedBy, Method = p.Method!.Value, p.Kind, p.Amount, p.ReversalOfId }).ToListAsync(ct);
        var reversals = await _db.FolioPostings.AsNoTracking()
            .Where(p => p.Folio.BranchId == branch && p.BusinessDate >= from && p.BusinessDate <= to && p.Kind == PostingKind.Adjustment && p.ReversalOfId != null && p.Method != null)
            .Select(p => new { p.PostedBy, Method = p.Method!.Value, p.Amount }).ToListAsync(ct);
        var deposits = await _db.ReservationDeposits.AsNoTracking().Where(d => d.Reservation.BranchId == branch && d.ReceivedAt >= start && d.ReceivedAt < end)
            .Select(d => new { d.ReceivedBy, d.Method, d.Amount }).ToListAsync(ct);
        var invoice = await _db.InvoicePayments.AsNoTracking().Where(p => p.Invoice.BranchId == branch && p.ReceivedAt >= start && p.ReceivedAt < end)
            .Select(p => new { p.ReceivedBy, p.Method, p.Amount }).ToListAsync(ct);
        var dayUse = await _db.DayUseCharges.AsNoTracking().Where(c => c.BranchId == branch && c.BusinessDate >= from && c.BusinessDate <= to && c.Stay.VoidedAt == null)
            .Select(c => new { c.ByUserId, c.Method, c.Amount }).ToListAsync(ct);
        var rows = postings.Select(p => (User: p.PostedBy, p.Method, Kind: p.Kind == PostingKind.Payment ? "Folio payment" : "Folio refund", Amount: -p.Amount))
            .Concat(reversals.Select(p => (User: p.PostedBy, p.Method, Kind: "Payment reversed", Amount: -p.Amount)))
            .Concat(deposits.Select(d => (User: d.ReceivedBy, d.Method, Kind: d.Amount >= 0 ? "Booking deposit" : "Deposit refund", d.Amount)))
            .Concat(invoice.Select(p => (User: p.ReceivedBy, p.Method, Kind: "Invoice payment", p.Amount)))
            .Concat(dayUse.Select(c => (User: c.ByUserId, c.Method, Kind: "Day use", c.Amount))).ToList();
        var names = await _users.GetNamesAsync(rows.Where(r => r.User != null).Select(r => r.User!.Value).Distinct(), ct);
        var lines = rows.GroupBy(r => (r.User, r.Method, r.Kind))
            .Select(g => new CashierLineDto(g.Key.User is { } u ? names.GetValueOrDefault(u) ?? "Unknown" : "System", g.Key.Method, g.Key.Kind, g.Count(), StayMath.R2(g.Sum(x => x.Amount))))
            .OrderBy(l => l.User).ThenBy(l => l.Method).ThenBy(l => l.Kind).ToList();
        return new CashierReportDto(from, to, lines, StayMath.R2(lines.Sum(l => l.Amount)));
    }
}
