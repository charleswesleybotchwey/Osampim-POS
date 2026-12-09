using Microsoft.EntityFrameworkCore;
using Osampim.Modules.FrontDesk.Domain;
using Osampim.Modules.FrontDesk.Persistence;
using Osampim.Shared.Abstractions;

namespace Osampim.Modules.FrontDesk.Services;

/// <summary>
/// Sprint 4.5 — rooms for the owners' cloud dashboard: rooms available and sold, room revenue (posted by the night audit; before the audit,
/// the night's booked rates, flagged as an estimate), arrivals, departures, other folio charges, and right now: guests in house,
/// open guest requests and what open folios owe.
/// </summary>
public sealed class FrontDeskSiteMetrics : ISiteMetricsSource
{
    private readonly FrontDeskDbContext _db;
    public FrontDeskSiteMetrics(FrontDeskDbContext db) { _db = db; }

    /// <summary>A stay occupies the night of <paramref name="night"/> when its dates cover it and it had not checked out before the next day began.</summary>
    public static bool Occupies(DateOnly arrival, DateOnly departure, DateTimeOffset? checkedOutAt, DateTimeOffset nextDayStartUtc, DateOnly night) =>
        arrival <= night && night < departure && (checkedOutAt is null || checkedOutAt >= nextDayStartUtc);

    public async Task CollectAsync(SiteMetricsRequest r, SiteMetricsResult into, CancellationToken ct)
    {
        var d = r.Date;
        var rooms = await _db.Rooms.AsNoTracking().CountAsync(x => x.CompanyId == r.CompanyId && x.BranchId == r.BranchId && x.IsActive, ct);
        if (rooms == 0) return;   // no rooms here: a restaurant or bar only
        var ooo = await _db.RoomBlocks.AsNoTracking().Where(b => b.BranchId == r.BranchId && b.Kind == BlockKind.OutOfOrder && b.From <= d && b.To > d)
            .Select(b => b.RoomId).Distinct().CountAsync(ct);
        var stays = await _db.Stays.AsNoTracking().Where(s => s.CompanyId == r.CompanyId && s.BranchId == r.BranchId && s.Arrival <= d && s.Departure > d)
            .Select(s => new { s.ReservationRoomId, s.Arrival, s.Departure, s.CheckedOutAt }).ToListAsync(ct);
        // Checked out during the day (before the night began) means the room was not sold that night.
        var occupied = stays.Where(s => Occupies(s.Arrival, s.Departure, s.CheckedOutAt, r.ToUtc, d)).ToList();
        into.Set("rooms.total", rooms).Set("rooms.available", Math.Max(0, rooms - ooo)).Set("rooms.out_of_order", ooo).Set("rooms.occupied", occupied.Count);

        var posted = await _db.FolioPostings.AsNoTracking()
            .Where(p => p.Folio.CompanyId == r.CompanyId && p.Folio.BranchId == r.BranchId && p.Kind == PostingKind.Room && p.SourceDate == d)
            .Select(p => p.Amount).ToListAsync(ct);
        if (posted.Count > 0) into.Set("rooms.revenue", posted.Sum()).Set("rooms.revenue_estimated", 0);
        else
        {
            var lines = occupied.Select(s => s.ReservationRoomId).ToList();
            var rates = await _db.ReservationNights.AsNoTracking().Where(n => lines.Contains(n.ReservationRoomId) && n.Date == d).Select(n => n.Rate).ToListAsync(ct);
            into.Set("rooms.revenue", rates.Sum()).Set("rooms.revenue_estimated", occupied.Count > 0 ? 1 : 0);
        }
        var other = await _db.FolioPostings.AsNoTracking()
            .Where(p => p.Folio.CompanyId == r.CompanyId && p.Folio.BranchId == r.BranchId && p.BusinessDate == d && (p.Kind == PostingKind.Extra || p.Kind == PostingKind.Fee))
            .Select(p => p.Amount).ToListAsync(ct);
        into.Set("rooms.other_revenue", other.Sum());
        into.Set("rooms.arrivals", await _db.Stays.AsNoTracking().CountAsync(s => s.CompanyId == r.CompanyId && s.BranchId == r.BranchId && s.Arrival == d, ct));
        into.Set("rooms.departures", await _db.Stays.AsNoTracking().CountAsync(s => s.CompanyId == r.CompanyId && s.BranchId == r.BranchId
            && s.CheckedOutAt >= r.FromUtc && s.CheckedOutAt < r.ToUtc, ct));

        if (!r.IsToday) return;
        into.Set("now.in_house", await _db.Stays.AsNoTracking().CountAsync(s => s.CompanyId == r.CompanyId && s.BranchId == r.BranchId && s.Status == StayStatus.InHouse, ct));
        into.Set("now.guest_requests_open", await _db.StayRequests.AsNoTracking().CountAsync(x => x.CompanyId == r.CompanyId && x.BranchId == r.BranchId
            && (x.Status == StayRequestStatus.New || x.Status == StayRequestStatus.InProgress), ct));
        var owed = await _db.Folios.AsNoTracking().Where(f => f.CompanyId == r.CompanyId && f.BranchId == r.BranchId && f.Status == FolioStatus.Open && f.Balance > 0)
            .Select(f => f.Balance).ToListAsync(ct);
        into.Set("now.folio_balance", owed.Sum());
    }
}
