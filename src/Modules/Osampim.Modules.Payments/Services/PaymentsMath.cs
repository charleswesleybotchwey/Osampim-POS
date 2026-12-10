using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Osampim.Modules.Payments.Contracts;
using Osampim.Modules.Payments.Domain;
using Osampim.Modules.Sales.Events;

namespace Osampim.Modules.Payments.Services;

/// <summary>Gateway and GRA rules that need no database or network: amounts, phones, networks, signatures, statuses, invoice bodies. Unit-tested.</summary>
public static class PaymentsMath
{
    public static readonly string[] Networks = { "MTN", "Telecel", "AT" };

    /// <summary>Pesewas, as the providers want them.</summary>
    public static long ToMinor(decimal amount) => (long)Math.Round(amount * 100m, MidpointRounding.AwayFromZero);
    public static decimal FromMinor(long minor) => minor / 100m;

    /// <summary>A Ghana mobile number as 0XXXXXXXXX, or null when it is not one.</summary>
    public static string? LocalPhone(string? phone)
    {
        if (string.IsNullOrWhiteSpace(phone)) return null;
        var d = new string(phone.Where(char.IsDigit).ToArray());
        if (d.StartsWith("233") && d.Length == 12) d = "0" + d[3..];
        if (d.Length == 9) d = "0" + d;
        return d.Length == 10 && d[0] == '0' && d[1] is '2' or '5' ? d : null;
    }

    public static string? IntlPhone(string? phone) => LocalPhone(phone) is { } l ? "233" + l[1..] : null;

    public static string MaskPhone(string? phone) => LocalPhone(phone) is { } l ? $"{l[..3]}•••{l[^3..]}" : "";

    /// <summary>The network a number belongs to by its prefix (numbers can be ported, so the cashier can change it).</summary>
    public static string? GuessNetwork(string? phone)
    {
        var l = LocalPhone(phone);
        if (l is null) return null;
        return l[..3] switch
        {
            "024" or "025" or "053" or "054" or "055" or "059" => "MTN",
            "020" or "050" => "Telecel",
            "026" or "027" or "056" or "057" => "AT",
            _ => null
        };
    }

    public static string? Network(string? network) => Networks.FirstOrDefault(n => string.Equals(n, network?.Trim(), StringComparison.OrdinalIgnoreCase))
        ?? (string.Equals(network?.Trim(), "Vodafone", StringComparison.OrdinalIgnoreCase) ? "Telecel" : string.Equals(network?.Trim(), "AirtelTigo", StringComparison.OrdinalIgnoreCase) ? "AT" : null);

    public static string PaystackNetwork(string network) => network switch { "MTN" => "mtn", "Telecel" => "vod", "AT" => "atl", _ => throw new ArgumentException(network) };
    public static string HubtelChannel(string network) => network switch { "MTN" => "mtn-gh", "Telecel" => "vodafone-gh", "AT" => "tigo-gh", _ => throw new ArgumentException(network) };

    /// <summary>Our unique reference for a charge, e.g. OSP261209K7Q2M9X4TA.</summary>
    public static string NewReference(DateTimeOffset now)
    {
        const string alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
        var bytes = RandomNumberGenerator.GetBytes(10);
        return "OSP" + now.ToString("yyMMdd", CultureInfo.InvariantCulture) + new string(bytes.Select(b => alphabet[b % alphabet.Length]).ToArray());
    }

    /// <summary>Paystack signs each callback with HMAC-SHA512 of the raw body and the secret key (header x-paystack-signature).</summary>
    public static bool PaystackSignatureValid(string secret, string body, string? header)
    {
        if (string.IsNullOrEmpty(secret) || string.IsNullOrWhiteSpace(header)) return false;
        using var h = new HMACSHA512(Encoding.UTF8.GetBytes(secret));
        var expected = Encoding.ASCII.GetBytes(Convert.ToHexString(h.ComputeHash(Encoding.UTF8.GetBytes(body))).ToLowerInvariant());
        var given = Encoding.ASCII.GetBytes(header.Trim().ToLowerInvariant());
        return expected.Length == given.Length && CryptographicOperations.FixedTimeEquals(expected, given);
    }

    public static string PaystackSign(string secret, string body)
    {
        using var h = new HMACSHA512(Encoding.UTF8.GetBytes(secret));
        return Convert.ToHexString(h.ComputeHash(Encoding.UTF8.GetBytes(body))).ToLowerInvariant();
    }

    /// <summary>Paystack transaction status → ours. Anything not final stays pending.</summary>
    public static ChargeStatus PaystackStatus(string? status) => status?.ToLowerInvariant() switch
    {
        "success" => ChargeStatus.Succeeded,
        "failed" or "abandoned" or "reversed" => ChargeStatus.Failed,
        _ => ChargeStatus.Pending
    };

    /// <summary>Hubtel status-check answer → ours.</summary>
    public static ChargeStatus HubtelStatus(string? status) => status?.ToLowerInvariant() switch
    {
        "paid" or "success" or "successful" => ChargeStatus.Succeeded,
        "failed" or "cancelled" or "declined" => ChargeStatus.Failed,
        "refunded" => ChargeStatus.Refunded,
        _ => ChargeStatus.Pending
    };

    /// <summary>
    /// Whether a verified charge may pay what is being recorded: verified, for this bill/deposit/folio, for exactly this amount,
    /// and not already used by another payment. Returns the reason when not.
    /// </summary>
    public static string? CanClaim(GatewayCharge c, string purpose, Guid purposeId, decimal amount, Guid claimId)
    {
        if (c.ClaimedBy is { } by) return by == claimId ? null : "This payment was already recorded.";
        if (c.Status != ChargeStatus.Succeeded) return c.Status == ChargeStatus.Pending ? "The payer has not approved the payment yet." : $"This payment {(c.Status == ChargeStatus.Failed ? "failed" : "is " + c.Status.ToString().ToLowerInvariant())}.";
        if (c.Purpose != purpose || c.PurposeId != purposeId) return "This payment was made for something else.";
        if (Math.Abs(c.Amount - amount) > 0.004m) return $"The payment was for {c.Amount:N2}, not {amount:N2}.";
        return null;
    }

    /// <summary>Applies the provider's answer. Success is final; a late success after expiry or failure still counts (the money was taken).</summary>
    public static void Apply(GatewayCharge c, ProviderAnswer a, DateTimeOffset now)
    {
        if (a.TransactionId is not null) c.ProviderTransactionId = a.TransactionId;
        if (a.Fee is { } fee) c.Fee = fee;
        if (a.Message is not null) c.Message = a.Message.Length > 256 ? a.Message[..256] : a.Message;
        switch (a.Status)
        {
            case ChargeStatus.Succeeded when c.Status is ChargeStatus.Pending or ChargeStatus.Expired or ChargeStatus.Failed:
                c.Status = ChargeStatus.Succeeded; c.PaidAt = now; c.AwaitingOtp = false;
                c.Raise(new GatewayChargeSucceeded(c.CompanyId, c.BranchId, c.Id, c.Purpose, c.PurposeId, c.Amount, c.Provider, c.Network, c.ProviderTransactionId ?? c.Reference));
                break;
            case ChargeStatus.Failed when c.Status == ChargeStatus.Pending:
                c.Status = ChargeStatus.Failed; c.AwaitingOtp = false;
                break;
            case ChargeStatus.Pending when c.Status == ChargeStatus.Pending:
                c.AwaitingOtp = a.NeedsOtp;
                break;
        }
    }

    /// <summary>How much of a charge can still be refunded.</summary>
    public static decimal Refundable(GatewayCharge c) => c.Status is ChargeStatus.Succeeded or ChargeStatus.PartRefunded ? Math.Max(0m, c.Amount - c.Refunded) : 0m;

    // ================= GRA E-VAT =================

    /// <summary>Which levy slot (A–E) of GRA's invoice each of our tax codes goes into, e.g. "NHIL=A,GETF=B,COVID=C,CST=D,TL=E,TOURISM=E".</summary>
    public static Dictionary<string, char> LevyMap(string? setting)
    {
        var map = new Dictionary<string, char>(StringComparer.OrdinalIgnoreCase);
        foreach (var part in (setting ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var kv = part.Split('=', 2, StringSplitOptions.TrimEntries);
            if (kv.Length == 2 && kv[1].Length == 1 && kv[1][0] is >= 'A' and <= 'E') map[kv[0]] = kv[1][0];
        }
        return map;
    }

    /// <summary>
    /// The invoice body for GRA's E-VAT API (field names from GRA's integration document): totals, VAT, levies A–E and the items with
    /// their share of each levy. Taxes are split over taxable lines in proportion to their value; refunds go with flag REFUND and the
    /// original number. Settings decide the levy slots and which codes are VAT, so a change in the law is a setting, not a release.
    /// </summary>
    public static JsonObject GraInvoice(FiscalDocument d, string userName, Dictionary<string, char> levyMap, ISet<string> vatCodes)
    {
        decimal R(decimal v) => Math.Round(v, 2, MidpointRounding.AwayFromZero);
        var vat = d.Taxes.Where(t => vatCodes.Contains(t.Code)).Sum(t => t.Amount);
        var levies = new Dictionary<char, decimal> { ['A'] = 0, ['B'] = 0, ['C'] = 0, ['D'] = 0, ['E'] = 0 };
        foreach (var t in d.Taxes.Where(t => !vatCodes.Contains(t.Code)))
            if (levyMap.TryGetValue(t.Code, out var slot)) levies[slot] += t.Amount;
        var taxable = d.Lines.Where(l => !l.TaxExempt).Sum(l => l.LineTotal);
        var items = new JsonArray();
        foreach (var l in d.Lines)
        {
            var share = l.TaxExempt || taxable == 0 ? 0m : l.LineTotal / taxable;
            items.Add(new JsonObject
            {
                ["itemCode"] = l.Code, ["itemCategory"] = l.TaxExempt ? "EXM" : "", ["expireDate"] = "", ["description"] = l.Name,
                ["quantity"] = R(l.Qty), ["unitPrice"] = R(l.UnitPrice), ["discountAmount"] = R(l.Discount), ["batchCode"] = "",
                ["levyAmountA"] = R(levies['A'] * share), ["levyAmountB"] = R(levies['B'] * share), ["levyAmountC"] = R(levies['C'] * share),
                ["levyAmountD"] = R(levies['D'] * share), ["levyAmountE"] = R(levies['E'] * share)
            });
        }
        return new JsonObject
        {
            ["currency"] = "GHS", ["exchangeRate"] = 1, ["invoiceNumber"] = d.Number, ["totalLevy"] = R(levies.Values.Sum()), ["userName"] = userName,
            ["flag"] = d.Kind == "Refund" ? "REFUND" : "INVOICE", ["calculationType"] = d.PricesIncludeTax ? "INCLUSIVE" : "EXCLUSIVE",
            ["totalVat"] = R(vat), ["transactionDate"] = d.At.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture), ["totalAmount"] = R(d.Total),
            ["voucherAmount"] = 0, ["businessPartnerName"] = d.CustomerName ?? "Cash customer", ["businessPartnerTin"] = d.CustomerTin ?? "C0000000000",
            ["saleType"] = "NORMAL", ["discountType"] = "GENERAL", ["discountAmount"] = R(d.Discount), ["reference"] = d.OriginalNumber ?? "",
            ["groupReferenceId"] = "", ["purchaseOrderReference"] = "", ["items"] = items
        };
    }

    public sealed record GraStamp(string? SdcId, string? ReceiptNumber, string? Signature, string? QrText, string? Error);

    /// <summary>Reads GRA's answer wherever its fields sit (they are nested differently between versions): the SDC id, receipt number, signature and QR text.</summary>
    public static GraStamp ParseGra(string json)
    {
        try
        {
            var root = JsonNode.Parse(json);
            string? Find(params string[] names) => Search(root, names);
            var code = Find("code", "status");
            var sdc = Find("ysdcid", "sdcId", "sdc_id");
            var rec = Find("ysdcrecnum", "receiptNumber", "ysdcmrc");
            var sig = Find("ysdcregsig", "ysdcintdata", "signature");
            var qr = Find("qr_code", "qrCode", "qrcode");
            if (sdc is null && sig is null && qr is null) return new GraStamp(null, null, null, null, Find("message", "error", "detail") ?? $"GRA did not sign the invoice{(code is null ? "" : $" (code {code})")}.");
            return new GraStamp(sdc, rec, sig, qr, null);
        }
        catch (JsonException) { return new GraStamp(null, null, null, null, "GRA's answer could not be read."); }
    }

    private static string? Search(JsonNode? node, string[] names)
    {
        switch (node)
        {
            case JsonObject o:
                foreach (var (k, v) in o)
                    if (names.Any(n => string.Equals(n, k, StringComparison.OrdinalIgnoreCase)) && v is JsonValue jv && jv.ToString() is { Length: > 0 } s) return s;
                foreach (var (_, v) in o) if (Search(v, names) is { } found) return found;
                return null;
            case JsonArray a:
                foreach (var v in a) if (Search(v, names) is { } found) return found;
                return null;
            default: return null;
        }
    }

    public sealed record GraExtras(string? InternalData, string? Mrc, string? Time, int? Items);

    /// <summary>
    /// The rest of what a GRA receipt must show, read from what GRA answered and what was sent: the internal data, the machine code (MRC),
    /// GRA's own date and time, and how many lines were signed.
    /// </summary>
    public static GraExtras Extras(string? responseJson, string? requestJson)
    {
        string? intData = null, mrc = null, time = null; int? items = null;
        try
        {
            if (!string.IsNullOrWhiteSpace(responseJson))
            {
                var root = JsonNode.Parse(responseJson);
                intData = Search(root, new[] { "ysdcintdata", "internalData", "internal_data" });
                mrc = Search(root, new[] { "ysdcmrc", "mrc" });
                time = Search(root, new[] { "ysdctime", "ysdcmrctim", "fiscalTime" });
            }
        }
        catch (JsonException) { }
        try
        {
            if (!string.IsNullOrWhiteSpace(requestJson) && FindArray(JsonNode.Parse(requestJson), "items") is { } a) items = a.Count;
        }
        catch (JsonException) { }
        return new(intData, mrc, time, items);
    }

    private static JsonArray? FindArray(JsonNode? node, string name)
    {
        if (node is JsonObject o)
        {
            foreach (var (k, v) in o) if (string.Equals(k, name, StringComparison.OrdinalIgnoreCase) && v is JsonArray a) return a;
            foreach (var (_, v) in o) if (FindArray(v, name) is { } found) return found;
        }
        else if (node is JsonArray arr) foreach (var v in arr) if (FindArray(v, name) is { } found) return found;
        return null;
    }

    /// <summary>What is kept as GRA's "answer" for a training stamp, shaped like the real one so the receipt prints in full.</summary>
    public static string SimulatedResponse(GraStamp stamp, string body, DateTimeOffset now)
    {
        var hex = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("int:" + body)))[..24];
        var intData = string.Join("-", Enumerable.Range(0, 6).Select(i => hex.Substring(i * 4, 4)));
        return new JsonObject
        {
            ["simulated"] = true, ["ysdcid"] = stamp.SdcId, ["ysdcrecnum"] = stamp.ReceiptNumber, ["ysdcregsig"] = stamp.Signature, ["qr_code"] = stamp.QrText,
            ["ysdcintdata"] = intData, ["ysdcmrc"] = "SIMULATED", ["ysdctime"] = now.ToString("yyyy/MM/dd HH:mm:ss", CultureInfo.InvariantCulture),
        }.ToJsonString();
    }

    /// <summary>Training stamp: looks like the real one, says it is simulated, and changes with the invoice's content.</summary>
    public static GraStamp SimulatedStamp(string number, decimal total, string body)
    {
        var sig = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(body)))[..24];
        return new GraStamp("SIMULATED-SDC", $"SIM-{number}", sig, $"GRA E-VAT SIMULATED|{number}|{total.ToString("0.00", CultureInfo.InvariantCulture)}|{sig}", null);
    }

    /// <summary>Waits between attempts to sign an invoice: 1, 5, 15, 60 minutes, then hourly (GRA may be down; receipts still print).</summary>
    public static TimeSpan InvoiceBackoff(int attempts) => attempts switch { <= 1 => TimeSpan.FromMinutes(1), 2 => TimeSpan.FromMinutes(5), 3 => TimeSpan.FromMinutes(15), _ => TimeSpan.FromHours(1) };
}
