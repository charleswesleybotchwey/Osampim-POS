using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Osampim.Modules.Organisation.Contracts;
using Osampim.Modules.Sales.Domain;
using Osampim.Modules.Sales.Dtos;
using Osampim.Modules.Sales.Persistence;
using Osampim.Shared.Abstractions;
using Osampim.Shared.Results;

namespace Osampim.Modules.Sales.Services;

/// <summary>
/// Kitchen and bar tickets. Sending a bill makes one ticket per station for what has not been sent yet (new items or
/// higher quantities) and a cancellation ticket for anything voided or reduced after it was sent. Displays move tickets
/// New → Preparing → Ready → Served; the waiter is told when a ticket is ready.
/// </summary>
public sealed class KitchenService
{
    private readonly SalesDbContext _db;
    private readonly ICurrentUser _user;
    private readonly IClock _clock;
    private readonly INumberSequences _numbers;
    private readonly IUserDirectory _users;
    private readonly INotifier _notifier;
    private readonly IBranchDirectory _branches;
    private readonly ILogger<KitchenService> _log;

    public KitchenService(SalesDbContext db, ICurrentUser user, IClock clock, INumberSequences numbers, IUserDirectory users, INotifier notifier, IBranchDirectory branches,
        ILogger<KitchenService> log)
    {
        _db = db; _user = user; _clock = clock; _numbers = numbers; _users = users; _notifier = notifier; _branches = branches; _log = log;
    }

    private Guid CompanyId => _user.CompanyId ?? throw new InvalidOperationException("No tenant in token.");

    /// <summary>Adds tickets for the unsent part of a tracked order (the caller saves), then returns them so they can be pushed after the save.</summary>
    /// <param name="cancelsOnly">Only items taken off after they were sent (voids, reduced quantities) — the kitchen hears about those at once.</param>
    internal async Task<List<KitchenTicket>> QueueAsync(Order order, bool rush, CancellationToken ct, bool cancelsOnly = false)
    {
        var deltas = KitchenMath.Deltas(order.Lines.Select(l => new KitchenMath.LineState(l.Id, l.Station, l.IsVoided || order.Status == OrderStatus.Void ? 0 : l.Qty, l.SentQty)).ToList());
        if (cancelsOnly) deltas = deltas.Where(d => d.Qty < 0).ToList();
        if (deltas.Count == 0) return new();
        var outlet = (await _branches.ListOutletsAsync(null, ct)).FirstOrDefault(o => o.OutletId == order.OutletId);
        if (outlet is { SendToKitchen: false }) return new();
        var waiter = order.WaiterId is { } w ? (await _users.GetNamesAsync(new[] { w }, ct)).GetValueOrDefault(w) : null;
        var tickets = new List<KitchenTicket>();
        foreach (var group in deltas.GroupBy(d => (d.Station, Void: d.Qty < 0)))
        {
            var t = new KitchenTicket
            {
                CompanyId = order.CompanyId, BranchId = order.BranchId, OutletId = order.OutletId, OrderId = order.Id, OrderNumber = order.Number,
                Number = await _numbers.NextAsync(order.BranchId, "KOT", "KOT", ct), Station = group.Key.Station, OrderType = order.Type,
                TableName = order.TableName, CustomerName = order.CustomerName ?? order.RoomNumber, WaiterId = order.WaiterId, WaiterName = waiter,
                Rush = rush && !group.Key.Void, IsVoid = group.Key.Void, CreatedAt = _clock.UtcNow,
                Status = group.Key.Void ? TicketStatus.Ready : TicketStatus.New
            };
            foreach (var d in group)
            {
                var line = order.Lines.First(l => l.Id == d.LineId);
                t.Items.Add(new KitchenTicketItem
                {
                    Ticket = t, TicketId = t.Id, OrderLineId = line.Id, Name = line.Name, Qty = d.Qty,
                    Modifiers = line.Modifiers.Count == 0 ? null : string.Join(", ", line.Modifiers.Select(m => m.Name)), Notes = line.Notes
                });
                line.SentQty += d.Qty;
            }
            _db.KitchenTickets.Add(t);
            tickets.Add(t);
        }
        return tickets;
    }

    /// <summary>Pushes new or changed tickets to the outlet's displays (best effort).</summary>
    internal async Task PublishAsync(IEnumerable<KitchenTicket> tickets, CancellationToken ct)
    {
        foreach (var t in tickets)
        {
            try
            {
                await _notifier.OutletAsync(t.OutletId, "kitchen.ticket", ToDto(t), ct);
                if (t.Status == TicketStatus.Ready && !t.IsVoid && t.WaiterId is { } w)
                    await _notifier.UserAsync(w, "kitchen.ready", new { t.Id, t.Number, t.OrderId, t.OrderNumber, t.TableName, t.Station }, ct);
            }
            catch (Exception e) { _log.LogWarning(e, "Could not push ticket {Ticket}", t.Number); }
        }
    }

    public static TicketDto ToDto(KitchenTicket t) => new(t.Id, t.Number, t.OutletId, t.OrderId, t.OrderNumber, t.Station, t.OrderType, t.TableName, t.CustomerName, t.WaiterName,
        t.Status, t.Rush, t.IsVoid, t.CreatedAt, t.StartedAt, t.ReadyAt, t.ServedAt,
        t.Items.Select(i => new TicketItemDto(i.Id, i.OrderLineId, i.Name, i.Qty, i.Modifiers, i.Notes, i.Done)).ToList());

    /// <summary>Tickets to cook for an outlet's displays (optionally some stations), plus those bumped in the last 20 minutes for recall.</summary>
    public async Task<IReadOnlyList<TicketDto>> BoardAsync(Guid outletId, string[]? stations, CancellationToken ct)
    {
        var since = _clock.UtcNow.AddMinutes(-20);
        var q = _db.KitchenTickets.AsNoTracking().Include(t => t.Items)
            .Where(t => t.CompanyId == CompanyId && t.OutletId == outletId && (t.Status == TicketStatus.New || t.Status == TicketStatus.Preparing
                || ((t.Status == TicketStatus.Ready || t.Status == TicketStatus.Served) && (t.ReadyAt ?? t.CreatedAt) > since)));
        if (stations is { Length: > 0 }) q = q.Where(t => stations.Contains(t.Station));
        var list = await q.OrderByDescending(t => t.Rush).ThenBy(t => t.CreatedAt).Take(300).ToListAsync(ct);
        return list.Select(ToDto).ToList();
    }

    public async Task<IReadOnlyList<string>> StationsAsync(Guid outletId, CancellationToken ct)
    {
        var used = await _db.KitchenTickets.AsNoTracking().Where(t => t.CompanyId == CompanyId && t.OutletId == outletId).Select(t => t.Station).Distinct().ToListAsync(ct);
        return used.Concat(new[] { "kitchen", "bar" }).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(s => s).ToList();
    }

    public async Task<IReadOnlyList<TicketDto>> ForOrderAsync(Guid orderId, CancellationToken ct) =>
        (await _db.KitchenTickets.AsNoTracking().Include(t => t.Items).Where(t => t.OrderId == orderId).OrderBy(t => t.CreatedAt).ToListAsync(ct)).Select(ToDto).ToList();

    public async Task<Result<TicketDto>> SetStatusAsync(Guid id, TicketStatus status, CancellationToken ct)
    {
        var t = await _db.KitchenTickets.Include(x => x.Items).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == CompanyId, ct);
        if (t is null) return Error.NotFound("Ticket");
        if (!KitchenMath.CanMove(t.Status, status)) return Error.Conflict($"Ticket {t.Number} is {t.Status}; it cannot go to {status}.");
        var now = _clock.UtcNow;
        if (status == TicketStatus.Preparing) { t.StartedAt ??= now; t.ReadyAt = null; }
        if (status == TicketStatus.Ready) { t.StartedAt ??= now; t.ReadyAt = now; foreach (var i in t.Items) i.Done = true; }
        if (status == TicketStatus.Served) { t.ReadyAt ??= now; t.ServedAt = now; }
        if (status == TicketStatus.New) { t.StartedAt = null; t.ReadyAt = null; t.ServedAt = null; }
        t.Status = status; t.BumpedBy = _user.UserId;
        try { await _db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return Error.Conflict("Another screen changed this ticket; it has been refreshed."); }
        await PublishAsync(new[] { t }, ct);
        return ToDto(t);
    }

    public async Task<Result<TicketDto>> ToggleItemAsync(Guid id, Guid itemId, CancellationToken ct)
    {
        var t = await _db.KitchenTickets.Include(x => x.Items).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == CompanyId, ct);
        if (t is null) return Error.NotFound("Ticket");
        var item = t.Items.FirstOrDefault(i => i.Id == itemId);
        if (item is null) return Error.NotFound("Item");
        item.Done = !item.Done;
        if (t.Status == TicketStatus.New) { t.Status = TicketStatus.Preparing; t.StartedAt ??= _clock.UtcNow; }
        await _db.SaveChangesAsync(ct);
        await PublishAsync(new[] { t }, ct);
        return ToDto(t);
    }

    public async Task<Result<TicketDto>> RushAsync(Guid id, CancellationToken ct)
    {
        var t = await _db.KitchenTickets.Include(x => x.Items).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == CompanyId, ct);
        if (t is null) return Error.NotFound("Ticket");
        t.Rush = !t.Rush;
        await _db.SaveChangesAsync(ct);
        await PublishAsync(new[] { t }, ct);
        return ToDto(t);
    }

    /// <summary>Preparation times per station: from ticket to start and to ready; "late" beyond the outlet's late threshold.</summary>
    public async Task<IReadOnlyList<KitchenTimesDto>> TimesAsync(DateTimeOffset from, DateTimeOffset to, Guid? outletId, int lateMinutes, CancellationToken ct)
    {
        var q = _db.KitchenTickets.AsNoTracking().Where(t => t.CompanyId == CompanyId && !t.IsVoid && t.CreatedAt >= from && t.CreatedAt < to);
        if (outletId is not null) q = q.Where(t => t.OutletId == outletId);
        var rows = await q.Select(t => new { t.Station, t.CreatedAt, t.StartedAt, t.ReadyAt, Items = t.Items.Count }).ToListAsync(ct);
        return rows.GroupBy(r => r.Station).Select(g =>
        {
            var start = g.Where(r => r.StartedAt != null).Select(r => (r.StartedAt!.Value - r.CreatedAt).TotalMinutes).ToList();
            var ready = g.Where(r => r.ReadyAt != null).Select(r => (r.ReadyAt!.Value - r.CreatedAt).TotalMinutes).ToList();
            return new KitchenTimesDto(g.Key, g.Count(), g.Sum(r => r.Items), start.Count == 0 ? 0 : Math.Round(start.Average(), 1), ready.Count == 0 ? 0 : Math.Round(ready.Average(), 1),
                ready.Count == 0 ? 0 : Math.Round(ready.Max(), 1), ready.Count(m => m > lateMinutes));
        }).OrderBy(x => x.Station).ToList();
    }
}

/// <summary>Pure rules for kitchen tickets, happy hours and comps (unit-tested).</summary>
public static class KitchenMath
{
    public sealed record LineState(Guid LineId, string? Station, decimal WantedQty, decimal SentQty);
    public sealed record Delta(Guid LineId, string Station, decimal Qty);

    /// <summary>What the kitchen still has to hear about: positive = to make, negative = cancel. Lines without a station never make tickets.</summary>
    public static IReadOnlyList<Delta> Deltas(IReadOnlyList<LineState> lines) =>
        lines.Where(l => !string.IsNullOrWhiteSpace(l.Station) && l.WantedQty != l.SentQty)
            .Select(l => new Delta(l.LineId, l.Station!.Trim().ToLowerInvariant(), l.WantedQty - l.SentQty)).ToList();

    public static bool CanMove(TicketStatus from, TicketStatus to) => (from, to) switch
    {
        (TicketStatus.New, TicketStatus.Preparing or TicketStatus.Ready or TicketStatus.Served) => true,
        (TicketStatus.Preparing, TicketStatus.Ready or TicketStatus.Served or TicketStatus.New) => true,
        (TicketStatus.Ready, TicketStatus.Served or TicketStatus.Preparing) => true,   // recall
        (TicketStatus.Served, TicketStatus.Ready) => true,                               // undo a mistaken serve
        _ => false
    };

    /// <summary>Whether a happy hour applies at a local time to a category. Windows may cross midnight (22:00–02:00 counts from the start day).</summary>
    public static bool HappyHourApplies(int days, TimeOnly start, TimeOnly end, IReadOnlyCollection<Guid> categories, DateTime local, Guid categoryId)
    {
        if (categories.Count > 0 && !categories.Contains(categoryId)) return false;
        var t = TimeOnly.FromDateTime(local);
        bool On(DayOfWeek d) => (days & (1 << (int)d)) != 0;
        if (start <= end) return On(local.DayOfWeek) && t >= start && t < end;
        // Crosses midnight: evening part belongs to today, early-morning part to yesterday's window.
        return (t >= start && On(local.DayOfWeek)) || (t < end && On(local.AddDays(-1).DayOfWeek));
    }
}
