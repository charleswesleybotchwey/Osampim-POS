using Osampim.Shared.Domain;
using Osampim.Shared.Results;

namespace Osampim.Modules.Payments.Contracts;

/// <summary>What a gateway charge pays for. The owning module claims the charge when it records the payment.</summary>
public static class ChargePurposes
{
    public const string Order = "Order";           // a POS bill (Sales)
    public const string Deposit = "Deposit";       // a reservation deposit taken at the desk (FrontDesk)
    public const string Folio = "Folio";           // a payment on a guest folio (FrontDesk)
    public const string OnlineBooking = "OnlineBooking"; // a deposit paid by the guest on the booking site (applied automatically)
    public const string Event = "Event";           // an event's deposit or invoice (Events)
    public const string Invoice = "Invoice";       // a company (city-ledger) invoice (FrontDesk)
    public const string GuestFolio = "GuestFolio"; // the in-house guest paying their bill from their stay page (applied automatically)
    public const string Membership = "Membership"; // a membership invoice (Memberships; applied automatically)
    public static readonly string[] All = { Order, Deposit, Folio, OnlineBooking, Event, Invoice, GuestFolio, Membership };
}

/// <summary>Start a charge: a mobile-money prompt to the payer's phone, or a payment link (card or mobile money on the provider's page).</summary>
public sealed record StartCharge(Guid Id, Guid CompanyId, Guid BranchId, string Purpose, Guid PurposeId, string PurposeRef, decimal Amount, string Channel, string? Phone, string? Network,
    string? Email, string? PayerName, Guid? CreatedBy, string CreatedByName, string? ReturnUrl = null);

/// <summary>A charge as callers see it. NeedsOtp: the provider wants the one-time code sent to the payer. Status: Pending (waiting for the payer), Succeeded (verified with the provider), Failed, Expired, Refunded, PartRefunded.</summary>
public sealed record ChargeView(Guid Id, string Provider, string Channel, string? Network, string? PhoneMasked, decimal Amount, string Currency, string Purpose, Guid PurposeId, string PurposeRef,
    string Status, string? Message, string? CheckoutUrl, string? ProviderReference, decimal Fee, DateTimeOffset CreatedAt, DateTimeOffset? PaidAt, Guid? ClaimedBy, decimal Refunded, bool NeedsOtp = false);

/// <summary>A verified charge handed to the module recording the payment.</summary>
public sealed record ClaimedCharge(Guid ChargeId, string Provider, string? Network, string Reference, decimal Amount, decimal Fee);

public sealed record GatewayRefundResult(Guid RefundId, string Status, string? Reference, string Message);

/// <summary>
/// Electronic payments through the configured gateway (Paystack, Hubtel, or the simulator for training). A charge is only ever
/// "Succeeded" after the provider confirmed it (callback checked against the provider, or polling) — never from what the payer shows.
/// </summary>
public interface IGatewayCharges
{
    /// <summary>Whether a gateway is set up, and which (for the till and the booking site).</summary>
    Task<GatewayInfo> InfoAsync(Guid companyId, CancellationToken ct);
    Task<Result<ChargeView>> StartAsync(StartCharge request, CancellationToken ct);
    Task<ChargeView?> GetAsync(Guid companyId, Guid chargeId, CancellationToken ct);
    /// <summary>Asks the provider now (pending charges are also checked in the background).</summary>
    Task<ChargeView?> CheckAsync(Guid companyId, Guid chargeId, CancellationToken ct);
    /// <summary>Passes on the one-time code the payer received, when the provider asked for one (NeedsOtp).</summary>
    Task<Result<ChargeView>> SubmitOtpAsync(Guid companyId, Guid chargeId, string otp, CancellationToken ct);
    /// <summary>Charges started for a bill, deposit or folio (to finish one whose till was closed meanwhile).</summary>
    Task<IReadOnlyList<ChargeView>> ForPurposeAsync(Guid companyId, string purpose, Guid purposeId, CancellationToken ct);
    /// <summary>
    /// Ties a succeeded charge to the payment being recorded (<paramref name="claimId"/> = that payment's id). Refused when it is not verified,
    /// is for another bill/deposit/folio, is for another amount, or was already used by another payment. Repeating with the same claim id is harmless.
    /// </summary>
    Task<Result<ClaimedCharge>> ClaimAsync(Guid companyId, Guid chargeId, string purpose, Guid purposeId, decimal amount, Guid claimId, CancellationToken ct);
    /// <summary>Undoes a claim when the payment could not be saved after all.</summary>
    Task ReleaseAsync(Guid companyId, Guid chargeId, Guid claimId, CancellationToken ct);
    /// <summary>Sends money back through the provider (Paystack); providers without refunds answer with the reason and staff refund by hand.</summary>
    Task<Result<GatewayRefundResult>> RefundAsync(Guid companyId, Guid chargeId, decimal amount, string reason, Guid refundId, Guid? by, string byName, CancellationToken ct);
}

public sealed record GatewayInfo(bool Enabled, string Provider, bool MobileMoney, bool PaymentLinks, bool Refunds, IReadOnlyList<string> Networks, bool ManualMoMoAllowed);

/// <summary>Raised when a charge is verified with the provider. The booking site applies its deposits from it; others claim charges when recording payments.</summary>
public sealed record GatewayChargeSucceeded(Guid CompanyId, Guid BranchId, Guid ChargeId, string Purpose, Guid PurposeId, decimal Amount, string Provider, string? Network, string Reference) : DomainEvent;

// ---------- GRA e-invoicing ----------

/// <summary>The fiscal stamp GRA's E-VAT system returned for a bill or refund (printed on the receipt as text and QR code).</summary>
/// <summary>
/// InternalData, Mrc and FiscalTime are GRA's own values as returned (the receipt shows them unchanged); LineItemCount is how many lines were signed.
/// </summary>
public sealed record FiscalStamp(string Status, string? SdcId, string? ReceiptNumber, string? Signature, string? QrText, DateTimeOffset? SignedAt, string? Error,
    string? InternalData = null, string? Mrc = null, string? FiscalTime = null, int? LineItemCount = null);

public interface IFiscalReceipts
{
    /// <summary>Null when e-invoicing is off or the document was never queued.</summary>
    Task<FiscalStamp?> StampAsync(Guid companyId, string sourceType, Guid sourceId, CancellationToken ct);
}
