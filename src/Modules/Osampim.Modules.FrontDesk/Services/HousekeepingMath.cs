using Osampim.Modules.FrontDesk.Domain;

namespace Osampim.Modules.FrontDesk.Services;

/// <summary>Pure rules for housekeeping and laundry (unit tested).</summary>
public static class HousekeepingMath
{
    /// <summary>Workload points per job; a room attendant does roughly 14–16 points a shift.</summary>
    public static int Credits(HkTaskKind kind) => kind switch
    {
        HkTaskKind.Departure => 3, HkTaskKind.Stayover => 2, HkTaskKind.Deep => 5, HkTaskKind.Touchup => 1, HkTaskKind.Turndown => 1, _ => 1
    };

    public static bool CanMove(HkTaskStatus from, HkTaskStatus to) => (from, to) switch
    {
        (HkTaskStatus.Pending, HkTaskStatus.InProgress or HkTaskStatus.Cleaned or HkTaskStatus.Skipped) => true,
        (HkTaskStatus.InProgress, HkTaskStatus.Cleaned or HkTaskStatus.Pending or HkTaskStatus.Skipped) => true,
        (HkTaskStatus.Skipped, HkTaskStatus.Pending or HkTaskStatus.InProgress) => true,
        (HkTaskStatus.Cleaned, HkTaskStatus.Passed or HkTaskStatus.Pending) => true,   // inspection pass / fail
        _ => false
    };

    /// <summary>The room's housekeeping state once a task reaches a status.</summary>
    public static HousekeepingStatus RoomAfter(HkTaskStatus status, HousekeepingStatus current) => status switch
    {
        HkTaskStatus.Cleaned => HousekeepingStatus.Clean,
        HkTaskStatus.Passed => HousekeepingStatus.Inspected,
        HkTaskStatus.Pending or HkTaskStatus.InProgress => HousekeepingStatus.Dirty,
        _ => current
    };

    public sealed record Job(Guid Id, int Floor, int Credits, bool Priority);

    /// <summary>
    /// Shares jobs between attendants: priority rooms (arrivals waiting) go one by one to whoever is least loaded; the rest are
    /// walked floor by floor and cut into consecutive runs of about equal workload, so each attendant works one stretch of rooms.
    /// Existing loads (jobs already assigned today) count.
    /// </summary>
    public static Dictionary<Guid, Guid> AutoAssign(IReadOnlyList<Job> jobs, IReadOnlyList<Guid> staff, IReadOnlyDictionary<Guid, int>? existing = null)
    {
        var result = new Dictionary<Guid, Guid>();
        if (staff.Count == 0 || jobs.Count == 0) return result;
        var load = staff.ToDictionary(s => s, s => existing?.GetValueOrDefault(s) ?? 0);
        foreach (var j in jobs.Where(j => j.Priority).OrderBy(j => j.Floor))
        {
            var who = staff.OrderBy(s => load[s]).First();
            result[j.Id] = who; load[who] += j.Credits;
        }
        var queue = new Queue<Job>(jobs.Where(j => !j.Priority).OrderBy(j => j.Floor).ThenByDescending(j => j.Credits));
        var target = (load.Values.Sum() + queue.Sum(j => j.Credits)) / (decimal)staff.Count;
        var order = staff.OrderBy(s => load[s]).ToList();
        for (var i = 0; i < order.Count && queue.Count > 0; i++)
        {
            var who = order[i];
            var last = i == order.Count - 1;
            while (queue.Count > 0 && (last || load[who] + queue.Peek().Credits <= target + queue.Peek().Credits / 2m))
            {
                var j = queue.Dequeue(); result[j.Id] = who; load[who] += j.Credits;
            }
        }
        return result;
    }

    public sealed record LinenBalance(int Store, int Floors, int Laundry, int Discarded)
    {
        public int InCirculation => Store + Floors + Laundry;
    }

    public static LinenBalance Linen(IEnumerable<(LinenMoveKind Kind, LinenState? From, int Qty)> moves)
    {
        int store = 0, floors = 0, laundry = 0, gone = 0;
        foreach (var (kind, from, qty) in moves)
        {
            switch (kind)
            {
                case LinenMoveKind.Purchase: store += qty; break;
                case LinenMoveKind.Issue: store -= qty; floors += qty; break;
                case LinenMoveKind.Soiled: floors -= qty; laundry += qty; break;
                case LinenMoveKind.Laundered: laundry -= qty; store += qty; break;
                case LinenMoveKind.Discard:
                    gone += qty;
                    if (from == LinenState.Floors) floors -= qty; else if (from == LinenState.Laundry) laundry -= qty; else store -= qty;
                    break;
            }
        }
        return new LinenBalance(store, floors, laundry, gone);
    }

    /// <summary>How many pieces a move takes out of a pile (for refusing moves that would go negative).</summary>
    public static LinenState? Source(LinenMoveKind kind, LinenState? from) => kind switch
    {
        LinenMoveKind.Issue => LinenState.Store, LinenMoveKind.Soiled => LinenState.Floors, LinenMoveKind.Laundered => LinenState.Laundry,
        LinenMoveKind.Discard => from ?? LinenState.Store, _ => null
    };

    public static int Available(LinenBalance b, LinenState s) => s switch { LinenState.Store => b.Store, LinenState.Floors => b.Floors, _ => b.Laundry };

    public static decimal R2(decimal v) => Math.Round(v, 2, MidpointRounding.AwayFromZero);

    /// <summary>Laundry bill: lines plus the express surcharge (a percentage of the lines).</summary>
    public static (decimal Subtotal, decimal Express, decimal Total) LaundryTotal(IEnumerable<(int Qty, decimal UnitPrice)> lines, bool express, decimal expressPercent)
    {
        var sub = R2(lines.Sum(l => l.Qty * l.UnitPrice));
        var ex = express ? R2(sub * expressPercent / 100m) : 0m;
        return (sub, ex, sub + ex);
    }

    public static bool CanMove(LaundryStatus from, LaundryStatus to) => (from, to) switch
    {
        (LaundryStatus.Received, LaundryStatus.Processing or LaundryStatus.Ready or LaundryStatus.Cancelled) => true,
        (LaundryStatus.Processing, LaundryStatus.Ready or LaundryStatus.Cancelled) => true,
        (LaundryStatus.Ready, LaundryStatus.Delivered or LaundryStatus.Processing) => true,
        _ => false
    };
}
