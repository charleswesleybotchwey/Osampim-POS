using Osampim.Shared.Domain;
using Osampim.Shared.Results;

namespace Osampim.Modules.Crm.Contracts;

/// <summary>Where a guest spent money.</summary>
public static class ActivityChannels
{
    public const string Stay = "Stay";
    public const string Pos = "Pos";
    public const string Event = "Event";
}

/// <summary>
/// Raised by the front desk (check-out), POS (a bill closed or refunded) and events (final invoice) for a known guest. CRM records the visit and spend
/// and awards loyalty points. A refund or reversal carries a negative amount and <see cref="ReversalOfSourceId"/>. Handlers are idempotent by channel + source.
/// </summary>
public sealed record CustomerActivity(Guid CompanyId, Guid BranchId, Guid GuestId, string Channel, Guid SourceId, Guid? ReversalOfSourceId, string Reference, string Description,
    decimal Amount, DateTimeOffset At) : DomainEvent;

/// <summary>A bill using a coupon was paid in full.</summary>
public sealed record CouponRedeemed(Guid CompanyId, string Code, Guid OrderId, string OrderNumber, Guid? GuestId, decimal Discount, DateTimeOffset At) : DomainEvent;

public sealed record CouponQuote(Guid CouponId, string Code, string Description, string DiscountType, decimal DiscountValue, decimal Discount);

/// <summary>Coupons (discount codes) checked when a bill is priced.</summary>
public interface ICoupons
{
    /// <summary>The discount the code gives on <paramref name="subtotal"/> for this guest now, or why it cannot be used. <paramref name="excludeOrderId"/> is the bill itself (not counted as a use).</summary>
    Task<Result<CouponQuote>> QuoteAsync(Guid companyId, string code, Guid? guestId, decimal subtotal, Guid? excludeOrderId, CancellationToken ct);
}

public sealed record PointsRedemption(decimal Points, decimal Value, decimal BalanceAfter);

/// <summary>Paying with loyalty points and gift vouchers at the POS. Both are idempotent by payment id and can be reversed when the payment is.</summary>
public interface ILoyaltyWallet
{
    /// <summary>Takes points worth <paramref name="amount"/> (GH₵) from an enrolled guest.</summary>
    Task<Result<PointsRedemption>> RedeemPointsAsync(Guid companyId, Guid guestId, Guid paymentId, decimal amount, string reference, CancellationToken ct);
    Task ReversePointsAsync(Guid companyId, Guid paymentId, string reason, CancellationToken ct);
    /// <summary>Takes <paramref name="amount"/> from the voucher with this code (partial use leaves a balance). Returns the balance left.</summary>
    Task<Result<decimal>> RedeemVoucherAsync(Guid companyId, string code, Guid paymentId, decimal amount, string reference, CancellationToken ct);
    Task ReverseVoucherAsync(Guid companyId, Guid paymentId, string reason, CancellationToken ct);
}

/// <summary>A service message (booking confirmation, receipt) rather than marketing: no consent needed, sent once per key.</summary>
public sealed record TransactionalMessage(Guid CompanyId, Guid? GuestId, string Channel, string To, string? Subject, string Body, string Key);

/// <summary>Queues service messages on the CRM outbox (e-mail, SMS, WhatsApp) using the installation's messaging settings.</summary>
public interface ITransactionalMessages
{
    /// <summary>False when the address is not usable for the channel; a repeated key is ignored (true).</summary>
    Task<bool> QueueAsync(TransactionalMessage message, CancellationToken ct);
}
