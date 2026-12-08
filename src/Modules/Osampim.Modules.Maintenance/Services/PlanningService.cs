using Microsoft.EntityFrameworkCore;
using Osampim.Modules.Accounting.Contracts;
using Osampim.Modules.Maintenance.Domain;
using Osampim.Modules.Maintenance.Dtos;
using Osampim.Modules.Maintenance.Persistence;
using Osampim.Shared.Results;

namespace Osampim.Modules.Maintenance.Services;

/// <summary>Preventive schedules (raising tickets when due), property meter readings and fuel.</summary>
public sealed class PlanningService
{
    private readonly MaintenanceDbContext _db;
    private readonly MaintenanceContext _ctx;
    private readonly TicketService _tickets;

    public PlanningService(MaintenanceDbContext db, MaintenanceContext ctx, TicketService tickets) { _db = db; _ctx = ctx; _tickets = tickets; }

    private static readonly TicketStatus[] Done = { TicketStatus.Resolved, TicketStatus.Closed, TicketStatus.Cancelled };

    private async Task<int> LeadAsync(CancellationToken ct) => int.TryParse(await _ctx.SettingAsync("maintenance.schedule_lead_days", "3", ct), out var d) ? Math.Max(0, d) : 3;

    // ================= schedules =================

    public async Task<IReadOnlyList<ScheduleDto>> SchedulesAsync(CancellationToken ct)
    {
        var branch = await _ctx.BranchAsync(ct);
        var list = await _db.Schedules.AsNoTracking().Where(s => s.CompanyId == _ctx.CompanyId && s.BranchId == branch).OrderBy(s => s.NextDue).ToListAsync(ct);
        var assets = await _db.Assets.AsNoTracking().Where(a => a.BranchId == branch).ToDictionaryAsync(a => a.Id, ct);
        var ids = list.Select(s => s.Id).ToList();
        var open = await _db.Tickets.AsNoTracking().Where(t => t.ScheduleId != null && ids.Contains(t.ScheduleId.Value) && !Done.Contains(t.Status))
            .Select(t => new { t.ScheduleId, t.Id, t.Number }).ToListAsync(ct);
        var names = await _ctx.UserNamesAsync(list.Where(s => s.AssignedTo != null).Select(s => s.AssignedTo!.Value).Distinct(), ct);
        var lead = await LeadAsync(ct); var today = _ctx.Today;
        return list.Select(s =>
        {
            var a = s.AssetId is { } aid ? assets.GetValueOrDefault(aid) : null;
            var o = open.FirstOrDefault(x => x.ScheduleId == s.Id);
            return new ScheduleDto(s.Id, s.AssetId, a?.Name, s.Title, s.Instructions, s.Category, s.Priority, s.EveryDays, s.EveryMeter, s.NextDue, s.LastDone, s.LastMeter, s.AssignedTo,
                s.AssignedTo is { } u ? names.GetValueOrDefault(u) : null, s.IsActive, s.IsActive && MaintenanceMath.IsDue(s.NextDue, lead, today, s.EveryMeter, s.LastMeter, a?.CurrentMeter ?? 0), o?.Id, o?.Number);
        }).ToList();
    }

    public async Task<Result<ScheduleDto>> SaveScheduleAsync(Guid? id, SaveScheduleRequest r, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(r.Title) || string.IsNullOrWhiteSpace(r.Category)) return Error.Validation("Enter the task and category.");
        if (r.EveryDays < 0 || r.EveryMeter < 0 || (r.EveryDays == 0 && r.EveryMeter == 0)) return Error.Validation("Repeat every so many days, every so many meter units, or both.");
        var branch = await _ctx.BranchAsync(ct);
        if (r.AssetId is { } aid && !await _db.Assets.AnyAsync(a => a.Id == aid && a.BranchId == branch && a.Status != AssetStatus.Disposed, ct)) return Error.Validation("The asset was not found.");
        if (r.EveryMeter > 0 && (r.AssetId is null || await _db.Assets.Where(a => a.Id == r.AssetId).Select(a => a.MeterUnit).FirstOrDefaultAsync(ct) is null))
            return Error.Validation("Meter-based schedules need an asset with an hour meter or odometer.");
        if (r.AssignedTo is { } who && (await _ctx.TechniciansAsync(ct)).All(u => u.Id != who)) return Error.Validation("Assign the schedule to a maintenance technician.");
        Schedule? s = id is { } sid ? await _db.Schedules.FirstOrDefaultAsync(x => x.Id == sid && x.BranchId == branch, ct) : null;
        if (id is not null && s is null) return Error.NotFound("Schedule");
        if (s is null)
        {
            s = new Schedule { CompanyId = _ctx.CompanyId, BranchId = branch };
            if (r.AssetId is { } a0) s.LastMeter = await _db.Assets.Where(a => a.Id == a0).Select(a => a.CurrentMeter).FirstAsync(ct);
            _db.Schedules.Add(s);
        }
        s.AssetId = r.AssetId; s.Title = r.Title.Trim(); s.Instructions = r.Instructions?.Trim(); s.Category = r.Category.Trim(); s.Priority = r.Priority; s.EveryDays = r.EveryDays;
        s.EveryMeter = r.EveryMeter; s.NextDue = r.NextDue; s.AssignedTo = r.AssignedTo; s.IsActive = r.IsActive;
        await _db.SaveChangesAsync(ct);
        return (await SchedulesAsync(ct)).First(x => x.Id == s.Id);
    }

    /// <summary>Raises a preventive ticket for every active schedule that is due and has no open ticket.</summary>
    public async Task<GenerateResult> GenerateAsync(CancellationToken ct)
    {
        var due = (await SchedulesAsync(ct)).Where(s => s.Due && s.OpenTicketId is null).ToList();
        var branch = await _ctx.BranchAsync(ct);
        var numbers = new List<string>();
        foreach (var s in due)
        {
            var t = await _tickets.NewTicketAsync(Guid.NewGuid(), branch, $"Preventive: {s.Title}", s.Instructions, s.Category, s.Priority, s.AssetName, null, null, s.AssetId, s.Id, ct);
            t.DueAt = new DateTimeOffset(s.NextDue.ToDateTime(new TimeOnly(17, 0)), TimeSpan.Zero) is var d && d > t.ReportedAt ? d : t.DueAt;
            if (s.AssignedTo is { } who && s.AssignedToName is { } name) { t.AssignedTo = who; t.AssignedToName = name; t.Status = TicketStatus.Assigned; }
            _db.Logs.Add(new TicketLog { TicketId = t.Id, At = _ctx.Now, ByName = "Preventive schedule", Kind = "Status", Text = $"Raised from the schedule (due {s.NextDue:d MMM yyyy})" });
            numbers.Add(t.Number);
        }
        await _db.SaveChangesAsync(ct);
        return new GenerateResult(numbers.Count, numbers);
    }

    // ================= property meters =================

    public async Task<IReadOnlyList<UtilityMeterDto>> MetersAsync(CancellationToken ct)
    {
        var branch = await _ctx.BranchAsync(ct);
        var meters = await _db.Meters.AsNoTracking().Where(m => m.BranchId == branch).OrderBy(m => m.Kind).ThenBy(m => m.Name).ToListAsync(ct);
        var ids = meters.Select(m => m.Id).ToList();
        var today = _ctx.Today; var thisMonth = new DateOnly(today.Year, today.Month, 1); var lastMonth = thisMonth.AddMonths(-1);
        var readings = await _db.Readings.AsNoTracking().Where(r => ids.Contains(r.MeterId) && r.Date >= lastMonth).ToListAsync(ct);
        var last = (await _db.Readings.AsNoTracking().Where(r => ids.Contains(r.MeterId)).Select(r => new { r.MeterId, r.Date, r.Reading, r.RecordedAt }).ToListAsync(ct))
            .GroupBy(r => r.MeterId).ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.Date).ThenByDescending(x => x.RecordedAt).First());
        return meters.Select(m => new UtilityMeterDto(m.Id, m.Name, m.Kind, m.Unit, m.Rate, m.InitialReading, m.IsActive, last.GetValueOrDefault(m.Id)?.Reading, last.GetValueOrDefault(m.Id)?.Date,
            readings.Where(r => r.MeterId == m.Id && r.Date >= thisMonth).Sum(r => r.Units), readings.Where(r => r.MeterId == m.Id && r.Date >= lastMonth && r.Date < thisMonth).Sum(r => r.Units),
            readings.Where(r => r.MeterId == m.Id && r.Date >= thisMonth).Sum(r => r.Cost))).ToList();
    }

    public async Task<Result<UtilityMeterDto>> SaveMeterAsync(Guid? id, SaveUtilityMeterRequest r, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(r.Name)) return Error.Validation("Name the meter.");
        if (r.Rate < 0 || r.InitialReading < 0) return Error.Validation("Rate and reading cannot be negative.");
        var branch = await _ctx.BranchAsync(ct);
        var name = r.Name.Trim();
        if (await _db.Meters.AnyAsync(m => m.BranchId == branch && m.Name == name && m.Id != (id ?? Guid.Empty), ct)) return Error.Conflict($"A meter called {name} exists.");
        UtilityMeter? m = id is { } mid ? await _db.Meters.FirstOrDefaultAsync(x => x.Id == mid && x.BranchId == branch, ct) : null;
        if (id is not null && m is null) return Error.NotFound("Meter");
        if (m is null) { m = new UtilityMeter { CompanyId = _ctx.CompanyId, BranchId = branch }; _db.Meters.Add(m); }
        else if (m.InitialReading != r.InitialReading && await _db.Readings.AnyAsync(x => x.MeterId == m.Id, ct)) return Error.Conflict("The meter has readings; its starting reading cannot change.");
        m.Name = name; m.Kind = r.Kind; m.Rate = r.Rate; m.InitialReading = r.InitialReading; m.IsActive = r.IsActive;
        m.Unit = string.IsNullOrWhiteSpace(r.Unit) ? r.Kind switch { UtilityKind.Electricity => "kWh", UtilityKind.Water => "m³", UtilityKind.Gas => "kg", UtilityKind.GeneratorHours => "hours", _ => "units" } : r.Unit.Trim();
        await _db.SaveChangesAsync(ct);
        return (await MetersAsync(ct)).First(x => x.Id == m.Id);
    }

    public async Task<IReadOnlyList<UtilityReadingDto>> ReadingsAsync(Guid? meterId, DateOnly? from, DateOnly? to, CancellationToken ct)
    {
        var branch = await _ctx.BranchAsync(ct);
        var meters = await _db.Meters.AsNoTracking().Where(m => m.BranchId == branch).ToDictionaryAsync(m => m.Id, ct);
        var ids = meters.Keys.ToList();
        var q = _db.Readings.AsNoTracking().Where(r => ids.Contains(r.MeterId));
        if (meterId is not null) q = q.Where(r => r.MeterId == meterId);
        if (from is not null) q = q.Where(r => r.Date >= from);
        if (to is not null) q = q.Where(r => r.Date <= to);
        var list = await q.OrderBy(r => r.MeterId).ThenBy(r => r.Date).ThenBy(r => r.RecordedAt).Take(1000).ToListAsync(ct);
        var result = new List<UtilityReadingDto>();
        foreach (var g in list.GroupBy(r => r.MeterId))
        {
            DateOnly? prevDate = null;
            foreach (var r in g)
            {
                var days = prevDate is { } p ? r.Date.DayNumber - p.DayNumber : 0;
                result.Add(new UtilityReadingDto(r.Id, r.MeterId, meters[r.MeterId].Name, meters[r.MeterId].Unit, r.Date, r.Reading, r.Previous, r.Units, r.Cost,
                    days > 0 ? Math.Round(r.Units / days, 2) : null, r.Note, r.RecordedByName));
                prevDate = r.Date;
            }
        }
        return result.OrderByDescending(r => r.Date).ToList();
    }

    public async Task<Result<UtilityReadingDto>> RecordReadingAsync(RecordUtilityRequest r, CancellationToken ct)
    {
        if (await _db.Readings.AsNoTracking().AnyAsync(x => x.Id == r.Id, ct)) return (await ReadingsAsync(r.MeterId, null, null, ct)).First(x => x.Id == r.Id);
        var branch = await _ctx.BranchAsync(ct);
        var m = await _db.Meters.AsNoTracking().FirstOrDefaultAsync(x => x.Id == r.MeterId && x.BranchId == branch, ct);
        if (m is null) return Error.NotFound("Meter");
        if (!m.IsActive) return Error.Conflict($"{m.Name} is not in use.");
        if (r.Date > _ctx.Today) return Error.Validation("The reading date is in the future.");
        var prev = await _db.Readings.AsNoTracking().Where(x => x.MeterId == m.Id).OrderByDescending(x => x.Date).ThenByDescending(x => x.RecordedAt).FirstOrDefaultAsync(ct);
        if (prev is not null && r.Date < prev.Date) return Error.Validation($"The last reading was on {prev.Date:d MMM yyyy}; enter readings in order.");
        var previous = prev?.Reading ?? m.InitialReading;
        decimal units;
        try { units = MaintenanceMath.Units(previous, r.Reading, r.Rollover ?? 0); }
        catch (ArgumentException) { return Error.Validation($"The reading {r.Reading:N2} is below the previous {previous:N2}. If the meter rolled over, give its maximum."); }
        var reading = new UtilityReading(r.Id) { CompanyId = _ctx.CompanyId, MeterId = m.Id, Date = r.Date, Reading = r.Reading, Previous = previous, Units = units, Cost = MaintenanceMath.R2(units * m.Rate),
            Note = r.Note?.Trim(), RecordedAt = _ctx.Now, RecordedByName = await _ctx.UserNameAsync(ct) };
        _db.Readings.Add(reading);
        // generator hour meters keep the asset's meter in step when one is linked by name
        await _db.SaveChangesAsync(ct);
        return (await ReadingsAsync(m.Id, r.Date, r.Date, ct)).First(x => x.Id == reading.Id);
    }

    // ================= fuel =================

    public async Task<IReadOnlyList<FuelDto>> FuelAsync(Guid? assetId, DateOnly? from, DateOnly? to, CancellationToken ct)
    {
        var branch = await _ctx.BranchAsync(ct);
        var q = _db.FuelLogs.AsNoTracking().Where(f => f.BranchId == branch);
        if (assetId is not null) q = q.Where(f => f.AssetId == assetId);
        var all = await q.OrderBy(f => f.AssetId).ThenBy(f => f.Date).ThenBy(f => f.RecordedAt).ToListAsync(ct);
        var assets = await _db.Assets.AsNoTracking().Where(a => a.BranchId == branch).ToDictionaryAsync(a => a.Id, ct);
        var result = new List<FuelDto>();
        foreach (var g in all.GroupBy(f => f.AssetId))
        {
            decimal prevMeter = 0;
            foreach (var f in g)
            {
                var a = assets.GetValueOrDefault(f.AssetId);
                result.Add(new FuelDto(f.Id, f.AssetId, a?.Name ?? "?", a?.MeterUnit, f.Date, f.Litres, f.UnitPrice, f.Amount, f.Meter, MaintenanceMath.Consumption(prevMeter, f.Meter, f.Litres),
                    f.Supplier, f.JournalId is not null, f.Note, f.RecordedByName));
                if (f.Meter > 0) prevMeter = f.Meter;
            }
        }
        return result.Where(f => (from is null || f.Date >= from) && (to is null || f.Date <= to)).OrderByDescending(f => f.Date).ToList();
    }

    /// <summary>Fuel for a generator or vehicle; its meter moves the asset's meter on (for meter-based schedules). Paid from a money account it posts Dr fuel / Cr that account.</summary>
    public async Task<Result<FuelDto>> RecordFuelAsync(RecordFuelRequest r, CancellationToken ct)
    {
        if (await _db.FuelLogs.AsNoTracking().AnyAsync(x => x.Id == r.Id, ct)) return (await FuelAsync(r.AssetId, null, null, ct)).First(x => x.Id == r.Id);
        var branch = await _ctx.BranchAsync(ct);
        var a = await _db.Assets.FirstOrDefaultAsync(x => x.Id == r.AssetId && x.BranchId == branch, ct);
        if (a is null) return Error.NotFound("Asset");
        if (a.Status == AssetStatus.Disposed) return Error.Validation("The asset has been disposed of.");
        if (r.Litres <= 0 || r.UnitPrice < 0 || r.Meter < 0) return Error.Validation("Enter the litres and price.");
        if (r.Date > _ctx.Today) return Error.Validation("The date is in the future.");
        if (r.Meter > 0 && a.MeterUnit is null) return Error.Validation($"{a.Name} has no hour meter or odometer; leave the reading blank.");
        if (r.Meter > 0 && r.Meter < a.CurrentMeter && await _db.FuelLogs.AnyAsync(f => f.AssetId == a.Id && f.Date > r.Date, ct) == false)
            return Error.Validation($"The {a.MeterUnit} reading is below the last one ({a.CurrentMeter:N1}).");
        var amount = MaintenanceMath.R2(r.Litres * r.UnitPrice);
        var log = new FuelLog(r.Id) { CompanyId = _ctx.CompanyId, BranchId = branch, AssetId = a.Id, Date = r.Date, Litres = r.Litres, UnitPrice = r.UnitPrice, Amount = amount, Meter = r.Meter,
            Supplier = r.Supplier?.Trim(), Note = r.Note?.Trim(), RecordedAt = _ctx.Now, RecordedByName = await _ctx.UserNameAsync(ct) };
        if (r.PaidFromAccountId is { } acc && amount > 0)
        {
            var account = await _ctx.MoneyAccountAsync(acc, ct);
            if (account is null) return Error.Validation("Choose a cash, bank or mobile money account.");
            log.AccountId = account.Id;
            log.JournalId = await _ctx.Journals.PostAsync(new JournalPostRequest(_ctx.CompanyId, branch, r.Date, "Fuel", log.Id.ToString(), $"Fuel {r.Litres:0.##} L for {a.Name}", new[]
            {
                new JournalPostLine("fuel", null, amount, 0, $"{r.Litres:0.##} L {a.Code}"),
                new JournalPostLine(null, account.Id, 0, amount, $"Fuel {a.Code}{(string.IsNullOrWhiteSpace(r.Supplier) ? "" : $" {r.Supplier.Trim()}")}"),
            }, a.Code), ct);
        }
        if (r.Meter > a.CurrentMeter) a.CurrentMeter = r.Meter;
        _db.FuelLogs.Add(log);
        await _db.SaveChangesAsync(ct);
        return (await FuelAsync(a.Id, null, null, ct)).First(x => x.Id == log.Id);
    }

    public async Task<Result<AssetDto>> SetMeterAsync(Guid assetId, decimal reading, AssetService assets, CancellationToken ct)
    {
        var a = await _db.Assets.FirstOrDefaultAsync(x => x.Id == assetId && x.CompanyId == _ctx.CompanyId, ct);
        if (a is null) return Error.NotFound("Asset");
        if (a.MeterUnit is null) return Error.Validation("The asset has no meter.");
        if (reading < a.CurrentMeter) return Error.Validation($"The reading is below the last one ({a.CurrentMeter:N1}).");
        a.CurrentMeter = reading;
        await _db.SaveChangesAsync(ct);
        return await assets.GetAsync(assetId, ct);
    }
}
