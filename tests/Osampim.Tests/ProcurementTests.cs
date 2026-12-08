using FluentAssertions;
using Osampim.Modules.Accounting.Services;
using Osampim.Modules.Procurement.Domain;
using Osampim.Modules.Procurement.Services;

namespace Osampim.Tests;

public class ProcurementTests
{
    private static PurchaseOrderLine L(decimal qty, decimal price = 100m, decimal tax = 20m, decimal received = 0, decimal returned = 0, decimal invoiced = 0) =>
        new() { Qty = qty, UnitPrice = price, TaxRate = tax, QtyReceived = received, QtyReturned = returned, QtyInvoiced = invoiced };

    [Fact]
    public void Order_totals_add_line_net_and_input_tax()
    {
        var po = new PurchaseOrder();
        po.Lines.Add(L(4, 612.50m)); po.Lines.Add(L(3, 33.333m, 0));
        ProcurementMath.Totals(po);
        po.Subtotal.Should().Be(2450m + 100m);
        po.TaxTotal.Should().Be(490m);
        po.Total.Should().Be(3040m);
    }

    [Fact]
    public void Receiving_status_follows_net_quantities_and_returns()
    {
        var a = L(10, received: 10); var b = L(5);
        ProcurementMath.ReceivingStatus(new[] { a, b }).Should().Be(PurchaseOrderStatus.PartReceived);
        b.QtyReceived = 5;
        ProcurementMath.ReceivingStatus(new[] { a, b }).Should().Be(PurchaseOrderStatus.Received);
        b.QtyReturned = 2;   // damaged ones went back; 2 are outstanding again
        ProcurementMath.ReceivingStatus(new[] { a, b }).Should().Be(PurchaseOrderStatus.PartReceived);
        ProcurementMath.Outstanding(b).Should().Be(2);
        ProcurementMath.ReceivingStatus(new[] { L(3), L(2, received: 1, returned: 1) }).Should().Be(PurchaseOrderStatus.Approved);
    }

    [Fact]
    public void Over_receipt_is_limited_by_the_allowance()
    {
        var l = L(10, received: 8);
        ProcurementMath.MaxAcceptable(l, 0).Should().Be(2);
        ProcurementMath.MaxAcceptable(l, 10).Should().Be(3);
        ProcurementMath.MaxAcceptable(L(10, received: 12), 0).Should().Be(0);
    }

    [Fact]
    public void Three_way_match_holds_price_and_tax_outside_tolerance()
    {
        var within = new ProcurementMath.MatchLine("Rice", 4, 101.5m, 81.2m, 100m, 20m);      // +1.5% price, tax on the invoiced amount
        ProcurementMath.HoldReasons(new[] { within }, 2m).Should().BeEmpty();
        var dear = new ProcurementMath.MatchLine("Rice", 4, 103m, 82.4m, 100m, 20m);
        var r = ProcurementMath.HoldReasons(new[] { dear }, 2m);
        (r.Count == 1 && r[0].Contains("+3%")).Should().BeTrue();
        var badTax = new ProcurementMath.MatchLine("Oil", 2, 100m, 0m, 100m, 20m);
        r = ProcurementMath.HoldReasons(new[] { badTax }, 2m);
        (r.Count == 1 && r[0].Contains("tax")).Should().BeTrue();
        var free = new ProcurementMath.MatchLine("Sample", 1, 10m, 2m, 0m, 20m);
        ProcurementMath.HoldReasons(new[] { free }, 2m).Count.Should().Be(1);
    }

    [Fact]
    public void Returns_after_invoicing_need_a_debit_note_only_for_the_invoiced_part()
    {
        // 10 received, 6 invoiced: returning 3 leaves 7 received ≥ 6 invoiced → no debit note
        ProcurementMath.DebitNoteQty(L(10, received: 10, invoiced: 6), 3).Should().Be(0);
        // returning 6 leaves 4 received against 6 invoiced → 2 must be credited
        ProcurementMath.DebitNoteQty(L(10, received: 10, invoiced: 6), 6).Should().Be(2);
        // fully invoiced: everything returned is credited
        ProcurementMath.DebitNoteQty(L(10, received: 10, invoiced: 10), 4).Should().Be(4);
        ProcurementMath.Invoiceable(L(10, received: 10, returned: 2, invoiced: 6)).Should().Be(2);
    }

    [Fact]
    public void Budget_use_counts_committed_spent_and_this_document()
    {
        var u = ProcurementMath.Use(10000m, 3000m, 5000m, 1500m);
        u.Remaining.Should().Be(500m);
        u.Over.Should().BeFalse();
        u.UsedPercent.Should().Be(95m);
        ProcurementMath.Use(10000m, 3000m, 5000m, 2500m).Over.Should().BeTrue();
        ProcurementMath.Use(0m, 100m, 0m).Over.Should().BeFalse();
    }

    [Fact]
    public void Cheapest_quote_must_price_every_line()
    {
        var l1 = Guid.NewGuid(); var l2 = Guid.NewGuid();
        var qty = new Dictionary<Guid, decimal> { [l1] = 10, [l2] = 2 };
        SupplierQuote Q(decimal? p1, decimal? p2, decimal tax = 0)
        {
            var q = new SupplierQuote { TaxRate = tax };
            q.Lines.Add(new SupplierQuoteLine { RfqLineId = l1, UnitPrice = p1 });
            q.Lines.Add(new SupplierQuoteLine { RfqLineId = l2, UnitPrice = p2 });
            ProcurementMath.QuoteTotals(q, qty);
            return q;
        }
        var partial = Q(50m, null); var full = Q(60m, 100m, 20m); var dearer = Q(70m, 100m);
        partial.Total.Should().Be(500m);
        full.Subtotal.Should().Be(800m); full.Total.Should().Be(960m);
        ProcurementMath.Cheapest(new[] { partial, full, dearer }, 2).Should().Be(full.Id);
        ProcurementMath.Cheapest(new[] { partial }, 2).Should().BeNull();
    }

    [Fact]
    public void Stock_journal_puts_purchase_returns_against_goods_received_not_invoiced()
    {
        var lines = AccountingMath.Stock(new[] { new AccountingMath.StockValueByKindLite("Receipt", 2400m), new AccountingMath.StockValueByKindLite("PurchaseReturn", -600m) });
        AccountingMath.IsBalanced(lines.Select(x => (x.Debit, x.Credit))).Should().BeTrue();
        lines.Where(x => x.AccountKey == "inventory").Sum(x => x.Debit - x.Credit).Should().Be(1800m);
        lines.Where(x => x.AccountKey == "grni").Sum(x => x.Debit - x.Credit).Should().Be(-1800m);
    }
}
