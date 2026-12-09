using Microsoft.Extensions.Logging;
using Osampim.Modules.Crm.Contracts;
using Osampim.Modules.FrontDesk.Contracts;
using Osampim.Modules.Payments.Contracts;
using Osampim.Modules.Sales.Events;
using Osampim.Shared.Abstractions;
using Osampim.Shared.Domain;

namespace Osampim.Modules.Automation.Services;

/// <summary>
/// Sprint 5.3 — turns what happens in the other modules into rule triggers. Values whose names start with "_" only identify the event (so a
/// redelivered event acts once) and are never shown.
/// </summary>
public sealed class AutomationHandlers :
    IDomainEventHandler<OrderClosed>, IDomainEventHandler<OrderRefunded>, IDomainEventHandler<OrderVoided>, IDomainEventHandler<OrderPaymentReversed>,
    IDomainEventHandler<CashSessionClosed>, IDomainEventHandler<ReservationChanged>, IDomainEventHandler<StayRoomReleased>, IDomainEventHandler<GuestIssueReported>,
    IDomainEventHandler<GatewayChargeSucceeded>, IDomainEventHandler<CouponRedeemed>, IDomainEventHandler<ClockWentOffline>, IDomainEventHandler<KeyCardLost>
{
    private readonly RuleEngine _engine;
    private readonly IClock _clock;
    private readonly ILogger<AutomationHandlers> _log;
    public AutomationHandlers(RuleEngine engine, IClock clock, ILogger<AutomationHandlers> log) { _engine = engine; _clock = clock; _log = log; }

    /// <summary>Rules never hold up the other modules' handlers: a failure is logged and the event goes on.</summary>
    private async Task Run(string trigger, Guid company, Guid? branch, string? link, params (string, object?)[] values)
    {
        try { await _engine.RunAsync(new EventFacts(trigger, company, branch, values.ToDictionary(v => v.Item1, v => v.Item2), link), CancellationToken.None); }
        catch (Exception ex) { _log.LogWarning(ex, "Rules for {Trigger} could not run", trigger); }
    }

    public Task HandleAsync(OrderClosed e, CancellationToken ct) => Run("order.closed", e.CompanyId, e.BranchId, null,
        ("_id", e.OrderId), ("number", e.Number), ("total", e.Total), ("tax", e.TaxTotal), ("items", e.Lines.Sum(l => l.Qty)), ("roomCharge", e.RoomCharges is { Count: > 0 }));

    public Task HandleAsync(OrderRefunded e, CancellationToken ct) => Run("order.refunded", e.CompanyId, e.BranchId, null,
        ("_id", e.RefundId), ("refund", e.RefundNumber), ("order", e.OrderNumber), ("amount", e.Amount), ("restocked", e.RestockItems));

    public Task HandleAsync(OrderVoided e, CancellationToken ct) => Run("order.voided", e.CompanyId, e.BranchId, null,
        ("_id", e.OrderId), ("order", e.Number), ("reason", e.Reason));

    public Task HandleAsync(OrderPaymentReversed e, CancellationToken ct) => Run("payment.reversed", e.CompanyId, e.BranchId, null,
        ("_id", e.ReversalId), ("order", e.Number), ("stillPaid", e.StillClosed));

    public Task HandleAsync(CashSessionClosed e, CancellationToken ct) => Run("till.closed", e.CompanyId, e.BranchId, "/reports",
        ("_id", e.SessionId), ("session", e.Number), ("expected", e.ExpectedCash), ("counted", e.CountedCash), ("variance", e.Variance),
        ("short", e.Variance < 0 ? -e.Variance : 0m), ("over", e.Variance > 0 ? e.Variance : 0m));

    public Task HandleAsync(ReservationChanged e, CancellationToken ct) => Run("reservation.changed", e.CompanyId, e.BranchId, "/frontdesk",
        ("_id", e.ReservationId), ("number", e.Number), ("status", e.Status), ("source", e.Source), ("arrival", e.Arrival.ToString("yyyy-MM-dd")),
        ("departure", e.Departure.ToString("yyyy-MM-dd")), ("nights", (decimal)(e.Departure.DayNumber - e.Arrival.DayNumber)), ("deposit", e.DepositRequired), ("depositDue", e.DepositBalance));

    public Task HandleAsync(StayRoomReleased e, CancellationToken ct) => Run("stay.ended", e.CompanyId, e.BranchId, "/frontdesk",
        ("_id", e.StayId), ("_room", e.RoomId), ("room", e.RoomNumber), ("guest", e.GuestName), ("reason", e.Reason));

    public Task HandleAsync(GuestIssueReported e, CancellationToken ct) => Run("guest.issue", e.CompanyId, e.BranchId, "/maintenance",
        ("_id", e.RequestId), ("room", e.RoomNumber), ("guest", e.GuestName), ("details", e.Details));

    public Task HandleAsync(GatewayChargeSucceeded e, CancellationToken ct) => Run("payment.received", e.CompanyId, e.BranchId, "/payments",
        ("_id", e.ChargeId), ("amount", e.Amount), ("purpose", e.Purpose), ("provider", e.Provider), ("network", e.Network ?? ""), ("reference", e.Reference));

    public Task HandleAsync(CouponRedeemed e, CancellationToken ct) => Run("coupon.redeemed", e.CompanyId, null, "/crm",
        ("_id", e.OrderId), ("code", e.Code), ("order", e.OrderNumber), ("discount", e.Discount));

    public Task HandleAsync(ClockWentOffline e, CancellationToken ct) => Run("clock.offline", e.CompanyId, e.BranchId, "/settings/devices",
        ("_id", e.DeviceId), ("_at", e.LastSeenAt), ("clock", e.Name),
        ("lastSeen", e.LastSeenAt is { } s ? TimeZoneInfo.ConvertTime(s, _clock.TimeZone).ToString("dd MMM HH:mm") : "never"));

    public Task HandleAsync(KeyCardLost e, CancellationToken ct) => Run("key.lost", e.CompanyId, e.BranchId, "/frontdesk/keys",
        ("_id", e.KeyId), ("room", e.RoomNumber), ("guest", e.GuestName), ("card", e.CardNumber ?? ""));
}
