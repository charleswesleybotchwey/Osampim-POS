using FluentAssertions;
using Osampim.Modules.Payments.Contracts;
using Osampim.Modules.Payments.Domain;
using Osampim.Modules.Payments.Endpoints;
using Osampim.Modules.Payments.Services;
using Osampim.Modules.Sales.Events;

namespace Osampim.Tests;

public class PaymentsTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 11, 10, 0, 0, TimeSpan.Zero);

    private static GatewayCharge Charge(ChargeStatus status = ChargeStatus.Pending, decimal amount = 150m, Guid? purposeId = null) => new()
    {
        CompanyId = Guid.NewGuid(), BranchId = Guid.NewGuid(), Provider = "Simulated", Channel = ChargeChannel.MobileMoney, Network = "MTN", Phone = "0244111222",
        Amount = amount, Purpose = ChargePurposes.Order, PurposeId = purposeId ?? Guid.NewGuid(), PurposeRef = "B-0001", Status = status, Reference = "OSP261211ABCDEFGHJK",
        CreatedAt = Now, ExpiresAt = Now.AddMinutes(10)
    };

    [Fact]
    public void Ghana_mobile_numbers_are_read_in_any_usual_form()
    {
        PaymentsMath.LocalPhone("024 411 1222").Should().Be("0244111222");
        PaymentsMath.LocalPhone("+233 24 411 1222").Should().Be("0244111222");
        PaymentsMath.LocalPhone("244111222").Should().Be("0244111222");
        PaymentsMath.LocalPhone("0544111222").Should().Be("0544111222");
        PaymentsMath.LocalPhone("0344111222").Should().BeNull();   // a landline
        PaymentsMath.LocalPhone("12345").Should().BeNull();
        PaymentsMath.IntlPhone("0244111222").Should().Be("233244111222");
        PaymentsMath.MaskPhone("0244111222").Should().Be("024•••222");
    }

    [Fact]
    public void The_network_is_guessed_from_the_prefix_and_named_the_way_providers_expect()
    {
        PaymentsMath.GuessNetwork("0244111222").Should().Be("MTN");
        PaymentsMath.GuessNetwork("0594111222").Should().Be("MTN");
        PaymentsMath.GuessNetwork("0204111222").Should().Be("Telecel");
        PaymentsMath.GuessNetwork("0274111222").Should().Be("AT");
        PaymentsMath.Network("vodafone").Should().Be("Telecel");
        PaymentsMath.Network("AirtelTigo").Should().Be("AT");
        PaymentsMath.Network("glo").Should().BeNull();
        PaymentsMath.PaystackNetwork("Telecel").Should().Be("vod");
        PaymentsMath.PaystackNetwork("AT").Should().Be("atl");
        PaymentsMath.HubtelChannel("AT").Should().Be("tigo-gh");
        PaymentsMath.ToMinor(12.345m).Should().Be(1235L);
        PaymentsMath.FromMinor(1235).Should().Be(12.35m);
    }

    [Fact]
    public void Paystack_callbacks_are_believed_only_with_the_right_signature()
    {
        const string body = "{\"event\":\"charge.success\",\"data\":{\"reference\":\"OSP1\"}}";
        var sig = PaymentsMath.PaystackSign("sk_test_secret", body);
        PaymentsMath.PaystackSignatureValid("sk_test_secret", body, sig).Should().BeTrue();
        PaymentsMath.PaystackSignatureValid("sk_test_secret", body, sig.ToUpperInvariant()).Should().BeTrue();
        PaymentsMath.PaystackSignatureValid("sk_test_secret", body.Replace("OSP1", "OSP2"), sig).Should().BeFalse();
        PaymentsMath.PaystackSignatureValid("sk_test_other", body, sig).Should().BeFalse();
        PaymentsMath.PaystackSignatureValid("", body, sig).Should().BeFalse();
        PaymentsMath.PaystackSignatureValid("sk_test_secret", body, null).Should().BeFalse();
    }

    [Fact]
    public void Provider_statuses_map_to_ours_and_anything_unclear_stays_pending()
    {
        PaymentsMath.PaystackStatus("success").Should().Be(ChargeStatus.Succeeded);
        PaymentsMath.PaystackStatus("abandoned").Should().Be(ChargeStatus.Failed);
        PaymentsMath.PaystackStatus("ongoing").Should().Be(ChargeStatus.Pending);
        PaymentsMath.PaystackStatus("send_otp").Should().Be(ChargeStatus.Pending);
        PaymentsMath.PaystackStatus(null).Should().Be(ChargeStatus.Pending);
        PaymentsMath.HubtelStatus("Paid").Should().Be(ChargeStatus.Succeeded);
        PaymentsMath.HubtelStatus("Unpaid").Should().Be(ChargeStatus.Pending);
        PaymentsMath.HubtelStatus("Failed").Should().Be(ChargeStatus.Failed);
    }

    [Fact]
    public void Only_the_providers_answer_makes_a_charge_succeed_and_success_raises_one_event()
    {
        var c = Charge();
        PaymentsMath.Apply(c, new ProviderAnswer(ChargeStatus.Pending, "T1", "Waiting", NeedsOtp: true), Now);
        c.Status.Should().Be(ChargeStatus.Pending);
        c.AwaitingOtp.Should().BeTrue();
        c.ProviderTransactionId.Should().Be("T1");

        PaymentsMath.Apply(c, new ProviderAnswer(ChargeStatus.Succeeded, null, "Approved", 150m, 1.5m), Now.AddMinutes(1));
        c.Status.Should().Be(ChargeStatus.Succeeded);
        c.AwaitingOtp.Should().BeFalse();
        c.Fee.Should().Be(1.5m);
        c.PaidAt.Should().Be(Now.AddMinutes(1));
        c.DomainEvents.Should().HaveCount(1);

        // A later "failed" (or a repeated success) does not undo or repeat it.
        PaymentsMath.Apply(c, new ProviderAnswer(ChargeStatus.Failed, null, "x"), Now.AddMinutes(2));
        PaymentsMath.Apply(c, new ProviderAnswer(ChargeStatus.Succeeded, null, null), Now.AddMinutes(3));
        c.Status.Should().Be(ChargeStatus.Succeeded);
        c.DomainEvents.Should().HaveCount(1);
    }

    [Fact]
    public void A_late_approval_after_the_prompt_lapsed_still_counts_because_the_money_was_taken()
    {
        var c = Charge(ChargeStatus.Expired);
        PaymentsMath.Apply(c, new ProviderAnswer(ChargeStatus.Succeeded, null, null), Now);
        c.Status.Should().Be(ChargeStatus.Succeeded);
        var failed = Charge();
        PaymentsMath.Apply(failed, new ProviderAnswer(ChargeStatus.Failed, null, "Declined"), Now);
        failed.Status.Should().Be(ChargeStatus.Failed);
        failed.Message.Should().Be("Declined");
    }

    [Fact]
    public void A_charge_pays_only_its_own_bill_for_its_exact_amount_and_only_once()
    {
        var bill = Guid.NewGuid();
        var payment = Guid.NewGuid();
        var c = Charge(ChargeStatus.Succeeded, 150m, bill);
        PaymentsMath.CanClaim(c, ChargePurposes.Order, bill, 150m, payment).Should().BeNull();
        PaymentsMath.CanClaim(c, ChargePurposes.Order, Guid.NewGuid(), 150m, payment).Should().Contain("something else");
        PaymentsMath.CanClaim(c, ChargePurposes.Folio, bill, 150m, payment).Should().Contain("something else");
        PaymentsMath.CanClaim(c, ChargePurposes.Order, bill, 140m, payment).Should().Contain("150.00, not 140.00");
        PaymentsMath.CanClaim(Charge(ChargeStatus.Pending, 150m, bill), ChargePurposes.Order, bill, 150m, payment).Should().Contain("not approved");
        PaymentsMath.CanClaim(Charge(ChargeStatus.Failed, 150m, bill), ChargePurposes.Order, bill, 150m, payment).Should().Contain("failed");
        c.ClaimedBy = payment;
        PaymentsMath.CanClaim(c, ChargePurposes.Order, bill, 150m, payment).Should().BeNull();   // the same payment again (retry)
        PaymentsMath.CanClaim(c, ChargePurposes.Order, bill, 150m, Guid.NewGuid()).Should().Contain("already recorded");
    }

    [Fact]
    public void Only_what_was_paid_and_not_yet_returned_can_be_refunded()
    {
        var c = Charge(ChargeStatus.Succeeded, 200m);
        PaymentsMath.Refundable(c).Should().Be(200m);
        c.Refunded = 50m; c.Status = ChargeStatus.PartRefunded;
        PaymentsMath.Refundable(c).Should().Be(150m);
        PaymentsMath.Refundable(Charge(ChargeStatus.Pending)).Should().Be(0m);
        PaymentsMath.Refundable(Charge(ChargeStatus.Failed)).Should().Be(0m);
    }

    [Fact]
    public void References_are_unique_and_dated()
    {
        var a = PaymentsMath.NewReference(Now);
        var b = PaymentsMath.NewReference(Now);
        a.Should().MatchRegex("^OSP261211[A-Z2-9]{10}$");
        (a == b).Should().BeFalse();
    }

    [Fact]
    public async Task The_simulator_declines_000_waits_on_111_asks_a_code_on_999_and_approves_the_rest()
    {
        var sim = new SimulatedProvider();
        var declined = Charge(); declined.Phone = "0244111000";
        (await sim.StartMobileMoneyAsync(declined, null, default)).Status.Should().Be(ChargeStatus.Failed);

        var ok = Charge();
        (await sim.StartMobileMoneyAsync(ok, null, default)).Status.Should().Be(ChargeStatus.Pending);
        var approved = await sim.CheckAsync(ok, default);
        approved.Status.Should().Be(ChargeStatus.Succeeded);
        approved.Fee.Should().Be(1.5m);

        var slow = Charge(); slow.Phone = "0244111111";
        (await sim.CheckAsync(slow, default)).Status.Should().Be(ChargeStatus.Pending);

        var otp = Charge(); otp.Phone = "0244111999";
        var started = await sim.StartMobileMoneyAsync(otp, null, default);
        started.NeedsOtp.Should().BeTrue();
        PaymentsMath.Apply(otp, started, Now);
        (await sim.CheckAsync(otp, default)).Status.Should().Be(ChargeStatus.Pending);
        (await sim.SubmitOtpAsync(otp, "000000", default)).NeedsOtp.Should().BeTrue();
        PaymentsMath.Apply(otp, await sim.SubmitOtpAsync(otp, "123456", default), Now);
        otp.AwaitingOtp.Should().BeFalse();
        (await sim.CheckAsync(otp, default)).Status.Should().Be(ChargeStatus.Succeeded);

        var link = Charge(); link.Channel = ChargeChannel.Link;
        var page = await sim.StartLinkAsync(link, "https://pos.example.com/api/public/payments/simulated", "/book/b/abc", default);
        page.CheckoutUrl.Should().Contain("/api/public/payments/simulated/pay?reference=");
        (await sim.CheckAsync(link, default)).Status.Should().Be(ChargeStatus.Pending);   // not paid on the page yet
        link.ProviderTransactionId = SimulatedProvider.PaidMark + link.Reference;
        (await sim.CheckAsync(link, default)).Status.Should().Be(ChargeStatus.Succeeded);
    }

    [Fact]
    public void Payment_pages_only_send_the_payer_back_to_this_server()
    {
        PaymentsEndpoints.SafeReturn("/book/b/abc").Should().Be("/book/b/abc");
        PaymentsEndpoints.SafeReturn("https://evil.example").Should().BeNull();
        PaymentsEndpoints.SafeReturn("//evil.example").Should().BeNull();
        PaymentsEndpoints.SafeReturn("/\\evil.example").Should().BeNull();
        PaymentsEndpoints.SafeReturn(null).Should().BeNull();
    }

    [Fact]
    public void Starting_a_charge_needs_the_right_to_take_that_kind_of_payment()
    {
        PaymentsEndpoints.StartPermission(ChargePurposes.Order).Should().Be("sales.sell");
        PaymentsEndpoints.StartPermission(ChargePurposes.Deposit).Should().Be("frontdesk.reservations.manage");
        PaymentsEndpoints.StartPermission(ChargePurposes.Folio).Should().Be("frontdesk.folio.post");
        PaymentsEndpoints.StartPermission(ChargePurposes.Invoice).Should().Be("frontdesk.folio.post");
        PaymentsEndpoints.StartPermission(ChargePurposes.Event).Should().Be("events.settle");
        PaymentsEndpoints.StartPermission(ChargePurposes.OnlineBooking).Should().BeNull();   // the booking site starts these itself
    }

    // ================= GRA E-VAT =================

    private static FiscalDocument Bill(string kind = "Invoice") => new(kind, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), kind == "Refund" ? "RFD-0007" : "B-0042",
        kind == "Refund" ? "B-0042" : null, new DateTimeOffset(2026, 12, 11, 13, 5, 0, TimeSpan.Zero), null, null, true, 236m, 0m,
        new[]
        {
            new FiscalLine("JOL-01", "Jollof rice", 2, 80m, 0m, 160m, false),
            new FiscalLine("WAT-01", "Water", 2, 6m, 0m, 12m, true),
            new FiscalLine("CLUB", "Club beer", 2, 32m, 0m, 64m, false),
        },
        new[] { new LedgerTax("VAT", "VAT 15%", 26.40m), new LedgerTax("NHIL", "NHIL 2.5%", 4.40m), new LedgerTax("GETF", "GETFund 2.5%", 4.40m) });

    [Fact]
    public void Levy_slots_come_from_the_setting_and_bad_entries_are_ignored()
    {
        var map = PaymentsMath.LevyMap("NHIL=A, GETF=B ,COVID=C,BAD=Z,NOEQUALS,TOURISM=E");
        map.Should().HaveCount(4);
        map["nhil"].Should().Be('A');
        map["TOURISM"].Should().Be('E');
        map.ContainsKey("BAD").Should().BeFalse();
        PaymentsMath.LevyMap(null).Should().BeEmpty();
    }

    [Fact]
    public void A_bill_is_sent_to_GRA_with_VAT_and_levies_split_over_taxable_items_only()
    {
        var body = PaymentsMath.GraInvoice(Bill(), "Osampim POS", PaymentsMath.LevyMap("NHIL=A,GETF=B"), new HashSet<string> { "VAT" });
        body["invoiceNumber"]!.ToString().Should().Be("B-0042");
        body["flag"]!.ToString().Should().Be("INVOICE");
        body["calculationType"]!.ToString().Should().Be("INCLUSIVE");
        ((decimal)body["totalVat"]!).Should().Be(26.40m);
        ((decimal)body["totalLevy"]!).Should().Be(8.80m);
        ((decimal)body["totalAmount"]!).Should().Be(236m);
        body["businessPartnerName"]!.ToString().Should().Be("Cash customer");
        body["transactionDate"]!.ToString().Should().Be("2026-12-11T13:05:00");
        var items = body["items"]!.AsArray();
        items.Should().HaveCount(3);
        ((decimal)items[0]!["levyAmountA"]!).Should().Be(3.14m);   // 4.40 × 160/224
        ((decimal)items[1]!["levyAmountA"]!).Should().Be(0m);      // exempt water carries no levy
        items[1]!["itemCategory"]!.ToString().Should().Be("EXM");
        ((decimal)items[2]!["levyAmountB"]!).Should().Be(1.26m);   // 4.40 × 64/224
    }

    [Fact]
    public void A_refund_goes_to_GRA_flagged_as_a_refund_of_the_original_bill()
    {
        var body = PaymentsMath.GraInvoice(Bill("Refund"), "Osampim POS", PaymentsMath.LevyMap("NHIL=A"), new HashSet<string> { "VAT" });
        body["flag"]!.ToString().Should().Be("REFUND");
        body["reference"]!.ToString().Should().Be("B-0042");
        body["invoiceNumber"]!.ToString().Should().Be("RFD-0007");
    }

    [Fact]
    public void GRAs_answer_is_read_wherever_its_fields_sit_and_a_refusal_is_reported()
    {
        var flat = PaymentsMath.ParseGra("{\"response\":{\"ysdcid\":\"SDC-77\",\"ysdcrecnum\":\"99/1\",\"ysdcregsig\":\"ABCD\",\"qr_code\":\"https://gra/qr/1\"}}");
        flat.Error.Should().BeNull();
        flat.SdcId.Should().Be("SDC-77");
        flat.ReceiptNumber.Should().Be("99/1");
        flat.Signature.Should().Be("ABCD");
        flat.QrText.Should().Be("https://gra/qr/1");
        var refused = PaymentsMath.ParseGra("{\"status\":\"FAILED\",\"message\":\"Invalid TIN\"}");
        refused.Error.Should().Be("Invalid TIN");
        PaymentsMath.ParseGra("<html>").Error.Should().Contain("could not be read");
    }

    [Fact]
    public void The_training_stamp_says_it_is_simulated_and_changes_with_the_invoice()
    {
        var a = PaymentsMath.SimulatedStamp("B-1", 10m, "{\"a\":1}");
        var b = PaymentsMath.SimulatedStamp("B-1", 10m, "{\"a\":2}");
        a.SdcId.Should().Be("SIMULATED-SDC");
        a.QrText.Should().Contain("SIMULATED");
        (a.Signature == b.Signature).Should().BeFalse();
    }

    [Fact]
    public void Signing_retries_back_off_to_hourly()
    {
        PaymentsMath.InvoiceBackoff(1).Should().Be(TimeSpan.FromMinutes(1));
        PaymentsMath.InvoiceBackoff(3).Should().Be(TimeSpan.FromMinutes(15));
        PaymentsMath.InvoiceBackoff(9).Should().Be(TimeSpan.FromHours(1));
    }
}
