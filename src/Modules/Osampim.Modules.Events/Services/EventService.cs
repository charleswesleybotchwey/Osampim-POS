using Microsoft.EntityFrameworkCore;
using Osampim.Modules.Accounting.Contracts;
using Osampim.Modules.Events.Domain;
using Osampim.Modules.Events.Dtos;
using Osampim.Modules.Events.Persistence;
using Osampim.Modules.Organisation.Contracts;
using Osampim.Modules.Payments.Contracts;
using Osampim.Shared.Results;
using Osampim.Shared.Security;

namespace Osampim.Modules.Events.Services;

/// <summary>Event bookings: enquiry → quotation → confirmation (deposit) → final invoice, with venue clashes, payments, expenses and profitability.</summary>
public sealed class EventService
{
    private readonly EventsDbContext _db;
    private readonly EventsContext _ctx;

    private readonly Osampim.Modules.FrontDesk.Contracts.IGuestDirectory _guests;
    private readonly IGatewayCharges _gateway;
    private readonly ISettingsReader _settings;
    public EventService(EventsDbContext db, EventsContext ctx, Osampim.Modules.FrontDesk.Contracts.IGuestDirectory guests, IGatewayCharges gateway, ISettingsReader settings)
    {
        _db = db; _ctx = ctx; _guests = guests; _gateway = gateway; _settings = settings;
    }

    private static readonly EventStatus[] Holding = { EventStatus.Quoted, EventStatus.Confirmed, EventStatus.Invoiced };
    private IQueryable<Event> Full => _db.Events.Include(e => e.Venues).Include(e => e.Lines).Include(e => e.Staff).Include(e => e.Instalments);

    // ================= reading =================

    public async Task<IReadOnlyList<EventSummaryDto>> ListAsync(EventStatus? status, DateOnly? from, DateOnly? to, string? search, CancellationToken ct)
    {
        var branch = await _ctx.BranchAsync(ct);
        var q = Full.AsNoTracking().Where(e => e.CompanyId == _ctx.CompanyId && e.BranchId == branch);
        if (status is not null) q = q.Where(e => e.Status == status);
        if (from is not null) { var f = new DateTimeOffset(from.Value.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero); q = q.Where(e => e.EndAt >= f); }
        if (to is not null) { var t = new DateTimeOffset(to.Value.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero); q = q.Where(e => e.StartAt < t); }
        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = $"%{search.Trim()}%";
            q = q.Where(e => EF.Functions.ILike(e.Title, s) || EF.Functions.ILike(e.Number, s) || EF.Functions.ILike(e.ClientName, s) || (e.ClientCompany != null && EF.Functions.ILike(e.ClientCompany, s)));
        }
        return await SummariesAsync(await q.OrderBy(e => e.StartAt).Take(500).ToListAsync(ct), ct);
    }

    private async Task<List<EventSummaryDto>> SummariesAsync(IReadOnlyList<Event> list, CancellationToken ct)
    {
        var venues = await _db.Venues.AsNoTracking().Where(v => v.CompanyId == _ctx.CompanyId).ToDictionaryAsync(v => v.Id, v => v.Name, ct);
        var pct = await _ctx.DepositPercentAsync(ct);
        var balanceDays = await _ctx.IntSettingAsync("events.balance_due_days", 7, ct);
        return list.Select(e => Summary(e, venues, pct, balanceDays)).ToList();
    }

    private EventSummaryDto Summary(Event e, IReadOnlyDictionary<Guid, string> venues, decimal pct, int balanceDays)
    {
        var deposit = EventsMath.Deposit(e.Total, pct);
        var open = e.Status is EventStatus.Quoted or EventStatus.Confirmed or EventStatus.Invoiced;
        return new EventSummaryDto(e.Id, e.Number, e.Title, e.Kind, e.Status, e.ClientName, e.ClientCompany, e.Guests, e.StartAt, e.EndAt,
            e.Venues.OrderBy(v => v.StartAt).Select(v => venues.GetValueOrDefault(v.VenueId) ?? "?").Distinct().ToList(), e.Total, e.Paid,
            e.Status == EventStatus.Cancelled ? 0 : EventsMath.R2(e.Total - e.Paid), deposit, e.Paid >= deposit,
            open ? EventsMath.OverdueAmount(Plan(e, pct, balanceDays).Select(p => (p.Due, p.Amount)), e.Paid, _ctx.Today) : 0, e.InvoiceNumber);
    }

    private IReadOnlyList<(string Label, DateOnly Due, decimal Amount)> Plan(Event e, decimal pct, int balanceDays) =>
        e.Instalments.Count > 0 ? e.Instalments.OrderBy(i => i.DueDate).Select(i => (i.Label, i.DueDate, i.Amount)).ToList()
            : EventsMath.Plan(e.Total, pct, e.QuotedAt is { } q ? _ctx.DateOf(q) : _ctx.Today, _ctx.DateOf(e.StartAt), balanceDays);

    public async Task<Result<EventDto>> GetAsync(Guid id, CancellationToken ct)
    {
        var e = await Full.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == _ctx.CompanyId, ct);
        if (e is null) return Error.NotFound("Event");
        var venues = await _db.Venues.AsNoTracking().Where(v => v.CompanyId == _ctx.CompanyId).ToDictionaryAsync(v => v.Id, v => v.Name, ct);
        var pct = await _ctx.DepositPercentAsync(ct);
        var balanceDays = await _ctx.IntSettingAsync("events.balance_due_days", 7, ct);
        var payments = await _db.Payments.AsNoTracking().Where(p => p.EventId == id).OrderBy(p => p.Date).ThenBy(p => p.RecordedAt).ToListAsync(ct);
        var expenses = await _db.Expenses.AsNoTracking().Where(x => x.EventId == id).OrderBy(x => x.Date).ToListAsync(ct);
        var totals = EventsMath.Totals(e.Lines.Select(l => l.Amount), e.Discount, await _ctx.TaxesAsync(ct), e.PricesIncludeTax);
        // instalments: paid amounts are applied oldest first
        var left = e.Paid; var today = _ctx.Today;
        var plan = Plan(e, pct, balanceDays).Select((p, i) =>
        {
            var towards = Math.Min(Math.Max(left, 0), p.Amount); left -= towards;
            return new InstalmentDto(e.Instalments.OrderBy(x => x.DueDate).ElementAtOrDefault(i)?.Id ?? Guid.Empty, p.Label, p.Due, p.Amount, towards, p.Due < today && towards < p.Amount && e.Status != EventStatus.Cancelled);
        }).ToList();
        var revenue = e.Status == EventStatus.Cancelled ? e.CancellationFee : totals.Net;
        var exp = expenses.Sum(x => x.Amount); var staff = e.Staff.Sum(s => s.Cost);
        var profit = revenue - exp - staff;
        var byCat = e.Lines.GroupBy(l => l.Category).Select(g => g.Key).Union(expenses.Select(x => x.Category)).Distinct()
            .Select(c => new CategoryProfit(c, e.Lines.Where(l => l.Category == c).Sum(l => l.Amount), expenses.Where(x => x.Category == c).Sum(x => x.Amount) + (c == LineCategory.Staff ? staff : 0)))
            .OrderBy(c => c.Category).ToList();
        return new EventDto(Summary(e, venues, pct, balanceDays), e.ClientPhone, e.ClientEmail, e.ClientTin, e.FinalGuests, e.PackageId, e.Notes, e.PricesIncludeTax, e.Subtotal, e.Discount, totals.Net,
            totals.Taxes.Select(t => new TaxLineDto(t.Code, t.Name, t.Rate, t.Amount)).ToList(), e.TaxTotal, e.QuoteValidUntil, e.QuotedAt, e.ConfirmedAt, e.InvoicedAt, e.CancelledReason,
            e.CancellationFee, e.CreatedByName,
            e.Venues.OrderBy(v => v.StartAt).Select(v => new EventVenueDto(v.Id, v.VenueId, venues.GetValueOrDefault(v.VenueId) ?? "?", v.StartAt, v.EndAt, v.Layout)).ToList(),
            e.Lines.OrderBy(l => l.SortOrder).Select(l => new EventLineDto(l.Id, l.Category, l.Description, l.Qty, l.UnitPrice, l.PerGuest, l.Amount)).ToList(),
            e.Staff.Select(s => new EventStaffDto(s.Id, s.Name, s.Role, s.UserId, s.Hours, s.Cost)).ToList(), plan,
            payments.Select(p => new PaymentDto(p.Id, p.Number, p.Date, p.Amount, p.AccountId, p.Reference, p.Kind, p.RecordedByName, p.GatewayChargeId)).ToList(),
            expenses.Select(x => new ExpenseDto(x.Id, x.Date, x.Category, x.Description, x.Amount, x.JournalId is not null, x.RecordedByName)).ToList(),
            new ProfitDto(revenue, exp, staff, profit, revenue == 0 ? null : Math.Round(profit / revenue * 100m, 1), e.Guests == 0 ? 0 : EventsMath.R2(revenue / (e.FinalGuests ?? e.Guests)), byCat), e.GuestId);
    }

    // ================= availability =================

    /// <summary>The first booking (in a quoted, confirmed or invoiced event) that clashes with a slot, or null.</summary>
    private async Task<string?> ClashAsync(Guid venueId, DateTimeOffset start, DateTimeOffset end, Guid? exceptEvent, CancellationToken ct)
    {
        var venue = await _db.Venues.AsNoTracking().FirstAsync(v => v.Id == venueId, ct);
        var buffer = venue.BufferMinutes;
        var from = start.AddMinutes(-buffer - 24 * 60); var to = end.AddMinutes(buffer + 24 * 60);
        var others = await _db.EventVenues.AsNoTracking().Where(x => x.VenueId == venueId && x.EventId != (exceptEvent ?? Guid.Empty) && x.StartAt < to && x.EndAt > from)
            .Join(_db.Events.AsNoTracking().Where(e => Holding.Contains(e.Status)), x => x.EventId, e => e.Id, (x, e) => new { x.StartAt, x.EndAt, e.Number, e.Title }).ToListAsync(ct);
        var hit = others.FirstOrDefault(o => EventsMath.Clash(start, end, o.StartAt, o.EndAt, buffer));
        return hit is null ? null : $"{venue.Name} is booked for {hit.Number} {hit.Title} ({hit.StartAt:d MMM HH:mm}–{hit.EndAt:HH:mm})";
    }

    public async Task<IReadOnlyList<AvailabilityDto>> AvailabilityAsync(DateTimeOffset start, DateTimeOffset end, Guid? exceptEvent, CancellationToken ct)
    {
        var branch = await _ctx.BranchAsync(ct);
        var venues = await _db.Venues.AsNoTracking().Where(v => v.BranchId == branch && v.IsActive).OrderBy(v => v.Name).ToListAsync(ct);
        var list = new List<AvailabilityDto>();
        foreach (var v in venues)
        {
            var clash = end > start ? await ClashAsync(v.Id, start, end, exceptEvent, ct) : null;
            list.Add(new AvailabilityDto(v.Id, v.Name, clash is null, clash, EventsMath.VenueCharge((end - start).TotalHours, v.HourlyRate, v.HalfDayRate, v.FullDayRate), v.CapacitySeated, v.CapacityStanding));
        }
        return list;
    }

    public async Task<IReadOnlyList<CalendarEntryDto>> CalendarAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        var branch = await _ctx.BranchAsync(ct);
        var f = new DateTimeOffset(from.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero); var t = new DateTimeOffset(to.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        var venues = await _db.Venues.AsNoTracking().Where(v => v.BranchId == branch).ToDictionaryAsync(v => v.Id, v => v.Name, ct);
        return await _db.EventVenues.AsNoTracking().Where(x => x.StartAt < t && x.EndAt > f)
            .Join(_db.Events.AsNoTracking().Where(e => e.BranchId == branch && e.Status != EventStatus.Cancelled), x => x.EventId, e => e.Id,
                (x, e) => new { e.Id, e.Number, e.Title, e.Status, x.VenueId, x.StartAt, x.EndAt, e.Guests, e.ClientName })
            .OrderBy(x => x.StartAt).ToListAsync(ct)
            .ContinueWith(r => (IReadOnlyList<CalendarEntryDto>)r.Result.Select(x => new CalendarEntryDto(x.Id, x.Number, x.Title, x.Status, x.VenueId, venues.GetValueOrDefault(x.VenueId) ?? "?",
                x.StartAt, x.EndAt, x.Guests, x.ClientName)).ToList(), ct);
    }

    // ================= saving =================

    public async Task<Result<EventDto>> SaveAsync(SaveEventRequest r, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(r.Title) || string.IsNullOrWhiteSpace(r.ClientName)) return Error.Validation("Enter the event title and the client's name.");
        if (r.Guests <= 0) return Error.Validation("Enter the number of guests.");
        if (r.EndAt <= r.StartAt) return Error.Validation("The event ends before it starts.");
        if (r.Discount < 0) return Error.Validation("The discount cannot be negative.");
        if (r.GuestId is { } gid && !(await _guests.GetAsync(_ctx.CompanyId, new[] { gid }, ct)).ContainsKey(gid)) return Error.Validation("The guest profile was not found.");
        var branch = await _ctx.BranchAsync(ct);
        var e = await Full.FirstOrDefaultAsync(x => x.Id == r.Id && x.CompanyId == _ctx.CompanyId, ct);
        if (e is not null && e.Status is EventStatus.Invoiced or EventStatus.Cancelled) return Error.Conflict($"{e.Number} is {e.Status.ToString().ToLowerInvariant()}.");
        if (e is null && r.StartAt < _ctx.Now.AddDays(-1)) return Error.Validation("The event date has passed.");
        // venues: active, big enough, inside the event, not clashing with held bookings
        var venues = await _db.Venues.AsNoTracking().Where(v => v.BranchId == branch).ToDictionaryAsync(v => v.Id, ct);
        foreach (var b in r.Venues ?? Array.Empty<VenueBookingRequest>())
        {
            if (!venues.TryGetValue(b.VenueId, out var v) || !v.IsActive) return Error.Validation("A venue was not found.");
            if (b.EndAt <= b.StartAt) return Error.Validation($"The {v.Name} booking ends before it starts.");
            var cap = Math.Max(v.CapacitySeated, v.CapacityStanding);
            if (cap > 0 && r.Guests > cap) return Error.Validation($"{v.Name} holds up to {cap} guests.");
            // enquiries do not hold venues; once quoted, the booking must stay clear of other held bookings
            if (e is not null && e.Status != EventStatus.Enquiry && await ClashAsync(b.VenueId, b.StartAt, b.EndAt, r.Id, ct) is { } clash) return Error.Conflict(clash);
        }
        if ((r.Venues ?? Array.Empty<VenueBookingRequest>()).GroupBy(b => b.VenueId).Any(g => g.Count() > 1 && g.OrderBy(x => x.StartAt).Zip(g.OrderBy(x => x.StartAt).Skip(1)).Any(p => p.First.EndAt > p.Second.StartAt)))
            return Error.Validation("The same venue is booked twice at once.");
        Domain.Package? package = null;
        if (r.PackageId is { } pid && (package = await _db.Packages.AsNoTracking().Include(p => p.Items).FirstOrDefaultAsync(p => p.Id == pid && p.CompanyId == _ctx.CompanyId, ct)) is null)
            return Error.Validation("The package was not found.");
        if (package is not null && package.MinimumGuests > 0 && r.Guests < package.MinimumGuests) return Error.Validation($"{package.Name} is for at least {package.MinimumGuests} guests.");
        var lineRequests = r.Lines ?? package?.Items.OrderBy(i => i.SortOrder).Select(i => new LineRequest(i.Category, i.Description, i.Qty, i.UnitPrice, i.PerGuest)).ToList() ?? new List<LineRequest>();
        if (lineRequests.Any(l => string.IsNullOrWhiteSpace(l.Description) || l.Qty < 0 || l.UnitPrice < 0)) return Error.Validation("Every line needs a description, a quantity and a price.");
        if ((r.Staff ?? Array.Empty<StaffRequest>()).Any(s => string.IsNullOrWhiteSpace(s.Name) || s.Cost < 0 || s.Hours < 0)) return Error.Validation("Every staff entry needs a name; hours and cost cannot be negative.");

        if (e is null)
        {
            e = new Event(r.Id) { CompanyId = _ctx.CompanyId, BranchId = branch, Number = await _ctx.Numbers.NextAsync(branch, "EVT", "EV", ct), PricesIncludeTax = await _ctx.PricesIncludeTaxAsync(ct),
                CreatedByName = await _ctx.UserNameAsync(ct) };
            _db.Events.Add(e);
        }
        else
        {
            _db.EventVenues.RemoveRange(e.Venues); e.Venues.Clear();
            _db.EventLines.RemoveRange(e.Lines); e.Lines.Clear();
            _db.EventStaff.RemoveRange(e.Staff); e.Staff.Clear();
            _db.Instalments.RemoveRange(e.Instalments); e.Instalments.Clear();
        }
        e.Title = r.Title.Trim(); e.Kind = r.Kind; e.ClientName = r.ClientName.Trim(); e.ClientPhone = r.ClientPhone?.Trim(); e.ClientEmail = r.ClientEmail?.Trim(); e.ClientCompany = r.ClientCompany?.Trim();
        e.ClientTin = r.ClientTin?.Trim(); e.Guests = r.Guests; e.StartAt = r.StartAt; e.EndAt = r.EndAt; e.Notes = r.Notes?.Trim(); e.PackageId = r.PackageId; e.Discount = EventsMath.R2(r.Discount); e.GuestId = r.GuestId;
        foreach (var b in r.Venues ?? Array.Empty<VenueBookingRequest>())
        {
            var ev = new EventVenue { EventId = e.Id, Event = e, VenueId = b.VenueId, StartAt = b.StartAt, EndAt = b.EndAt, Layout = b.Layout?.Trim() };
            e.Venues.Add(ev); _db.EventVenues.Add(ev);
        }
        var i = 0;
        foreach (var l in lineRequests)
        {
            var priced = EventsMath.Price(l.Qty, l.UnitPrice, l.PerGuest, e.Guests);
            var line = new EventLine { EventId = e.Id, Event = e, Category = l.Category, Description = l.Description.Trim(), Qty = l.PerGuest ? (l.Qty <= 0 ? 1 : l.Qty) : l.Qty, UnitPrice = l.UnitPrice,
                PerGuest = l.PerGuest, Amount = priced.Amount, SortOrder = i++ };
            e.Lines.Add(line); _db.EventLines.Add(line);
        }
        foreach (var s in r.Staff ?? Array.Empty<StaffRequest>())
        {
            var st = new EventStaff { EventId = e.Id, Event = e, Name = s.Name.Trim(), Role = string.IsNullOrWhiteSpace(s.Role) ? "Staff" : s.Role.Trim(), UserId = s.UserId, Hours = s.Hours, Cost = EventsMath.R2(s.Cost) };
            e.Staff.Add(st); _db.EventStaff.Add(st);
        }
        await RecalcAsync(e, ct);
        if (r.Instalments is { Count: > 0 } plan)
        {
            if (plan.Any(p => p.Amount <= 0 || string.IsNullOrWhiteSpace(p.Label))) return Error.Validation("Every instalment needs a label and an amount.");
            if (Math.Abs(plan.Sum(p => p.Amount) - e.Total) > 0.01m) return Error.Validation($"The instalments add up to {plan.Sum(p => p.Amount):N2}; the event total is {e.Total:N2}.");
            foreach (var p in plan.OrderBy(p => p.DueDate))
            {
                var ins = new EventInstalment { EventId = e.Id, Event = e, Label = p.Label.Trim(), DueDate = p.DueDate, Amount = EventsMath.R2(p.Amount) };
                e.Instalments.Add(ins); _db.Instalments.Add(ins);
            }
        }
        await _db.SaveChangesAsync(ct);
        return await GetAsync(e.Id, ct);
    }

    private async Task RecalcAsync(Event e, CancellationToken ct)
    {
        var t = EventsMath.Totals(e.Lines.Select(l => l.Amount), e.Discount, await _ctx.TaxesAsync(ct), e.PricesIncludeTax);
        e.Subtotal = t.Subtotal; e.Discount = t.Discount; e.TaxTotal = t.TaxTotal; e.Total = t.Total;
    }

    // ================= workflow =================

    private async Task<Event?> LoadAsync(Guid id, CancellationToken ct) => await Full.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == _ctx.CompanyId, ct);

    private async Task<string?> AnyClashAsync(Event e, CancellationToken ct)
    {
        foreach (var v in e.Venues) if (await ClashAsync(v.VenueId, v.StartAt, v.EndAt, e.Id, ct) is { } c) return c;
        return null;
    }

    /// <summary>Issues (or re-issues) the quotation: the venues are held from now on.</summary>
    public async Task<Result<EventDto>> QuoteAsync(Guid id, CancellationToken ct)
    {
        var e = await LoadAsync(id, ct);
        if (e is null) return Error.NotFound("Event");
        if (e.Status is not (EventStatus.Enquiry or EventStatus.Quoted)) return Error.Conflict($"{e.Number} is {e.Status.ToString().ToLowerInvariant()}.");
        if (e.Total <= 0) return Error.Validation("Add the priced items before quoting.");
        if (await AnyClashAsync(e, ct) is { } clash) return Error.Conflict(clash);
        e.Status = EventStatus.Quoted; e.QuotedAt = _ctx.Now; e.QuoteValidUntil = _ctx.Today.AddDays(await _ctx.IntSettingAsync("events.quote_valid_days", 14, ct));
        await _db.SaveChangesAsync(ct);
        return await GetAsync(id, ct);
    }

    /// <summary>Confirms the booking (the contract) once the deposit is paid; a settlement officer may waive the deposit with a reason.</summary>
    public async Task<Result<EventDto>> ConfirmAsync(Guid id, ConfirmRequest r, CancellationToken ct)
    {
        var e = await LoadAsync(id, ct);
        if (e is null) return Error.NotFound("Event");
        if (e.Status != EventStatus.Quoted) return Error.Conflict("Quote the event before confirming it.");
        if (e.QuoteValidUntil is { } until && until < _ctx.Today) return Error.Conflict($"The quotation expired on {until:d MMM yyyy}; quote again.");
        var deposit = EventsMath.Deposit(e.Total, await _ctx.DepositPercentAsync(ct));
        if (e.Paid < deposit)
        {
            if (!r.WaiveDeposit) return Error.Conflict($"A deposit of {deposit:N2} is required before confirming ({e.Paid:N2} paid).");
            if (!_ctx.Has(Permissions.EventsSettle)) return Error.Forbidden("Only a settlement officer can confirm without the deposit.");
            if (string.IsNullOrWhiteSpace(r.Note)) return Error.Validation("Say why the deposit is waived.");
            e.Notes = $"{e.Notes} Deposit waived by {await _ctx.UserNameAsync(ct)}: {r.Note.Trim()}".Trim();
            if (e.Notes.Length > 2048) e.Notes = e.Notes[^2048..];
        }
        if (await AnyClashAsync(e, ct) is { } clash) return Error.Conflict(clash);
        e.Status = EventStatus.Confirmed; e.ConfirmedAt = _ctx.Now;
        await _db.SaveChangesAsync(ct);
        return await GetAsync(id, ct);
    }

    /// <summary>
    /// Money in (or a refund when negative). Before the invoice it is a deposit (Cr event deposits); after, it settles the invoice (Cr event receivables).
    /// Through the gateway the money is verified with the provider and sits in gateway clearing until the payout; refunds go back through it.
    /// </summary>
    public async Task<Result<EventDto>> PayAsync(Guid id, PaymentRequest r, CancellationToken ct)
    {
        if (await _db.Payments.AsNoTracking().AnyAsync(p => p.Id == r.Id, ct)) return await GetAsync(id, ct);
        var e = await LoadAsync(id, ct);
        if (e is null) return Error.NotFound("Event");
        var viaGateway = r.GatewayChargeId is not null;
        PayableAccountInfo? account = null;
        if (!viaGateway)
        {
            account = await _ctx.MoneyAccountAsync(r.AccountId, ct);
            if (account is null) return Error.Validation("Choose a cash, bank or mobile money account.");
        }
        var amount = EventsMath.R2(r.Amount);
        if (amount == 0) return Error.Validation("Enter the amount.");
        var date = viaGateway ? _ctx.Today : r.Date ?? _ctx.Today;
        if (date > _ctx.Today) return Error.Validation("The payment date is in the future.");
        if (amount > 0 && account?.SubType == "MobileMoney" && !await ManualMoMoAllowedAsync(e.BranchId, ct))
            return Error.Forbidden("Mobile money is taken with the payment prompt here. Recording it by hand needs a supervisor (payments.manual_verify).");
        string kind; string creditKey;
        if (amount > 0)
        {
            if (e.Status == EventStatus.Cancelled) return Error.Conflict("The event is cancelled.");
            if (e.Status == EventStatus.Invoiced)
            {
                if (amount > e.Total - e.Paid + 0.004m) return Error.Validation($"Only {Math.Max(0, e.Total - e.Paid):N2} is outstanding on invoice {e.InvoiceNumber}.");
                kind = "Payment"; creditKey = "event_receivable";
            }
            else { kind = "Deposit"; creditKey = "event_deposits"; }
        }
        else
        {
            var refundable = e.Status switch
            {
                EventStatus.Cancelled => e.Paid - e.CancellationFee,
                EventStatus.Invoiced => e.Paid - e.Total,
                _ => e.Paid,
            };
            if (-amount > refundable + 0.004m) return Error.Validation($"Only {Math.Max(0, refundable):N2} can be refunded.");
            kind = "Refund"; creditKey = "event_deposits";
        }
        var reference = r.Reference?.Trim();
        if (r.GatewayChargeId is { } chargeId)
        {
            if (amount > 0)
            {
                var claim = await _gateway.ClaimAsync(e.CompanyId, chargeId, ChargePurposes.Event, e.Id, amount, r.Id, ct);
                if (!claim.IsSuccess) return claim.Error;
                reference = claim.Value.Reference;
            }
            else
            {
                if (!await _db.Payments.AnyAsync(p => p.EventId == e.Id && p.GatewayChargeId == chargeId && p.Amount > 0, ct)) return Error.Validation("That gateway payment was not made for this event.");
                // Through the provider first; nothing is recorded if it refuses.
                var sent = await _gateway.RefundAsync(e.CompanyId, chargeId, -amount, $"Refund {e.Number}", r.Id, _ctx.UserId, await _ctx.UserNameAsync(ct), ct);
                if (!sent.IsSuccess) return sent.Error;
                reference = sent.Value.Reference ?? $"Gateway refund {sent.Value.Status.ToLowerInvariant()}";
            }
        }
        var p = new EventPayment(r.Id) { CompanyId = e.CompanyId, BranchId = e.BranchId, EventId = e.Id, Number = await _ctx.Numbers.NextAsync(e.BranchId, "EVP", "EVR", ct), Date = date, Amount = amount,
            AccountId = account?.Id ?? Guid.Empty, Reference = reference, Kind = kind, RecordedAt = _ctx.Now, RecordedByName = await _ctx.UserNameAsync(ct), GatewayChargeId = r.GatewayChargeId };
        var party = (Type: "Customer", Id: (Guid?)e.Id, Name: e.ClientCompany ?? e.ClientName);
        JournalPostLine Money(decimal debit, decimal credit, string text) => viaGateway ? new("pay.Gateway", null, debit, credit, text) : new(null, account!.Id, debit, credit, text);
        try
        {
            p.JournalId = await _ctx.Journals.PostAsync(new JournalPostRequest(e.CompanyId, e.BranchId, date, "EventPayment", p.Id.ToString(), $"{kind} {e.Number} {e.Title}",
                amount > 0
                    ? new[] { Money(amount, 0, $"{e.Number} {e.ClientName}"), new JournalPostLine(creditKey, null, 0, amount, $"{kind} {e.Number}", null, party.Type, party.Id, party.Name) }
                    : new[] { new JournalPostLine(creditKey, null, -amount, 0, $"Refund {e.Number}", null, party.Type, party.Id, party.Name), Money(0, -amount, $"Refund {e.Number} {e.ClientName}") },
                p.Reference ?? p.Number), ct);
            _db.Payments.Add(p);
            e.Paid = EventsMath.R2(e.Paid + amount);
            await _db.SaveChangesAsync(ct);
        }
        catch (Exception) when (viaGateway && amount > 0)
        {
            await _gateway.ReleaseAsync(e.CompanyId, r.GatewayChargeId!.Value, r.Id, ct);
            throw;
        }
        return await GetAsync(id, ct);
    }

    private async Task<bool> ManualMoMoAllowedAsync(Guid branchId, CancellationToken ct) =>
        _ctx.Has(Permissions.PaymentsManualVerify) || !string.Equals(await _settings.GetAsync(branchId, "payments.require_gateway_momo", ct), "true", StringComparison.OrdinalIgnoreCase)
        || !(await _gateway.InfoAsync(_ctx.CompanyId, ct)).Enabled;

    /// <summary>The consolidated final invoice: per-guest items at the final head count, then Dr deposits applied (and receivable for the rest) / Cr event revenue and each tax.</summary>
    public async Task<Result<EventDto>> InvoiceAsync(Guid id, InvoiceRequest r, CancellationToken ct)
    {
        var e = await LoadAsync(id, ct);
        if (e is null) return Error.NotFound("Event");
        if (e.Status != EventStatus.Confirmed) return Error.Conflict("Only confirmed events are invoiced.");
        if (_ctx.DateOf(e.StartAt) > _ctx.Today) return Error.Conflict("Invoice the event once it has taken place (from its start date).");
        if (r.FinalGuests is { } fg)
        {
            if (fg <= 0) return Error.Validation("Enter the final number of guests.");
            e.FinalGuests = fg;
            foreach (var l in e.Lines.Where(l => l.PerGuest)) l.Amount = EventsMath.Price(l.Qty, l.UnitPrice, true, fg).Amount;
            await RecalcAsync(e, ct);
        }
        var totals = EventsMath.Totals(e.Lines.Select(l => l.Amount), e.Discount, await _ctx.TaxesAsync(ct), e.PricesIncludeTax);
        e.InvoiceNumber = await _ctx.Numbers.NextAsync(e.BranchId, "EVI", "EVI", ct);
        var party = e.ClientCompany ?? e.ClientName;
        var applied = Math.Min(Math.Max(e.Paid, 0), e.Total);
        var lines = new List<JournalPostLine>();
        if (applied > 0) lines.Add(new("event_deposits", null, applied, 0, $"Deposits applied to {e.InvoiceNumber}", null, "Customer", e.Id, party));
        if (e.Total - applied > 0) lines.Add(new("event_receivable", null, e.Total - applied, 0, $"Balance on {e.InvoiceNumber}", null, "Customer", e.Id, party));
        lines.Add(new("revenue.events", null, 0, totals.Net, $"{e.Number} {e.Title}"));
        foreach (var t in totals.Taxes.Where(t => t.Amount != 0)) lines.Add(new($"tax.{t.Code}", null, 0, t.Amount, $"{t.Name} on {e.InvoiceNumber}"));
        var date = _ctx.Today;
        e.InvoiceJournalId = await _ctx.Journals.PostAsync(new JournalPostRequest(e.CompanyId, e.BranchId, date, "EventInvoice", e.Id.ToString(), $"Invoice {e.InvoiceNumber} {e.Title} ({party})", lines, e.InvoiceNumber), ct);
        e.Status = EventStatus.Invoiced; e.InvoicedAt = _ctx.Now;
        if (e.GuestId is { } guest)
            e.Raise(new Osampim.Modules.Crm.Contracts.CustomerActivity(e.CompanyId, e.BranchId, guest, Osampim.Modules.Crm.Contracts.ActivityChannels.Event, e.Id, null, e.InvoiceNumber!,
                $"{e.Kind}: {e.Title}", e.Total, e.InvoicedAt.Value));
        await _db.SaveChangesAsync(ct);
        return await GetAsync(id, ct);
    }

    /// <summary>Cancels before the invoice; a fee kept from the deposits becomes cancellation income, the rest can then be refunded.</summary>
    public async Task<Result<EventDto>> CancelAsync(Guid id, CancelRequest r, CancellationToken ct)
    {
        var e = await LoadAsync(id, ct);
        if (e is null) return Error.NotFound("Event");
        if (e.Status is EventStatus.Invoiced or EventStatus.Cancelled) return Error.Conflict($"{e.Number} is {e.Status.ToString().ToLowerInvariant()}.");
        if (string.IsNullOrWhiteSpace(r.Reason)) return Error.Validation("Say why the event is cancelled.");
        var fee = EventsMath.R2(r.Fee);
        if (fee < 0 || fee > e.Paid) return Error.Validation($"The cancellation fee is kept from what was paid ({e.Paid:N2}).");
        if (fee > 0)
            await _ctx.Journals.PostAsync(new JournalPostRequest(e.CompanyId, e.BranchId, _ctx.Today, "EventCancellation", e.Id.ToString(), $"Cancellation fee {e.Number} {e.Title}", new[]
            {
                new JournalPostLine("event_deposits", null, fee, 0, $"Fee kept on {e.Number}", null, "Customer", e.Id, e.ClientCompany ?? e.ClientName),
                new JournalPostLine("revenue.fees", null, 0, fee, $"Cancellation fee {e.Number}"),
            }, e.Number), ct);
        e.Status = EventStatus.Cancelled; e.CancelledReason = r.Reason.Trim(); e.CancellationFee = fee;
        await _db.SaveChangesAsync(ct);
        return await GetAsync(id, ct);
    }

    public async Task<Result<EventDto>> ExpenseAsync(Guid id, ExpenseRequest r, CancellationToken ct)
    {
        if (await _db.Expenses.AsNoTracking().AnyAsync(x => x.Id == r.Id, ct)) return await GetAsync(id, ct);
        var e = await LoadAsync(id, ct);
        if (e is null) return Error.NotFound("Event");
        if (r.Amount <= 0 || string.IsNullOrWhiteSpace(r.Description)) return Error.Validation("Describe the cost and give the amount.");
        var amount = EventsMath.R2(r.Amount);
        var x = new EventExpense(r.Id) { CompanyId = e.CompanyId, EventId = e.Id, Date = r.Date, Category = r.Category, Description = r.Description.Trim(), Amount = amount,
            RecordedAt = _ctx.Now, RecordedByName = await _ctx.UserNameAsync(ct) };
        if (r.PaidFromAccountId is { } acc)
        {
            var account = await _ctx.MoneyAccountAsync(acc, ct);
            if (account is null) return Error.Validation("Choose a cash, bank or mobile money account.");
            x.AccountId = account.Id;
            x.JournalId = await _ctx.Journals.PostAsync(new JournalPostRequest(e.CompanyId, e.BranchId, r.Date > _ctx.Today ? _ctx.Today : r.Date, "EventExpense", x.Id.ToString(),
                $"{e.Number} {e.Title}: {x.Description}", new[]
                {
                    new JournalPostLine("event_costs", null, amount, 0, $"{e.Number} {x.Description}"),
                    new JournalPostLine(null, account.Id, 0, amount, $"{e.Number} {x.Description}"),
                }, e.Number), ct);
        }
        _db.Expenses.Add(x);
        e.Costs = EventsMath.R2(e.Costs + amount);
        await _db.SaveChangesAsync(ct);
        return await GetAsync(id, ct);
    }

    public async Task<EventsDashboardDto> DashboardAsync(CancellationToken ct)
    {
        var branch = await _ctx.BranchAsync(ct);
        var now = _ctx.Now;
        var live = await Full.AsNoTracking().Where(e => e.BranchId == branch && e.Status != EventStatus.Cancelled && (e.Status != EventStatus.Invoiced || e.Paid < e.Total || e.EndAt >= now.AddDays(-30))).ToListAsync(ct);
        var summaries = await SummariesAsync(live, ct);
        var monthStart = new DateTimeOffset(now.Year, now.Month, 1, 0, 0, 0, TimeSpan.Zero);
        var held = await _db.Events.AsNoTracking().Where(e => e.BranchId == branch && (e.Status == EventStatus.Quoted || e.Status == EventStatus.Confirmed || e.Status == EventStatus.Cancelled)).SumAsync(e => e.Paid - e.CancellationFee, ct);
        var receivable = await _db.Events.AsNoTracking().Where(e => e.BranchId == branch && e.Status == EventStatus.Invoiced && e.Paid < e.Total).SumAsync(e => e.Total - e.Paid, ct);
        return new EventsDashboardDto(live.Count(e => e.Status == EventStatus.Enquiry), live.Count(e => e.Status == EventStatus.Quoted), live.Count(e => e.Status == EventStatus.Confirmed && e.StartAt >= now.AddDays(-1)),
            live.Count(e => e.StartAt >= monthStart && e.StartAt < monthStart.AddMonths(1)), live.Where(e => e.Status is EventStatus.Quoted or EventStatus.Confirmed).Sum(e => e.Total), held, receivable,
            summaries.Sum(s => s.Overdue),
            summaries.Where(s => s.EndAt >= now && s.Status is EventStatus.Confirmed or EventStatus.Quoted).OrderBy(s => s.StartAt).Take(10).ToList(),
            summaries.Where(s => s.Overdue > 0 || (s.Status == EventStatus.Confirmed && s.StartAt <= now) || (s.Status == EventStatus.Enquiry) || (s.Status == EventStatus.Invoiced && s.Balance > 0))
                .OrderBy(s => s.StartAt).Take(15).ToList());
    }
}

public sealed record ConfirmRequest(bool WaiveDeposit, string? Note);
