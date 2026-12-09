using Osampim.Modules.Payments.Contracts;

namespace Osampim.Modules.Payments.Dtos;

public sealed record PaymentsOverviewDto(string? Provider, bool Refunds, string EvatMode, int PaidToday, decimal CollectedToday, int Pending, int Unapplied, decimal UnappliedAmount,
    int RefundsToFinish, int Unsettled, decimal UnsettledGross, decimal UnsettledFees, int InvoicesWaiting, int InvoicesSignedToday);

/// <summary>Started from the till, the desk or the booking site. Channel: MobileMoney (prompt to the phone) or Link (card or mobile money on the provider's page).</summary>
public sealed record StartChargeRequest(Guid? Id, Guid? BranchId, string Purpose, Guid PurposeId, string PurposeRef, decimal Amount, string Channel, string? Phone, string? Network,
    string? Email, string? PayerName);

public sealed record OtpRequest(string Otp);
public sealed record ChargeRefundRequest(decimal Amount, string Reason, Guid? RefundId);
public sealed record CompleteRefundRequest(string Reference);

public sealed record RefundDto(Guid Id, Guid ChargeId, string Provider, string PurposeRef, string? PhoneMasked, string? Network, decimal Amount, string Reason, string Status,
    string? ProviderReference, string? Message, string RequestedByName, DateTimeOffset CreatedAt, DateTimeOffset? CompletedAt);

public sealed record SettlementPreviewDto(string Provider, DateOnly UpTo, int Count, decimal Gross, decimal Fees, decimal Net, IReadOnlyList<ChargeView> Charges);
/// <summary>NetReceived: what reached the bank (defaults to gross − fees); ChargeIds: settle exactly these instead of everything paid up to UpTo.</summary>
public sealed record RecordSettlementRequest(Guid? BranchId, string? Provider, DateOnly Date, DateOnly UpTo, Guid BankAccountId, decimal? NetReceived, string? Reference, IReadOnlyList<Guid>? ChargeIds);
public sealed record SettlementDto(Guid Id, string Provider, DateOnly Date, decimal Gross, decimal Fees, decimal Net, int Charges, Guid BankAccountId, string? Reference, Guid? JournalId,
    DateTimeOffset RecordedAt, string RecordedByName);

public sealed record CallbackDto(Guid Id, string Provider, string EventType, string? Reference, bool SignatureValid, string Outcome, DateTimeOffset ReceivedAt);

public sealed record EInvoiceDto(Guid Id, string SourceType, Guid SourceId, string Number, decimal Total, string Status, int Attempts, string? SdcId, string? ReceiptNumber, string? Signature,
    string? QrText, DateTimeOffset? SignedAt, string? Error, DateTimeOffset CreatedAt);
public sealed record EInvoiceDetailDto(Guid Id, string Number, string Status, string? RequestJson, string? ResponseJson, string? Error);

/// <summary>The till's view of the gateway: whether prompts can be sent and whether this user may still record mobile money by hand.</summary>
public sealed record GatewayStatusDto(bool Enabled, string Provider, bool MobileMoney, bool PaymentLinks, bool Refunds, IReadOnlyList<string> Networks, bool ManualMoMoAllowed, string EvatMode);
