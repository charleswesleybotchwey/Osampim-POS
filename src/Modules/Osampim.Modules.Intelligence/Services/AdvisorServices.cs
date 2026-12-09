using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Osampim.Modules.Accounting.Contracts;
using Osampim.Modules.FrontDesk.Contracts;
using Osampim.Modules.Intelligence.Domain;
using Osampim.Modules.Intelligence.Persistence;
using Osampim.Modules.Inventory.Contracts;
using Osampim.Modules.Organisation.Contracts;
using Osampim.Modules.Sales.Events;
using Osampim.Shared.Abstractions;
using Osampim.Shared.Reporting;
using Osampim.Shared.Results;

namespace Osampim.Modules.Intelligence.Services;

public sealed record DemandDto(IReadOnlyList<DayValue> Takings, IReadOnlyList<ForecastDay> TakingsForecast, IReadOnlyList<DayValue> Sales, IReadOnlyList<ForecastDay> SalesForecast, string Currency);
public sealed record NightTypeDto(Guid RoomTypeId, string RoomType, int Rooms, int OnBooks, decimal Rate, decimal Forecast);
public sealed record NightDto(DateOnly Night, int Rooms, int OnBooks, decimal OnBooksPercent, decimal Forecast, IReadOnlyList<NightTypeDto> Types);
public sealed record OccupancyDto(IReadOnlyList<NightDto> Nights, IReadOnlyList<DayValue> Past);
public sealed record PriceDto(Guid Id, Guid RoomTypeId, string RoomType, DateOnly Night, decimal CurrentRate, decimal SuggestedRate, decimal ChangePercent, decimal Occupancy, int OnBooks,
    int Rooms, string Reason, SuggestionStatus Status, DateTimeOffset CreatedAt, DateTimeOffset? DecidedAt, string? DecidedByName);
public sealed record FlagDto(Guid Id, DateOnly Date, Guid UserId, string UserName, string Kind, string Label, string Severity, decimal Value, decimal PeerValue, string Detail,
    FlagStatus Status, string? ReviewNote, DateTimeOffset? ReviewedAt, string? ReviewedByName);
public sealed record ReviewFlagRequest(FlagStatus Status, string? Note);

/// <summary>Sprint 5.2 — forecasts: takings and outlet sales for the next 14 days, room occupancy for the next 30 nights, and what to reorder.</summary>
public sealed class ForecastService
{
    private readonly IntelContext _ctx;
    private readonly DailyFigures _figures;
    private readonly IRateOutlook _rooms;
    private readonly IStockOutlook _stock;
    private readonly IBranchDirectory _branches;

    public ForecastService(IntelContext ctx, DailyFigures figures, IRateOutlook rooms, IStockOutlook stock, IBranchDirectory branches)
    {
        _ctx = ctx; _figures = figures; _rooms = rooms; _stock = stock; _branches = branches;
    }

    public async Task<DemandDto> DemandAsync(Guid? branch, CancellationToken ct)
    {
        var b = await _ctx.BranchAsync(branch, ct);
        var takings = new List<DayValue>(); var sales = new List<DayValue>();
        for (var d = _ctx.Today.AddDays(-56); d < _ctx.Today; d = d.AddDays(1))
        {
            var r = await _figures.DayAsync(_ctx.CompanyId, b, d, ct);
            takings.Add(new(d, IntelMath.R2(DailyFigures.Takings(r))));
            sales.Add(new(d, IntelMath.R2(DailyFigures.Get(r, "sales.total"))));
        }
        return new DemandDto(takings.TakeLast(28).ToList(), IntelMath.ForecastDaily(takings, _ctx.Today, 14), sales.TakeLast(28).ToList(), IntelMath.ForecastDaily(sales, _ctx.Today, 14),
            (await _branches.FindAsync(b, ct))?.Currency ?? "GHS");
    }

    /// <summary>Same-weekday occupancy (%) of each room type over the last 8 weeks, from the nights already past.</summary>
    internal static Dictionary<(Guid Type, DayOfWeek Day), List<decimal>> History(IEnumerable<RoomNightOutlook> past) =>
        past.Where(p => p.Rooms - p.Blocked > 0).GroupBy(p => (p.RoomTypeId, p.Night.DayOfWeek))
            .ToDictionary(g => g.Key, g => g.Select(p => 100m * Math.Min(p.Sold, p.Rooms - p.Blocked) / (p.Rooms - p.Blocked)).ToList());

    public static async Task<(List<RoomNightOutlook> Future, Dictionary<(Guid, DayOfWeek), List<decimal>> History)> RoomsAsync(IRateOutlook rooms, Guid company, Guid branch,
        DateOnly today, int nights, CancellationToken ct)
    {
        var all = await rooms.OutlookAsync(company, branch, today.AddDays(-56), today.AddDays(nights), ct);
        return (all.Where(n => n.Night >= today).ToList(), History(all.Where(n => n.Night < today)));
    }

    public async Task<OccupancyDto> OccupancyAsync(Guid? branch, CancellationToken ct)
    {
        var b = await _ctx.BranchAsync(branch, ct);
        var (future, hist) = await RoomsAsync(_rooms, _ctx.CompanyId, b, _ctx.Today, 30, ct);
        var nights = future.GroupBy(n => n.Night).OrderBy(g => g.Key).Select(g =>
        {
            var types = g.Select(t =>
            {
                var sellable = t.Rooms - t.Blocked;
                var f = IntelMath.ForecastOccupancy(t.Sold, sellable, hist.GetValueOrDefault((t.RoomTypeId, t.Night.DayOfWeek)) ?? new(), g.Key.DayNumber - _ctx.Today.DayNumber);
                return new NightTypeDto(t.RoomTypeId, t.RoomTypeName, sellable, t.Sold, t.Rate, f);
            }).ToList();
            var rooms = types.Sum(t => t.Rooms); var sold = types.Sum(t => t.OnBooks);
            var forecast = rooms == 0 ? 0 : IntelMath.R2(types.Sum(t => t.Forecast * t.Rooms) / rooms);
            return new NightDto(g.Key, rooms, sold, rooms == 0 ? 0 : IntelMath.R2(100m * sold / rooms), forecast, types);
        }).ToList();
        var pastAll = await _rooms.OutlookAsync(_ctx.CompanyId, b, _ctx.Today.AddDays(-28), _ctx.Today, ct);
        var past = pastAll.GroupBy(n => n.Night).OrderBy(g => g.Key)
            .Select(g => new DayValue(g.Key, g.Sum(x => x.Rooms - x.Blocked) == 0 ? 0 : IntelMath.R2(100m * g.Sum(x => Math.Min(x.Sold, x.Rooms - x.Blocked)) / g.Sum(x => x.Rooms - x.Blocked)))).ToList();
        return new OccupancyDto(nights, past);
    }

    public async Task<IReadOnlyList<ReorderAdvice>> PurchasingAsync(Guid? branch, CancellationToken ct)
    {
        var b = await _ctx.BranchAsync(branch, ct);
        var items = await _stock.OutlookAsync(_ctx.CompanyId, b, _ctx.Clock.UtcNow, 28, ct);
        return items.Select(i => IntelMath.Reorder(i)).Where(a => a is not null).Select(a => a!).OrderBy(a => a.DaysLeft ?? 0).ThenBy(a => a.Name).ToList();
    }
}

/// <summary>
/// Sprint 5.2 — pricing suggestions: each night of the next 30 for each room type, compared with how full it is expected to be.
/// A suggestion changes nothing; a manager with rates permission applies it (a one-night rate on the rack plan) or dismisses it.
/// </summary>
public sealed class PricingService
{
    private readonly IntelligenceDbContext _db;
    private readonly IRateOutlook _rooms;
    private readonly IClock _clock;
    public PricingService(IntelligenceDbContext db, IRateOutlook rooms, IClock clock) { _db = db; _rooms = rooms; _clock = clock; }

    public static PriceDto Dto(PriceSuggestion p) => new(p.Id, p.RoomTypeId, p.RoomTypeName, p.Night, p.CurrentRate, p.SuggestedRate,
        p.CurrentRate == 0 ? 0 : IntelMath.R2((p.SuggestedRate - p.CurrentRate) / p.CurrentRate * 100), p.Occupancy, p.OnBooks, p.Rooms, p.Reason, p.Status, p.CreatedAt, p.DecidedAt, p.DecidedByName);

    /// <summary>Works the suggestions out again: new ones added, changed ones updated, ones no longer right (or for past nights) expired.</summary>
    public async Task<int> RefreshAsync(Guid companyId, Guid branchId, DateOnly today, CancellationToken ct)
    {
        foreach (var old in await _db.Prices.Where(p => p.BranchId == branchId && p.Status == SuggestionStatus.Open && p.Night < today).ToListAsync(ct)) old.Status = SuggestionStatus.Expired;
        var plan = await _rooms.BasePlanAsync(companyId, ct);
        if (plan is null) { await _db.SaveChangesAsync(ct); return 0; }
        var settings = await IntelContext.SettingsAsync(_db, companyId, ct);
        var (future, hist) = await ForecastService.RoomsAsync(_rooms, companyId, branchId, today, 30, ct);
        var open = await _db.Prices.Where(p => p.BranchId == branchId && p.Status == SuggestionStatus.Open && p.Night >= today).ToListAsync(ct);
        var made = 0;
        foreach (var n in future)
        {
            var sellable = n.Rooms - n.Blocked;
            if (sellable <= 0 || n.Rate <= 0) continue;
            var daysOut = n.Night.DayNumber - today.DayNumber;
            var forecast = IntelMath.ForecastOccupancy(n.Sold, sellable, hist.GetValueOrDefault((n.RoomTypeId, n.Night.DayOfWeek)) ?? new(), daysOut);
            // Always measured from the usual rate, so an accepted suggestion is not cut (or raised) again the next morning.
            var target = IntelMath.TargetRate(n.BaseRate > 0 ? n.BaseRate : n.Rate, n.Rate, forecast, daysOut, settings.MaxChangePercent);
            var existing = open.FirstOrDefault(p => p.RoomTypeId == n.RoomTypeId && p.Night == n.Night);
            if (target is null) { if (existing is not null) existing.Status = SuggestionStatus.Expired; continue; }
            var advice = target;
            var reason = $"{advice.Reason}: {n.Sold} of {sellable} booked.";
            if (existing is null)
            {
                _db.Prices.Add(new PriceSuggestion(Guid.NewGuid())
                {
                    CompanyId = companyId, BranchId = branchId, RatePlanId = plan.Id, RoomTypeId = n.RoomTypeId, RoomTypeName = n.RoomTypeName, Night = n.Night, CurrentRate = n.Rate,
                    SuggestedRate = advice.SuggestedRate, Occupancy = forecast, OnBooks = n.Sold, Rooms = sellable, Reason = reason, CreatedAt = _clock.UtcNow
                });
                made++;
            }
            else
            {
                existing.RatePlanId = plan.Id; existing.CurrentRate = n.Rate; existing.SuggestedRate = advice.SuggestedRate; existing.Occupancy = forecast;
                existing.OnBooks = n.Sold; existing.Rooms = sellable; existing.Reason = reason;
            }
        }
        await _db.SaveChangesAsync(ct);
        return made;
    }

    public async Task<IReadOnlyList<PriceDto>> ListAsync(Guid companyId, Guid branchId, bool openOnly, CancellationToken ct)
    {
        var q = _db.Prices.AsNoTracking().Where(p => p.CompanyId == companyId && p.BranchId == branchId);
        q = openOnly ? q.Where(p => p.Status == SuggestionStatus.Open) : q.Where(p => p.Status != SuggestionStatus.Open && p.Status != SuggestionStatus.Expired);
        return (await q.OrderBy(p => p.Night).ThenBy(p => p.RoomTypeName).Take(openOnly ? 500 : 100).ToListAsync(ct)).Select(Dto).ToList();
    }

    /// <summary>Applies a suggestion (optionally at a rate the manager typed), or dismisses it.</summary>
    public async Task<Result<PriceDto>> DecideAsync(Guid companyId, Guid id, bool apply, decimal? rate, string byName, CancellationToken ct)
    {
        var p = await _db.Prices.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == companyId, ct);
        if (p is null) return Error.NotFound("Suggestion");
        if (p.Status != SuggestionStatus.Open) return Error.Conflict($"This suggestion is {p.Status.ToString().ToLowerInvariant()}.");
        if (apply)
        {
            var final = IntelMath.R2(rate ?? p.SuggestedRate);
            if (final <= 0) return Error.Validation("The rate must be more than zero.");
            var set = await _rooms.SetNightRateAsync(companyId, p.RatePlanId, p.RoomTypeId, p.Night, final, $"{p.Night:d MMM} {p.RoomTypeName}", ct);
            if (!set.IsSuccess) return set.Error;
            p.SuggestedRate = final;
        }
        p.Status = apply ? SuggestionStatus.Applied : SuggestionStatus.Dismissed;
        p.DecidedAt = _clock.UtcNow; p.DecidedByName = byName;
        await _db.SaveChangesAsync(ct);
        return Dto(p);
    }
}

/// <summary>
/// Sprint 5.2 — till flags: each day's activity per person checked against colleagues (voids, discounts, comps, refunds, short tills, mobile money
/// recorded by hand). A flag asks a manager to look; it accuses no one, and clearing it with a note is part of the record.
/// </summary>
public sealed class FraudService
{
    private readonly IntelligenceDbContext _db;
    private readonly IStaffActivitySource _activity;
    private readonly IUserDirectory _users;
    private readonly IClock _clock;
    public FraudService(IntelligenceDbContext db, IStaffActivitySource activity, IUserDirectory users, IClock clock) { _db = db; _activity = activity; _users = users; _clock = clock; }

    public static FlagDto Dto(FraudFlag f) => new(f.Id, f.Date, f.UserId, f.UserName, f.Kind, IntelMath.FlagLabel(f.Kind), f.Severity, f.Value, f.PeerValue, f.Detail, f.Status,
        f.ReviewNote, f.ReviewedAt, f.ReviewedByName);

    /// <summary>Checks one business day; flags already raised for that day are kept as they are.</summary>
    public async Task<int> ScanAsync(Guid companyId, Guid branchId, DateOnly date, CancellationToken ct)
    {
        var rows = await _activity.ActivityAsync(companyId, branchId, ReportPeriod.StartOf(date, _clock.TimeZone), ReportPeriod.StartOf(date.AddDays(1), _clock.TimeZone), ct);
        var found = IntelMath.Flags(rows);
        if (found.Count == 0) return 0;
        var names = await _users.GetNamesAsync(found.Select(f => f.UserId).Distinct().ToList(), ct);
        var existing = await _db.Flags.Where(f => f.BranchId == branchId && f.Date == date).Select(f => new { f.UserId, f.Kind }).ToListAsync(ct);
        var added = 0;
        foreach (var f in found.Where(f => !existing.Any(e => e.UserId == f.UserId && e.Kind == f.Kind)))
        {
            _db.Flags.Add(new FraudFlag(Guid.NewGuid())
            {
                CompanyId = companyId, BranchId = branchId, Date = date, UserId = f.UserId, UserName = names.GetValueOrDefault(f.UserId) ?? "Unknown user", Kind = f.Kind, Severity = f.Severity,
                Value = f.Value, PeerValue = f.PeerValue, Detail = f.Detail.Length > 512 ? f.Detail[..512] : f.Detail, CreatedAt = _clock.UtcNow
            });
            added++;
        }
        await _db.SaveChangesAsync(ct);
        return added;
    }

    public async Task<IReadOnlyList<FlagDto>> ListAsync(Guid companyId, Guid branchId, bool openOnly, CancellationToken ct)
    {
        var q = _db.Flags.AsNoTracking().Where(f => f.CompanyId == companyId && f.BranchId == branchId);
        if (openOnly) q = q.Where(f => f.Status == FlagStatus.Open);
        return (await q.OrderByDescending(f => f.Date).ThenBy(f => f.UserName).Take(200).ToListAsync(ct)).Select(Dto).ToList();
    }

    public async Task<Result<FlagDto>> ReviewAsync(Guid companyId, Guid id, ReviewFlagRequest r, string byName, CancellationToken ct)
    {
        if (r.Status is not (FlagStatus.Cleared or FlagStatus.Confirmed)) return Error.Validation("Clear the flag or confirm it.");
        if (string.IsNullOrWhiteSpace(r.Note)) return Error.Validation("Say what you found.");
        var f = await _db.Flags.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == companyId, ct);
        if (f is null) return Error.NotFound("Flag");
        f.Status = r.Status; f.ReviewNote = r.Note.Trim().Length > 512 ? r.Note.Trim()[..512] : r.Note.Trim(); f.ReviewedAt = _clock.UtcNow; f.ReviewedByName = byName;
        await _db.SaveChangesAsync(ct);
        return Dto(f);
    }
}

public sealed record ScanUpload(string FileName, string ContentType, string DataBase64);
public sealed record ScanDto(Guid Id, string FileName, string ContentType, ScanStatus Status, string Method, IntelMath.InvoiceDraft? Draft, Guid? SupplierId, string? Error, Guid? BillId,
    string? BillNumber, DateTimeOffset CreatedAt, string CreatedByName);
public sealed record ScanBillLine(string Description, Guid AccountId, decimal Amount, decimal TaxAmount);
public sealed record ScanBillRequest(Guid BillId, Guid? SupplierId, string? NewSupplierName, string? SupplierRef, DateOnly BillDate, DateOnly? DueDate, List<ScanBillLine> Lines, string? Notes);

/// <summary>
/// Sprint 5.2 — invoice scanning: a photo or PDF of a supplier's invoice is read into a draft (by the AI service when set up; otherwise from a PDF's own text),
/// matched to a supplier, and turned into a bill only when a person has checked it and chosen the expense accounts.
/// </summary>
public sealed class ScanService
{
    public const int MaxBytes = 8 * 1024 * 1024;
    private readonly IntelContext _ctx;
    private readonly AiClient _ai;
    private readonly IPayablesGateway _payables;
    public ScanService(IntelContext ctx, AiClient ai, IPayablesGateway payables) { _ctx = ctx; _ai = ai; _payables = payables; }

    public static string? Sniff(byte[] b) =>
        b.Length >= 5 && b[0] == '%' && b[1] == 'P' && b[2] == 'D' && b[3] == 'F' ? "application/pdf"
        : b.Length >= 8 && b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47 ? "image/png"
        : b.Length >= 3 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF ? "image/jpeg"
        : b.Length >= 12 && b[0] == 'R' && b[1] == 'I' && b[2] == 'F' && b[3] == 'F' && b[8] == 'W' && b[9] == 'E' ? "image/webp" : null;

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private async Task<ScanDto> DtoAsync(ScannedDocument d, CancellationToken ct)
    {
        var draft = d.ExtractionJson is null ? null : JsonSerializer.Deserialize<IntelMath.InvoiceDraft>(d.ExtractionJson, Web);
        Guid? supplier = null;
        if (draft?.SupplierName is { Length: > 2 } name)
        {
            var key = Norm(name);
            supplier = (await _payables.SuppliersAsync(ct)).Where(s => s.IsActive).FirstOrDefault(s => Norm(s.Name) == key || (key.Length >= 5 && (Norm(s.Name).Contains(key) || key.Contains(Norm(s.Name)))))?.Id;
        }
        return new ScanDto(d.Id, d.FileName, d.ContentType, d.Status, d.Method, draft, supplier, d.Error, d.BillId, d.BillNumber, d.CreatedAt, d.CreatedByName);
    }

    private static string Norm(string s) => new string(s.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray()).Replace("limited", "").Replace("ltd", "").Replace("company", "");

    /// <summary>Turns what the AI service returned into a draft (amounts that do not parse are left empty).</summary>
    public static IntelMath.InvoiceDraft FromAi(JsonObject o)
    {
        static string? S(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) && !string.IsNullOrWhiteSpace(s) ? s.Trim() : null;
        static decimal? D(JsonNode? n) => n is JsonValue v ? (v.TryGetValue<decimal>(out var d) ? d : v.TryGetValue<string>(out var s) && decimal.TryParse(s.Replace(",", ""), NumberStyles.Number, CultureInfo.InvariantCulture, out var p) ? p : null) : null;
        var lines = (o["lines"] as JsonArray ?? new JsonArray()).OfType<JsonObject>().Select(l => new IntelMath.InvoiceLine(S(l["description"]) ?? "Item", D(l["qty"]) ?? 1,
            D(l["unitPrice"]) ?? D(l["amount"]) ?? 0, D(l["amount"]) ?? (D(l["qty"]) ?? 1) * (D(l["unitPrice"]) ?? 0), D(l["taxAmount"]) ?? 0)).Take(100).ToList();
        return new IntelMath.InvoiceDraft(S(o["supplierName"]), S(o["supplierTin"]), S(o["invoiceNumber"]), S(o["invoiceDate"]) is { } a ? IntelMath.ParseDate(a) : null,
            S(o["dueDate"]) is { } b ? IntelMath.ParseDate(b) : null, S(o["currency"]), lines, D(o["subtotal"]), D(o["tax"]), D(o["total"]), S(o["notes"]));
    }

    public async Task<Result<ScanDto>> UploadAsync(ScanUpload r, Guid? branch, CancellationToken ct)
    {
        byte[] bytes;
        try { bytes = Convert.FromBase64String(r.DataBase64 ?? ""); } catch (FormatException) { return Error.Validation("The file could not be read."); }
        if (bytes.Length == 0 || bytes.Length > MaxBytes) return Error.Validation("Upload a PDF or a photo of up to 8 MB.");
        var type = Sniff(bytes);
        if (type is null) return Error.Validation("Upload a PDF, JPEG, PNG or WebP file.");
        var doc = new ScannedDocument(Guid.NewGuid())
        {
            CompanyId = _ctx.CompanyId, BranchId = await _ctx.BranchAsync(branch, ct), FileName = Path.GetFileName(r.FileName ?? "invoice") is { Length: > 0 } n ? (n.Length > 256 ? n[..256] : n) : "invoice",
            ContentType = type, File = bytes, CreatedAt = _ctx.Clock.UtcNow, CreatedByName = await _ctx.NameAsync(ct)
        };
        var settings = await IntelContext.SettingsAsync(_ctx.Db, _ctx.CompanyId, ct);
        IntelMath.InvoiceDraft? draft = null;
        if (IntelContext.Ai(settings, _ctx.Secrets) is { } ai)
        {
            var answer = await _ai.AskAsync(ai, new AiRequest(
                "You read supplier invoices for a hotel in Ghana. Reply with one JSON object only, no other text, with these fields: supplierName, supplierTin, invoiceNumber, " +
                "invoiceDate (yyyy-MM-dd), dueDate (yyyy-MM-dd), currency, lines (array of {description, qty, unitPrice, amount, taxAmount}), subtotal, tax (VAT, NHIL, GETFund and other levies together), " +
                "total, notes. Use null for anything you cannot read. Copy numbers exactly as printed; do not work out missing ones.",
                "Read this invoice.", new AiAttachment(bytes, type), 2000), ct);
            if (answer.Ok && AiClient.JsonIn(answer.Text) is { } json) { draft = FromAi(json); doc.Method = "AI"; }
            else doc.Error = answer.Ok ? "The AI service's answer could not be read." : answer.Error;
        }
        if (draft is null && type == "application/pdf")
        {
            var text = PdfText.Extract(bytes);
            if (text.Length > 20) { draft = IntelMath.ParseInvoiceText(text); doc.Method = "Text"; doc.Error = null; }
        }
        if (draft is null)
        {
            doc.Status = ScanStatus.Failed;
            doc.Error ??= type == "application/pdf" ? "This PDF has no text to read (it is probably a scan). Set up the AI service under Settings → AI to read scans and photos."
                : "Photos are read by the AI service. Set it up under Settings → AI, or upload the invoice as a PDF.";
        }
        else doc.ExtractionJson = JsonSerializer.Serialize(draft, Web);
        if (doc.Error is { Length: > 512 }) doc.Error = doc.Error[..512];
        _ctx.Db.Scans.Add(doc);
        await _ctx.Db.SaveChangesAsync(ct);
        return await DtoAsync(doc, ct);
    }

    public async Task<IReadOnlyList<ScanDto>> ListAsync(CancellationToken ct)
    {
        var docs = await _ctx.Db.Scans.AsNoTracking().Where(d => d.CompanyId == _ctx.CompanyId && d.Status != ScanStatus.Discarded).OrderByDescending(d => d.CreatedAt).Take(100)
            .Select(d => new ScannedDocument(d.Id) { CompanyId = d.CompanyId, BranchId = d.BranchId, FileName = d.FileName, ContentType = d.ContentType, Status = d.Status, Method = d.Method,
                ExtractionJson = d.ExtractionJson, Error = d.Error, BillId = d.BillId, BillNumber = d.BillNumber, CreatedAt = d.CreatedAt, CreatedByName = d.CreatedByName }).ToListAsync(ct);
        var list = new List<ScanDto>();
        foreach (var d in docs) list.Add(await DtoAsync(d, ct));
        return list;
    }

    public async Task<ScanDto?> GetAsync(Guid id, CancellationToken ct) =>
        await _ctx.Db.Scans.AsNoTracking().FirstOrDefaultAsync(d => d.Id == id && d.CompanyId == _ctx.CompanyId, ct) is { } d ? await DtoAsync(d, ct) : null;

    public async Task<(byte[] Bytes, string Type, string Name)?> FileAsync(Guid id, CancellationToken ct) =>
        await _ctx.Db.Scans.AsNoTracking().Where(d => d.Id == id && d.CompanyId == _ctx.CompanyId && d.File != null).Select(d => new { d.File, d.ContentType, d.FileName }).FirstOrDefaultAsync(ct)
            is { } f ? (f.File!, f.ContentType, f.FileName) : null;

    public async Task<Result<ScanDto>> DiscardAsync(Guid id, CancellationToken ct)
    {
        var d = await _ctx.Db.Scans.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == _ctx.CompanyId, ct);
        if (d is null) return Error.NotFound("Scan");
        if (d.Status == ScanStatus.Billed) return Error.Conflict($"Bill {d.BillNumber} was made from it; void the bill in Accounts instead.");
        d.Status = ScanStatus.Discarded; d.File = null;
        await _ctx.Db.SaveChangesAsync(ct);
        return await DtoAsync(d, ct);
    }

    /// <summary>Makes the bill from the checked draft (the person chooses the supplier and the expense account of every line). Repeating with the same bill id is harmless.</summary>
    public async Task<Result<ScanDto>> BillAsync(Guid id, ScanBillRequest r, CancellationToken ct)
    {
        var d = await _ctx.Db.Scans.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == _ctx.CompanyId, ct);
        if (d is null) return Error.NotFound("Scan");
        if (d.Status == ScanStatus.Billed) return d.BillId == r.BillId ? await DtoAsync(d, ct) : Error.Conflict($"Bill {d.BillNumber} was already made from this invoice.");
        if (d.Status == ScanStatus.Discarded) return Error.Conflict("This scan was discarded.");
        if (r.Lines is null || r.Lines.Count == 0 || r.Lines.Any(l => l.Amount <= 0 || l.TaxAmount < 0 || string.IsNullOrWhiteSpace(l.Description)))
            return Error.Validation("Each line needs a description and an amount above zero.");
        foreach (var l in r.Lines)
            if (!await _payables.IsPostingAccountAsync(l.AccountId, ct)) return Error.Validation($"Choose an expense or stock account for \"{l.Description}\".");
        var supplierId = r.SupplierId;
        if (supplierId is null)
        {
            if (string.IsNullOrWhiteSpace(r.NewSupplierName)) return Error.Validation("Choose the supplier or enter a new one.");
            var name = r.NewSupplierName.Trim();
            var code = new string(name.ToUpperInvariant().Where(char.IsLetterOrDigit).Take(6).ToArray()) + _ctx.Clock.UtcNow.ToString("mmss", CultureInfo.InvariantCulture);
            var created = await _payables.SaveSupplierAsync(null, new PayableSupplierSave(code, name.Length > 128 ? name[..128] : name, null, null, null, null, null, null, null, 30), ct);
            if (!created.IsSuccess) return created.Error;
            supplierId = created.Value.Id;
        }
        var bill = await _payables.CreateBillAsync(new PayableBillRequest(r.BillId, supplierId.Value, r.SupplierRef?.Trim(), r.BillDate, r.DueDate,
            r.Lines.Select(l => new PayableBillLine(null, l.AccountId, l.Description.Trim().Length > 256 ? l.Description.Trim()[..256] : l.Description.Trim(), IntelMath.R2(l.Amount), IntelMath.R2(l.TaxAmount))).ToList(),
            string.IsNullOrWhiteSpace(r.Notes) ? $"From scanned invoice {d.FileName}" : r.Notes.Trim()), ct);
        if (!bill.IsSuccess) return bill.Error;
        d.Status = ScanStatus.Billed; d.BillId = bill.Value.Id; d.BillNumber = bill.Value.Number;
        await _ctx.Db.SaveChangesAsync(ct);
        return await DtoAsync(d, ct);
    }
}

/// <summary>Each morning (after the hour in Settings → AI) for every branch: yesterday's brief (and e-mail), yesterday's till flags, and fresh price suggestions.</summary>
public sealed class IntelWorker : BackgroundService
{
    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<IntelWorker> _log;
    private readonly Dictionary<Guid, DateOnly> _done = new();
    public IntelWorker(IServiceScopeFactory scopes, ILogger<IntelWorker> log) { _scopes = scopes; _log = log; }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Delay(TimeSpan.FromMinutes(3), stoppingToken);
        while (!stoppingToken.IsCancellationRequested)
        {
            try { await RunAsync(stoppingToken); }
            catch (Exception ex) when (ex is not OperationCanceledException) { _log.LogError(ex, "Morning insights failed"); }
            await Task.Delay(TimeSpan.FromMinutes(10), stoppingToken);
        }
    }

    private async Task RunAsync(CancellationToken ct)
    {
        using var scope = _scopes.CreateScope();
        var sp = scope.ServiceProvider;
        var clock = sp.GetRequiredService<IClock>();
        var today = DateOnly.FromDateTime(clock.Now.DateTime);
        foreach (var b in await sp.GetRequiredService<IBranchDirectory>().ListAsync(ct))
        {
            if (_done.GetValueOrDefault(b.BranchId) == today) continue;
            var db = sp.GetRequiredService<IntelligenceDbContext>();
            var settings = await IntelContext.SettingsAsync(db, b.CompanyId, ct);
            if (clock.Now.Hour < settings.BriefHour) continue;
            await new MorningRun(sp).RunAsync(b.CompanyId, b.BranchId, today, settings.BriefEnabled, ct);
            _done[b.BranchId] = today;
        }
    }
}

/// <summary>The morning's work for one branch (also started from Insights → Run now).</summary>
public sealed class MorningRun
{
    private readonly IServiceProvider _sp;
    public MorningRun(IServiceProvider sp) { _sp = sp; }
    public sealed record Result(bool Brief, int Flags, int Suggestions);

    public async Task<Result> RunAsync(Guid companyId, Guid branchId, DateOnly today, bool brief, CancellationToken ct)
    {
        var flags = await _sp.GetRequiredService<FraudService>().ScanAsync(companyId, branchId, today.AddDays(-1), ct);
        var prices = await _sp.GetRequiredService<PricingService>().RefreshAsync(companyId, branchId, today, ct);
        if (brief)
        {
            var briefs = _sp.GetRequiredService<BriefService>();
            var b = await briefs.WriteAsync(companyId, branchId, today.AddDays(-1), ct);
            await briefs.SendAsync(b, ct);
        }
        return new Result(brief, flags, prices);
    }
}
