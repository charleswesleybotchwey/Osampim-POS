using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Osampim.Modules.Catalogue.Contracts;
using Osampim.Modules.Portal.Domain;
using Osampim.Modules.Portal.Dtos;
using Osampim.Modules.Portal.Persistence;
using Osampim.Modules.Sales.Events;
using Osampim.Shared.Abstractions;
using Osampim.Shared.Results;
using Osampim.Shared.Security;

namespace Osampim.Modules.Portal.Services;

/// <summary>
/// QR codes on tables and pick-up counters: the public menu behind each code, what guests send from it, and staff accepting it onto a bill.
/// Nothing a guest sends reaches the kitchen until a member of staff accepts it.
/// </summary>
public sealed class QrService
{
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly PortalDbContext _db;
    private readonly PortalContext _ctx;
    private readonly IMenuReader _menu;
    private readonly IOrderIntake _intake;
    private readonly IOutletScope _outlets;
    private readonly INotifier _notifier;

    public QrService(PortalDbContext db, PortalContext ctx, IMenuReader menu, IOrderIntake intake, IOutletScope outlets, INotifier notifier)
    {
        _db = db; _ctx = ctx; _menu = menu; _intake = intake; _outlets = outlets; _notifier = notifier;
    }

    public static string Path(string token) => $"/m/{token}";

    // ================= staff: codes =================

    private async Task<Error?> OutletAllowedAsync(Guid outletId, CancellationToken ct)
    {
        var outlets = await _ctx.Branches.ListOutletsAsync(null, ct);
        if (outlets.FirstOrDefault(o => o.OutletId == outletId) is not { } outlet) return Error.NotFound("Outlet");
        if (await _ctx.Branches.FindAsync(outlet.BranchId, ct) is not { } b || b.CompanyId != _ctx.CompanyId) return Error.NotFound("Outlet");
        if (_ctx.User.OutletId is { } own && own != outletId) return Error.Forbidden("This device works only in its own outlet.");
        if (await _outlets.RestrictedToAsync(ct) is { } only && !only.Contains(outletId)) return Error.Forbidden("You can work only in your own outlet.");
        return null;
    }

    public async Task<Result<IReadOnlyList<QrPointDto>>> PointsAsync(Guid outletId, CancellationToken ct)
    {
        if (await OutletAllowedAsync(outletId, ct) is { } err) return err;
        var rows = await _db.QrPoints.AsNoTracking().Where(p => p.CompanyId == _ctx.CompanyId && p.OutletId == outletId && p.Kind != QrKind.RoomService).ToListAsync(ct);
        return rows.OrderBy(p => p.Kind).ThenBy(p => p.Label.Length).ThenBy(p => p.Label).Select(ToDto).ToList();
    }

    /// <summary>Makes a code for every active table of the outlet that has none, and renames codes whose table was renamed.</summary>
    public async Task<Result<IReadOnlyList<QrPointDto>>> GenerateAsync(GenerateQrRequest r, CancellationToken ct)
    {
        if (await OutletAllowedAsync(r.OutletId, ct) is { } err) return err;
        var outlet = (await _ctx.Branches.ListOutletsAsync(null, ct)).First(o => o.OutletId == r.OutletId);
        var tables = await _intake.TablesAsync(_ctx.CompanyId, r.OutletId, ct);
        if (tables.Count == 0) return Error.Validation("This outlet has no tables. Draw its floor plan first, or add a pick-up code.");
        var existing = await _db.QrPoints.Where(p => p.OutletId == r.OutletId && p.TableId != null).ToListAsync(ct);
        foreach (var t in tables)
        {
            var label = Label(t);
            if (existing.FirstOrDefault(p => p.TableId == t.Id) is { } p) { p.Label = label; continue; }
            _db.QrPoints.Add(new QrPoint { CompanyId = _ctx.CompanyId, BranchId = outlet.BranchId, OutletId = r.OutletId, TableId = t.Id, Kind = QrKind.Table,
                Label = label, Token = PortalMath.Token(), CreatedAt = _ctx.Now });
        }
        await _db.SaveChangesAsync(ct);
        return await PointsAsync(r.OutletId, ct);
    }

    private static string Label(TableRef t)
    {
        var s = string.IsNullOrWhiteSpace(t.AreaName) ? $"Table {t.Name}" : $"{t.AreaName} · Table {t.Name}";
        return s.Length > 64 ? s[..64] : s;
    }

    public async Task<Result<QrPointDto>> AddPickupAsync(AddPickupRequest r, CancellationToken ct)
    {
        if (await OutletAllowedAsync(r.OutletId, ct) is { } err) return err;
        var label = r.Label?.Trim() ?? "";
        if (label.Length is 0 or > 64) return Error.Validation("Give the code a label, e.g. \"Pool bar pick-up\".");
        var outlet = (await _ctx.Branches.ListOutletsAsync(null, ct)).First(o => o.OutletId == r.OutletId);
        var p = new QrPoint { CompanyId = _ctx.CompanyId, BranchId = outlet.BranchId, OutletId = r.OutletId, Kind = QrKind.Pickup, Label = label, Token = PortalMath.Token(), CreatedAt = _ctx.Now };
        _db.QrPoints.Add(p);
        await _db.SaveChangesAsync(ct);
        return ToDto(p);
    }

    private async Task<Result<QrPoint>> LoadPointAsync(Guid id, CancellationToken ct)
    {
        var p = await _db.QrPoints.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == _ctx.CompanyId, ct);
        if (p is null) return Error.NotFound("QR code");
        if (await OutletAllowedAsync(p.OutletId, ct) is { } err) return err;
        return p;
    }

    public async Task<Result<QrPointDto>> UpdateAsync(Guid id, UpdateQrRequest r, CancellationToken ct)
    {
        var p = await LoadPointAsync(id, ct);
        if (p.IsFailure) return p.Error;
        var label = r.Label?.Trim() ?? "";
        if (label.Length is 0 or > 64) return Error.Validation("Give the code a label.");
        p.Value.Label = label; p.Value.IsActive = r.IsActive;
        await _db.SaveChangesAsync(ct);
        return ToDto(p.Value);
    }

    /// <summary>A new code for the same table: the old print stops working (e.g. a photo of it was shared).</summary>
    public async Task<Result<QrPointDto>> RotateAsync(Guid id, CancellationToken ct)
    {
        var p = await LoadPointAsync(id, ct);
        if (p.IsFailure) return p.Error;
        p.Value.Token = PortalMath.Token();
        await _db.SaveChangesAsync(ct);
        return ToDto(p.Value);
    }

    public async Task<Result> DeleteAsync(Guid id, CancellationToken ct)
    {
        var p = await LoadPointAsync(id, ct);
        if (p.IsFailure) return Result.Failure(p.Error);
        if (await _db.GuestRequests.AnyAsync(x => x.QrPointId == id, ct)) { p.Value.IsActive = false; }   // keep it for the request history
        else _db.QrPoints.Remove(p.Value);
        await _db.SaveChangesAsync(ct);
        return Result.Success();
    }

    private static QrPointDto ToDto(QrPoint p) => new(p.Id, p.OutletId, p.TableId, p.Kind, p.Label, p.Token, Path(p.Token), p.IsActive, p.CreatedAt);

    // ================= public =================

    private async Task<(QrPoint Point, Site Site)?> ActiveAsync(string token, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(token) || token.Length > 32) return null;
        var p = await _db.QrPoints.AsNoTracking().FirstOrDefaultAsync(x => x.Token == token && x.IsActive && x.Kind != QrKind.RoomService, ct);
        if (p is null) return null;
        var site = await _db.Sites.AsNoTracking().FirstOrDefaultAsync(x => x.BranchId == p.BranchId && x.QrEnabled, ct);
        return site is null ? null : (p, site);
    }

    private async Task<PublicMenu> MenuAsync(QrPoint p, CancellationToken ct) =>
        await _menu.MenuAsync(p.CompanyId, p.OutletId, await _outlets.VendorForOutletAsync(p.OutletId, ct) is not null, _ctx.Now, ct);

    public async Task<Result<PublicQrDto>> PublicAsync(string token, CancellationToken ct)
    {
        if (await ActiveAsync(token, ct) is not { } found) return Error.NotFound("This code is not in use");
        var (p, site) = found;
        var outlet = (await _ctx.Branches.ListOutletsAsync(p.BranchId, ct)).FirstOrDefault(o => o.OutletId == p.OutletId);
        if (outlet is null || !outlet.IsActive) return Error.NotFound("This code is not in use");
        var branch = await _ctx.Branches.FindAsync(p.BranchId, ct);
        return new PublicQrDto(p.Token, p.Kind, p.Label, outlet.Name, site.Title, site.AccentColor, branch?.Currency ?? "GHS", site.QrOrdering, await MenuAsync(p, ct));
    }

    public async Task<Result<PublicRequestCreatedDto>> SubmitAsync(string token, PublicRequestInput r, CancellationToken ct)
    {
        if (!string.IsNullOrEmpty(r.Website)) return Error.Validation("Please try again.");
        if (await ActiveAsync(token, ct) is not { } found) return Error.NotFound("This code is not in use");
        var (p, site) = found;
        if (!Enum.IsDefined(r.Kind)) return Error.Validation("Unknown request.");
        if (r.Kind == RequestKind.Bill && p.Kind == QrKind.Pickup) return Error.Validation("Pay at the counter when you collect your order.");
        var name = Clean(r.Name);
        var phone = Clean(r.Phone);
        var note = Clean(r.Note);
        if (name?.Length > 64 || phone?.Length > 32 || note?.Length > 256) return Error.Validation("Keep the name, phone and note short.");

        // A guest pressing "call waiter" twice gets the same call back.
        if (r.Kind != RequestKind.Order && await _db.GuestRequests.AsNoTracking()
                .FirstOrDefaultAsync(x => x.QrPointId == p.Id && x.Kind == r.Kind && x.Status == RequestStatus.Pending, ct) is { } open)
            return new PublicRequestCreatedDto(open.Id, open.AccessKey, open.Status);

        var request = new GuestRequest(Guid.NewGuid())
        {
            CompanyId = p.CompanyId, BranchId = p.BranchId, OutletId = p.OutletId, QrPointId = p.Id, TableId = p.TableId, Label = p.Label, Kind = r.Kind,
            CustomerName = name, CustomerPhone = phone, Note = note, AccessKey = PortalMath.Token(), CreatedAt = _ctx.Now
        };
        if (r.Kind == RequestKind.Order)
        {
            if (!site.QrOrdering) return Error.Conflict("Ordering from the table is off. Please call a waiter.");
            if (p.Kind == QrKind.Pickup && (name is null || phone is null)) return Error.Validation("Give your name and phone number so we can call you when it is ready.");
            var pending = await _db.GuestRequests.CountAsync(x => x.QrPointId == p.Id && x.Kind == RequestKind.Order && x.Status == RequestStatus.Pending, ct);
            if (pending >= PortalMath.MaxPendingOrdersPerCode) return Error.Conflict("Several orders are already waiting here. Please wait for a waiter.");
            var (items, error) = PortalMath.PriceCart(await MenuAsync(p, ct), r.Items);
            if (error is not null) return Error.Validation(error);
            request.ItemsJson = JsonSerializer.Serialize(items, Json);
            request.ItemCount = items!.Sum(i => i.Qty);
            request.EstimatedTotal = PortalMath.Estimate(items!);
        }
        _db.GuestRequests.Add(request);
        await _db.SaveChangesAsync(ct);
        await _notifier.OutletAsync(p.OutletId, "qr.request", new { request.Id, request.Kind, request.Label, request.ItemCount }, ct);
        return new PublicRequestCreatedDto(request.Id, request.AccessKey, request.Status);
    }

    public async Task<Result<PublicRequestDto>> StatusAsync(string token, Guid id, string? key, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(key)) return Error.NotFound("Request");
        var point = await _db.QrPoints.AsNoTracking().FirstOrDefaultAsync(x => x.Token == token, ct);
        var r = point is null ? null : await _db.GuestRequests.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.QrPointId == point.Id, ct);
        if (r is null || !string.Equals(r.AccessKey, key, StringComparison.Ordinal)) return Error.NotFound("Request");
        return new PublicRequestDto(r.Id, r.Kind, r.Status, r.CreatedAt, r.HandledAt, r.RejectReason, r.OrderNumber, Items(r), r.EstimatedTotal);
    }

    internal static List<RequestItem> Items(GuestRequest r) => JsonSerializer.Deserialize<List<RequestItem>>(r.ItemsJson, Json) ?? new();

    // ================= staff: requests =================

    public async Task<Result<IReadOnlyList<GuestRequestDto>>> RequestsAsync(Guid outletId, RequestStatus? status, CancellationToken ct)
    {
        if (await OutletAllowedAsync(outletId, ct) is { } err) return err;
        var since = _ctx.Now.AddHours(-12);
        var q = _db.GuestRequests.AsNoTracking().Where(x => x.CompanyId == _ctx.CompanyId && x.OutletId == outletId);
        q = status is { } s ? q.Where(x => x.Status == s && x.CreatedAt >= since) : q.Where(x => x.Status == RequestStatus.Pending || x.CreatedAt >= since);
        return (await q.OrderBy(x => x.Status).ThenBy(x => x.CreatedAt).Take(200).ToListAsync(ct)).Select(ToDto).ToList();
    }

    private static GuestRequestDto ToDto(GuestRequest r) => new(r.Id, r.OutletId, r.TableId, r.Label, r.Kind, r.Status, r.CustomerName, r.CustomerPhone, r.Note, Items(r), r.ItemCount,
        r.EstimatedTotal, r.CreatedAt, r.HandledAt, r.HandledByName, r.RejectReason, r.OrderId, r.OrderNumber);

    private async Task<Result<GuestRequest>> LoadRequestAsync(Guid id, CancellationToken ct)
    {
        var r = await _db.GuestRequests.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == _ctx.CompanyId, ct);
        if (r is null) return Error.NotFound("Request");
        if (await OutletAllowedAsync(r.OutletId, ct) is { } err) return err;
        return r;
    }

    public async Task<Result<IReadOnlyList<OpenBillDto>>> BillsAsync(Guid id, CancellationToken ct)
    {
        var r = await LoadRequestAsync(id, ct);
        if (r.IsFailure) return r.Error;
        if (r.Value.TableId is not { } table) return Result.Success<IReadOnlyList<OpenBillDto>>(Array.Empty<OpenBillDto>());
        return (await _intake.OpenBillsAsync(_ctx.CompanyId, table, ct)).Select(b => new OpenBillDto(b.OrderId, b.Number, b.Total)).ToList();
    }

    /// <summary>
    /// Puts the order on the table's bill (or a new takeaway bill) as the accepting staff member, then sends it to the kitchen when the site says so.
    /// The request is claimed first, so two waiters accepting at once cannot both add it.
    /// </summary>
    public async Task<Result<GuestRequestDto>> AcceptAsync(Guid id, AcceptRequest a, CancellationToken ct)
    {
        if (!_ctx.Has(Permissions.PosSell)) return Error.Forbidden("You are not allowed to take orders.");
        var loaded = await LoadRequestAsync(id, ct);
        if (loaded.IsFailure) return loaded.Error;
        var r = loaded.Value;
        if (r.Kind != RequestKind.Order) return Error.Validation("Mark a call as done instead.");
        if (r.Status != RequestStatus.Pending) return Error.Conflict(r.Status == RequestStatus.Accepted ? $"Already accepted by {r.HandledByName}." : $"This order is {r.Status.ToString().ToLowerInvariant()}.");
        var site = await _db.Sites.AsNoTracking().FirstOrDefaultAsync(x => x.BranchId == r.BranchId, ct);
        r.Status = RequestStatus.Accepted; r.HandledAt = _ctx.Now; r.HandledBy = _ctx.UserId; r.HandledByName = await _ctx.UserNameAsync(ct);
        try { await _db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return Error.Conflict("Someone else is handling this order."); }

        var items = Items(r);
        var placed = await _intake.PlaceAsync(new IntakeRequest(r.OutletId, r.TableId, a.TargetOrderId, r.StayId is not null ? r.Label : r.CustomerName ?? (r.TableId is null ? r.Label : null), r.CustomerPhone,
            (r.StayId is not null ? "Room service" : "QR order") + (r.Note is null ? $" ({r.Label})" : $" ({r.Label}): {r.Note}"),
            items.Select(i => new IntakeLine(i.ProductId, i.Qty, i.ModifierIds, i.Notes)).ToList(), a.SendToKitchen ?? site?.QrSendToKitchen ?? true, r.Id), ct);
        if (placed.IsFailure)
        {
            r.Status = RequestStatus.Pending; r.HandledAt = null; r.HandledBy = null; r.HandledByName = null;
            await _db.SaveChangesAsync(ct);
            return placed.Error;
        }
        r.OrderId = placed.Value.OrderId; r.OrderNumber = placed.Value.Number;
        await _db.SaveChangesAsync(ct);
        await _notifier.OutletAsync(r.OutletId, "qr.request.handled", new { r.Id, r.Status }, ct);
        return ToDto(r);
    }

    public async Task<Result<GuestRequestDto>> RejectAsync(Guid id, RejectRequest body, CancellationToken ct)
    {
        var reason = body.Reason?.Trim() ?? "";
        if (reason.Length is 0 or > 256) return Error.Validation("Tell the guest why (it is shown on their phone).");
        return await CloseAsync(id, RequestStatus.Rejected, reason, ct);
    }

    public Task<Result<GuestRequestDto>> DoneAsync(Guid id, CancellationToken ct) => CloseAsync(id, RequestStatus.Done, null, ct);

    private async Task<Result<GuestRequestDto>> CloseAsync(Guid id, RequestStatus status, string? reason, CancellationToken ct)
    {
        if (!_ctx.Has(Permissions.PosSell)) return Error.Forbidden("You are not allowed to handle table requests.");
        var loaded = await LoadRequestAsync(id, ct);
        if (loaded.IsFailure) return loaded.Error;
        var r = loaded.Value;
        if (r.Status != RequestStatus.Pending) return Error.Conflict($"This request is already {r.Status.ToString().ToLowerInvariant()}.");
        if (status == RequestStatus.Done && r.Kind == RequestKind.Order) return Error.Validation("Accept or decline an order.");
        r.Status = status; r.RejectReason = reason; r.HandledAt = _ctx.Now; r.HandledBy = _ctx.UserId; r.HandledByName = await _ctx.UserNameAsync(ct);
        try { await _db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return Error.Conflict("Someone else handled this request."); }
        await _notifier.OutletAsync(r.OutletId, "qr.request.handled", new { r.Id, r.Status }, ct);
        return ToDto(r);
    }

    /// <summary>Closes requests nobody answered, so guests are not left waiting on a screen.</summary>
    public async Task<int> ExpireStaleAsync(CancellationToken ct)
    {
        var cutoff = _ctx.Now - PortalMath.RequestLifetime;
        var stale = await _db.GuestRequests.Where(x => x.Status == RequestStatus.Pending && x.CreatedAt < cutoff).OrderBy(x => x.CreatedAt).Take(200).ToListAsync(ct);
        foreach (var r in stale) { r.Status = RequestStatus.Expired; r.HandledAt = _ctx.Now; r.RejectReason = "Not answered in time. Please ask a waiter."; }
        if (stale.Count > 0)
            try { await _db.SaveChangesAsync(ct); } catch (DbUpdateConcurrencyException) { return 0; }
        return stale.Count;
    }

    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
