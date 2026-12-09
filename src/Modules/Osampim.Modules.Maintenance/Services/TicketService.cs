using Microsoft.EntityFrameworkCore;
using Osampim.Modules.Accounting.Contracts;
using Osampim.Modules.Inventory.Contracts;
using Osampim.Modules.Maintenance.Domain;
using Osampim.Modules.Maintenance.Dtos;
using Osampim.Modules.Maintenance.Persistence;
using Osampim.Shared.Results;
using Osampim.Shared.Security;

namespace Osampim.Modules.Maintenance.Services;

public sealed record TicketFilter(TicketStatus? Status = null, bool IncludeDone = false, Guid? AssetId = null, Guid? AssignedTo = null, string? Category = null, bool Mine = false,
    bool OverdueOnly = false, string? Search = null);

/// <summary>Maintenance tickets: report (with photos, optionally blocking the room), assign, work, parts from stores, outside costs, resolve, close.</summary>
public sealed class TicketService
{
    private readonly MaintenanceDbContext _db;
    private readonly MaintenanceContext _ctx;
    private readonly IPurchaseStock _stock;
    public const int MaxPhotoBytes = 3 * 1024 * 1024;
    public const int MaxPhotos = 6;

    public TicketService(MaintenanceDbContext db, MaintenanceContext ctx, IPurchaseStock stock) { _db = db; _ctx = ctx; _stock = stock; }

    private static readonly TicketStatus[] Done = { TicketStatus.Resolved, TicketStatus.Closed, TicketStatus.Cancelled };
    private static bool IsDone(TicketStatus s) => Done.Contains(s);

    public async Task<IReadOnlyList<TicketSummaryDto>> ListAsync(TicketFilter f, CancellationToken ct)
    {
        var branch = await _ctx.BranchAsync(ct);
        var q = _db.Tickets.AsNoTracking().Where(t => t.CompanyId == _ctx.CompanyId && t.BranchId == branch);
        if (f.Status is not null) q = q.Where(t => t.Status == f.Status);
        else if (!f.IncludeDone) q = q.Where(t => t.Status != TicketStatus.Resolved && t.Status != TicketStatus.Closed && t.Status != TicketStatus.Cancelled);
        if (f.AssetId is not null) q = q.Where(t => t.AssetId == f.AssetId);
        if (f.AssignedTo is not null) q = q.Where(t => t.AssignedTo == f.AssignedTo);
        if (f.Mine && _ctx.UserId is { } me) q = q.Where(t => t.AssignedTo == me || t.ReportedBy == me);
        if (!string.IsNullOrWhiteSpace(f.Category)) q = q.Where(t => t.Category == f.Category);
        if (f.OverdueOnly) { var now = _ctx.Now; q = q.Where(t => t.DueAt != null && t.DueAt < now); }
        if (!string.IsNullOrWhiteSpace(f.Search))
        {
            var s = $"%{f.Search.Trim()}%";
            q = q.Where(t => EF.Functions.ILike(t.Title, s) || EF.Functions.ILike(t.Number, s) || (t.Location != null && EF.Functions.ILike(t.Location, s)) || (t.RoomNumber != null && EF.Functions.ILike(t.RoomNumber, s)));
        }
        var list = await q.OrderByDescending(t => t.Priority).ThenBy(t => t.DueAt).ThenByDescending(t => t.ReportedAt).Take(500).ToListAsync(ct);
        return await SummariesAsync(list, ct);
    }

    private async Task<List<TicketSummaryDto>> SummariesAsync(IReadOnlyList<Ticket> list, CancellationToken ct)
    {
        var ids = list.Select(t => t.Id).ToList();
        var photos = (await _db.Photos.AsNoTracking().Where(p => ids.Contains(p.TicketId)).Select(p => p.TicketId).ToListAsync(ct)).GroupBy(x => x).ToDictionary(g => g.Key, g => g.Count());
        var assetIds = list.Where(t => t.AssetId != null).Select(t => t.AssetId!.Value).Distinct().ToList();
        var assets = await _db.Assets.AsNoTracking().Where(a => assetIds.Contains(a.Id)).ToDictionaryAsync(a => a.Id, a => a.Name, ct);
        var now = _ctx.Now;
        return list.Select(t => new TicketSummaryDto(t.Id, t.Number, t.Title, t.Category, t.Priority, t.Status, t.Location, t.RoomNumber, t.AssetId,
            t.AssetId is { } a ? assets.GetValueOrDefault(a) : null, t.AssignedToName, t.ReportedByName, t.ReportedAt, t.DueAt, !IsDone(t.Status) && t.DueAt < now,
            t.RoomBlockId is not null, t.BlockedUntil, photos.GetValueOrDefault(t.Id), t.LabourCost + t.PartsCost + t.ExternalCost, t.ScheduleId is not null)).ToList();
    }

    public async Task<Result<TicketDto>> GetAsync(Guid id, CancellationToken ct)
    {
        var t = await _db.Tickets.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == _ctx.CompanyId, ct);
        if (t is null) return Error.NotFound("Ticket");
        var photos = await _db.Photos.AsNoTracking().Where(p => p.TicketId == id).OrderBy(p => p.UploadedAt).Select(p => new PhotoDto(p.Id, p.Name, p.ContentType, p.UploadedAt)).ToListAsync(ct);
        var log = await _db.Logs.AsNoTracking().Where(l => l.TicketId == id).OrderBy(l => l.At).Select(l => new TicketLogDto(l.At, l.ByName, l.Kind, l.Text, l.Minutes, l.Amount)).ToListAsync(ct);
        var parts = await _db.Parts.AsNoTracking().Where(p => p.TicketId == id).OrderBy(p => p.IssuedAt).Select(p => new TicketPartDto(p.Id, p.ItemName, p.Qty, p.Amount, p.StockDocumentNumber, p.IssuedAt)).ToListAsync(ct);
        return new TicketDto((await SummariesAsync(new[] { t }, ct))[0], t.Description, t.RoomId, t.AssignedTo, t.StartedAt, t.ResolvedAt, t.ClosedAt, t.Resolution, t.LabourMinutes, t.LabourCost,
            t.PartsCost, t.ExternalCost, photos, log, parts);
    }

    public async Task<(string Name, string ContentType, byte[] Bytes)?> PhotoAsync(Guid ticketId, Guid photoId, CancellationToken ct)
    {
        if (!await _db.Tickets.AnyAsync(t => t.Id == ticketId && t.CompanyId == _ctx.CompanyId, ct)) return null;
        var p = await _db.Photos.AsNoTracking().FirstOrDefaultAsync(x => x.Id == photoId && x.TicketId == ticketId, ct);
        return p is null ? null : (p.Name, p.ContentType, Convert.FromBase64String(p.Data));
    }

    private async Task LogAsync(Guid ticketId, string kind, string text, CancellationToken ct, int minutes = 0, decimal amount = 0, Guid? journal = null) =>
        _db.Logs.Add(new TicketLog { TicketId = ticketId, At = _ctx.Now, ByName = await _ctx.UserNameAsync(ct), Kind = kind, Text = text.Length > 1024 ? text[..1024] : text, Minutes = minutes, Amount = amount, JournalId = journal });

    private static Result<TicketPhoto> Photo(Guid ticketId, PhotoUpload p, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(p.Data)) return Error.Validation("A photo is empty.");
        byte[] bytes;
        try { bytes = Convert.FromBase64String(p.Data); } catch (FormatException) { return Error.Validation("A photo could not be read."); }
        if (bytes.Length > MaxPhotoBytes) return Error.Validation("Photos can be up to 3 MB each.");
        // The type comes from the picture itself: an SVG or web page dressed up as "image/…" could run scripts when opened.
        if (Osampim.Shared.FileKinds.Image(bytes) is not { } type) return Error.Validation("Photos must be JPEG, PNG, GIF or WebP pictures.");
        return new TicketPhoto { TicketId = ticketId, Name = string.IsNullOrWhiteSpace(p.Name) ? "photo.jpg" : (p.Name.Length > 128 ? p.Name[..128] : p.Name), ContentType = type, Data = p.Data, UploadedAt = now };
    }

    internal async Task<Ticket> NewTicketAsync(Guid id, Guid branch, string title, string? description, string category, TicketPriority priority, string? location, Guid? roomId, string? roomNumber,
        Guid? assetId, Guid? scheduleId, CancellationToken ct)
    {
        var hours = MaintenanceMath.ResponseHours(await _ctx.SettingAsync("maintenance.response_hours", "", ct));
        var t = new Ticket(id)
        {
            CompanyId = _ctx.CompanyId, BranchId = branch, Number = await _ctx.Numbers.NextAsync(branch, "MNT", "MT", ct), Title = title.Trim(), Description = description?.Trim(), Category = category.Trim(),
            Priority = priority, Location = location?.Trim(), RoomId = roomId, RoomNumber = roomNumber, AssetId = assetId, ScheduleId = scheduleId, ReportedBy = _ctx.UserId,
            ReportedByName = await _ctx.UserNameAsync(ct), ReportedAt = _ctx.Now, DueAt = _ctx.Now.AddHours(hours[priority]),
        };
        _db.Tickets.Add(t);
        return t;
    }

    public async Task<Result<TicketDto>> CreateAsync(CreateTicketRequest r, CancellationToken ct)
    {
        if (await _db.Tickets.AsNoTracking().AnyAsync(t => t.Id == r.Id, ct)) return await GetAsync(r.Id, ct);
        if (string.IsNullOrWhiteSpace(r.Title) || string.IsNullOrWhiteSpace(r.Category)) return Error.Validation("Say what is wrong and choose a category.");
        if (r.RoomId is null && r.AssetId is null && string.IsNullOrWhiteSpace(r.Location)) return Error.Validation("Say where: a room, an asset or a location.");
        if ((r.Photos?.Count ?? 0) > MaxPhotos) return Error.Validation($"Attach up to {MaxPhotos} photos.");
        var branch = await _ctx.BranchAsync(ct);
        string? roomNumber = null;
        if (r.RoomId is { } roomId)
        {
            var room = (await _ctx.Rooms.RoomsAsync(_ctx.CompanyId, branch, ct)).FirstOrDefault(x => x.Id == roomId);
            if (room is null) return Error.Validation("The room was not found.");
            roomNumber = room.Number;
        }
        Asset? asset = null;
        if (r.AssetId is { } aid && (asset = await _db.Assets.FirstOrDefaultAsync(a => a.Id == aid && a.CompanyId == _ctx.CompanyId, ct)) is null) return Error.Validation("The asset was not found.");
        if (asset?.Status == AssetStatus.Disposed) return Error.Validation("The asset has been disposed of.");
        if (r.BlockRoom && r.RoomId is null) return Error.Validation("Choose the room to block.");
        if (r.BlockRoom && !_ctx.Has(Permissions.MaintenanceManage)) return Error.Forbidden("Only maintenance managers can take a room out of order.");
        var t = await NewTicketAsync(r.Id, branch, r.Title, r.Description, r.Category, r.Priority, r.Location, r.RoomId, roomNumber, r.AssetId, null, ct);
        if (t.RoomNumber is not null && string.IsNullOrWhiteSpace(t.Location)) t.Location = $"Room {t.RoomNumber}";
        foreach (var p in r.Photos ?? Array.Empty<PhotoUpload>())
        {
            var photo = Photo(t.Id, p, _ctx.Now);
            if (!photo.IsSuccess) return photo.Error;
            _db.Photos.Add(photo.Value);
        }
        await LogAsync(t.Id, "Status", $"Reported: {t.Title}", ct);
        if (r.BlockRoom)
        {
            var until = r.BlockUntil ?? _ctx.Today.AddDays(1);
            var block = await _ctx.Rooms.BlockAsync(_ctx.CompanyId, r.RoomId!.Value, _ctx.Today, until, $"Maintenance {t.Number}: {t.Title}", ct);
            if (!block.IsSuccess) return block.Error;
            t.RoomBlockId = block.Value; t.BlockedUntil = until;
            await LogAsync(t.Id, "Status", $"Room {roomNumber} out of order until {until:d MMM}", ct);
        }
        if (r.AssignTo is { } who && _ctx.Has(Permissions.MaintenanceManage))
        {
            var assigned = await AssignCoreAsync(t, who, ct);
            if (!assigned.IsSuccess) return assigned.Error;
        }
        if (asset is not null && r.Priority >= TicketPriority.High && asset.Status == AssetStatus.InService) asset.Status = AssetStatus.UnderRepair;
        await _db.SaveChangesAsync(ct);
        return await GetAsync(t.Id, ct);
    }

    private async Task<Ticket?> LoadAsync(Guid id, CancellationToken ct) => await _db.Tickets.FirstOrDefaultAsync(t => t.Id == id && t.CompanyId == _ctx.CompanyId, ct);

    public async Task<Result<TicketDto>> UpdateAsync(Guid id, UpdateTicketRequest r, CancellationToken ct)
    {
        var t = await LoadAsync(id, ct);
        if (t is null) return Error.NotFound("Ticket");
        if (IsDone(t.Status)) return Error.Conflict($"{t.Number} is {t.Status.ToString().ToLowerInvariant()}.");
        if (string.IsNullOrWhiteSpace(r.Title) || string.IsNullOrWhiteSpace(r.Category)) return Error.Validation("Title and category are required.");
        if (r.Priority != t.Priority)
        {
            var hours = MaintenanceMath.ResponseHours(await _ctx.SettingAsync("maintenance.response_hours", "", ct));
            t.DueAt = t.ReportedAt.AddHours(hours[r.Priority]);
            await LogAsync(t.Id, "Status", $"Priority {t.Priority} → {r.Priority}", ct);
        }
        t.Title = r.Title.Trim(); t.Description = r.Description?.Trim(); t.Category = r.Category.Trim(); t.Priority = r.Priority; t.Location = r.Location?.Trim();
        await _db.SaveChangesAsync(ct);
        return await GetAsync(id, ct);
    }

    public async Task<Result<TicketDto>> AddPhotosAsync(Guid id, IReadOnlyList<PhotoUpload> photos, CancellationToken ct)
    {
        var t = await LoadAsync(id, ct);
        if (t is null) return Error.NotFound("Ticket");
        if (await _db.Photos.CountAsync(p => p.TicketId == id, ct) + photos.Count > MaxPhotos) return Error.Validation($"A ticket holds up to {MaxPhotos} photos.");
        foreach (var p in photos)
        {
            var photo = Photo(id, p, _ctx.Now);
            if (!photo.IsSuccess) return photo.Error;
            _db.Photos.Add(photo.Value);
        }
        await LogAsync(id, "Note", $"{photos.Count} photo(s) added", ct);
        await _db.SaveChangesAsync(ct);
        return await GetAsync(id, ct);
    }

    private async Task<Result> AssignCoreAsync(Ticket t, Guid? userId, CancellationToken ct)
    {
        if (userId is { } uid)
        {
            var tech = (await _ctx.TechniciansAsync(ct)).FirstOrDefault(u => u.Id == uid);
            if (tech is null) return Result.Failure(Error.Validation("Assign the ticket to a maintenance technician."));
            t.AssignedTo = uid; t.AssignedToName = tech.Name;
            if (t.Status == TicketStatus.Open) t.Status = TicketStatus.Assigned;
            await LogAsync(t.Id, "Assign", $"Assigned to {tech.Name}", ct);
        }
        else
        {
            t.AssignedTo = null; t.AssignedToName = null;
            if (t.Status == TicketStatus.Assigned) t.Status = TicketStatus.Open;
            await LogAsync(t.Id, "Assign", "Unassigned", ct);
        }
        return Result.Success();
    }

    public async Task<Result<TicketDto>> AssignAsync(Guid id, AssignRequest r, CancellationToken ct)
    {
        var t = await LoadAsync(id, ct);
        if (t is null) return Error.NotFound("Ticket");
        if (IsDone(t.Status)) return Error.Conflict($"{t.Number} is {t.Status.ToString().ToLowerInvariant()}.");
        var res = await AssignCoreAsync(t, r.UserId, ct);
        if (!res.IsSuccess) return res.Error;
        await _db.SaveChangesAsync(ct);
        return await GetAsync(id, ct);
    }

    /// <summary>Start, hold, resume or cancel. Resolving and closing have their own steps.</summary>
    public async Task<Result<TicketDto>> SetStatusAsync(Guid id, TicketStatusRequest r, CancellationToken ct)
    {
        var t = await LoadAsync(id, ct);
        if (t is null) return Error.NotFound("Ticket");
        if (IsDone(t.Status)) return Error.Conflict($"{t.Number} is {t.Status.ToString().ToLowerInvariant()}.");
        switch (r.Status)
        {
            case TicketStatus.InProgress:
                if (t.AssignedTo is null && _ctx.UserId is { } me && (await _ctx.TechniciansAsync(ct)).Any(u => u.Id == me)) await AssignCoreAsync(t, me, ct);
                t.StartedAt ??= _ctx.Now; break;
            case TicketStatus.OnHold:
                if (string.IsNullOrWhiteSpace(r.Note)) return Error.Validation("Say why the job is on hold (waiting for parts, access…)."); break;
            case TicketStatus.Cancelled:
                if (string.IsNullOrWhiteSpace(r.Note)) return Error.Validation("Say why the ticket is cancelled.");
                if (await _db.Parts.AnyAsync(p => p.TicketId == id, ct) || t.ExternalCost > 0) return Error.Conflict("Parts or costs are recorded on the ticket; resolve it instead.");
                await ReleaseRoomAsync(t, ct); t.ClosedAt = _ctx.Now; break;
            case TicketStatus.Open: case TicketStatus.Assigned:
                r = r with { Status = t.AssignedTo is null ? TicketStatus.Open : TicketStatus.Assigned }; break;
            default: return Error.Validation("Use resolve and close for finished work.");
        }
        await LogAsync(t.Id, "Status", $"{t.Status} → {r.Status}{(string.IsNullOrWhiteSpace(r.Note) ? "" : $": {r.Note.Trim()}")}", ct);
        t.Status = r.Status;
        await _db.SaveChangesAsync(ct);
        return await GetAsync(id, ct);
    }

    public async Task<Result<TicketDto>> NoteAsync(Guid id, NoteRequest r, CancellationToken ct)
    {
        var t = await LoadAsync(id, ct);
        if (t is null) return Error.NotFound("Ticket");
        if (string.IsNullOrWhiteSpace(r.Text)) return Error.Validation("Write the note.");
        await LogAsync(id, "Note", r.Text.Trim(), ct);
        await _db.SaveChangesAsync(ct);
        return await GetAsync(id, ct);
    }

    public async Task<Result<TicketDto>> WorkAsync(Guid id, WorkRequest r, CancellationToken ct)
    {
        var t = await LoadAsync(id, ct);
        if (t is null) return Error.NotFound("Ticket");
        if (IsDone(t.Status)) return Error.Conflict($"{t.Number} is {t.Status.ToString().ToLowerInvariant()}.");
        if (r.Minutes <= 0 || r.Minutes > 24 * 60 || r.LabourCost < 0) return Error.Validation("Enter the time spent (up to a day per entry).");
        if (string.IsNullOrWhiteSpace(r.Note)) return Error.Validation("Say what was done.");
        t.LabourMinutes += r.Minutes; t.LabourCost += MaintenanceMath.R2(r.LabourCost);
        t.StartedAt ??= _ctx.Now;
        if (t.Status is TicketStatus.Open or TicketStatus.Assigned) t.Status = TicketStatus.InProgress;
        await LogAsync(id, "Work", r.Note.Trim(), ct, r.Minutes, MaintenanceMath.R2(r.LabourCost));
        await _db.SaveChangesAsync(ct);
        return await GetAsync(id, ct);
    }

    /// <summary>Issues a spare part from a store: an Issue movement in inventory (posted by accounting as stores issued), costed on the ticket.</summary>
    public async Task<Result<TicketDto>> PartAsync(Guid id, PartRequest r, CancellationToken ct)
    {
        if (await _db.Parts.AsNoTracking().AnyAsync(p => p.Id == r.Id, ct)) return await GetAsync(id, ct);
        var t = await LoadAsync(id, ct);
        if (t is null) return Error.NotFound("Ticket");
        if (IsDone(t.Status)) return Error.Conflict($"{t.Number} is {t.Status.ToString().ToLowerInvariant()}.");
        if (r.Qty <= 0) return Error.Validation("Enter the quantity used.");
        var item = (await _stock.ItemsAsync(new[] { r.ItemId }, ct)).GetValueOrDefault(r.ItemId);
        if (item is null) return Error.Validation("The stock item was not found.");
        var issued = await _stock.IssueAsync(r.Id, r.LocationId, $"Maintenance {t.Number}: {t.Title}", new[] { new PurchaseStockLine(r.ItemId, r.Qty, 0) }, ct);
        if (!issued.IsSuccess) return issued.Error;
        var amount = MaintenanceMath.R2(issued.Value.Value);
        _db.Parts.Add(new TicketPart { Id = r.Id, TicketId = id, ItemId = r.ItemId, ItemName = item.Name, Qty = r.Qty, Amount = amount, LocationId = r.LocationId,
            StockDocumentId = issued.Value.DocumentId, StockDocumentNumber = issued.Value.Number, IssuedAt = _ctx.Now });
        t.PartsCost += amount;
        await LogAsync(id, "Part", $"{r.Qty:0.###} {item.BaseUnit} {item.Name} ({issued.Value.Number})", ct, 0, amount);
        await _db.SaveChangesAsync(ct);
        return await GetAsync(id, ct);
    }

    /// <summary>An outside cost (contractor, spare bought for the job). Paid from a money account it posts Dr repairs / Cr that account; otherwise it is only recorded (e.g. billed through payables).</summary>
    public async Task<Result<TicketDto>> CostAsync(Guid id, CostRequest r, CancellationToken ct)
    {
        if (await _db.Logs.AsNoTracking().AnyAsync(l => l.Id == r.Id, ct)) return await GetAsync(id, ct);
        var t = await LoadAsync(id, ct);
        if (t is null) return Error.NotFound("Ticket");
        if (t.Status is TicketStatus.Closed or TicketStatus.Cancelled) return Error.Conflict($"{t.Number} is {t.Status.ToString().ToLowerInvariant()}.");
        if (r.Amount <= 0 || string.IsNullOrWhiteSpace(r.Description)) return Error.Validation("Describe the cost and give the amount.");
        Guid? journal = null;
        var amount = MaintenanceMath.R2(r.Amount);
        if (r.PaidFromAccountId is { } acc)
        {
            var account = await _ctx.MoneyAccountAsync(acc, ct);
            if (account is null) return Error.Validation("Choose a cash, bank or mobile money account.");
            journal = await _ctx.Journals.PostAsync(new JournalPostRequest(t.CompanyId, t.BranchId, _ctx.Today, "MaintenanceCost", r.Id.ToString(), $"{t.Number} {t.Title}: {r.Description.Trim()}", new[]
            {
                new JournalPostLine("repairs", null, amount, 0, $"{t.Number} {r.Description.Trim()}"),
                new JournalPostLine(null, account.Id, 0, amount, $"{t.Number} {r.Description.Trim()}"),
            }, t.Number), ct);
        }
        t.ExternalCost += amount;
        _db.Logs.Add(new TicketLog { Id = r.Id, TicketId = id, At = _ctx.Now, ByName = await _ctx.UserNameAsync(ct), Kind = "Cost", Text = r.Description.Trim(), Amount = amount, JournalId = journal });
        await _db.SaveChangesAsync(ct);
        return await GetAsync(id, ct);
    }

    public async Task<Result<TicketDto>> BlockAsync(Guid id, BlockRequest r, CancellationToken ct)
    {
        var t = await LoadAsync(id, ct);
        if (t is null) return Error.NotFound("Ticket");
        if (t.RoomId is null) return Error.Validation("The ticket is not for a room.");
        if (IsDone(t.Status)) return Error.Conflict($"{t.Number} is {t.Status.ToString().ToLowerInvariant()}.");
        if (!r.Block) { await ReleaseRoomAsync(t, ct); await _db.SaveChangesAsync(ct); return await GetAsync(id, ct); }
        var until = r.Until ?? _ctx.Today.AddDays(1);
        if (until <= _ctx.Today) return Error.Validation("Block the room until a later date.");
        if (t.RoomBlockId is { } block)
        {
            var ext = await _ctx.Rooms.ExtendAsync(block, until, ct);
            if (!ext.IsSuccess) return ext.Error;
        }
        else
        {
            var res = await _ctx.Rooms.BlockAsync(t.CompanyId, t.RoomId.Value, _ctx.Today, until, $"Maintenance {t.Number}: {t.Title}", ct);
            if (!res.IsSuccess) return res.Error;
            t.RoomBlockId = res.Value;
        }
        t.BlockedUntil = until;
        await LogAsync(id, "Status", $"Room {t.RoomNumber} out of order until {until:d MMM}", ct);
        await _db.SaveChangesAsync(ct);
        return await GetAsync(id, ct);
    }

    private async Task ReleaseRoomAsync(Ticket t, CancellationToken ct)
    {
        if (t.RoomBlockId is not { } block) return;
        await _ctx.Rooms.ReleaseAsync(block, _ctx.Today, ct);
        await LogAsync(t.Id, "Status", $"Room {t.RoomNumber} back in service", ct);
        t.RoomBlockId = null; t.BlockedUntil = null;
    }

    /// <summary>Work finished: the room goes back into service and the asset back to "in service"; a preventive job moves its schedule on.</summary>
    public async Task<Result<TicketDto>> ResolveAsync(Guid id, ResolveRequest r, CancellationToken ct)
    {
        var t = await LoadAsync(id, ct);
        if (t is null) return Error.NotFound("Ticket");
        if (IsDone(t.Status)) return Error.Conflict($"{t.Number} is {t.Status.ToString().ToLowerInvariant()}.");
        if (string.IsNullOrWhiteSpace(r.Resolution)) return Error.Validation("Say what was done to fix it.");
        t.Status = TicketStatus.Resolved; t.ResolvedAt = _ctx.Now; t.StartedAt ??= _ctx.Now; t.Resolution = r.Resolution.Trim();
        await LogAsync(id, "Status", $"Resolved: {t.Resolution}", ct);
        await ReleaseRoomAsync(t, ct);
        if (t.AssetId is { } aid && await _db.Assets.FirstOrDefaultAsync(a => a.Id == aid, ct) is { Status: AssetStatus.UnderRepair } asset
            && !await _db.Tickets.AnyAsync(x => x.AssetId == aid && x.Id != t.Id && !Done.Contains(x.Status) && x.Priority >= TicketPriority.High, ct))
            asset.Status = AssetStatus.InService;
        if (t.ScheduleId is { } sid && await _db.Schedules.FirstOrDefaultAsync(s => s.Id == sid, ct) is { } sched)
        {
            sched.LastDone = _ctx.Today;
            sched.NextDue = MaintenanceMath.NextDue(_ctx.Today, sched.EveryDays, sched.NextDue);
            if (sched.AssetId is { } said && await _db.Assets.AsNoTracking().FirstOrDefaultAsync(a => a.Id == said, ct) is { } sa) sched.LastMeter = sa.CurrentMeter;
        }
        await _db.SaveChangesAsync(ct);
        return await GetAsync(id, ct);
    }

    /// <summary>Closed by the person who reported it or a manager once satisfied; reopen sends it back to work.</summary>
    public async Task<Result<TicketDto>> CloseAsync(Guid id, bool reopen, string? note, CancellationToken ct)
    {
        var t = await LoadAsync(id, ct);
        if (t is null) return Error.NotFound("Ticket");
        if (t.Status != TicketStatus.Resolved) return Error.Conflict("Only resolved tickets are closed or reopened.");
        if (!_ctx.Has(Permissions.MaintenanceManage) && t.ReportedBy != _ctx.UserId) return Error.Forbidden("The reporter or a maintenance manager closes the ticket.");
        if (reopen)
        {
            if (string.IsNullOrWhiteSpace(note)) return Error.Validation("Say what is still wrong.");
            t.Status = TicketStatus.InProgress; t.ResolvedAt = null;
            await LogAsync(id, "Status", $"Reopened: {note.Trim()}", ct);
        }
        else
        {
            t.Status = TicketStatus.Closed; t.ClosedAt = _ctx.Now;
            await LogAsync(id, "Status", $"Closed{(string.IsNullOrWhiteSpace(note) ? "" : $": {note.Trim()}")}", ct);
        }
        await _db.SaveChangesAsync(ct);
        return await GetAsync(id, ct);
    }

    public async Task<DashboardDto> DashboardAsync(CancellationToken ct)
    {
        var branch = await _ctx.BranchAsync(ct);
        var now = _ctx.Now; var since = now.AddDays(-30);
        var open = await _db.Tickets.AsNoTracking().Where(t => t.BranchId == branch && t.Status != TicketStatus.Resolved && t.Status != TicketStatus.Closed && t.Status != TicketStatus.Cancelled).ToListAsync(ct);
        var recent = await _db.Tickets.AsNoTracking().Where(t => t.BranchId == branch && t.ResolvedAt != null && t.ResolvedAt >= since).ToListAsync(ct);
        var monthStart = new DateTimeOffset(now.Year, now.Month, 1, 0, 0, 0, TimeSpan.Zero);
        var costMonth = await _db.Logs.AsNoTracking().Where(l => l.At >= monthStart && (l.Kind == "Cost" || l.Kind == "Part" || l.Kind == "Work"))
            .Join(_db.Tickets.AsNoTracking().Where(t => t.BranchId == branch), l => l.TicketId, t => t.Id, (l, t) => l.Amount).SumAsync(x => x, ct);
        var lead = int.TryParse(await _ctx.SettingAsync("maintenance.schedule_lead_days", "3", ct), out var ld) ? ld : 3;
        var today = _ctx.Today;
        var schedules = await _db.Schedules.AsNoTracking().Where(s => s.BranchId == branch && s.IsActive).ToListAsync(ct);
        var meters = await _db.Assets.AsNoTracking().Where(a => a.BranchId == branch).ToDictionaryAsync(a => a.Id, a => a.CurrentMeter, ct);
        var openBySchedule = open.Where(t => t.ScheduleId != null).Select(t => t.ScheduleId!.Value).ToHashSet();
        var due = schedules.Count(s => !openBySchedule.Contains(s.Id) && MaintenanceMath.IsDue(s.NextDue, lead, today, s.EveryMeter, s.LastMeter, s.AssetId is { } a ? meters.GetValueOrDefault(a) : 0));
        var warranties = await _db.Assets.CountAsync(a => a.BranchId == branch && a.Status != AssetStatus.Disposed && a.WarrantyUntil != null && a.WarrantyUntil >= today && a.WarrantyUntil <= today.AddDays(30), ct);
        var attention = open.Where(t => t.Priority == TicketPriority.Urgent || t.DueAt < now || t.AssignedTo == null).OrderByDescending(t => t.Priority).ThenBy(t => t.DueAt).Take(12).ToList();
        var categories = open.Select(t => t.Category).Concat(recent.Select(t => t.Category)).Distinct().OrderBy(c => c);
        return new DashboardDto(open.Count, open.Count(t => t.DueAt < now), open.Count(t => t.Priority == TicketPriority.Urgent), open.Count(t => t.AssignedTo == null),
            open.Count(t => t.RoomBlockId != null), due, warranties, costMonth, await SummariesAsync(attention, ct),
            categories.Select(c => new CategoryCount(c, open.Count(t => t.Category == c), recent.Count(t => t.Category == c), recent.Where(t => t.Category == c).Sum(t => t.LabourCost + t.PartsCost + t.ExternalCost),
                recent.Any(t => t.Category == c) ? Math.Round(recent.Where(t => t.Category == c).Average(t => (t.ResolvedAt!.Value - t.ReportedAt).TotalHours), 1) : (double?)null)).ToList());
    }
}
