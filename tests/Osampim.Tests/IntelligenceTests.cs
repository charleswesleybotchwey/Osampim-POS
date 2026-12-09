using System.IO.Compression;
using System.Text;
using System.Text.Json.Nodes;
using FluentAssertions;
using Osampim.Modules.Intelligence.Services;
using Osampim.Modules.Inventory.Contracts;
using Osampim.Modules.Sales.Events;

namespace Osampim.Tests;

/// <summary>Sprint 5.2 — forecasts, pricing and purchasing rules, till flags, the assistant's reading of questions, invoice reading, key encryption.</summary>
public class IntelligenceTests
{
    private static readonly DateOnly Today = new(2026, 12, 16);   // a Wednesday

    [Fact]
    public void Demand_follows_the_weekday_pattern_and_the_trend()
    {
        // 8 weeks where Saturdays take 1000 and other days 400, the last 4 weeks 10% busier.
        var history = Enumerable.Range(1, 56).Select(i => Today.AddDays(-i)).Select(d =>
            new DayValue(d, (d.DayOfWeek == DayOfWeek.Saturday ? 1000m : 400m) * (d >= Today.AddDays(-28) ? 1.1m : 1m))).ToList();
        var f = IntelMath.ForecastDaily(history, Today, 7);
        (f.Count == 7).Should().BeTrue();
        var sat = f.First(x => x.Date.DayOfWeek == DayOfWeek.Saturday);
        var thu = f.First(x => x.Date.DayOfWeek == DayOfWeek.Thursday);
        (sat.Expected > 1100 && sat.Expected < 1200).Should().BeTrue();   // weekday average × trend 1.1
        (thu.Expected > 440 && thu.Expected < 480).Should().BeTrue();
        (sat.Low <= sat.Expected && sat.High >= sat.Expected && sat.Basis == 8).Should().BeTrue();
        IntelMath.ForecastDaily(Array.Empty<DayValue>(), Today, 3).All(x => x.Expected == 0).Should().BeTrue();
    }

    [Fact]
    public void Occupancy_leans_on_history_far_out_and_on_the_books_close_in()
    {
        var usual = new List<decimal> { 80, 90 };
        IntelMath.ForecastOccupancy(5, 10, usual, 0).Should().Be(50);
        IntelMath.ForecastOccupancy(5, 10, usual, 30).Should().Be(85);
        IntelMath.ForecastOccupancy(5, 10, usual, 7).Should().Be(61.67m);
        IntelMath.ForecastOccupancy(9, 10, usual, 30).Should().Be(90);       // already above usual: stays
        IntelMath.ForecastOccupancy(3, 0, usual, 5).Should().Be(0);
    }

    [Fact]
    public void Rates_go_up_when_filling_and_down_close_in_when_quiet()
    {
        IntelMath.SuggestRate(500, 92, 10, 20)!.SuggestedRate.Should().Be(575);
        IntelMath.SuggestRate(500, 96, 10, 10)!.SuggestedRate.Should().Be(550);     // capped at 10%
        IntelMath.SuggestRate(500, 25, 5, 20)!.SuggestedRate.Should().Be(450);
        IntelMath.SuggestRate(500, 38, 12, 20)!.SuggestedRate.Should().Be(475);
        IntelMath.SuggestRate(500, 38, 20, 20).Should().BeNull();                  // far out: wait
        IntelMath.SuggestRate(500, 55, 3, 20).Should().BeNull();
        IntelMath.SuggestRate(500, 92, 10, 0).Should().BeNull();
        IntelMath.SuggestRate(40, 85, 3, 20)!.SuggestedRate.Should().Be(44);       // small rates round to 1
    }

    [Fact]
    public void Suggestions_are_measured_from_the_usual_rate_and_do_not_compound()
    {
        IntelMath.TargetRate(500, 500, 25, 5, 20)!.SuggestedRate.Should().Be(450);
        IntelMath.TargetRate(500, 450, 25, 5, 20).Should().BeNull();                       // already applied: nothing more
        var back = IntelMath.TargetRate(500, 450, 55, 5, 20)!;                             // demand back to normal
        back.SuggestedRate.Should().Be(500);
        back.ChangePercent.Should().Be(11.11m);
        IntelMath.TargetRate(500, 450, 92, 5, 20)!.SuggestedRate.Should().Be(575);         // from the usual rate, not the cut one
        IntelMath.TargetRate(500, 500, 55, 5, 20).Should().BeNull();
    }

    [Fact]
    public void Reorder_when_stock_will_not_last_the_delivery()
    {
        var rice = new StockOutlookItem(Guid.NewGuid(), "RICE", "Rice 50kg", "Dry", "bag", 2, 28, 28, 0, 0, 0, 600);
        var a = IntelMath.Reorder(rice)!;                       // 1 a day, 3 days lead: order 17 days' worth less on hand
        a.SuggestedQty.Should().Be(15);
        a.DaysLeft.Should().Be(2);
        a.EstimatedCost.Should().Be(9000);
        IntelMath.Reorder(rice with { OnOrder = 20 }).Should().BeNull();            // already ordered
        IntelMath.Reorder(rice with { OnHand = 30 }).Should().BeNull();
        IntelMath.Reorder(rice with { MaxLevel = 40 })!.SuggestedQty.Should().Be(38);
        IntelMath.Reorder(new StockOutlookItem(Guid.NewGuid(), "SOAP", "Soap", null, "bar", 3, 0, 28, 10, 0, 0, 2))!.SuggestedQty.Should().Be(17);
        IntelMath.Reorder(new StockOutlookItem(Guid.NewGuid(), "X", "Unused", null, "pc", 0, 0, 28, 0, 0, 0, 1)).Should().BeNull();
    }

    private static StaffActivity Act(Guid id, decimal sales, decimal voids = 0, decimal disc = 0, decimal comps = 0, int refunds = 0, decimal refundValue = 0, decimal shortage = 0,
        int momo = 0, decimal momoValue = 0) =>
        new(id, 20, sales, disc, voids > 0 ? 3 : 0, voids, refunds, refundValue, comps > 0 ? 2 : 0, comps, momo, momoValue, 1, shortage, shortage);

    [Fact]
    public void Flags_compare_each_person_with_colleagues()
    {
        var odd = Guid.NewGuid();
        var rows = new List<StaffActivity>
        {
            Act(Guid.NewGuid(), 3000, voids: 30, disc: 50), Act(Guid.NewGuid(), 2500, voids: 20, disc: 40), Act(Guid.NewGuid(), 2800, voids: 0, disc: 30),
            Act(odd, 2000, voids: 600, disc: 700, comps: 400, refunds: 3, refundValue: 450, shortage: -250, momo: 4, momoValue: 900),
        };
        var f = IntelMath.Flags(rows);
        f.All(x => x.UserId == odd).Should().BeTrue();
        var kinds = f.Select(x => x.Kind).ToHashSet();
        kinds.SetEquals(new[] { "Voids", "Discounts", "Comps", "Refunds", "CashShort", "ManualMoMo" }).Should().BeTrue();
        f.First(x => x.Kind == "Voids").Severity.Should().Be("Warning");       // 600 of 2600 = 23%: below the 25% "High" line
    }

    [Fact]
    public void Without_colleagues_only_fixed_limits_apply()
    {
        var alone = IntelMath.Flags(new[] { Act(Guid.NewGuid(), 1000, voids: 120) });     // 10.7%: below the 15% fixed limit
        alone.Should().BeEmpty();
        IntelMath.Flags(new[] { Act(Guid.NewGuid(), 1000, voids: 300) }).Single().Kind.Should().Be("Voids");
    }

    [Fact]
    public void Questions_name_their_period_and_subject()
    {
        IntelMath.ParsePeriod("How did the bar do last week?", Today).Should().Be(new IntelMath.Period(new DateOnly(2026, 12, 7), new DateOnly(2026, 12, 13), "last week"));
        IntelMath.ParsePeriod("sales this month", Today).From.Should().Be(new DateOnly(2026, 12, 1));
        IntelMath.ParsePeriod("rooms in the last 10 days", Today).From.Should().Be(Today.AddDays(-10));
        IntelMath.ParsePeriod("anything odd?", Today).Label.Should().Be("yesterday");
        var t = IntelMath.ParseTopics("How did the Pool Bar do and what was occupancy?", new[] { "Pool Bar", "Garden Restaurant" });
        (t.Contains("outlet:Pool Bar") && t.Contains("rooms") && t.Contains("sales")).Should().BeTrue();
        IntelMath.ParseTopics("anything odd?", Array.Empty<string>()).Contains("all").Should().BeTrue();
        IntelMath.ParseTopics("any refunds or voids?", Array.Empty<string>()).SetEquals(new[] { "refunds", "voids" }).Should().BeTrue();
    }

    private const string InvoiceText = """
        Makola Wholesale Ltd
        TIN: C0012345678
        TAX INVOICE
        Invoice No: MW-5521
        Invoice Date: 12/12/2026
        Due Date: 11 Jan 2027
        Rice 50kg bag 2 600.00 1,200.00
        Frytol oil 5L 3 150.00 450.00
        Subtotal 1,650.00
        VAT 15% 247.50
        NHIL 2.5% 41.25
        Total 1,938.75
        """;

    [Fact]
    public void Invoices_are_read_from_their_text()
    {
        var d = IntelMath.ParseInvoiceText(InvoiceText);
        d.SupplierName.Should().Be("Makola Wholesale Ltd");
        d.SupplierTin.Should().Be("C0012345678");
        d.InvoiceNumber.Should().Be("MW-5521");
        d.InvoiceDate.Should().Be(new DateOnly(2026, 12, 12));
        d.DueDate.Should().Be(new DateOnly(2027, 1, 11));
        (d.Lines.Count == 2).Should().BeTrue();
        d.Lines[0].Amount.Should().Be(1200);
        d.Lines[1].Qty.Should().Be(3);
        d.Subtotal.Should().Be(1650);
        d.Tax.Should().Be(288.75m);
        d.Total.Should().Be(1938.75m);
    }

    private static byte[] Pdf(string content, bool compress)
    {
        var data = Encoding.Latin1.GetBytes(content);
        if (compress) { using var o = new MemoryStream(); using (var z = new ZLibStream(o, CompressionLevel.Optimal, true)) z.Write(data); data = o.ToArray(); }
        var head = Encoding.Latin1.GetBytes($"%PDF-1.4\n1 0 obj\n<< /Length {data.Length}{(compress ? " /Filter /FlateDecode" : "")} >>\nstream\n");
        var tail = Encoding.Latin1.GetBytes("\nendstream\nendobj\n%%EOF");
        return head.Concat(data).Concat(tail).ToArray();
    }

    [Fact]
    public void Pdf_text_is_read_plain_and_compressed()
    {
        const string c = "BT /F1 12 Tf 72 720 Td (Makola Wholesale Ltd) Tj 0 -14 Td (Invoice No: MW-77) Tj 0 -14 Td [(Rice 50kg) -400 (2 600.00 1200.00)] TJ 0 -14 Td (Total \\(GHS\\) 1200.00) Tj ET";
        foreach (var compress in new[] { false, true })
        {
            var text = PdfText.Extract(Pdf(c, compress));
            text.Contains("Makola Wholesale Ltd\n").Should().BeTrue();
            text.Contains("Rice 50kg 2 600.00 1200.00").Should().BeTrue();
            text.Contains("Total (GHS) 1200.00").Should().BeTrue();
            IntelMath.ParseInvoiceText(text).InvoiceNumber.Should().Be("MW-77");
        }
        PdfText.Extract(Encoding.ASCII.GetBytes("not a pdf")).Should().Be("");
    }

    [Fact]
    public void Ai_answers_become_drafts_and_odd_numbers_are_left_empty()
    {
        var o = AiClient.JsonIn("Here you are:\n```json\n{\"supplierName\":\"Voltic\",\"invoiceNumber\":\"V-1\",\"invoiceDate\":\"2026-12-10\",\"lines\":[{\"description\":\"Water\",\"qty\":\"24\",\"unitPrice\":5,\"amount\":120}],\"tax\":null,\"total\":\"1,120.50\"}\n```")!;
        var d = ScanService.FromAi(o);
        d.SupplierName.Should().Be("Voltic");
        d.InvoiceDate.Should().Be(new DateOnly(2026, 12, 10));
        d.Lines[0].Qty.Should().Be(24);
        d.Total.Should().Be(1120.50m);
        (d.Tax is null).Should().BeTrue();
        (AiClient.JsonIn("no json here") is null).Should().BeTrue();
    }

    [Fact]
    public void Only_pdfs_and_pictures_are_accepted()
    {
        ScanService.Sniff(Encoding.ASCII.GetBytes("%PDF-1.7 ...")).Should().Be("application/pdf");
        ScanService.Sniff(new byte[] { 0xFF, 0xD8, 0xFF, 0xE0 }).Should().Be("image/jpeg");
        ScanService.Sniff(Encoding.ASCII.GetBytes("<svg onload=alert(1)>")).Should().BeNull();
    }

    [Fact]
    public void The_ai_key_is_sealed_and_only_this_server_can_open_it()
    {
        var box = new SecretBox(new byte[32]);
        var sealedKey = box.Seal("sk-ant-test-1234567890");
        sealedKey.Contains("sk-ant").Should().BeFalse();
        box.Open(sealedKey).Should().Be("sk-ant-test-1234567890");
        (box.Seal("same") == box.Seal("same")).Should().BeFalse();
        new SecretBox(Enumerable.Repeat((byte)7, 32).ToArray()).Open(sealedKey).Should().BeNull();
        box.Open("garbage").Should().BeNull();
    }

    [Fact]
    public void Ai_addresses_must_be_https()
    {
        AiClient.CheckBaseUrl(null, false).Should().BeNull();
        AiClient.CheckBaseUrl("https://my-proxy.example.com", false).Should().BeNull();
        (AiClient.CheckBaseUrl("http://api.example.com", false) is not null).Should().BeTrue();
        (AiClient.CheckBaseUrl("http://127.0.0.1:9100", false) is not null).Should().BeTrue();
        AiClient.CheckBaseUrl("http://127.0.0.1:9100", true).Should().BeNull();
    }

    private static Totals T(DateOnly from, DateOnly to, decimal takings, params (string, decimal)[] m) =>
        new(from, to, to.DayNumber - from.DayNumber + 1, takings, m.ToDictionary(x => x.Item1, x => x.Item2), new Dictionary<string, decimal> { ["Pool Bar"] = 900, ["Restaurant"] = 1100 },
            new Dictionary<string, decimal>());

    [Fact]
    public void The_built_in_brief_and_answers_use_the_figures()
    {
        var d = new DateOnly(2026, 12, 12);
        var day = T(d, d, 13700, ("sales.total", 2000), ("sales.bills", 25), ("rooms.available", 20), ("rooms.occupied", 15), ("rooms.revenue", 11700), ("sales.voids", 2), ("sales.void_total", 80));
        var week = T(d.AddDays(-7), d.AddDays(-7), 12500, ("sales.total", 1800), ("sales.bills", 22), ("rooms.available", 20), ("rooms.occupied", 12), ("rooms.revenue", 9000));
        var brief = BriefService.BuiltIn("Main", d, day, week, 1, 3, "GHS");
        brief.Contains("Takings GHS 13,700.00 (+9.6%) on last Saturday").Should().BeTrue();
        brief.Contains("15 of 20 room nights sold (75%").Should().BeTrue();
        brief.Contains("2 void(s) worth GHS 80.00").Should().BeTrue();
        brief.Contains("1 till flag(s) to review, 3 price suggestion(s) waiting").Should().BeTrue();
        var p = IntelMath.ParsePeriod("how did the pool bar do yesterday", d.AddDays(1));
        var a = AssistantService.BuiltInAnswer(p, IntelMath.ParseTopics("how did the pool bar do", new[] { "Pool Bar" }), day, week, "GHS");
        a.Contains("Pool Bar: GHS 900.00").Should().BeTrue();
        a.Contains("45% of outlet sales").Should().BeTrue();
    }
}
