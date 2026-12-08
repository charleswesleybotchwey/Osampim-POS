using FluentAssertions;
using Osampim.Modules.Accounting.Contracts;
using Osampim.Modules.Accounting.Services;
using Osampim.Modules.FrontDesk.Contracts;
using Osampim.Modules.Sales.Events;

namespace Osampim.Tests;

public class AccountingTests
{
    private static decimal Dr(IEnumerable<JournalPostLine> l, string key) => l.Where(x => x.AccountKey == key).Sum(x => x.Debit - x.Credit);
    private static bool Balanced(IReadOnlyList<JournalPostLine> l) => AccountingMath.IsBalanced(l.Select(x => (x.Debit, x.Credit)));

    [Fact]
    public void Sale_journal_splits_tenders_taxes_service_tips_and_revenue()
    {
        var food = Guid.NewGuid(); var drinks = Guid.NewGuid(); var outlet = Guid.NewGuid();
        var s = new SaleLedgerData(Guid.NewGuid(), "ORD-1", Guid.NewGuid(), Guid.NewGuid(), outlet, "", DateTimeOffset.UtcNow, Total: 252m, TaxTotal: 42m, ServiceCharge: 10m,
            new[] { new LedgerTax("VAT", "VAT", 40m), new LedgerTax("TL", "Tourism Levy", 2m) },
            new[] { new LedgerRevenue(food, 150m), new LedgerRevenue(drinks, 50m) },
            new[] { new LedgerPayment("Cash", 100m, 5m, null), new LedgerPayment("MobileMoney", 152m, 0m, "MTN MoMo") });
        var l = AccountingMath.Sale(s);
        Balanced(l).Should().BeTrue();
        Dr(l, "pay.Cash").Should().Be(105m);
        Dr(l, "pay.MobileMoney").Should().Be(152m);
        Dr(l, "tips").Should().Be(-5m);
        Dr(l, "service_charge").Should().Be(-10m);
        Dr(l, "tax.VAT").Should().Be(-40m);
        Dr(l, "tax.TL").Should().Be(-2m);
        Dr(l, $"revenue.category.{food}").Should().Be(-150m);      // net 200 split 3:1
        Dr(l, $"revenue.category.{drinks}").Should().Be(-50m);
        l.Any(x => x.AccountKey == "rounding").Should().BeFalse();
    }

    [Fact]
    public void Refund_takes_back_revenue_and_taxes_in_proportion()
    {
        var r = new RefundLedgerData(Guid.NewGuid(), "RF-1", "ORD-1", Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), DateTimeOffset.UtcNow, 63m, "Cash",
            252m, 42m, 10m, new[] { new LedgerTax("VAT", "VAT", 40m), new LedgerTax("TL", "Tourism Levy", 2m) }, new[] { new LedgerRevenue(null, 200m) });
        var l = AccountingMath.Refund(r);
        Balanced(l).Should().BeTrue();
        Dr(l, "pay.Cash").Should().Be(-63m);
        Dr(l, "tax.VAT").Should().Be(10m);
        Dr(l, "service_charge").Should().Be(2.5m);
        Dr(l, "revenue.sales").Should().Be(50m);
    }

    [Fact]
    public void Front_office_day_runs_everything_through_the_guest_ledger()
    {
        var corp = Guid.NewGuid();
        var rows = new[]
        {
            new FrontOfficeLedgerRow("Room", null, null, null, null, 1210m, 210m),
            new FrontOfficeLedgerRow("Extra", "minibar", null, null, null, 60m, 10m),
            new FrontOfficeLedgerRow("Payment", null, "MobileMoney", null, null, -500m, 0m),
            new FrontOfficeLedgerRow("Deposit", null, null, null, null, -200m, 0m),
            new FrontOfficeLedgerRow("CityLedger", null, null, corp, "Acme Ltd", -570m, 0m),
            new FrontOfficeLedgerRow("DepositReceived", null, "Cash", null, null, 300m, 0m),
            new FrontOfficeLedgerRow("InvoicePayment", null, "BankTransfer", corp, "Acme Ltd", 400m, 0m),
        };
        var l = AccountingMath.FrontOffice(rows, new[] { ("VAT", 0.20m), ("TL", 0.01m) });
        Balanced(l).Should().BeTrue();
        Dr(l, "guest_ledger").Should().Be(0m);                  // charged 1270, settled by payment, deposit and company billing
        Dr(l, "revenue.rooms").Should().Be(-1000m);
        Dr(l, "revenue.minibar").Should().Be(-50m);
        (Dr(l, "tax.VAT") + Dr(l, "tax.TL")).Should().Be(-220m);
        Dr(l, "deposits").Should().Be(200m - 300m);
        Dr(l, "ar_city").Should().Be(570m - 400m);
        l.Where(x => x.AccountKey == "ar_city").All(x => x.PartyId == corp).Should().BeTrue();
        Dr(l, "pay.Cash").Should().Be(300m);
    }

    [Fact]
    public void Stock_journal_pairs_inventory_with_the_right_accounts_and_skips_transfers()
    {
        var l = AccountingMath.Stock(new[]
        {
            new AccountingMath.StockValueByKindLite("Receipt", 1000m), new AccountingMath.StockValueByKindLite("Sale", -320m),
            new AccountingMath.StockValueByKindLite("Breakage", -15m), new AccountingMath.StockValueByKindLite("TransferOut", -100m),
            new AccountingMath.StockValueByKindLite("TransferIn", 100m), new AccountingMath.StockValueByKindLite("CountVariance", 4m),
        });
        Balanced(l).Should().BeTrue();
        Dr(l, "inventory").Should().Be(669m);
        Dr(l, "grni").Should().Be(-1000m);
        Dr(l, "cogs").Should().Be(320m);
        Dr(l, "stock_loss").Should().Be(15m);
        Dr(l, "stock_variance").Should().Be(-4m);
    }

    [Fact]
    public void Allocation_and_tax_split_add_up_exactly()
    {
        AccountingMath.Allocate(100m, new[] { 1m, 1m, 1m }).Sum().Should().Be(100m);
        AccountingMath.Allocate(10m, new[] { 0m, 0m }).Should().Equal(10m, 0m);
        var split = AccountingMath.SplitTax(21.01m, new[] { ("VAT", 0.20m), ("TL", 0.01m) });
        split.Sum(x => x.Amount).Should().Be(21.01m);
        AccountingMath.SplitTax(5m, Array.Empty<(string, decimal)>()).Single().Code.Should().Be("default");
    }

    [Fact]
    public void Locked_months_push_journals_forward_and_ageing_buckets()
    {
        var locked = new HashSet<(int, int)> { (2026, 10), (2026, 11) };
        AccountingMath.EffectiveDate(new DateOnly(2026, 10, 15), locked).Should().Be(new DateOnly(2026, 12, 1));
        AccountingMath.EffectiveDate(new DateOnly(2026, 12, 8), locked).Should().Be(new DateOnly(2026, 12, 8));
        var asOf = new DateOnly(2026, 12, 8);
        AccountingMath.AgeBucket(asOf, asOf).Should().Be("Current");
        AccountingMath.AgeBucket(asOf.AddDays(-10), asOf).Should().Be("1–30");
        AccountingMath.AgeBucket(asOf.AddDays(-75), asOf).Should().Be("61–90");
        AccountingMath.AgeBucket(asOf.AddDays(-200), asOf).Should().Be("90+");
    }

    [Fact]
    public void Bank_auto_match_pairs_by_amount_and_date_and_leaves_ties()
    {
        var d = new DateOnly(2026, 12, 1);
        var s1 = new AccountingMath.BankItem(Guid.NewGuid(), d, 500m);
        var s2 = new AccountingMath.BankItem(Guid.NewGuid(), d, 80m);
        var b1 = new AccountingMath.BankItem(Guid.NewGuid(), d.AddDays(-2), 500m);
        var b2 = new AccountingMath.BankItem(Guid.NewGuid(), d.AddDays(-1), 80m);
        var b3 = new AccountingMath.BankItem(Guid.NewGuid(), d.AddDays(1), 80m);   // tie with b2: left alone
        var far = new AccountingMath.BankItem(Guid.NewGuid(), d.AddDays(-20), 500m);
        var pairs = AccountingMath.AutoMatch(new[] { s1, s2 }, new[] { b1, b2, b3, far });
        pairs.Should().HaveCount(1);
        pairs[0].Should().Be((s1.Id, b1.Id));
        AccountingMath.IsBalanced(new[] { (10m, 0m), (0m, 10m) }).Should().BeTrue();
        AccountingMath.IsBalanced(new[] { (10m, 10m), (0m, 0m) }).Should().BeFalse();
    }
}
