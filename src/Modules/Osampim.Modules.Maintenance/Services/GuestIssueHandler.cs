using Microsoft.EntityFrameworkCore;
using Osampim.Modules.FrontDesk.Contracts;
using Osampim.Modules.Organisation.Contracts;
using Osampim.Modules.Maintenance.Domain;
using Osampim.Modules.Maintenance.Persistence;
using Osampim.Shared.Abstractions;
using Osampim.Shared.Domain;

namespace Osampim.Modules.Maintenance.Services;

/// <summary>
/// Sprint 4.4 — a guest reported something not working from their stay page: a ticket is opened for the room (high priority, the room is
/// occupied). The ticket's id is the guest request's id, so a repeated event opens nothing new.
/// </summary>
public sealed class GuestIssueHandler : IDomainEventHandler<GuestIssueReported>
{
    private readonly MaintenanceDbContext _db;
    private readonly INumberSequences _numbers;
    private readonly ISettingsReader _settings;
    private readonly IClock _clock;
    private readonly INotifier _notifier;

    public GuestIssueHandler(MaintenanceDbContext db, INumberSequences numbers, ISettingsReader settings, IClock clock, INotifier notifier)
    {
        _db = db; _numbers = numbers; _settings = settings; _clock = clock; _notifier = notifier;
    }

    public static string Title(string details)
    {
        var line = details.Trim().Split('\n', 2)[0].Trim();
        return line.Length > 80 ? line[..77].TrimEnd() + "…" : line;
    }

    public async Task HandleAsync(GuestIssueReported e, CancellationToken ct)
    {
        if (await _db.Tickets.IgnoreQueryFilters().AsNoTracking().AnyAsync(t => t.Id == e.RequestId, ct)) return;
        var hours = MaintenanceMath.ResponseHours(await _settings.GetAsync(e.BranchId, "maintenance.response_hours", ct));
        var now = _clock.UtcNow;
        var by = $"Guest, room {e.RoomNumber}";
        var t = new Ticket(e.RequestId)
        {
            CompanyId = e.CompanyId, BranchId = e.BranchId, Number = await _numbers.NextAsync(e.BranchId, "MNT", "MT", ct), Title = Title(e.Details),
            Description = $"{e.Details.Trim()}\n\nReported by {e.GuestName} from their stay page.", Category = "Guest report", Priority = TicketPriority.High,
            Location = $"Room {e.RoomNumber}", RoomId = e.RoomId, RoomNumber = e.RoomNumber, ReportedByName = by, ReportedAt = now, DueAt = now.AddHours(hours[TicketPriority.High])
        };
        _db.Tickets.Add(t);
        _db.Logs.Add(new TicketLog { TicketId = t.Id, At = now, ByName = by, Kind = "Status", Text = $"Reported: {t.Title}" });
        try { await _db.SaveChangesAsync(ct); }
        catch (DbUpdateException) { return; }   // the same report, handled at the same moment
        try { await _notifier.BranchAsync(e.BranchId, "maintenance.ticket", new { id = t.Id, t.Number, t.Title, room = e.RoomNumber, priority = t.Priority.ToString() }, ct); } catch { }
    }
}
