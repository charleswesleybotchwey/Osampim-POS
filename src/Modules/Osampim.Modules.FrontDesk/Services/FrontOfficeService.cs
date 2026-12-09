using Microsoft.EntityFrameworkCore;
using Osampim.Modules.FrontDesk.Contracts;
using Osampim.Modules.FrontDesk.Domain;
using Osampim.Modules.FrontDesk.Dtos;
using Osampim.Modules.FrontDesk.Persistence;
using Osampim.Modules.Organisation.Contracts;
using Osampim.Modules.Payments.Contracts;
using Osampim.Shared.Abstractions;
using Osampim.Shared.Results;
using Osampim.Shared.Security;

namespace Osampim.Modules.FrontDesk.Services;

/// <summary>
/// Stays and folios: check-in (deposit moves to the folio, ID recorded), charges, payments, refunds, reversals, adjustments,
/// transfers, room moves, extensions and early departures, check-out (settled, or billed to the company's account).
/// Room nights are posted by the night audit for the business date; anything due earlier is caught up at check-in/check-out.
/// </summary>
public sealed class FrontOfficeService
{
    private readonly FrontDeskDbContext _db;
    private readonly FrontDeskScope _scope;
    private readonly ReservationService _res;
    private readonly ICurrentUser _user;
    private readonly IClock _clock;
    private readonly ITaxDirectory _taxes;
    private readonly ISettingsReader _settings;
    private readonly INumberSequences _numbers;
    private readonly IUserDirectory _users;
    private readonly IGatewayCharges _gateway;

    public FrontOfficeService(FrontDeskDbContext db, FrontDeskScope scope, ReservationService res, ICurrentUser user, IClock clock, ITaxDirectory taxes,
        ISettingsReader settings, INumberSequences numbers, IUserDirectory users, IGatewayCharges gateway)
    {
        _db = db; _scope = scope; _res = res; _user = user; _clock = clock; _taxes = taxes; _settings = settings; _numbers = numbers; _users = users; _gateway = gateway;
    }

    private Guid CompanyId => _scope.CompanyId;
    private DateOnly Today => _res.Today;

    // ================= business date =================

    public async Task<BusinessDay> BusinessDayAsync(Guid branch, CancellationToken ct)
    {
        var day = await _db.BusinessDays.FirstOrDefaultAsync(d => d.BranchId == branch, ct);
        if (day is not null) return day;
        day = new BusinessDay { BranchId = branch, Date = Today, UpdatedAt = _clock.UtcNow };
        _db.BusinessDays.Add(day);
        await _db.SaveChangesAsync(ct);
        return day;
    }

    public async Task<BusinessDateDto> BusinessDateAsync(CancellationToken ct)
    {
        var day = await BusinessDayAsync(await _scope.BranchIdAsync(ct), ct);
        return new BusinessDateDto(day.Date, Today, day.Date < Today);
    }

    private async Task<bool> SettingAsync(Guid branch, string key, bool fallback, CancellationToken ct)
    {
        var v = await _settings.GetAsync(branch, key, ct);
        return v is null ? fallback : string.Equals(v, "true", StringComparison.OrdinalIgnoreCase);
    }

    // ================= postings =================

    internal static void Recompute(Folio f) => f.Balance = StayMath.R2(f.Postings.Sum(p => p.Amount));

    private FolioPosting Post(Folio f, DateOnly businessDate, PostingKind kind, string description, decimal amount, decimal tax = 0m, decimal qty = 1m,
        DepositMethod? method = null, string? reference = null, string? sourceType = null, Guid? sourceId = null, DateOnly? sourceDate = null, Guid? id = null, string? note = null)
    {
        var p = new FolioPosting
        {
            Id = id ?? Guid.NewGuid(), Folio = f, FolioId = f.Id, BusinessDate = businessDate, Kind = kind, Description = description.Length > 256 ? description[..256] : description,
            Quantity = qty, Amount = StayMath.R2(amount), TaxAmount = StayMath.R2(tax), Method = method, Reference = reference, SourceType = sourceType, SourceId = sourceId,
            SourceDate = sourceDate, PostedAt = _clock.UtcNow, PostedBy = _user.UserId, Note = note
        };
        f.Postings.Add(p);
        _db.FolioPostings.Add(p);
        Recompute(f);
        return p;
    }

    /// <summary>Posts every night of the stay before <paramref name="upTo"/> that has not been posted yet: room rate, plus tax (inside the rate or added).</summary>
    internal async Task<int> PostNightsAsync(Folio folio, ReservationRoom line, string roomNumber, DateOnly upTo, DateOnly businessDate, CancellationToken ct)
    {
        if (!line.Nights.Any(n => n.Date < upTo)) return 0;
        var posted = folio.Postings.Where(p => p.SourceType == "room" && p.SourceId == line.Id).Select(p => p.SourceDate).ToList();
        posted.AddRange(await _db.FolioPostings.AsNoTracking().Where(p => p.SourceType == "room" && p.SourceId == line.Id).Select(p => p.SourceDate).ToListAsync(ct));
        var dueDates = AuditMath.DueNights(line.Nights.Select(n => n.Date), posted, upTo).ToHashSet();
        if (dueDates.Count == 0) return 0;
        var plan = await _db.RatePlans.AsNoTracking().FirstAsync(p => p.Id == line.RatePlanId, ct);
        var taxes = await _taxes.GetActiveAsync(CompanyId, ct);
        var count = 0;
        foreach (var n in line.Nights.Where(n => dueDates.Contains(n.Date)).OrderBy(n => n.Date))
        {
            var t = TaxCalculator.Compute(n.Rate, taxes, plan.PricesIncludeTax);
            var label = $"Room {roomNumber} · {n.Date:ddd d MMM}{(plan.IncludesBreakfast ? " · B&B" : "")}";
            Post(folio, businessDate, PostingKind.Room, label, n.Rate, plan.PricesIncludeTax ? t.TotalTax : 0m, sourceType: "room", sourceId: line.Id, sourceDate: n.Date);
            if (!plan.PricesIncludeTax && t.TotalTax > 0)
                Post(folio, businessDate, PostingKind.Tax, $"Taxes on room {roomNumber} · {n.Date:d MMM} ({string.Join(", ", t.Lines.Select(l => l.Code))})", t.TotalTax, t.TotalTax,
                    sourceType: "roomtax", sourceId: line.Id, sourceDate: n.Date);
            count++;
        }
        return count;
    }

    private Task<Folio?> FolioAsync(Guid id, Guid branch, CancellationToken ct) =>
        _db.Folios.Include(f => f.Postings).FirstOrDefaultAsync(f => f.Id == id && f.BranchId == branch, ct);

    // ================= check-in =================

    public async Task<Result<IReadOnlyList<StayDto>>> CheckInAsync(Guid reservationId, CheckInRequest req, CancellationToken ct)
    {
        if (req.Rooms is null || req.Rooms.Count == 0) return Error.Validation("Choose the rooms to check in.");
        var branch = await _scope.BranchIdAsync(ct);
        var policy = await _res.PolicyAsync(branch, ct);
        var requireId = await SettingAsync(branch, "frontdesk.require_id", true, ct);
        var requireClean = await SettingAsync(branch, "frontdesk.checkin_requires_clean", true, ct);

        return await _res.LockedAsync<IReadOnlyList<StayDto>>(branch, async () =>
        {
            var biz = (await BusinessDayAsync(branch, ct)).Date;
            var res = await _res.LoadAsync(reservationId, tracking: true, ct);
            if (res is null || res.BranchId != branch) return Error.NotFound("Reservation");
            if (res.Status is not (ReservationStatus.Tentative or ReservationStatus.Confirmed or ReservationStatus.CheckedIn))
                return Error.Conflict($"Booking {res.Number} is {res.Status}.");
            var guest = res.Guest;
            if (!string.IsNullOrWhiteSpace(req.IdNumber)) { guest.IdType = req.IdType; guest.IdNumber = req.IdNumber.Trim(); }
            if (!string.IsNullOrWhiteSpace(req.Nationality)) guest.Nationality = req.Nationality.Trim();
            if (!string.IsNullOrWhiteSpace(req.Phone)) guest.Phone = req.Phone.Trim();
            if (requireId && string.IsNullOrWhiteSpace(guest.IdNumber)) return Error.Validation("Record the guest's ID document (Ghana Card, passport…) to check in.");

            var existing = await _db.Stays.Where(s => s.ReservationId == res.Id).Select(s => s.ReservationRoomId).ToListAsync(ct);
            var created = new List<(Stay Stay, Folio Folio)>();
            foreach (var r in req.Rooms)
            {
                var line = res.Rooms.FirstOrDefault(x => x.Id == r.ReservationRoomId && !x.IsCancelled);
                if (line is null) return Error.Validation("That room is not on this booking.");
                if (existing.Contains(line.Id) || created.Any(c => c.Stay.ReservationRoomId == line.Id)) return Error.Conflict("That room is already checked in.");
                if (line.Arrival > Today) return Error.Conflict($"This room arrives on {line.Arrival:ddd d MMM}. Change the booking's dates to check in early.");
                if (line.Departure <= Today) return Error.Conflict("The departure date has passed. Change the dates first.");
                var room = await _db.Rooms.FirstOrDefaultAsync(x => x.Id == r.RoomId && x.BranchId == branch && x.IsActive, ct);
                if (room is null) return Error.Validation("Choose an active room.");
                if (room.IsOccupied) return Error.Conflict($"Room {room.Number} is occupied.");
                if (requireClean && room.Housekeeping == HousekeepingStatus.Dirty) return Error.Conflict($"Room {room.Number} is still dirty. Choose a clean room or ask housekeeping.");
                if (await _res.CheckRoomAsync(branch, room.Id, room.RoomTypeId, Today, line.Departure, line.Id, ct) is { } err) return err;
                if (room.RoomTypeId != line.RoomTypeId)
                {
                    // Upgrade or change at the desk: the guest keeps the booked rates; the new type must have space.
                    var shortage = await _res.ShortagesAsync(branch, new[] { new ReservationService.Line(room.RoomTypeId, line.RatePlanId, Today, line.Departure, line.Adults, line.Children) }, res.Id, ct);
                    if (shortage.Count > 0 && !policy.AllowOverbooking) return Error.Conflict($"No {shortage[0].RoomTypeName} room is free for the whole stay.");
                    line.RoomTypeId = room.RoomTypeId;
                }
                line.RoomId = room.Id;
                room.IsOccupied = true;

                var folio = new Folio
                {
                    CompanyId = CompanyId, BranchId = branch, Number = await _numbers.NextAsync(branch, "FOL", "FOL", ct),
                    Name = $"{line.GuestName ?? guest.FullName} · Room {room.Number}", ReservationId = res.Id, GuestId = guest.Id, CorporateAccountId = res.CorporateAccountId
                };
                var stay = new Stay
                {
                    CompanyId = CompanyId, BranchId = branch, ReservationId = res.Id, ReservationRoomId = line.Id, RoomId = room.Id, GuestId = guest.Id,
                    GuestName = line.GuestName ?? guest.FullName, Arrival = line.Arrival, Departure = line.Departure, CheckedInAt = _clock.UtcNow, CheckedInBy = _user.UserId,
                    Adults = line.Adults, Children = line.Children, AllowCharges = req.AllowCharges, FolioId = folio.Id, PortalToken = GuestStayMath.Token()
                };
                folio.StayId = stay.Id;
                _db.Folios.Add(folio); _db.Stays.Add(stay);
                // Nights already closed by an audit (late check-in after the audit) are charged now.
                await PostNightsAsync(folio, line, room.Number, biz, biz, ct);
                created.Add((stay, folio));
            }

            var available = StayMath.R2(res.DepositBalance - res.DepositApplied);
            if (available > 0.004m && created.Count > 0)
            {
                Post(created[0].Folio, biz, PostingKind.Deposit, $"Deposit from booking {res.Number}", -available, sourceType: "deposit", sourceId: res.Id);
                res.DepositApplied = StayMath.R2(res.DepositApplied + available);
            }
            res.Status = ReservationStatus.CheckedIn; res.ConfirmedAt ??= _clock.UtcNow; res.Version++;
            ReservationService.Recalculate(res);
            ReservationService.Changed(res, inventory: true);   // a desk upgrade moves a room between types
            await _db.SaveChangesAsync(ct);
            var ids = created.Select(c => c.Stay.Id).ToList();
            return Result.Success<IReadOnlyList<StayDto>>((await StaysAsync(null, ct, ids)).ToList());
        }, ct);
    }

    // ================= reads =================

    public async Task<IReadOnlyList<StayDto>> StaysAsync(StayStatus? status, CancellationToken ct, IReadOnlyList<Guid>? ids = null, Guid? reservationId = null)
    {
        var branch = await _scope.BranchIdAsync(ct);
        var q = _db.Stays.AsNoTracking().Where(s => s.BranchId == branch);
        if (ids is not null) q = q.Where(s => ids.Contains(s.Id));
        else if (reservationId is not null) q = q.Where(s => s.ReservationId == reservationId);
        else if (status is not null) q = q.Where(s => s.Status == status);
        var stays = await q.ToListAsync(ct);
        var roomIds = stays.Select(s => s.RoomId).Distinct().ToList();
        var rooms = await _db.Rooms.AsNoTracking().Include(r => r.RoomType).Where(r => roomIds.Contains(r.Id)).ToDictionaryAsync(r => r.Id, ct);
        var folioIds = stays.Select(s => s.FolioId).ToList();
        var folios = await _db.Folios.AsNoTracking().Where(f => folioIds.Contains(f.Id)).ToDictionaryAsync(f => f.Id, ct);
        var resIds = stays.Select(s => s.ReservationId).Distinct().ToList();
        var reservations = await _db.Reservations.AsNoTracking().Where(r => resIds.Contains(r.Id)).Select(r => new { r.Id, r.Number, r.CorporateAccountId, r.Guest.IsVip }).ToDictionaryAsync(r => r.Id, ct);
        var corpIds = reservations.Values.Where(r => r.CorporateAccountId != null).Select(r => r.CorporateAccountId!.Value).Distinct().ToList();
        var corps = await _db.CorporateAccounts.AsNoTracking().Where(c => corpIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.Name, ct);
        return stays.Select(s =>
        {
            var room = rooms.GetValueOrDefault(s.RoomId);
            var folio = folios.GetValueOrDefault(s.FolioId);
            var r = reservations.GetValueOrDefault(s.ReservationId);
            return new StayDto(s.Id, s.ReservationId, r?.Number ?? "", s.ReservationRoomId, s.RoomId, room?.Number ?? "", room?.RoomType?.Name ?? "", s.GuestId, s.GuestName,
                s.Arrival, s.Departure, s.Adults, s.Children, s.Status, s.CheckedInAt, s.CheckedOutAt, s.AllowCharges, s.FolioId, folio?.Number ?? "", folio?.Balance ?? 0m,
                r?.CorporateAccountId, r?.CorporateAccountId is { } c ? corps.GetValueOrDefault(c) : null, r?.IsVip ?? false);
        }).OrderBy(s => s.RoomNumber.Length).ThenBy(s => s.RoomNumber).ToList();
    }

    public async Task<FolioDto?> FolioDtoAsync(Guid id, CancellationToken ct)
    {
        var branch = await _scope.BranchIdAsync(ct);
        var f = await _db.Folios.AsNoTracking().Include(x => x.Postings).FirstOrDefaultAsync(x => x.Id == id && x.BranchId == branch, ct);
        if (f is null) return null;
        var names = await _users.GetNamesAsync(f.Postings.Where(p => p.PostedBy != null).Select(p => p.PostedBy!.Value), ct);
        var resNumber = f.ReservationId is { } rid ? await _db.Reservations.AsNoTracking().Where(r => r.Id == rid).Select(r => r.Number).FirstOrDefaultAsync(ct) : null;
        var corp = f.CorporateAccountId is { } cid ? await _db.CorporateAccounts.AsNoTracking().Where(c => c.Id == cid).Select(c => c.Name).FirstOrDefaultAsync(ct) : null;
        var reversed = f.Postings.Where(p => p.ReversalOfId != null).Select(p => p.ReversalOfId!.Value).ToHashSet();
        return new FolioDto(f.Id, f.Number, f.Name, f.Status, f.ReservationId, resNumber, f.StayId, f.GuestId, f.CorporateAccountId, corp,
            StayMath.R2(f.Postings.Where(p => p.Amount > 0).Sum(p => p.Amount)), StayMath.R2(-f.Postings.Where(p => p.Amount < 0).Sum(p => p.Amount)), f.Balance, f.ClosedAt,
            f.Postings.OrderBy(p => p.PostedAt).ThenBy(p => p.SourceDate).Select(p => new PostingDto(p.Id, p.BusinessDate, p.Kind, p.Description, p.Quantity, p.Amount, p.TaxAmount, p.Method,
                p.Reference, p.SourceType, p.SourceId, p.SourceDate, p.ReversalOfId, reversed.Contains(p.Id), p.TransferFolioId, p.PostedAt,
                p.PostedBy is { } u ? names.GetValueOrDefault(u) : null, p.Note, p.GatewayChargeId)).ToList());
    }

    public async Task<IReadOnlyList<FolioDto>> OpenFoliosAsync(CancellationToken ct)
    {
        var branch = await _scope.BranchIdAsync(ct);
        var folios = await _db.Folios.AsNoTracking().Where(f => f.BranchId == branch && (f.Status == FolioStatus.Open || f.Balance != 0)).OrderBy(f => f.Name).ToListAsync(ct);
        return folios.Select(f => new FolioDto(f.Id, f.Number, f.Name, f.Status, f.ReservationId, null, f.StayId, f.GuestId, f.CorporateAccountId, null, 0, 0, f.Balance, f.ClosedAt, Array.Empty<PostingDto>())).ToList();
    }

    // ================= folio operations =================

    private async Task<Result<FolioDto>> OnFolioAsync(Guid folioId, bool requireOpen, Func<Folio, DateOnly, Task<Error?>> work, CancellationToken ct)
    {
        var branch = await _scope.BranchIdAsync(ct);
        var folio = await FolioAsync(folioId, branch, ct);
        if (folio is null) return Error.NotFound("Folio");
        if (requireOpen && folio.Status != FolioStatus.Open) return Error.Conflict($"Folio {folio.Number} is closed.");
        var biz = (await BusinessDayAsync(branch, ct)).Date;
        if (await work(folio, biz) is { } err) return err;
        try { await _db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return Error.Conflict("The folio changed on another screen. Reload it and try again."); }
        return (await FolioDtoAsync(folioId, ct))!;
    }

    public Task<Result<FolioDto>> PostChargeAsync(Guid folioId, PostChargeRequest r, CancellationToken ct) => PostChargeAsync(folioId, r, null, null, ct);

    /// <summary>A charge raised by another department (minibar, laundry) and traceable to its source document.</summary>
    internal Task<Result<FolioDto>> PostChargeAsync(Guid folioId, PostChargeRequest r, string? sourceType, Guid? sourceId, CancellationToken ct) => OnFolioAsync(folioId, true, async (f, biz) =>
    {
        if (f.Postings.Any(p => p.Id == r.Id)) return null; // replay
        if (r.Kind is not (PostingKind.Extra or PostingKind.Fee)) return Error.Validation("Post extras or fees here; rooms are posted by the night audit.");
        if (string.IsNullOrWhiteSpace(r.Description)) return Error.Validation("Describe the charge.");
        if (r.Quantity <= 0 || r.UnitPrice <= 0) return Error.Validation("Quantity and price must be positive.");
        var amount = StayMath.R2(r.Quantity * r.UnitPrice);
        var t = TaxCalculator.Compute(amount, await _taxes.GetActiveAsync(CompanyId, ct), r.TaxInclusive);
        Post(f, biz, r.Kind, r.Description.Trim(), amount, r.TaxInclusive ? t.TotalTax : 0m, r.Quantity, reference: r.Reference, id: r.Id, sourceType: sourceType, sourceId: sourceId);
        if (!r.TaxInclusive && t.TotalTax > 0) Post(f, biz, PostingKind.Tax, $"Taxes on {r.Description.Trim()}", t.TotalTax, t.TotalTax, sourceType: "tax", sourceId: r.Id);
        return null;
    }, ct);

    public async Task<Result<FolioDto>> PaymentAsync(Guid folioId, FolioPaymentRequest r, CancellationToken ct)
    {
        Guid? claimed = null;
        var result = await OnFolioAsync(folioId, true, async (f, biz) =>
        {
            if (f.Postings.Any(p => p.Id == r.Id)) return null;
            if (r.Amount <= 0) return Error.Validation("The amount must be positive.");
            if (r.GatewayChargeId is not null && r.Method is not (DepositMethod.MobileMoney or DepositMethod.Card)) return Error.Validation("A gateway payment is mobile money or card.");
            if (r.GatewayChargeId is null && r.Method != DepositMethod.Cash && string.IsNullOrWhiteSpace(r.Reference)) return Error.Validation($"{r.Method} payments need the transaction reference.");
            if (r.GatewayChargeId is null && r.Method == DepositMethod.MobileMoney && !await ManualMoMoAllowedAsync(f.BranchId, ct))
                return Error.Forbidden("Mobile money is taken with the payment prompt here. Recording it by hand needs a supervisor (payments.manual_verify).");
            string? reference = r.Reference?.Trim(), note = r.Note;
            if (r.GatewayChargeId is { } chargeId)
            {
                var claim = await _gateway.ClaimAsync(CompanyId, chargeId, ChargePurposes.Folio, f.Id, StayMath.R2(r.Amount), r.Id, ct);
                if (!claim.IsSuccess) return claim.Error;
                claimed = chargeId; reference = claim.Value.Reference;
                note = string.IsNullOrWhiteSpace(note) ? $"Verified with {claim.Value.Provider}" : note;
            }
            else if (r.Method == DepositMethod.MobileMoney && string.IsNullOrWhiteSpace(note)) note = "Verified by hand";
            var posting = Post(f, biz, PostingKind.Payment, $"Payment · {Label(r.Method)}", -r.Amount, method: r.Method, reference: reference, id: r.Id, note: note);
            posting.GatewayChargeId = r.GatewayChargeId;
            return null;
        }, ct);
        if (!result.IsSuccess && claimed.HasValue) await _gateway.ReleaseAsync(CompanyId, claimed.Value, r.Id, ct);
        return result;
    }

    public Task<Result<FolioDto>> RefundAsync(Guid folioId, FolioPaymentRequest r, CancellationToken ct) => OnFolioAsync(folioId, false, async (f, biz) =>
    {
        if (f.Postings.Any(p => p.Id == r.Id)) return null;
        if (r.Amount <= 0) return Error.Validation("The amount must be positive.");
        if (r.Amount > -f.Balance + 0.004m) return Error.Validation($"Only a credit balance can be refunded ({Math.Max(0, -f.Balance):N2} available).");
        if (r.GatewayChargeId is null && r.Method != DepositMethod.Cash && string.IsNullOrWhiteSpace(r.Reference)) return Error.Validation("Non-cash refunds need the transaction reference.");
        if (string.IsNullOrWhiteSpace(r.Note)) return Error.Validation("A reason is required.");
        var reference = r.Reference?.Trim();
        if (r.GatewayChargeId is { } chargeId)
        {
            if (!f.Postings.Any(p => p.GatewayChargeId == chargeId && p.Kind == PostingKind.Payment)) return Error.Validation("That gateway payment was not made on this folio.");
            if (r.Method is not (DepositMethod.MobileMoney or DepositMethod.Card)) return Error.Validation("A gateway refund goes back as mobile money or card.");
            // Through the provider first; nothing is posted if the provider refuses.
            var sent = await _gateway.RefundAsync(CompanyId, chargeId, StayMath.R2(r.Amount), r.Note.Trim(), r.Id, _user.UserId, _user.Username ?? "Front desk", ct);
            if (!sent.IsSuccess) return sent.Error;
            reference = sent.Value.Reference ?? $"Gateway refund {sent.Value.Status.ToLowerInvariant()}";
        }
        var posting = Post(f, biz, PostingKind.Refund, $"Refund · {Label(r.Method)}", r.Amount, method: r.Method, reference: reference, id: r.Id, note: r.Note);
        posting.GatewayChargeId = r.GatewayChargeId;
        return null;
    }, ct);

    /// <summary>
    /// A payment the guest made from their stay page, recorded when the gateway confirms it (no staff involved). The charge id is the posting id,
    /// so the page's own check and the provider's callback can both arrive without paying twice.
    /// </summary>
    internal async Task<Result> AddGuestGatewayPaymentAsync(Guid companyId, Guid branchId, Guid folioId, Guid chargeId, CancellationToken ct)
    {
        _scope.ActFor(companyId, branchId);
        var folio = await FolioAsync(folioId, branchId, ct);
        if (folio is null) return Result.Failure(Error.NotFound("Folio"));
        if (folio.Postings.Any(p => p.Id == chargeId)) return Result.Success();
        var charge = await _gateway.GetAsync(companyId, chargeId, ct);
        if (charge is null) return Result.Failure(Error.NotFound("Gateway payment"));
        var claim = await _gateway.ClaimAsync(companyId, chargeId, ChargePurposes.GuestFolio, folio.Id, charge.Amount, chargeId, ct);
        if (!claim.IsSuccess) return Result.Failure(claim.Error);
        var biz = (await BusinessDayAsync(branchId, ct)).Date;
        var method = charge.Channel == "MobileMoney" ? DepositMethod.MobileMoney : DepositMethod.Card;
        var note = $"Paid by the guest from their stay page, verified with {claim.Value.Provider}" + (folio.Status == FolioStatus.Closed ? " — arrived after the folio closed: refund it or move it" : "");
        var posting = Post(folio, biz, PostingKind.Payment, $"Payment · {Label(method)}", -charge.Amount, method: method, reference: claim.Value.Reference, id: chargeId, note: note);
        posting.GatewayChargeId = chargeId;
        // Not released on failure: a collision here is the same charge applied at the same moment, and the claim lets the next attempt finish.
        await _db.SaveChangesAsync(ct);
        return Result.Success();
    }

    private async Task<bool> ManualMoMoAllowedAsync(Guid branchId, CancellationToken ct) =>
        _user.Has(Permissions.PaymentsManualVerify) || !string.Equals(await _settings.GetAsync(branchId, "payments.require_gateway_momo", ct), "true", StringComparison.OrdinalIgnoreCase)
        || !(await _gateway.InfoAsync(CompanyId, ct)).Enabled;

    public Task<Result<FolioDto>> ReverseAsync(Guid folioId, Guid postingId, ReversePostingRequest r, CancellationToken ct) => OnFolioAsync(folioId, true, (f, biz) =>
    {
        if (f.Postings.Any(p => p.Id == r.Id)) return Task.FromResult<Error?>(null);
        if (string.IsNullOrWhiteSpace(r.Reason)) return Task.FromResult<Error?>(Error.Validation("A reason is required."));
        var original = f.Postings.FirstOrDefault(p => p.Id == postingId);
        if (original is null) return Task.FromResult<Error?>(Error.NotFound("Posting"));
        if (original.ReversalOfId is not null) return Task.FromResult<Error?>(Error.Conflict("A reversal cannot be reversed; post the charge again instead."));
        if (f.Postings.Any(p => p.ReversalOfId == postingId)) return Task.FromResult<Error?>(Error.Conflict("This line was already reversed."));
        if (original.GatewayChargeId is not null)
            return Task.FromResult<Error?>(Error.Conflict("This payment was verified with the gateway: move it with a transfer, or refund it to the payer."));
        if (original.Kind is PostingKind.Transfer or PostingKind.CityLedger or PostingKind.Deposit)
            return Task.FromResult<Error?>(Error.Conflict("Transfers, deposits and company billing are corrected with a new transfer or on the invoice."));
        var p = Post(f, biz, PostingKind.Adjustment, $"Reversal: {original.Description}", -original.Amount, -original.TaxAmount, method: original.Method, reference: original.Reference, id: r.Id, note: r.Reason.Trim());
        p.ReversalOfId = original.Id;
        return Task.FromResult<Error?>(null);
    }, ct);

    public Task<Result<FolioDto>> AdjustAsync(Guid folioId, AdjustmentRequest r, CancellationToken ct) => OnFolioAsync(folioId, true, (f, biz) =>
    {
        if (f.Postings.Any(p => p.Id == r.Id)) return Task.FromResult<Error?>(null);
        if (r.Amount <= 0) return Task.FromResult<Error?>(Error.Validation("Enter the allowance as a positive amount; it is credited to the folio."));
        if (string.IsNullOrWhiteSpace(r.Reason)) return Task.FromResult<Error?>(Error.Validation("A reason is required."));
        Post(f, biz, PostingKind.Adjustment, $"Allowance: {r.Reason.Trim()}", -r.Amount, id: r.Id, note: r.Reason.Trim());
        return Task.FromResult<Error?>(null);
    }, ct);

    public async Task<Result<FolioDto>> TransferAsync(Guid folioId, TransferRequest r, CancellationToken ct)
    {
        var branch = await _scope.BranchIdAsync(ct);
        if (r.TargetFolioId == folioId) return Error.Validation("Choose another folio.");
        var target = await FolioAsync(r.TargetFolioId, branch, ct);
        if (target is null || target.Status != FolioStatus.Open) return Error.Validation("The target folio must be open.");
        return await OnFolioAsync(folioId, true, (f, biz) =>
        {
            if (f.Postings.Any(p => p.Id == r.Id)) return Task.FromResult<Error?>(null);
            if (r.Amount <= 0) return Task.FromResult<Error?>(Error.Validation("The amount must be positive."));
            if (string.IsNullOrWhiteSpace(r.Reason)) return Task.FromResult<Error?>(Error.Validation("A reason is required."));
            var o = Post(f, biz, PostingKind.Transfer, $"Transferred to {target.Number} ({target.Name})", -r.Amount, id: r.Id, note: r.Reason.Trim());
            o.TransferFolioId = target.Id;
            var i = Post(target, biz, PostingKind.Transfer, $"Transferred from {f.Number} ({f.Name})", r.Amount, note: r.Reason.Trim(), sourceType: "transfer", sourceId: r.Id);
            i.TransferFolioId = f.Id;
            return Task.FromResult<Error?>(null);
        }, ct);
    }

    public async Task<Result<StayDto>> SetChargesAsync(Guid stayId, bool allow, CancellationToken ct)
    {
        var branch = await _scope.BranchIdAsync(ct);
        var stay = await _db.Stays.FirstOrDefaultAsync(s => s.Id == stayId && s.BranchId == branch, ct);
        if (stay is null) return Error.NotFound("Stay");
        stay.AllowCharges = allow;
        await _db.SaveChangesAsync(ct);
        return (await StaysAsync(null, ct, new[] { stayId })).First();
    }

    // ================= room move, dates =================

    public async Task<Result<StayDto>> MoveAsync(Guid stayId, MoveRoomRequest req, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.Reason)) return Error.Validation("A reason is required.");
        var branch = await _scope.BranchIdAsync(ct);
        var policy = await _res.PolicyAsync(branch, ct);
        return await _res.LockedAsync<StayDto>(branch, async () =>
        {
            var stay = await _db.Stays.FirstOrDefaultAsync(s => s.Id == stayId && s.BranchId == branch, ct);
            if (stay is null || stay.Status != StayStatus.InHouse) return Error.Conflict("Only in-house guests can move.");
            if (stay.RoomId == req.RoomId) return Error.Validation("The guest is already in that room.");
            var line = await _db.ReservationRooms.FirstAsync(x => x.Id == stay.ReservationRoomId, ct);
            var target = await _db.Rooms.FirstOrDefaultAsync(x => x.Id == req.RoomId && x.BranchId == branch && x.IsActive, ct);
            if (target is null) return Error.Validation("Choose an active room.");
            if (target.IsOccupied) return Error.Conflict($"Room {target.Number} is occupied.");
            if (target.Housekeeping == HousekeepingStatus.Dirty) return Error.Conflict($"Room {target.Number} is dirty.");
            if (await _res.CheckRoomAsync(branch, target.Id, target.RoomTypeId, Today, stay.Departure, line.Id, ct) is { } err) return err;
            if (target.RoomTypeId != line.RoomTypeId)
            {
                var shortage = await _res.ShortagesAsync(branch, new[] { new ReservationService.Line(target.RoomTypeId, line.RatePlanId, Today, stay.Departure, line.Adults, line.Children) }, stay.ReservationId, ct);
                if (shortage.Count > 0 && !policy.AllowOverbooking) return Error.Conflict($"No {shortage[0].RoomTypeName} room is free for the rest of the stay.");
                line.RoomTypeId = target.RoomTypeId;
                stay.Raise(new InventoryChanged(CompanyId, branch, Today, stay.Departure));
            }
            var from = await _db.Rooms.FirstAsync(x => x.Id == stay.RoomId, ct);
            from.IsOccupied = false; from.Housekeeping = HousekeepingStatus.Dirty;
            if (await SettingAsync(branch, "housekeeping.auto_tasks", true, ct)) await HousekeepingService.EnsureTaskAsync(_db, CompanyId, from, Today, HkTaskKind.Departure, ct);
            target.IsOccupied = true;
            _db.RoomMoves.Add(new RoomMove { StayId = stay.Id, FromRoomId = from.Id, ToRoomId = target.Id, Reason = req.Reason.Trim(), MovedAt = _clock.UtcNow, MovedBy = _user.UserId });
            stay.Raise(new StayRoomReleased(CompanyId, branch, stay.Id, from.Id, from.Number, stay.GuestName, "room move"));
            stay.RoomId = target.Id; line.RoomId = target.Id;
            var folio = await _db.Folios.FirstAsync(f => f.Id == stay.FolioId, ct);
            folio.Name = $"{stay.GuestName} · Room {target.Number}";
            await _db.SaveChangesAsync(ct);
            return Result.Success((await StaysAsync(null, ct, new[] { stayId })).First());
        }, ct);
    }

    public async Task<Result<StayDto>> ChangeDepartureAsync(Guid stayId, ChangeDepartureRequest req, CancellationToken ct)
    {
        var branch = await _scope.BranchIdAsync(ct);
        var policy = await _res.PolicyAsync(branch, ct);
        return await _res.LockedAsync<StayDto>(branch, async () =>
        {
            var stay = await _db.Stays.FirstOrDefaultAsync(s => s.Id == stayId && s.BranchId == branch, ct);
            if (stay is null || stay.Status != StayStatus.InHouse) return Error.Conflict("Only in-house stays can change dates.");
            if (req.Departure <= Today || req.Departure <= stay.Arrival) return Error.Validation("The new departure must be after today.");
            var res = await _res.LoadAsync(stay.ReservationId, tracking: true, ct);
            var line = res!.Rooms.First(x => x.Id == stay.ReservationRoomId);
            var old = line.Departure;
            if (req.Departure == old) return Result.Success((await StaysAsync(null, ct, new[] { stayId })).First());
            if (req.Departure > old)
            {
                var priced = await _res.PriceAsync(new[] { new ReservationService.Line(line.RoomTypeId, line.RatePlanId, line.Arrival, req.Departure, line.Adults, line.Children) }, res.CorporateAccountId, policy, ct);
                if (priced.IsFailure) return priced.Error;
                var shortage = await _res.ShortagesAsync(branch, new[] { new ReservationService.Line(line.RoomTypeId, line.RatePlanId, old, req.Departure, line.Adults, line.Children) }, res.Id, ct);
                if (shortage.Count > 0 && !policy.AllowOverbooking) return Error.Conflict($"No {shortage[0].RoomTypeName} room is free on {shortage[0].Date:ddd d MMM}.");
                if (await _res.CheckRoomAsync(branch, stay.RoomId, line.RoomTypeId, old, req.Departure, line.Id, ct) is { } err)
                    return Error.Conflict($"{err.Message} Move the guest to another room to extend.");
                foreach (var (date, rate) in priced.Value[0].Nights.Where(n => n.Date >= old))
                {
                    var n = new ReservationNight { ReservationRoom = line, ReservationRoomId = line.Id, Date = date, Rate = rate };
                    line.Nights.Add(n); _db.ReservationNights.Add(n);
                }
            }
            else
            {
                var posted = await _db.FolioPostings.AnyAsync(p => p.SourceType == "room" && p.SourceId == line.Id && p.SourceDate >= req.Departure, ct);
                if (posted) return Error.Conflict("Nights after the new departure were already charged; reverse them on the folio first.");
                foreach (var n in line.Nights.Where(n => n.Date >= req.Departure).ToList()) { line.Nights.Remove(n); _db.ReservationNights.Remove(n); }
            }
            line.Departure = req.Departure; stay.Departure = req.Departure;
            line.Total = StayMath.R2(line.Nights.Sum(n => n.Rate));
            ReservationService.Recalculate(res); res.Version++;
            res.Raise(new InventoryChanged(res.CompanyId, res.BranchId, old < req.Departure ? old : req.Departure, old < req.Departure ? req.Departure : old));
            ReservationService.Changed(res, inventory: false);
            await _db.SaveChangesAsync(ct);
            return Result.Success((await StaysAsync(null, ct, new[] { stayId })).First());
        }, ct);
    }

    // ================= check-out =================

    public async Task<Result<StayDto>> CheckOutAsync(Guid stayId, CheckOutRequest req, CancellationToken ct)
    {
        var branch = await _scope.BranchIdAsync(ct);
        return await _res.LockedAsync<StayDto>(branch, async () =>
        {
            var stay = await _db.Stays.FirstOrDefaultAsync(s => s.Id == stayId && s.BranchId == branch, ct);
            if (stay is null) return Error.NotFound("Stay");
            if (stay.Status == StayStatus.CheckedOut) return Result.Success((await StaysAsync(null, ct, new[] { stayId })).First());
            var biz = (await BusinessDayAsync(branch, ct)).Date;
            var res = await _res.LoadAsync(stay.ReservationId, tracking: true, ct);
            var line = res!.Rooms.First(x => x.Id == stay.ReservationRoomId);
            var folio = (await FolioAsync(stay.FolioId, branch, ct))!;
            var room = await _db.Rooms.FirstAsync(x => x.Id == stay.RoomId, ct);

            // Charge every night up to today (at least one night); a guest staying past the booked departure pays the last rate.
            var end = Today > stay.Arrival ? Today : stay.Arrival.AddDays(1);
            // Never drop a night the audit has already charged.
            var lastPosted = folio.Postings.Where(p => p.SourceType == "room" && p.SourceId == line.Id && p.SourceDate != null).Select(p => p.SourceDate!.Value).DefaultIfEmpty(DateOnly.MinValue).Max();
            if (lastPosted != DateOnly.MinValue && lastPosted.AddDays(1) > end) end = lastPosted.AddDays(1);
            ExtendAtLastRate(line, end);
            await PostNightsAsync(folio, line, room.Number, end, biz, ct);
            // Early departure: drop the nights not stayed.
            foreach (var n in line.Nights.Where(n => n.Date >= end).ToList()) { line.Nights.Remove(n); _db.ReservationNights.Remove(n); }
            line.Departure = end; stay.Departure = end;
            line.Total = StayMath.R2(line.Nights.Sum(n => n.Rate));

            if (folio.Balance > 0.004m)
            {
                if (!req.BillToCompany) return Error.Conflict($"GH₵{folio.Balance:N2} is still due. Take payment or bill it to the company.");
                var corpId = folio.CorporateAccountId ?? res.CorporateAccountId;
                if (corpId is null) return Error.Validation("This guest has no company account to bill.");
                var corp = await _db.CorporateAccounts.FirstAsync(c => c.Id == corpId, ct);
                if (!corp.IsActive) return Error.Conflict($"{corp.Name}'s account is not active.");
                var outstanding = await _db.CorporateInvoices.Where(i => i.CorporateAccountId == corp.Id && (i.Status == InvoiceStatus.Open || i.Status == InvoiceStatus.PartPaid))
                    .SumAsync(i => (decimal?)(i.Total - i.AmountPaid), ct) ?? 0m;
                if (outstanding + folio.Balance > corp.CreditLimit + 0.004m && !_user.Has(Permissions.FolioAdjust))
                    return Error.Forbidden($"{corp.Name} would exceed its credit limit of GH₵{corp.CreditLimit:N2} (GH₵{outstanding:N2} outstanding). A supervisor must approve.");
                var invoice = new CorporateInvoice
                {
                    CompanyId = CompanyId, BranchId = branch, Number = await _numbers.NextAsync(branch, "INV", "INV", ct), CorporateAccountId = corp.Id,
                    IssueDate = Today, DueDate = Today.AddDays(corp.PaymentTermsDays), Total = folio.Balance, Notes = req.Note
                };
                invoice.Lines.Add(new CorporateInvoiceLine { Invoice = invoice, InvoiceId = invoice.Id, FolioId = folio.Id,
                    Description = $"{folio.Number} · {stay.GuestName} · Room {room.Number} · {stay.Arrival:d MMM} – {stay.Departure:d MMM yyyy} · booking {res.Number}", Amount = folio.Balance });
                _db.CorporateInvoices.Add(invoice);
                Post(folio, biz, PostingKind.CityLedger, $"Billed to {corp.Name} · invoice {invoice.Number}", -folio.Balance, sourceType: "invoice", sourceId: invoice.Id);
            }
            if (folio.Balance < -0.004m) return Error.Conflict($"The folio is GH₵{-folio.Balance:N2} in credit. Refund it before check-out.");

            folio.Status = FolioStatus.Closed; folio.ClosedAt = _clock.UtcNow;
            stay.Status = StayStatus.CheckedOut; stay.CheckedOutAt = _clock.UtcNow; stay.CheckedOutBy = _user.UserId;
            // CRM: the stay counts as a visit with what the guest was charged (rooms, extras, outlet bills, fees; taxes excluded) — Sprint 4.1.
            var spent = StayMath.R2(folio.Postings.Where(p => p.Kind is PostingKind.Room or PostingKind.Extra or PostingKind.Pos or PostingKind.Fee or PostingKind.Adjustment).Sum(p => p.Amount));
            stay.Raise(new Osampim.Modules.Crm.Contracts.CustomerActivity(CompanyId, branch, stay.GuestId, Osampim.Modules.Crm.Contracts.ActivityChannels.Stay, stay.Id, null, res.Number,
                $"Stay in room {room.Number}, {stay.Arrival:d MMM} – {stay.Departure:d MMM yyyy}", spent, _clock.UtcNow));
            room.IsOccupied = false; room.Housekeeping = HousekeepingStatus.Dirty; room.DoNotDisturb = false; room.DndSince = null;
            stay.Raise(new StayRoomReleased(CompanyId, branch, stay.Id, room.Id, room.Number, stay.GuestName, "check-out"));
            if (await SettingAsync(branch, "housekeeping.auto_tasks", true, ct)) await HousekeepingService.EnsureTaskAsync(_db, CompanyId, room, Today, HkTaskKind.Departure, ct);
            var stays = await _db.Stays.Where(s => s.ReservationId == res.Id).ToListAsync(ct);
            var open = res.Rooms.Where(r => !r.IsCancelled).Any(r => stays.All(s => s.ReservationRoomId != r.Id) || stays.Any(s => s.ReservationRoomId == r.Id && s.Status == StayStatus.InHouse));
            if (!open) res.Status = ReservationStatus.CheckedOut;
            var bookedDeparture = res.Departure;
            ReservationService.Recalculate(res); res.Version++;
            // An early departure frees the room for the nights not stayed.
            if (end < bookedDeparture) res.Raise(new InventoryChanged(res.CompanyId, res.BranchId, end, bookedDeparture));
            ReservationService.Changed(res, inventory: false);
            await _db.SaveChangesAsync(ct);
            return Result.Success((await StaysAsync(null, ct, new[] { stayId })).First());
        }, ct);
    }

    /// <summary>Adds overstay nights (booked departure → end) at the last booked rate.</summary>
    internal void ExtendAtLastRate(ReservationRoom line, DateOnly end)
    {
        if (end <= line.Departure || line.Nights.Count == 0) return;
        foreach (var (d, rate) in AuditMath.Overstay(line.Departure, end, line.Nights.OrderBy(n => n.Date).Last().Rate))
        {
            if (line.Nights.Any(n => n.Date == d)) continue;
            var n = new ReservationNight { ReservationRoom = line, ReservationRoomId = line.Id, Date = d, Rate = rate };
            line.Nights.Add(n); _db.ReservationNights.Add(n);
        }
        line.Departure = end;
        line.Total = StayMath.R2(line.Nights.Sum(x => x.Rate));
    }

    internal static string Label(DepositMethod m) => m switch { DepositMethod.MobileMoney => "Mobile money", DepositMethod.BankTransfer => "Bank transfer", _ => m.ToString() };
}
