using Microsoft.EntityFrameworkCore;
using Osampim.Modules.Accounting.Contracts;
using Osampim.Modules.Maintenance.Domain;
using Osampim.Modules.Maintenance.Dtos;
using Osampim.Modules.Maintenance.Persistence;
using Osampim.Shared.Results;

namespace Osampim.Modules.Maintenance.Services;

/// <summary>Asset register: acquisition (posted to fixed assets), monthly straight-line depreciation, disposal with gain or loss, repair history.</summary>
public sealed class AssetService
{
    private readonly MaintenanceDbContext _db;
    private readonly MaintenanceContext _ctx;

    public AssetService(MaintenanceDbContext db, MaintenanceContext ctx) { _db = db; _ctx = ctx; }

    private static readonly TicketStatus[] Done = { TicketStatus.Resolved, TicketStatus.Closed, TicketStatus.Cancelled };

    public async Task<IReadOnlyList<AssetDto>> ListAsync(string? search, string? category, bool includeDisposed, CancellationToken ct)
    {
        var branch = await _ctx.BranchAsync(ct);
        var q = _db.Assets.AsNoTracking().Where(a => a.CompanyId == _ctx.CompanyId && a.BranchId == branch);
        if (!includeDisposed) q = q.Where(a => a.Status != AssetStatus.Disposed);
        if (!string.IsNullOrWhiteSpace(category)) q = q.Where(a => a.Category == category);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = $"%{search.Trim()}%";
            q = q.Where(a => EF.Functions.ILike(a.Name, s) || EF.Functions.ILike(a.Code, s) || (a.Serial != null && EF.Functions.ILike(a.Serial, s)) || (a.Location != null && EF.Functions.ILike(a.Location, s)));
        }
        return await DtosAsync(await q.OrderBy(a => a.Category).ThenBy(a => a.Code).ToListAsync(ct), ct);
    }

    private async Task<List<AssetDto>> DtosAsync(IReadOnlyList<Asset> assets, CancellationToken ct)
    {
        var ids = assets.Select(a => a.Id).ToList();
        var tickets = await _db.Tickets.AsNoTracking().Where(t => t.AssetId != null && ids.Contains(t.AssetId.Value))
            .Select(t => new { t.AssetId, t.Status, Cost = t.LabourCost + t.PartsCost + t.ExternalCost }).ToListAsync(ct);
        var rooms = assets.Any(a => a.RoomId is not null) ? (await _ctx.Rooms.RoomsAsync(_ctx.CompanyId, await _ctx.BranchAsync(ct), ct)).ToDictionary(r => r.Id, r => r.Number) : new();
        var today = _ctx.Today;
        return assets.Select(a => new AssetDto(a.Id, a.BranchId, a.Code, a.Name, a.Category, a.Location, a.RoomId, a.RoomId is { } r ? rooms.GetValueOrDefault(r) : null, a.Serial, a.Make, a.Model,
            a.Supplier, a.PurchaseDate, a.Cost, a.SalvageValue, a.UsefulLifeMonths, a.DepreciationStart, MaintenanceMath.Monthly(a.Cost, a.SalvageValue, a.UsefulLifeMonths), a.AccumulatedDepreciation,
            MaintenanceMath.BookValue(a.Cost, a.AccumulatedDepreciation), a.DepreciatedTo, a.WarrantyUntil, a.WarrantyUntil is { } w && w >= today, a.Status, a.DisposedOn, a.DisposalProceeds, a.MeterUnit,
            a.CurrentMeter, a.IsCritical, a.Notes, tickets.Count(t => t.AssetId == a.Id && !Done.Contains(t.Status)), tickets.Where(t => t.AssetId == a.Id).Sum(t => t.Cost))).ToList();
    }

    public async Task<Result<AssetDto>> GetAsync(Guid id, CancellationToken ct)
    {
        var a = await _db.Assets.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == _ctx.CompanyId, ct);
        return a is null ? Error.NotFound("Asset") : (await DtosAsync(new[] { a }, ct))[0];
    }

    public async Task<Result<AssetHistoryDto>> HistoryAsync(Guid id, TicketService tickets, PlanningService planning, CancellationToken ct)
    {
        var a = await GetAsync(id, ct);
        if (!a.IsSuccess) return a.Error;
        var deps = await _db.DepreciationLines.AsNoTracking().Where(l => l.AssetId == id).Join(_db.DepreciationRuns.AsNoTracking(), l => l.RunId, r => r.Id, (l, r) => new { r.Year, r.Month, l.Amount })
            .OrderByDescending(x => x.Year).ThenByDescending(x => x.Month).ToListAsync(ct);
        return new AssetHistoryDto(a.Value, await tickets.ListAsync(new TicketFilter(AssetId: id, IncludeDone: true), ct), (await planning.SchedulesAsync(ct)).Where(s => s.AssetId == id).ToList(),
            await planning.FuelAsync(id, null, null, ct), deps.Select(d => new DepreciationEntryDto(d.Year, d.Month, d.Amount)).ToList());
    }

    public async Task<Result<AssetDto>> SaveAsync(Guid? id, SaveAssetRequest r, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(r.Name) || string.IsNullOrWhiteSpace(r.Category)) return Error.Validation("Enter the name and category.");
        var code = await Osampim.Shared.Codes.PickAsync(r.Code, r.Name, c => _db.Assets.AnyAsync(x => x.CompanyId == _ctx.CompanyId && x.Code == c && x.Id != (id ?? Guid.Empty), ct));
        if (r.Cost < 0 || r.SalvageValue < 0 || r.UsefulLifeMonths < 0) return Error.Validation("Cost, salvage value and life cannot be negative.");
        if (r.SalvageValue > r.Cost) return Error.Validation("The salvage value cannot exceed the cost.");
        if (r.UsefulLifeMonths > 0 && r.Cost > 0 && r.PurchaseDate is null && r.DepreciationStart is null) return Error.Validation("Give the purchase date (or the month depreciation starts).");
        if (await _db.Assets.AnyAsync(a => a.CompanyId == _ctx.CompanyId && a.Code == code && a.Id != (id ?? Guid.Empty), ct)) return Error.Conflict($"Asset code {code} is taken.");
        var branch = await _ctx.BranchAsync(ct);
        if (r.RoomId is { } room && (await _ctx.Rooms.RoomsAsync(_ctx.CompanyId, branch, ct)).All(x => x.Id != room)) return Error.Validation("The room was not found.");
        Asset? a = id is { } aid ? await _db.Assets.FirstOrDefaultAsync(x => x.Id == aid && x.CompanyId == _ctx.CompanyId, ct) : null;
        if (id is not null && a is null) return Error.NotFound("Asset");
        var start = r.DepreciationStart is { } ds ? MaintenanceMath.MonthOf(ds) : r.PurchaseDate is { } pd ? MaintenanceMath.MonthOf(pd) : (DateOnly?)null;
        if (a is null)
        {
            Accounting.Contracts.PayableAccountInfo? paidFrom = null;
            if (r.PaidFromAccountId is { } acc && (paidFrom = await _ctx.MoneyAccountAsync(acc, ct)) is null) return Error.Validation("Choose a cash, bank or mobile money account.");
            a = new Asset { CompanyId = _ctx.CompanyId, BranchId = branch, Cost = r.Cost };
            _db.Assets.Add(a);
            if (r.Cost > 0)
                a.AcquisitionJournalId = await _ctx.Journals.PostAsync(new JournalPostRequest(_ctx.CompanyId, branch, r.PurchaseDate is { } d && d <= _ctx.Today ? d : _ctx.Today, "AssetAcquisition",
                    a.Id.ToString(), $"Asset {code} {r.Name.Trim()}", new[]
                    {
                        new JournalPostLine("fixed_assets", null, r.Cost, 0, $"{code} {r.Name.Trim()}"),
                        paidFrom is null ? new JournalPostLine("opening_equity", null, 0, r.Cost, "Existing asset brought onto the register") : new JournalPostLine(null, paidFrom.Id, 0, r.Cost, $"Bought {code}"),
                    }, code), ct);
        }
        else
        {
            if (a.Status == AssetStatus.Disposed) return Error.Conflict("The asset has been disposed of.");
            var depreciated = a.DepreciatedTo is not null;
            if (r.Cost != a.Cost) return Error.Conflict("The cost was posted when the asset was registered; dispose of it and register it again to correct the cost.");
            if (depreciated && (r.SalvageValue != a.SalvageValue || r.UsefulLifeMonths != a.UsefulLifeMonths || start != a.DepreciationStart))
                return Error.Conflict("Depreciation has been posted; its basis (salvage, life, start) cannot change.");
            if (r.Status is { } st && st != AssetStatus.Disposed) a.Status = st;
        }
        a.Code = code; a.Name = r.Name.Trim(); a.Category = r.Category.Trim(); a.Location = r.Location?.Trim(); a.RoomId = r.RoomId; a.Serial = r.Serial?.Trim(); a.Make = r.Make?.Trim();
        a.Model = r.Model?.Trim(); a.Supplier = r.Supplier?.Trim(); a.PurchaseDate = r.PurchaseDate; a.SalvageValue = r.SalvageValue; a.UsefulLifeMonths = r.UsefulLifeMonths; a.DepreciationStart = start;
        a.WarrantyUntil = r.WarrantyUntil; a.MeterUnit = string.IsNullOrWhiteSpace(r.MeterUnit) ? null : r.MeterUnit.Trim(); a.IsCritical = r.IsCritical; a.Notes = r.Notes?.Trim();
        await _db.SaveChangesAsync(ct);
        return (await DtosAsync(new[] { a }, ct))[0];
    }

    /// <summary>Disposal: depreciation to date first, then Dr accumulated depreciation, Dr money (proceeds), Cr fixed assets at cost; the difference is the gain or loss.</summary>
    public async Task<Result<AssetDto>> DisposeAsync(Guid id, DisposeAssetRequest r, CancellationToken ct)
    {
        var a = await _db.Assets.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == _ctx.CompanyId, ct);
        if (a is null) return Error.NotFound("Asset");
        if (a.Status == AssetStatus.Disposed) return Error.Conflict("The asset has already been disposed of.");
        if (string.IsNullOrWhiteSpace(r.Reason)) return Error.Validation("Say how the asset left (sold, scrapped, stolen…).");
        if (r.Proceeds < 0) return Error.Validation("Proceeds cannot be negative.");
        if (r.Date > _ctx.Today) return Error.Validation("The disposal date is in the future.");
        Accounting.Contracts.PayableAccountInfo? into = null;
        if (r.Proceeds > 0 && (r.AccountId is not { } acc || (into = await _ctx.MoneyAccountAsync(acc, ct)) is null)) return Error.Validation("Choose the account the proceeds went into.");
        if (await _db.Tickets.AnyAsync(t => t.AssetId == a.Id && !Done.Contains(t.Status), ct)) return Error.Conflict("Close the asset's open tickets first.");
        // depreciation for the months before the disposal month that have not been run
        var lastFull = MaintenanceMath.MonthOf(r.Date).AddMonths(-1);
        var (catchUp, _) = MaintenanceMath.Due(a.Cost, a.SalvageValue, a.UsefulLifeMonths, a.DepreciationStart, a.AccumulatedDepreciation, a.DepreciatedTo, lastFull);
        var lines = new List<JournalPostLine>();
        if (catchUp > 0)
        {
            lines.Add(new("depreciation", null, catchUp, 0, $"Depreciation to disposal {a.Code}"));
            lines.Add(new("accumulated_depreciation", null, 0, catchUp, $"Depreciation to disposal {a.Code}"));
            a.AccumulatedDepreciation += catchUp; a.DepreciatedTo = lastFull;
        }
        var result = MaintenanceMath.DisposalResult(a.Cost, a.AccumulatedDepreciation, r.Proceeds);
        if (a.AccumulatedDepreciation > 0) lines.Add(new("accumulated_depreciation", null, a.AccumulatedDepreciation, 0, $"{a.Code} written off"));
        if (r.Proceeds > 0) lines.Add(new(null, into!.Id, r.Proceeds, 0, $"Proceeds {a.Code}"));
        if (a.Cost > 0) lines.Add(new("fixed_assets", null, 0, a.Cost, $"{a.Code} {a.Name} disposed"));
        if (result > 0) lines.Add(new("asset_disposal", null, 0, result, $"Gain on {a.Code}"));
        else if (result < 0) lines.Add(new("asset_disposal", null, -result, 0, $"Loss on {a.Code}"));
        if (lines.Count > 0)
            a.DisposalJournalId = await _ctx.Journals.PostAsync(new JournalPostRequest(a.CompanyId, a.BranchId, r.Date, "AssetDisposal", a.Id.ToString(), $"Disposal of {a.Code} {a.Name}: {r.Reason.Trim()}", lines, a.Code), ct);
        a.Status = AssetStatus.Disposed; a.DisposedOn = r.Date; a.DisposalProceeds = r.Proceeds;
        a.Notes = $"{a.Notes} Disposed {r.Date:d MMM yyyy}: {r.Reason.Trim()}".Trim();
        if (a.Notes.Length > 1024) a.Notes = a.Notes[^1024..];
        foreach (var s in await _db.Schedules.Where(s => s.AssetId == a.Id && s.IsActive).ToListAsync(ct)) s.IsActive = false;
        await _db.SaveChangesAsync(ct);
        return (await DtosAsync(new[] { a }, ct))[0];
    }

    // ================= depreciation =================

    public async Task<IReadOnlyList<DepreciationRunDto>> RunsAsync(CancellationToken ct)
    {
        var branch = await _ctx.BranchAsync(ct);
        var runs = await _db.DepreciationRuns.AsNoTracking().Include(r => r.Lines).Where(r => r.BranchId == branch).OrderByDescending(r => r.Year).ThenByDescending(r => r.Month).Take(36).ToListAsync(ct);
        var assets = await _db.Assets.AsNoTracking().Where(a => a.BranchId == branch).ToDictionaryAsync(a => a.Id, ct);
        return runs.Select(r => new DepreciationRunDto(r.Id, r.Year, r.Month, r.Total, r.Assets, r.PostedAt, r.PostedByName,
            r.Lines.Select(l => new DepreciationPreviewLine(l.AssetId, assets.GetValueOrDefault(l.AssetId)?.Code ?? "?", assets.GetValueOrDefault(l.AssetId)?.Name ?? "?", l.Amount, 0, 0)).ToList())).ToList();
    }

    public async Task<DepreciationPreviewDto> PreviewAsync(int year, int month, CancellationToken ct)
    {
        var branch = await _ctx.BranchAsync(ct);
        var target = new DateOnly(year, month, 1);
        var posted = await _db.DepreciationRuns.AnyAsync(r => r.BranchId == branch && r.Year == year && r.Month == month, ct);
        var assets = await _db.Assets.AsNoTracking().Where(a => a.BranchId == branch && a.CompanyId == _ctx.CompanyId && a.UsefulLifeMonths > 0
            && (a.Status == AssetStatus.InService || a.Status == AssetStatus.UnderRepair)).OrderBy(a => a.Code).ToListAsync(ct);
        var lines = new List<DepreciationPreviewLine>();
        foreach (var a in assets)
        {
            var (amount, months) = MaintenanceMath.Due(a.Cost, a.SalvageValue, a.UsefulLifeMonths, a.DepreciationStart, a.AccumulatedDepreciation, a.DepreciatedTo, target);
            if (amount > 0) lines.Add(new(a.Id, a.Code, a.Name, amount, months, MaintenanceMath.BookValue(a.Cost, a.AccumulatedDepreciation + amount)));
        }
        return new DepreciationPreviewDto(year, month, lines.Sum(l => l.Amount), lines, posted);
    }

    /// <summary>Posts a month's depreciation (Dr depreciation / Cr accumulated depreciation), catching up any months missed. One run per branch and month.</summary>
    public async Task<Result<DepreciationRunDto>> RunAsync(RunDepreciationRequest req, CancellationToken ct)
    {
        if (req.Month is < 1 or > 12 || req.Year < 2000) return Error.Validation("Choose a month.");
        var target = new DateOnly(req.Year, req.Month, 1);
        if (target > MaintenanceMath.MonthOf(_ctx.Today)) return Error.Validation("That month has not started.");
        var branch = await _ctx.BranchAsync(ct);
        if (await _db.DepreciationRuns.AnyAsync(r => r.BranchId == branch && r.Year == req.Year && r.Month == req.Month, ct))
            return Error.Conflict($"Depreciation for {target:MMMM yyyy} has already been posted.");
        if (await _db.DepreciationRuns.AnyAsync(r => r.BranchId == branch && (r.Year > req.Year || (r.Year == req.Year && r.Month > req.Month)), ct))
            return Error.Conflict("A later month has been run; months are run in order.");
        var preview = await PreviewAsync(req.Year, req.Month, ct);
        var run = new DepreciationRun(Guid.NewGuid()) { CompanyId = _ctx.CompanyId, BranchId = branch, Year = req.Year, Month = req.Month, Total = preview.Total, Assets = preview.Lines.Count,
            PostedAt = _ctx.Now, PostedByName = await _ctx.UserNameAsync(ct) };
        var ids = preview.Lines.Select(l => l.AssetId).ToList();
        var assets = await _db.Assets.Where(a => ids.Contains(a.Id)).ToDictionaryAsync(a => a.Id, ct);
        foreach (var l in preview.Lines)
        {
            run.Lines.Add(new DepreciationLine { RunId = run.Id, Run = run, AssetId = l.AssetId, Amount = l.Amount });
            assets[l.AssetId].AccumulatedDepreciation += l.Amount;
            assets[l.AssetId].DepreciatedTo = target;
        }
        // assets with nothing left still move their "depreciated to" so they are not picked up again
        foreach (var a in await _db.Assets.Where(a => a.BranchId == branch && a.UsefulLifeMonths > 0 && !ids.Contains(a.Id) && a.DepreciationStart != null && a.DepreciationStart <= target
                     && (a.DepreciatedTo == null || a.DepreciatedTo < target) && (a.Status == AssetStatus.InService || a.Status == AssetStatus.UnderRepair)).ToListAsync(ct))
            a.DepreciatedTo = target;
        _db.DepreciationRuns.Add(run);
        var monthEnd = target.AddMonths(1).AddDays(-1);
        if (preview.Total > 0)
            run.JournalId = await _ctx.Journals.PostAsync(new JournalPostRequest(_ctx.CompanyId, branch, monthEnd > _ctx.Today ? _ctx.Today : monthEnd, "Depreciation", $"{branch:N}-{req.Year}-{req.Month}",
                $"Depreciation {target:MMMM yyyy} ({preview.Lines.Count} assets)", new[]
                {
                    new JournalPostLine("depreciation", null, preview.Total, 0, $"Depreciation {target:MMM yyyy}"),
                    new JournalPostLine("accumulated_depreciation", null, 0, preview.Total, $"Depreciation {target:MMM yyyy}"),
                }, $"DEP {target:yyyy-MM}"), ct);
        await _db.SaveChangesAsync(ct);
        return (await RunsAsync(ct)).First(r => r.Id == run.Id);
    }
}
