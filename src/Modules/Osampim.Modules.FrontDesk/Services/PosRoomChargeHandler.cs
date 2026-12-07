using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Osampim.Modules.FrontDesk.Domain;
using Osampim.Modules.FrontDesk.Persistence;
using Osampim.Modules.Sales.Events;
using Osampim.Shared.Domain;

namespace Osampim.Modules.FrontDesk.Services;

/// <summary>
/// Posts restaurant and bar bills charged to a room onto the guest folio. Runs from the outbox (at-least-once): each payment
/// is posted once, keyed by its id. The POS already checked the room was in house; if the guest has since checked out the
/// charge still lands and the folio reopens with a balance so the desk can collect it.
/// </summary>
public sealed class PosRoomChargeHandler : IDomainEventHandler<OrderClosed>
{
    private readonly FrontDeskDbContext _db;
    private readonly ILogger<PosRoomChargeHandler> _log;
    public PosRoomChargeHandler(FrontDeskDbContext db, ILogger<PosRoomChargeHandler> log) { _db = db; _log = log; }

    public async Task HandleAsync(OrderClosed e, CancellationToken ct)
    {
        if (e.RoomCharges is not { Count: > 0 }) return;
        foreach (var c in e.RoomCharges)
        {
            if (await _db.FolioPostings.AnyAsync(p => p.SourceType == "pos" && p.SourceId == c.PaymentId, ct)) continue;
            var folio = await _db.Folios.FirstOrDefaultAsync(f => f.Id == c.FolioId && f.CompanyId == e.CompanyId, ct);
            if (folio is null) { _log.LogError("Room charge {Payment} on {Order} names unknown folio {Folio}", c.PaymentId, e.Number, c.FolioId); continue; }
            var day = await _db.BusinessDays.AsNoTracking().FirstOrDefaultAsync(d => d.BranchId == folio.BranchId, ct);
            var description = $"{c.OutletName} · bill {e.Number}" + (string.IsNullOrWhiteSpace(c.Summary) ? "" : $" · {c.Summary}");
            _db.FolioPostings.Add(new FolioPosting
            {
                FolioId = folio.Id, BusinessDate = day?.Date ?? DateOnly.FromDateTime(e.ClosedAt.UtcDateTime), Kind = PostingKind.Pos,
                Description = description.Length > 256 ? description[..253] + "…" : description, Amount = StayMath.R2(c.Amount), TaxAmount = StayMath.R2(c.TaxAmount),
                Reference = e.Number, SourceType = "pos", SourceId = c.PaymentId, PostedAt = e.ClosedAt
            });
            folio.Balance = StayMath.R2(folio.Balance + c.Amount);
            if (folio.Status == FolioStatus.Closed)
            {
                folio.Status = FolioStatus.Open; folio.ClosedAt = null;
                _log.LogWarning("Room charge {Order} reached closed folio {Folio}; reopened with a balance", e.Number, folio.Number);
            }
        }
        await _db.SaveChangesAsync(ct);
    }
}
