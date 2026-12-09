using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Configuration;
using Osampim.Modules.Payments.Domain;

namespace Osampim.Modules.Payments.Services;

/// <summary>What the provider said when a charge was started or checked.</summary>
public sealed record ProviderAnswer(ChargeStatus Status, string? TransactionId, string? Message, decimal? Amount = null, decimal? Fee = null, string? CheckoutUrl = null, bool NeedsOtp = false);
public sealed record ProviderRefundAnswer(RefundStatus Status, string? Reference, string Message);
/// <summary>A callback as the provider sent it: whose charge it is about and whether it really came from the provider.</summary>
public sealed record ProviderCallback(bool SignatureValid, string EventType, string? Reference);

/// <summary>A payment gateway. Every status it reports comes from the provider's own API, never from the payer.</summary>
public interface IPaymentProvider
{
    string Name { get; }
    bool MobileMoney { get; }
    bool PaymentLinks { get; }
    bool Refunds { get; }
    Task<ProviderAnswer> StartMobileMoneyAsync(GatewayCharge charge, string? callbackUrl, CancellationToken ct);
    Task<ProviderAnswer> StartLinkAsync(GatewayCharge charge, string callbackUrl, string? returnUrl, CancellationToken ct);
    Task<ProviderAnswer> SubmitOtpAsync(GatewayCharge charge, string otp, CancellationToken ct);
    Task<ProviderAnswer> CheckAsync(GatewayCharge charge, CancellationToken ct);
    Task<ProviderRefundAnswer> RefundAsync(GatewayCharge charge, decimal amount, string reason, CancellationToken ct);
    Task<ProviderRefundAnswer> RefundStatusAsync(GatewayRefund refund, CancellationToken ct);
    ProviderCallback ReadCallback(string body, Func<string, string?> header);
}

/// <summary>The provider chosen in configuration (Payments:Provider = Paystack, Hubtel or Simulated); null when none is set up.</summary>
public sealed class ProviderRegistry
{
    private readonly IEnumerable<IPaymentProvider> _all;
    private readonly IConfiguration _config;
    public ProviderRegistry(IEnumerable<IPaymentProvider> all, IConfiguration config) { _all = all; _config = config; }

    public IPaymentProvider? Active
    {
        get
        {
            var name = _config["Payments:Provider"];
            if (string.IsNullOrWhiteSpace(name)) return null;
            var p = _all.FirstOrDefault(x => string.Equals(x.Name, name.Trim(), StringComparison.OrdinalIgnoreCase));
            return p is not null && Configured(p) ? p : null;
        }
    }

    public IPaymentProvider? Named(string name) => _all.FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));

    private bool Configured(IPaymentProvider p) => p.Name switch
    {
        "Paystack" => !string.IsNullOrWhiteSpace(_config["Payments:Paystack:SecretKey"]),
        "Hubtel" => !string.IsNullOrWhiteSpace(_config["Payments:Hubtel:ApiId"]) && !string.IsNullOrWhiteSpace(_config["Payments:Hubtel:ApiKey"]) && !string.IsNullOrWhiteSpace(_config["Payments:Hubtel:MerchantAccount"]),
        _ => true
    };
}

internal static class Json
{
    public static string? Str(JsonNode? n, params string[] path)
    {
        foreach (var p in path) { if (n is not JsonObject o) return null; n = o.FirstOrDefault(kv => string.Equals(kv.Key, p, StringComparison.OrdinalIgnoreCase)).Value; }
        return n is JsonValue v ? v.ToString() : null;
    }

    public static decimal? Num(JsonNode? n, params string[] path) =>
        decimal.TryParse(Str(n, path), System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var d) ? d : null;

    public static async Task<(bool Ok, JsonNode? Body, string Raw)> ReadAsync(HttpResponseMessage res, CancellationToken ct)
    {
        var raw = await res.Content.ReadAsStringAsync(ct);
        JsonNode? body = null;
        try { body = string.IsNullOrWhiteSpace(raw) ? null : JsonNode.Parse(raw); } catch (JsonException) { }
        return (res.IsSuccessStatusCode, body, raw);
    }
}

/// <summary>
/// Paystack (Ghana): mobile money through POST /charge (mtn, vod for Telecel, atl for AT), payment links through /transaction/initialize,
/// verification with GET /transaction/verify/{reference}, refunds with POST /refund. Callbacks are signed (HMAC-SHA512 of the body with the secret key).
/// </summary>
public sealed class PaystackProvider : IPaymentProvider
{
    private readonly IHttpClientFactory _http;
    private readonly IConfiguration _config;
    public PaystackProvider(IHttpClientFactory http, IConfiguration config) { _http = http; _config = config; }

    public string Name => "Paystack";
    public bool MobileMoney => true;
    public bool PaymentLinks => true;
    public bool Refunds => true;
    private string Secret => _config["Payments:Paystack:SecretKey"] ?? "";

    private HttpClient Client()
    {
        var c = _http.CreateClient("payments");
        c.BaseAddress = new Uri((_config["Payments:Paystack:BaseUrl"] ?? "https://api.paystack.co").TrimEnd('/') + "/");
        c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Secret);
        return c;
    }

    private static ProviderAnswer FromTransaction(JsonNode? data, string? fallbackMessage)
    {
        var status = Json.Str(data, "status");
        var amount = Json.Num(data, "amount") is { } a ? PaymentsMath.FromMinor((long)a) : (decimal?)null;
        var fee = Json.Num(data, "fees") is { } f ? PaymentsMath.FromMinor((long)f) : (decimal?)null;
        var message = Json.Str(data, "display_text") ?? Json.Str(data, "gateway_response") ?? Json.Str(data, "message") ?? fallbackMessage;
        var otp = string.Equals(status, "send_otp", StringComparison.OrdinalIgnoreCase);
        return new ProviderAnswer(PaymentsMath.PaystackStatus(status), Json.Str(data, "id"), otp ? (message ?? "Enter the code sent to the payer's phone.") : message, amount, fee, null, otp);
    }

    public async Task<ProviderAnswer> StartMobileMoneyAsync(GatewayCharge c, string? callbackUrl, CancellationToken ct)
    {
        var res = await Client().PostAsJsonAsync("charge", new
        {
            email = c.Email, amount = PaymentsMath.ToMinor(c.Amount), currency = c.Currency, reference = c.Reference,
            mobile_money = new { phone = PaymentsMath.LocalPhone(c.Phone), provider = PaymentsMath.PaystackNetwork(c.Network!) },
            metadata = new { purpose = c.Purpose, purpose_ref = c.PurposeRef }
        }, ct);
        var (ok, body, _) = await Json.ReadAsync(res, ct);
        if (!ok && (int)res.StatusCode is >= 400 and < 500) return new ProviderAnswer(ChargeStatus.Failed, null, Json.Str(body, "message") ?? "Paystack refused the request.");
        if (!ok) return new ProviderAnswer(ChargeStatus.Pending, null, "Waiting for Paystack.");
        return FromTransaction(body?["data"], Json.Str(body, "message"));
    }

    public async Task<ProviderAnswer> StartLinkAsync(GatewayCharge c, string callbackUrl, string? returnUrl, CancellationToken ct)
    {
        var res = await Client().PostAsJsonAsync("transaction/initialize", new
        {
            email = c.Email, amount = PaymentsMath.ToMinor(c.Amount), currency = c.Currency, reference = c.Reference, callback_url = returnUrl ?? callbackUrl,
            channels = new[] { "card", "mobile_money" }, metadata = new { purpose = c.Purpose, purpose_ref = c.PurposeRef }
        }, ct);
        var (ok, body, _) = await Json.ReadAsync(res, ct);
        var url = Json.Str(body, "data", "authorization_url");
        if (!ok || url is null) return new ProviderAnswer(ChargeStatus.Failed, null, Json.Str(body, "message") ?? "Paystack could not create the payment page.");
        return new ProviderAnswer(ChargeStatus.Pending, Json.Str(body, "data", "access_code"), "Waiting for the payer to pay on the payment page.", CheckoutUrl: url);
    }

    public async Task<ProviderAnswer> SubmitOtpAsync(GatewayCharge c, string otp, CancellationToken ct)
    {
        var res = await Client().PostAsJsonAsync("charge/submit_otp", new { otp, reference = c.Reference }, ct);
        var (ok, body, _) = await Json.ReadAsync(res, ct);
        if (!ok) return new ProviderAnswer(ChargeStatus.Pending, null, Json.Str(body, "message") ?? "Paystack did not accept the code.", NeedsOtp: true);
        return FromTransaction(body?["data"], Json.Str(body, "message"));
    }

    public async Task<ProviderAnswer> CheckAsync(GatewayCharge c, CancellationToken ct)
    {
        var res = await Client().GetAsync($"transaction/verify/{Uri.EscapeDataString(c.Reference)}", ct);
        var (ok, body, _) = await Json.ReadAsync(res, ct);
        if (!ok) return new ProviderAnswer(ChargeStatus.Pending, null, null);   // not found yet, or Paystack unreachable: ask again later
        var a = FromTransaction(body?["data"], null);
        // A success for another amount or currency is not ours to accept.
        if (a.Status == ChargeStatus.Succeeded && (a.Amount != c.Amount || !string.Equals(Json.Str(body?["data"], "currency"), c.Currency, StringComparison.OrdinalIgnoreCase)))
            return a with { Status = ChargeStatus.Failed, Message = $"Paystack reports {a.Amount:N2} {Json.Str(body?["data"], "currency")}, not {c.Amount:N2} {c.Currency}." };
        return a;
    }

    private static RefundStatus RefundState(string? s) => s?.ToLowerInvariant() switch
    {
        "processed" => RefundStatus.Processed,
        "failed" => RefundStatus.Failed,
        "needs-attention" => RefundStatus.Manual,
        _ => RefundStatus.Pending
    };

    public async Task<ProviderRefundAnswer> RefundAsync(GatewayCharge c, decimal amount, string reason, CancellationToken ct)
    {
        var res = await Client().PostAsJsonAsync("refund", new { transaction = c.Reference, amount = PaymentsMath.ToMinor(amount), currency = c.Currency, merchant_note = reason }, ct);
        var (ok, body, _) = await Json.ReadAsync(res, ct);
        if (!ok) return new ProviderRefundAnswer(RefundStatus.Failed, null, Json.Str(body, "message") ?? "Paystack refused the refund.");
        return new ProviderRefundAnswer(RefundState(Json.Str(body, "data", "status")), Json.Str(body, "data", "id"), Json.Str(body, "message") ?? "Refund sent to Paystack.");
    }

    public async Task<ProviderRefundAnswer> RefundStatusAsync(GatewayRefund r, CancellationToken ct)
    {
        if (r.ProviderReference is null) return new ProviderRefundAnswer(r.Status, null, r.Message ?? "");
        var res = await Client().GetAsync($"refund/{Uri.EscapeDataString(r.ProviderReference)}", ct);
        var (ok, body, _) = await Json.ReadAsync(res, ct);
        if (!ok) return new ProviderRefundAnswer(RefundStatus.Pending, r.ProviderReference, r.Message ?? "");
        return new ProviderRefundAnswer(RefundState(Json.Str(body, "data", "status")), r.ProviderReference, Json.Str(body, "message") ?? "");
    }

    public ProviderCallback ReadCallback(string body, Func<string, string?> header)
    {
        var valid = PaymentsMath.PaystackSignatureValid(Secret, body, header("x-paystack-signature"));
        JsonNode? n = null;
        try { n = JsonNode.Parse(body); } catch (JsonException) { }
        return new ProviderCallback(valid, Json.Str(n, "event") ?? "unknown", Json.Str(n, "data", "reference") ?? Json.Str(n, "data", "transaction_reference"));
    }
}

/// <summary>
/// Hubtel: mobile money with the Receive Money API (mtn-gh, vodafone-gh, tigo-gh), payment links with Online Checkout, confirmation with the
/// Transaction Status API. Hubtel's callbacks are not signed, so a callback only makes us ask the status API. Hubtel's API has no refunds:
/// staff send the money back and record it.
/// </summary>
public sealed class HubtelProvider : IPaymentProvider
{
    private readonly IHttpClientFactory _http;
    private readonly IConfiguration _config;
    public HubtelProvider(IHttpClientFactory http, IConfiguration config) { _http = http; _config = config; }

    public string Name => "Hubtel";
    public bool MobileMoney => true;
    public bool PaymentLinks => true;
    public bool Refunds => false;
    private string Merchant => _config["Payments:Hubtel:MerchantAccount"] ?? "";

    private HttpClient Client()
    {
        var c = _http.CreateClient("payments");
        var token = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{_config["Payments:Hubtel:ApiId"]}:{_config["Payments:Hubtel:ApiKey"]}"));
        c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic", token);
        return c;
    }

    private string Url(string key, string fallback) => (_config[$"Payments:Hubtel:{key}"] ?? fallback).TrimEnd('/');

    public async Task<ProviderAnswer> StartMobileMoneyAsync(GatewayCharge c, string? callbackUrl, CancellationToken ct)
    {
        var res = await Client().PostAsJsonAsync($"{Url("ReceiveUrl", "https://rmp.hubtel.com/merchantaccount/merchants")}/{Merchant}/receive/mobilemoney", new
        {
            CustomerName = c.PayerName ?? "Customer", CustomerMsisdn = PaymentsMath.IntlPhone(c.Phone), CustomerEmail = c.Email,
            Channel = PaymentsMath.HubtelChannel(c.Network!), Amount = c.Amount, PrimaryCallbackUrl = callbackUrl ?? "",
            Description = $"{c.Purpose} {c.PurposeRef}", ClientReference = c.Reference
        }, ct);
        var (ok, body, _) = await Json.ReadAsync(res, ct);
        var code = Json.Str(body, "ResponseCode");
        var message = Json.Str(body, "Data", "Description") ?? Json.Str(body, "Message");
        if (code == "0001") return new ProviderAnswer(ChargeStatus.Pending, Json.Str(body, "Data", "TransactionId"), "Waiting for the payer to approve on their phone.", Fee: Json.Num(body, "Data", "Charges"));
        if (code == "0000") return new ProviderAnswer(ChargeStatus.Pending, Json.Str(body, "Data", "TransactionId"), "Hubtel accepted the payment; confirming.");
        if (!ok && (int)res.StatusCode >= 500) return new ProviderAnswer(ChargeStatus.Pending, null, "Waiting for Hubtel.");
        return new ProviderAnswer(ChargeStatus.Failed, null, message ?? $"Hubtel refused the request{(code is null ? "" : $" ({code})")}.");
    }

    public async Task<ProviderAnswer> StartLinkAsync(GatewayCharge c, string callbackUrl, string? returnUrl, CancellationToken ct)
    {
        var res = await Client().PostAsJsonAsync(Url("CheckoutUrl", "https://payproxyapi.hubtel.com/items/initiate"), new
        {
            totalAmount = c.Amount, description = $"{c.Purpose} {c.PurposeRef}", callbackUrl, returnUrl = returnUrl ?? callbackUrl,
            cancellationUrl = returnUrl ?? callbackUrl, merchantAccountNumber = Merchant, clientReference = c.Reference
        }, ct);
        var (ok, body, _) = await Json.ReadAsync(res, ct);
        var url = Json.Str(body, "data", "checkoutUrl");
        if (!ok || url is null) return new ProviderAnswer(ChargeStatus.Failed, null, Json.Str(body, "message") ?? "Hubtel could not create the payment page.");
        return new ProviderAnswer(ChargeStatus.Pending, Json.Str(body, "data", "checkoutId"), "Waiting for the payer to pay on the payment page.", CheckoutUrl: url);
    }

    public Task<ProviderAnswer> SubmitOtpAsync(GatewayCharge c, string otp, CancellationToken ct) =>
        Task.FromResult(new ProviderAnswer(ChargeStatus.Pending, null, "Hubtel does not use codes; the payer approves on their phone."));

    public async Task<ProviderAnswer> CheckAsync(GatewayCharge c, CancellationToken ct)
    {
        var res = await Client().GetAsync($"{Url("StatusUrl", "https://api-txnstatus.hubtel.com/transactions")}/{Merchant}/status?clientReference={Uri.EscapeDataString(c.Reference)}", ct);
        var (ok, body, _) = await Json.ReadAsync(res, ct);
        if (!ok) return new ProviderAnswer(ChargeStatus.Pending, null, null);
        var data = body?["data"];
        var status = PaymentsMath.HubtelStatus(Json.Str(data, "status"));
        var amount = Json.Num(data, "amount");
        if (status == ChargeStatus.Succeeded && amount is { } a && a != c.Amount)
            return new ProviderAnswer(ChargeStatus.Failed, Json.Str(data, "transactionId"), $"Hubtel reports {a:N2}, not {c.Amount:N2}.");
        return new ProviderAnswer(status, Json.Str(data, "transactionId"), null, amount, Json.Num(data, "charges"));
    }

    public Task<ProviderRefundAnswer> RefundAsync(GatewayCharge c, decimal amount, string reason, CancellationToken ct) =>
        Task.FromResult(new ProviderRefundAnswer(RefundStatus.Manual, null, "Hubtel has no refund API: send the money back from the Hubtel dashboard, then mark this refund done."));

    public Task<ProviderRefundAnswer> RefundStatusAsync(GatewayRefund r, CancellationToken ct) => Task.FromResult(new ProviderRefundAnswer(r.Status, r.ProviderReference, r.Message ?? ""));

    public ProviderCallback ReadCallback(string body, Func<string, string?> header)
    {
        JsonNode? n = null;
        try { n = JsonNode.Parse(body); } catch (JsonException) { }
        return new ProviderCallback(false, Json.Str(n, "ResponseCode") ?? "callback", Json.Str(n, "Data", "ClientReference") ?? Json.Str(n, "clientReference") ?? Json.Str(n, "Data", "clientReference"));
    }
}

/// <summary>
/// Training and testing gateway: no money moves. Numbers ending 000 are declined, numbers ending 111 never answer (the prompt lapses),
/// others are approved when first checked. Payment links open a page on this server with a "Pay" button. Fee: 1%.
/// </summary>
public sealed class SimulatedProvider : IPaymentProvider
{
    public string Name => "Simulated";
    public bool MobileMoney => true;
    public bool PaymentLinks => true;
    public bool Refunds => true;
    public const string PaidMark = "SIM-PAID-";

    private static decimal Fee(decimal amount) => Math.Round(amount * 0.01m, 2, MidpointRounding.AwayFromZero);

    public Task<ProviderAnswer> StartMobileMoneyAsync(GatewayCharge c, string? callbackUrl, CancellationToken ct) => Task.FromResult(
        c.Phone?.EndsWith("000") == true
            ? new ProviderAnswer(ChargeStatus.Failed, null, "Declined by the payer (simulated).")
            : c.Phone?.EndsWith("999") == true
                ? new ProviderAnswer(ChargeStatus.Pending, "SIM-" + c.Reference, "Enter the code sent to the payer's phone (simulated: 123456).", NeedsOtp: true)
                : new ProviderAnswer(ChargeStatus.Pending, "SIM-" + c.Reference, "Prompt sent to the payer's phone (simulated)."));

    public Task<ProviderAnswer> StartLinkAsync(GatewayCharge c, string callbackUrl, string? returnUrl, CancellationToken ct) =>
        Task.FromResult(new ProviderAnswer(ChargeStatus.Pending, "SIM-" + c.Reference, "Waiting for the payer to pay on the payment page (simulated).",
            CheckoutUrl: $"{callbackUrl.Replace("/simulated", "/simulated/pay")}?reference={Uri.EscapeDataString(c.Reference)}{(returnUrl is null ? "" : "&return=" + Uri.EscapeDataString(returnUrl))}"));

    public Task<ProviderAnswer> SubmitOtpAsync(GatewayCharge c, string otp, CancellationToken ct) => Task.FromResult(otp.Trim() == "123456"
        ? new ProviderAnswer(ChargeStatus.Pending, "SIM-" + c.Reference, "Code accepted (simulated).")
        : new ProviderAnswer(ChargeStatus.Pending, c.ProviderTransactionId, "That code is wrong (simulated: 123456).", NeedsOtp: true));

    public Task<ProviderAnswer> CheckAsync(GatewayCharge c, CancellationToken ct)
    {
        if (c.AwaitingOtp || c.Phone?.EndsWith("111") == true) return Task.FromResult(new ProviderAnswer(ChargeStatus.Pending, c.ProviderTransactionId, null, NeedsOtp: c.AwaitingOtp));
        if (c.Channel == ChargeChannel.Link && c.ProviderTransactionId?.StartsWith(PaidMark) != true) return Task.FromResult(new ProviderAnswer(ChargeStatus.Pending, c.ProviderTransactionId, null));
        return Task.FromResult(new ProviderAnswer(ChargeStatus.Succeeded, c.ProviderTransactionId, "Approved (simulated).", c.Amount, Fee(c.Amount)));
    }

    public Task<ProviderRefundAnswer> RefundAsync(GatewayCharge c, decimal amount, string reason, CancellationToken ct) =>
        Task.FromResult(new ProviderRefundAnswer(RefundStatus.Processed, "SIMR-" + Guid.NewGuid().ToString("N")[..10].ToUpperInvariant(), "Refunded (simulated)."));

    public Task<ProviderRefundAnswer> RefundStatusAsync(GatewayRefund r, CancellationToken ct) => Task.FromResult(new ProviderRefundAnswer(RefundStatus.Processed, r.ProviderReference, r.Message ?? ""));

    public ProviderCallback ReadCallback(string body, Func<string, string?> header)
    {
        JsonNode? n = null;
        try { n = JsonNode.Parse(body); } catch (JsonException) { }
        return new ProviderCallback(true, "simulated", Json.Str(n, "reference"));
    }
}
