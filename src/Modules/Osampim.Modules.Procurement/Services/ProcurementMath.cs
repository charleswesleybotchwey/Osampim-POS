using Osampim.Modules.Procurement.Domain;

namespace Osampim.Modules.Procurement.Services;

/// <summary>The pure rules of procurement: line and order totals, receiving status, the three-way invoice match, debit notes on returns, budget use.</summary>
public static class ProcurementMath
{
    public static decimal R2(decimal v) => Math.Round(v, 2, MidpointRounding.AwayFromZero);

    public static (decimal Net, decimal Tax) Line(decimal qty, decimal unitPrice, decimal taxRate)
    {
        var net = R2(qty * unitPrice);
        return (net, R2(net * taxRate / 100m));
    }

    public static void Totals(PurchaseOrder po)
    {
        po.Subtotal = 0; po.TaxTotal = 0;
        foreach (var l in po.Lines) { var (n, t) = Line(l.Qty, l.UnitPrice, l.TaxRate); po.Subtotal += n; po.TaxTotal += t; }
        po.Total = po.Subtotal + po.TaxTotal;
    }

    public static decimal NetReceived(PurchaseOrderLine l) => l.QtyReceived - l.QtyReturned;
    public static decimal Outstanding(PurchaseOrderLine l) => Math.Max(0, l.Qty - NetReceived(l));
    public static decimal Invoiceable(PurchaseOrderLine l) => Math.Max(0, NetReceived(l) - l.QtyInvoiced);

    /// <summary>Status of an approved order from what has (net) arrived.</summary>
    public static PurchaseOrderStatus ReceivingStatus(IReadOnlyCollection<PurchaseOrderLine> lines)
    {
        if (lines.All(l => NetReceived(l) <= 0)) return PurchaseOrderStatus.Approved;
        return lines.All(l => NetReceived(l) >= l.Qty) ? PurchaseOrderStatus.Received : PurchaseOrderStatus.PartReceived;
    }

    /// <summary>Most that may be accepted on a line now: what is outstanding plus the allowed over-delivery.</summary>
    public static decimal MaxAcceptable(PurchaseOrderLine l, decimal overReceiptPercent) =>
        Math.Max(0, l.Qty * (1 + overReceiptPercent / 100m) - NetReceived(l));

    public sealed record MatchLine(string Description, decimal Qty, decimal UnitPrice, decimal TaxAmount, decimal OrderPrice, decimal OrderTaxRate);

    /// <summary>
    /// Price and tax checks of the three-way match (quantities are checked against what was received before this).
    /// A line is out when its price differs from the order price by more than the tolerance; tax is out when it differs from the order's rate on the invoiced amount by more than the tolerance (and 1 cedi).
    /// </summary>
    public static IReadOnlyList<string> HoldReasons(IReadOnlyList<MatchLine> lines, decimal tolerancePercent)
    {
        var reasons = new List<string>();
        foreach (var l in lines)
        {
            if (l.OrderPrice > 0 && Math.Abs(l.UnitPrice - l.OrderPrice) > l.OrderPrice * tolerancePercent / 100m + 0.0001m)
                reasons.Add($"{l.Description}: price {l.UnitPrice:N2} against {l.OrderPrice:N2} ordered ({(l.UnitPrice - l.OrderPrice) / l.OrderPrice * 100m:+0.#;-0.#}%)");
            else if (l.OrderPrice == 0 && l.UnitPrice > 0)
                reasons.Add($"{l.Description}: priced {l.UnitPrice:N2} but ordered free of charge");
            var expectedTax = R2(R2(l.Qty * l.UnitPrice) * l.OrderTaxRate / 100m);
            if (Math.Abs(l.TaxAmount - expectedTax) > Math.Max(1m, expectedTax * tolerancePercent / 100m))
                reasons.Add($"{l.Description}: tax {l.TaxAmount:N2}, expected {expectedTax:N2} at {l.OrderTaxRate:0.##}%");
        }
        return reasons;
    }

    /// <summary>
    /// After returning <paramref name="returnQty"/> of a line, the part that had already been invoiced must come back from the supplier as a debit note.
    /// Returns the quantity to credit (0 when the return only reduces what is still to be invoiced).
    /// </summary>
    public static decimal DebitNoteQty(PurchaseOrderLine l, decimal returnQty)
    {
        var netAfter = NetReceived(l) - returnQty;
        return Math.Clamp(l.QtyInvoiced - netAfter, 0, returnQty);
    }

    public sealed record BudgetUse(decimal Budget, decimal Committed, decimal Spent, decimal Remaining, decimal UsedPercent, bool Over);

    public static BudgetUse Use(decimal budget, decimal committed, decimal spent, decimal extra = 0)
    {
        var used = committed + spent + extra;
        return new BudgetUse(budget, R2(committed), R2(spent), R2(budget - used), budget > 0 ? Math.Round(used / budget * 100m, 1) : 0, budget > 0 && used > budget + 0.004m);
    }

    /// <summary>Cheapest quote (before recoverable tax) that prices every line; null when none is complete.</summary>
    public static Guid? Cheapest(IEnumerable<SupplierQuote> quotes, int lineCount) =>
        quotes.Where(q => q.Lines.Count(l => l.UnitPrice is not null) == lineCount).OrderBy(q => q.Subtotal).ThenBy(q => q.DeliveryDays).Select(q => (Guid?)q.Id).FirstOrDefault();

    public static void QuoteTotals(SupplierQuote q, IReadOnlyDictionary<Guid, decimal> qtyByLine)
    {
        q.Subtotal = R2(q.Lines.Where(l => l.UnitPrice is not null).Sum(l => R2(qtyByLine.GetValueOrDefault(l.RfqLineId) * l.UnitPrice!.Value)));
        q.Total = q.Subtotal + R2(q.Subtotal * q.TaxRate / 100m);
    }
}
