using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Osampim.Modules.Organisation.Contracts;
using Osampim.Modules.Payments.Contracts;
using Osampim.Modules.Payments.Domain;
using Osampim.Modules.Payments.Persistence;
using Osampim.Modules.Sales.Events;
using Osampim.Shared.Abstractions;
using Osampim.Shared.Domain;
using Osampim.Shared.Results;

namespace Osampim.Modules.Payments.Services;

/// <summary>
/// GRA E-VAT: every closed bill and refund is queued, sent to GRA's E-VAT API (or stamped by the simulator), and the returned
/// SDC id, signature and QR code are kept for the receipt. Mode, TIN and the levy slots are settings; GRA's address and security
/// key are server configuration (Payments:Gra). Nothing about GRA's answer is assumed — only what it returns is printed.
/// </summary>
public sealed class EInvoiceService : IFiscalReceipts
{
    public const string Invoice = "Invoice";
    public const string Refund = "Refund";

    private readonly PaymentsDbContext _db;
    private readonly ISalesDocuments _documents;
    private readonly ISettingsReader _settings;
    private readonly IConfiguration _config;
    private readonly IHttpClientFactory _http;
    private readonly IClock _clock;
    private readonly ILogger<EInvoiceService> _log;

    public EInvoiceService(PaymentsDbContext db, ISalesDocuments documents, ISettingsReader settings, IConfiguration config, IHttpClientFactory http, IClock clock, ILogger<EInvoiceService> log)
    {
        _db = db; _documents = documents; _settings = settings; _config = config; _http = http; _clock = clock; _log = log;
    }

    public async Task<string> ModeAsync(Guid? branchId, CancellationToken ct) =>
        (await _settings.GetAsync(branchId, "gra.evat.mode", ct))?.Trim().ToLowerInvariant() switch
        {
            "simulate" => "simulate", "staging" => "staging", "live" => "live", _ => "off"
        };

    /// <summary>Queues a bill or refund (once) and tries to sign it straight away, so the receipt usually carries the stamp.</summary>
    public async Task EnqueueAsync(Guid companyId, Guid branchId, string sourceType, Guid sourceId, string number, decimal total, CancellationToken ct)
    {
        if (await ModeAsync(branchId, ct) == "off") return;
        if (await _db.EInvoices.AnyAsync(x => x.SourceType == sourceType && x.SourceId == sourceId, ct)) return;
        var now = _clock.UtcNow;
        var e = new EInvoice { CompanyId = companyId, BranchId = branchId, SourceType = sourceType, SourceId = sourceId, Number = number, Total = total, NextAttemptAt = now, CreatedAt = now };
        _db.EInvoices.Add(e);
        await _db.SaveChangesAsync(ct);
        await SignAsync(e, ct);
    }

    public async Task<int> ProcessDueAsync(CancellationToken ct)
    {
        var now = _clock.UtcNow;
        var due = await _db.EInvoices.Where(x => x.Status == InvoiceStatus.Pending && x.NextAttemptAt <= now).OrderBy(x => x.NextAttemptAt).Take(25).ToListAsync(ct);
        foreach (var e in due) await SignAsync(e, ct);
        return due.Count;
    }

    public async Task<Result> RetryAsync(Guid companyId, Guid id, CancellationToken ct)
    {
        var e = await _db.EInvoices.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == companyId, ct);
        if (e is null) return Result.Failure(Error.NotFound("E-invoice"));
        if (e.Status == InvoiceStatus.Signed) return Result.Failure(Error.Validation("This invoice is already signed."));
        e.Status = InvoiceStatus.Pending; e.NextAttemptAt = _clock.UtcNow;
        await SignAsync(e, ct);
        return Result.Success();
    }

    private async Task SignAsync(EInvoice e, CancellationToken ct)
    {
        var mode = await ModeAsync(e.BranchId, ct);
        var now = _clock.UtcNow;
        e.Attempts++;
        if (mode == "off") { e.Status = InvoiceStatus.Skipped; e.Error = "E-VAT signing was turned off."; await _db.SaveChangesAsync(ct); return; }
        var doc = e.SourceType == Refund ? await _documents.RefundAsync(e.SourceId, ct) : await _documents.InvoiceAsync(e.SourceId, ct);
        if (doc is null) { e.Status = InvoiceStatus.Skipped; e.Error = "The bill or refund no longer exists."; await _db.SaveChangesAsync(ct); return; }

        var levyMap = PaymentsMath.LevyMap(await _settings.GetAsync(e.BranchId, "gra.evat.levy_map", ct) ?? "NHIL=A,GETF=B,COVID=C,CST=D,TL=E,TOURISM=E");
        var vatCodes = ((await _settings.GetAsync(e.BranchId, "gra.evat.vat_codes", ct)) ?? "VAT").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        // Every tax on the bill must have its place on GRA's invoice; sending it without one would under-report.
        if (doc.Taxes.Where(t => t.Amount != 0).Select(t => t.Code).FirstOrDefault(code => !vatCodes.Contains(code) && !levyMap.ContainsKey(code)) is { } unmapped)
        {
            e.Error = $"Tax code {unmapped} has no GRA levy slot. Add it to gra.evat.levy_map (or gra.evat.vat_codes) in Settings, then send again.";
            e.NextAttemptAt = now + TimeSpan.FromHours(1);
            if (e.Attempts >= 12) e.Status = InvoiceStatus.Failed;
            await _db.SaveChangesAsync(ct);
            return;
        }
        var body = PaymentsMath.GraInvoice(doc, "Osampim POS", levyMap, vatCodes).ToJsonString();
        e.RequestJson = body;

        PaymentsMath.GraStamp stamp;
        if (mode == "simulate") stamp = PaymentsMath.SimulatedStamp(e.Number, e.Total, body);
        else
        {
            var url = _config[mode == "live" ? "Payments:Gra:LiveUrl" : "Payments:Gra:StagingUrl"];
            var key = _config["Payments:Gra:SecurityKey"];
            if (string.IsNullOrWhiteSpace(url) || string.IsNullOrWhiteSpace(key))
                stamp = new(null, null, null, null, $"GRA's {(mode == "live" ? "live" : "staging")} address or security key is not in the server settings (Payments:Gra).");
            else
            {
                try
                {
                    var client = _http.CreateClient("payments");
                    using var req = new HttpRequestMessage(HttpMethod.Post, url) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
                    req.Headers.TryAddWithoutValidation("security_key", key);
                    using var res = await client.SendAsync(req, ct);
                    var raw = await res.Content.ReadAsStringAsync(ct);
                    e.ResponseJson = IsJson(raw) ? raw : JsonSerializer.Serialize(new { status = (int)res.StatusCode, body = raw.Length > 2000 ? raw[..2000] : raw });
                    stamp = res.IsSuccessStatusCode ? PaymentsMath.ParseGra(raw) : new(null, null, null, null, $"GRA answered {(int)res.StatusCode}: {PaymentsMath.ParseGra(raw).Error ?? "error"}");
                }
                catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
                {
                    _log.LogWarning(ex, "GRA E-VAT unreachable for {Number}", e.Number);
                    stamp = new(null, null, null, null, "GRA's E-VAT server could not be reached.");
                }
            }
        }

        if (stamp.Error is null)
        {
            e.Status = InvoiceStatus.Signed; e.SdcId = Cut(stamp.SdcId, 64); e.ReceiptNumber = Cut(stamp.ReceiptNumber, 64); e.Signature = Cut(stamp.Signature, 256);
            e.QrText = Cut(stamp.QrText, 1024); e.SignedAt = now; e.Error = null;
            if (mode == "simulate") e.ResponseJson = PaymentsMath.SimulatedResponse(stamp, body, now);
        }
        else
        {
            e.Error = Cut(stamp.Error, 512);
            e.NextAttemptAt = now + PaymentsMath.InvoiceBackoff(e.Attempts);
            if (e.Attempts >= 12) e.Status = InvoiceStatus.Failed;   // a day of retries; staff can retry from Payments → E-VAT
        }
        await _db.SaveChangesAsync(ct);
    }

    private static string? Cut(string? s, int max) => s is null ? null : s.Length > max ? s[..max] : s;
    private static bool IsJson(string s) { try { JsonDocument.Parse(s).Dispose(); return true; } catch (JsonException) { return false; } }

    public async Task<FiscalStamp?> StampAsync(Guid companyId, string sourceType, Guid sourceId, CancellationToken ct)
    {
        var e = await _db.EInvoices.AsNoTracking().FirstOrDefaultAsync(x => x.CompanyId == companyId && x.SourceType == sourceType && x.SourceId == sourceId, ct);
        if (e is null) return null;
        // Until GRA has signed, the receipt says nothing about GRA unless the business asked for the "waiting" note (and never when E-VAT is off).
        // A stamp GRA already gave always prints.
        if (e.Status != InvoiceStatus.Signed)
        {
            if (await ModeAsync(e.BranchId, ct) == "off") return null;
            if (!string.Equals((await _settings.GetAsync(e.BranchId, "gra.evat.show_pending", ct))?.Trim(), "true", StringComparison.OrdinalIgnoreCase)) return null;
        }
        var x = e.Status == InvoiceStatus.Signed ? PaymentsMath.Extras(e.ResponseJson, e.RequestJson) : new PaymentsMath.GraExtras(null, null, null, null);
        return new FiscalStamp(e.Status.ToString(), e.SdcId, e.ReceiptNumber, e.Signature, e.QrText, e.SignedAt, e.Error, x.InternalData, x.Mrc, x.Time, x.Items);
    }
}

/// <summary>Queues closed bills and refunds for GRA E-VAT signing.</summary>
public sealed class EInvoiceEventsHandler : IDomainEventHandler<OrderClosed>, IDomainEventHandler<OrderRefunded>
{
    private readonly EInvoiceService _invoices;
    public EInvoiceEventsHandler(EInvoiceService invoices) { _invoices = invoices; }

    public Task HandleAsync(OrderClosed e, CancellationToken ct) => _invoices.EnqueueAsync(e.CompanyId, e.BranchId, EInvoiceService.Invoice, e.OrderId, e.Number, e.Total, ct);
    public Task HandleAsync(OrderRefunded e, CancellationToken ct) => _invoices.EnqueueAsync(e.CompanyId, e.BranchId, EInvoiceService.Refund, e.RefundId, e.RefundNumber, e.Amount, ct);
}
