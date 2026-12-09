using Osampim.Shared.Domain;

namespace Osampim.Modules.Payments.Domain;

public enum ChargeStatus { Pending = 1, Succeeded = 2, Failed = 3, Expired = 4, Refunded = 5, PartRefunded = 6 }
public enum ChargeChannel { MobileMoney = 1, Link = 2 }
public enum RefundStatus { Pending = 1, Processed = 2, Failed = 3, Manual = 4 }
public enum InvoiceStatus { Pending = 1, Signed = 2, Failed = 3, Skipped = 4 }

/// <summary>
/// Money asked from a payer through the gateway. It becomes Succeeded only when the provider confirms it (we ask the provider
/// ourselves — callbacks only tell us when to ask), and it is claimed once by the payment it pays (bill, deposit, folio).
/// </summary>
public sealed class GatewayCharge : Entity
{
    public GatewayCharge() { }
    public GatewayCharge(Guid id) : base(id) { }
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public string Provider { get; set; } = string.Empty;
    public ChargeChannel Channel { get; set; }
    public string? Network { get; set; }
    public string? Phone { get; set; }
    public string? Email { get; set; }
    public string? PayerName { get; set; }
    public decimal Amount { get; set; }
    public string Currency { get; set; } = "GHS";
    public string Purpose { get; set; } = string.Empty;
    public Guid PurposeId { get; set; }
    public string PurposeRef { get; set; } = string.Empty;
    public ChargeStatus Status { get; set; } = ChargeStatus.Pending;
    /// <summary>Our reference sent to the provider (unique); the provider's own id comes back in ProviderTransactionId.</summary>
    public string Reference { get; set; } = string.Empty;
    public string? ProviderTransactionId { get; set; }
    public string? CheckoutUrl { get; set; }
    public string? Message { get; set; }
    public decimal Fee { get; set; }
    public decimal Refunded { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public string CreatedByName { get; set; } = string.Empty;
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? PaidAt { get; set; }
    public DateTimeOffset? LastCheckedAt { get; set; }
    public int Checks { get; set; }
    /// <summary>The provider asked for the one-time code the payer received (Paystack send_otp).</summary>
    public bool AwaitingOtp { get; set; }
    public Guid? ClaimedBy { get; set; }
    public DateTimeOffset? ClaimedAt { get; set; }
    public Guid? SettlementId { get; set; }
}

/// <summary>Money sent back to a payer for a charge (through the provider, or recorded as done by hand).</summary>
public sealed class GatewayRefund
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CompanyId { get; set; }
    public Guid ChargeId { get; set; }
    public decimal Amount { get; set; }
    public string Reason { get; set; } = string.Empty;
    public RefundStatus Status { get; set; } = RefundStatus.Pending;
    public string? ProviderReference { get; set; }
    public string? Message { get; set; }
    public Guid? RequestedBy { get; set; }
    public string RequestedByName { get; set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
}

/// <summary>A callback received from a provider, kept for troubleshooting (with whether its signature was right).</summary>
public sealed class GatewayEvent
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Provider { get; set; } = string.Empty;
    public string EventType { get; set; } = string.Empty;
    public string? Reference { get; set; }
    public bool SignatureValid { get; set; }
    public string Body { get; set; } = string.Empty;
    public string Outcome { get; set; } = string.Empty;
    public DateTimeOffset ReceivedAt { get; set; }
}

/// <summary>The provider paying collected money into the bank, less its fees: clears the gateway account.</summary>
public sealed class Settlement
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public string Provider { get; set; } = string.Empty;
    public DateOnly Date { get; set; }
    public decimal Gross { get; set; }
    public decimal Fees { get; set; }
    public decimal Net { get; set; }
    public int Charges { get; set; }
    public Guid BankAccountId { get; set; }
    public string? Reference { get; set; }
    public Guid? JournalId { get; set; }
    public DateTimeOffset RecordedAt { get; set; }
    public string RecordedByName { get; set; } = string.Empty;
}

/// <summary>A bill or refund to be signed by GRA's E-VAT system; the stamp is printed on the receipt.</summary>
public sealed class EInvoice
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public string SourceType { get; set; } = string.Empty;
    public Guid SourceId { get; set; }
    public string Number { get; set; } = string.Empty;
    public decimal Total { get; set; }
    public InvoiceStatus Status { get; set; } = InvoiceStatus.Pending;
    public int Attempts { get; set; }
    public DateTimeOffset NextAttemptAt { get; set; }
    public string? RequestJson { get; set; }
    public string? ResponseJson { get; set; }
    public string? SdcId { get; set; }
    public string? ReceiptNumber { get; set; }
    public string? Signature { get; set; }
    public string? QrText { get; set; }
    public DateTimeOffset? SignedAt { get; set; }
    public string? Error { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}
