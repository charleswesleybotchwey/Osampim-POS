using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Osampim.Modules.Organisation.Contracts;
using Osampim.Modules.Payments.Contracts;
using Osampim.Modules.Payments.Domain;
using Osampim.Modules.Payments.Persistence;
using Osampim.Shared.Abstractions;
using Osampim.Shared.Results;

namespace Osampim.Modules.Payments.Services;

/// <summary>
/// Gateway charges: starting a mobile-money prompt or payment link, confirming it with the provider, handing it to the payment it pays for,
/// and refunds. A charge only becomes Succeeded from the provider's own answer.
/// </summary>
public sealed class GatewayService : IGatewayCharges
{
    private readonly PaymentsDbContext _db;
    private readonly ProviderRegistry _providers;
    private readonly IClock _clock;
    private readonly ISettingsReader _settings;
    private readonly ILogger<GatewayService> _log;

    public GatewayService(PaymentsDbContext db, ProviderRegistry providers, IClock clock, ISettingsReader settings, ILogger<GatewayService> log)
    {
        _db = db; _providers = providers; _clock = clock; _settings = settings; _log = log;
    }

    public static ChargeView View(GatewayCharge c) => new(c.Id, c.Provider, c.Channel.ToString(), c.Network, c.Phone is null ? null : PaymentsMath.MaskPhone(c.Phone), c.Amount, c.Currency,
        c.Purpose, c.PurposeId, c.PurposeRef, c.Status.ToString(), c.Message, c.CheckoutUrl, c.ProviderTransactionId ?? c.Reference, c.Fee, c.CreatedAt, c.PaidAt, c.ClaimedBy, c.Refunded,
        c.Status == ChargeStatus.Pending && c.AwaitingOtp);

    public async Task<GatewayInfo> InfoAsync(Guid companyId, CancellationToken ct)
    {
        var p = _providers.Active;
        var require = string.Equals(await _settings.GetAsync(null, "payments.require_gateway_momo", ct), "true", StringComparison.OrdinalIgnoreCase);
        return p is null
            ? new GatewayInfo(false, "", false, false, false, Array.Empty<string>(), true)
            : new GatewayInfo(true, p.Name, p.MobileMoney, p.PaymentLinks, p.Refunds, PaymentsMath.Networks, !require);
    }

    private async Task<string?> CallbackUrlAsync(Guid branchId, string provider, CancellationToken ct)
    {
        var url = await _settings.GetAsync(branchId, "crm.messaging.public_url", ct);
        return string.IsNullOrWhiteSpace(url) ? null : $"{url.Trim().TrimEnd('/')}/api/public/payments/{provider.ToLowerInvariant()}";
    }

    public async Task<Result<ChargeView>> StartAsync(StartCharge r, CancellationToken ct)
    {
        var provider = _providers.Active;
        if (provider is null) return Error.Validation("No payment gateway is set up (Payments:Provider in the server settings).");
        if (!ChargePurposes.All.Contains(r.Purpose)) return Error.Validation("Unknown payment purpose.");
        if (r.Amount <= 0) return Error.Validation("The amount must be more than zero.");
        if (r.Amount > 100_000m) return Error.Validation("The amount is above the gateway limit of 100,000.00.");
        if (await _db.Charges.AsNoTracking().FirstOrDefaultAsync(x => x.Id == r.Id, ct) is { } existing)
            return existing.CompanyId == r.CompanyId ? View(existing) : Error.Conflict("That charge id is taken.");
        var channel = string.Equals(r.Channel, "Link", StringComparison.OrdinalIgnoreCase) ? ChargeChannel.Link
            : string.Equals(r.Channel, "MobileMoney", StringComparison.OrdinalIgnoreCase) ? ChargeChannel.MobileMoney : (ChargeChannel?)null;
        if (channel is null) return Error.Validation("Choose mobile money or a payment link.");
        string? phone = null, network = null;
        if (channel == ChargeChannel.MobileMoney)
        {
            if (!provider.MobileMoney) return Error.Validation($"{provider.Name} is not set up for mobile money prompts.");
            phone = PaymentsMath.LocalPhone(r.Phone);
            if (phone is null) return Error.Validation("Enter the payer's mobile money number (e.g. 024 123 4567).");
            network = PaymentsMath.Network(r.Network) ?? PaymentsMath.GuessNetwork(phone);
            if (network is null) return Error.Validation("Choose the payer's network: MTN, Telecel or AT.");
            // One prompt at a time per phone and bill: a second tap while the first waits would charge twice.
            var open = await _db.Charges.AsNoTracking().FirstOrDefaultAsync(x => x.CompanyId == r.CompanyId && x.Purpose == r.Purpose && x.PurposeId == r.PurposeId && x.Phone == phone
                && x.Status == ChargeStatus.Pending && x.ExpiresAt > _clock.UtcNow, ct);
            if (open is not null) return Error.Conflict($"A prompt for {PaymentsMath.MaskPhone(phone)} is still waiting for the payer. Check it or wait for it to lapse.");
        }
        else if (!provider.PaymentLinks) return Error.Validation($"{provider.Name} is not set up for payment links.");

        var now = _clock.UtcNow;
        var minutes = int.TryParse(await _settings.GetAsync(r.BranchId, "payments.charge_minutes", ct), out var m) && m is >= 2 and <= 120 ? m : 10;
        var email = !string.IsNullOrWhiteSpace(r.Email) && r.Email.Contains('@') ? r.Email.Trim()
            : (await _settings.GetAsync(r.BranchId, "payments.default_email", ct)) is { Length: > 3 } d && d.Contains('@') ? d.Trim() : "payments@osampim.app";
        var c = new GatewayCharge(r.Id)
        {
            CompanyId = r.CompanyId, BranchId = r.BranchId, Provider = provider.Name, Channel = channel.Value, Network = network, Phone = phone, Email = email,
            PayerName = string.IsNullOrWhiteSpace(r.PayerName) ? null : r.PayerName.Trim(), Amount = Math.Round(r.Amount, 2), Purpose = r.Purpose, PurposeId = r.PurposeId,
            PurposeRef = r.PurposeRef.Length > 32 ? r.PurposeRef[..32] : r.PurposeRef, Reference = PaymentsMath.NewReference(now), CreatedAt = now, CreatedBy = r.CreatedBy,
            CreatedByName = r.CreatedByName, ExpiresAt = now.AddMinutes(channel == ChargeChannel.Link ? Math.Max(60, minutes) : minutes)
        };
        _db.Charges.Add(c);
        await _db.SaveChangesAsync(ct);   // saved before calling out, so a lost answer can still be checked later by its reference

        var callback = await CallbackUrlAsync(r.BranchId, provider.Name, ct);
        try
        {
            var answer = channel == ChargeChannel.MobileMoney
                ? await provider.StartMobileMoneyAsync(c, callback, ct)
                : await provider.StartLinkAsync(c, callback ?? "/api/public/payments/" + provider.Name.ToLowerInvariant(), r.ReturnUrl, ct);
            Apply(c, answer, now);
            if (answer.CheckoutUrl is not null) c.CheckoutUrl = answer.CheckoutUrl;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            _log.LogWarning(ex, "Starting charge {Reference} with {Provider} got no answer", c.Reference, provider.Name);
            c.Message = $"No answer from {provider.Name} yet; it will be checked again.";
        }
        await _db.SaveChangesAsync(ct);
        return View(c);
    }

    internal void Apply(GatewayCharge c, ProviderAnswer a, DateTimeOffset now) => PaymentsMath.Apply(c, a, now);

    public async Task<ChargeView?> GetAsync(Guid companyId, Guid chargeId, CancellationToken ct) =>
        await _db.Charges.AsNoTracking().FirstOrDefaultAsync(x => x.Id == chargeId && x.CompanyId == companyId, ct) is { } c ? View(c) : null;

    public async Task<ChargeView?> CheckAsync(Guid companyId, Guid chargeId, CancellationToken ct)
    {
        var c = await _db.Charges.FirstOrDefaultAsync(x => x.Id == chargeId && x.CompanyId == companyId, ct);
        if (c is null) return null;
        await RefreshAsync(c, ct);
        return View(c);
    }

    /// <summary>Asks the provider about a pending (or recently lapsed) charge and saves the answer; lapses it when the payer ran out of time.</summary>
    internal async Task RefreshAsync(GatewayCharge c, CancellationToken ct)
    {
        if (c.Status is not (ChargeStatus.Pending or ChargeStatus.Expired)) return;
        var now = _clock.UtcNow;
        if (c.LastCheckedAt is { } last && now - last < TimeSpan.FromSeconds(2)) return;   // the till polls; don't hammer the provider
        var provider = _providers.Named(c.Provider);
        if (provider is null) return;
        try
        {
            var answer = await provider.CheckAsync(c, ct);
            Apply(c, answer with { Message = answer.Status == ChargeStatus.Pending ? answer.Message ?? c.Message : answer.Message }, now);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            _log.LogWarning(ex, "Checking charge {Reference} with {Provider} failed", c.Reference, c.Provider);
        }
        c.LastCheckedAt = now; c.Checks++;
        if (c.Status == ChargeStatus.Pending && now > c.ExpiresAt) { c.Status = ChargeStatus.Expired; c.AwaitingOtp = false; c.Message = "The payer did not approve in time."; }
        try { await _db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { _db.ChangeTracker.Clear(); }   // checked at the same moment by the worker or a callback, which saved its answer
    }

    public async Task<Result<ChargeView>> SubmitOtpAsync(Guid companyId, Guid chargeId, string otp, CancellationToken ct)
    {
        var c = await _db.Charges.FirstOrDefaultAsync(x => x.Id == chargeId && x.CompanyId == companyId, ct);
        if (c is null) return Error.NotFound("Payment");
        if (c.Status != ChargeStatus.Pending || !c.AwaitingOtp) return Error.Validation("This payment is not waiting for a code.");
        if (string.IsNullOrWhiteSpace(otp) || otp.Trim().Length > 12) return Error.Validation("Enter the code the payer received.");
        var provider = _providers.Named(c.Provider);
        if (provider is null) return Error.Validation("The gateway for this payment is no longer set up.");
        Apply(c, await provider.SubmitOtpAsync(c, otp.Trim(), ct), _clock.UtcNow);
        await _db.SaveChangesAsync(ct);
        return View(c);
    }

    public async Task<IReadOnlyList<ChargeView>> ForPurposeAsync(Guid companyId, string purpose, Guid purposeId, CancellationToken ct) =>
        (await _db.Charges.AsNoTracking().Where(x => x.CompanyId == companyId && x.Purpose == purpose && x.PurposeId == purposeId).OrderByDescending(x => x.CreatedAt).ToListAsync(ct))
            .Select(View).ToList();

    public async Task<Result<ClaimedCharge>> ClaimAsync(Guid companyId, Guid chargeId, string purpose, Guid purposeId, decimal amount, Guid claimId, CancellationToken ct)
    {
        var c = await _db.Charges.FirstOrDefaultAsync(x => x.Id == chargeId && x.CompanyId == companyId, ct);
        if (c is null) return Error.NotFound("Gateway payment");
        if (c.Status is ChargeStatus.Pending or ChargeStatus.Expired) await RefreshAsync(c, ct);
        if (PaymentsMath.CanClaim(c, purpose, purposeId, amount, claimId) is { } why) return Error.Validation(why);
        if (c.ClaimedBy is null)
        {
            c.ClaimedBy = claimId; c.ClaimedAt = _clock.UtcNow;
            try { await _db.SaveChangesAsync(ct); }
            catch (DbUpdateConcurrencyException) { return Error.Conflict("This payment is being recorded at another till."); }
        }
        return new ClaimedCharge(c.Id, c.Provider, c.Network, c.ProviderTransactionId ?? c.Reference, c.Amount, c.Fee);
    }

    public async Task ReleaseAsync(Guid companyId, Guid chargeId, Guid claimId, CancellationToken ct)
    {
        var c = await _db.Charges.FirstOrDefaultAsync(x => x.Id == chargeId && x.CompanyId == companyId, ct);
        if (c is null || c.ClaimedBy != claimId) return;
        c.ClaimedBy = null; c.ClaimedAt = null;
        await _db.SaveChangesAsync(ct);
    }

    public async Task<Result<GatewayRefundResult>> RefundAsync(Guid companyId, Guid chargeId, decimal amount, string reason, Guid refundId, Guid? by, string byName, CancellationToken ct)
    {
        if (await _db.Refunds.AsNoTracking().FirstOrDefaultAsync(x => x.Id == refundId, ct) is { } done)
            return done.ChargeId == chargeId ? new GatewayRefundResult(done.Id, done.Status.ToString(), done.ProviderReference, done.Message ?? "") : Error.Conflict("That refund id is taken.");
        var c = await _db.Charges.FirstOrDefaultAsync(x => x.Id == chargeId && x.CompanyId == companyId, ct);
        if (c is null) return Error.NotFound("Gateway payment");
        amount = Math.Round(amount, 2);
        if (amount <= 0) return Error.Validation("The refund must be more than zero.");
        var refundable = PaymentsMath.Refundable(c);
        if (amount > refundable) return Error.Validation(refundable == 0 ? "Nothing is left to refund on this payment." : $"At most {refundable:N2} can be refunded on this payment.");
        if (string.IsNullOrWhiteSpace(reason)) return Error.Validation("Give a reason for the refund.");
        var provider = _providers.Named(c.Provider);
        if (provider is null) return Error.Validation("The gateway for this payment is no longer set up.");

        var now = _clock.UtcNow;
        ProviderRefundAnswer answer;
        try { answer = await provider.RefundAsync(c, amount, reason.Trim(), ct); }   // providers without a refund API answer Manual
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            _log.LogWarning(ex, "Refund on {Reference} with {Provider} got no answer", c.Reference, c.Provider);
            return Error.Validation($"{c.Provider} did not answer. Nothing was refunded; try again.");
        }
        if (answer.Status == RefundStatus.Failed) return Error.Validation(answer.Message);

        var r = new GatewayRefund
        {
            Id = refundId, CompanyId = companyId, ChargeId = c.Id, Amount = amount, Reason = reason.Trim().Length > 256 ? reason.Trim()[..256] : reason.Trim(),
            Status = answer.Status, ProviderReference = answer.Reference, Message = answer.Message.Length > 256 ? answer.Message[..256] : answer.Message,
            RequestedBy = by, RequestedByName = byName, CreatedAt = now, CompletedAt = answer.Status == RefundStatus.Processed ? now : null
        };
        _db.Refunds.Add(r);
        c.Refunded += amount;
        c.Status = c.Refunded >= c.Amount ? ChargeStatus.Refunded : ChargeStatus.PartRefunded;
        await _db.SaveChangesAsync(ct);
        return new GatewayRefundResult(r.Id, r.Status.ToString(), r.ProviderReference, r.Message ?? "");
    }

    /// <summary>Staff sent the money back by hand (providers without a refund API): records their reference.</summary>
    public async Task<Result> CompleteManualRefundAsync(Guid companyId, Guid refundId, string reference, CancellationToken ct)
    {
        var r = await _db.Refunds.FirstOrDefaultAsync(x => x.Id == refundId && x.CompanyId == companyId, ct);
        if (r is null) return Result.Failure(Error.NotFound("Refund"));
        if (r.Status is not (RefundStatus.Manual or RefundStatus.Pending)) return Result.Failure(Error.Validation("This refund is already finished."));
        if (string.IsNullOrWhiteSpace(reference)) return Result.Failure(Error.Validation("Enter the reference of the money sent back."));
        r.Status = RefundStatus.Processed; r.ProviderReference = reference.Trim().Length > 64 ? reference.Trim()[..64] : reference.Trim(); r.CompletedAt = _clock.UtcNow;
        r.Message = "Sent back by hand.";
        await _db.SaveChangesAsync(ct);
        return Result.Success();
    }

    /// <summary>A callback from a provider: logged, then the charge it names is checked with the provider (the callback itself is never trusted).</summary>
    public async Task<string> HandleCallbackAsync(string providerName, string body, Func<string, string?> header, CancellationToken ct)
    {
        var provider = _providers.Named(providerName);
        if (provider is null) return "unknown provider";
        var cb = provider.ReadCallback(body, header);
        string outcome;
        var c = cb.Reference is null ? null : await _db.Charges.FirstOrDefaultAsync(x => x.Reference == cb.Reference && x.Provider == provider.Name, ct);
        if (c is null) outcome = "no matching payment";
        else if (provider.Name == "Paystack" && !cb.SignatureValid) outcome = "signature wrong; ignored";
        else
        {
            var before = c.Status;
            c.LastCheckedAt = null;
            await RefreshAsync(c, ct);
            outcome = $"checked with {provider.Name}: {before} → {c.Status}";
        }
        _db.Events.Add(new GatewayEvent
        {
            Provider = provider.Name, EventType = cb.EventType.Length > 64 ? cb.EventType[..64] : cb.EventType, Reference = cb.Reference?.Length > 64 ? cb.Reference[..64] : cb.Reference,
            SignatureValid = cb.SignatureValid, Body = body.Length > 4000 ? body[..4000] : body, Outcome = outcome, ReceivedAt = _clock.UtcNow
        });
        await _db.SaveChangesAsync(ct);
        return outcome;
    }

    /// <summary>The simulator's payment page "Pay" button: marks the link paid at the (simulated) provider; the check then confirms it.</summary>
    public async Task<string?> SimulatePayAsync(string reference, CancellationToken ct)
    {
        var c = await _db.Charges.FirstOrDefaultAsync(x => x.Reference == reference && x.Provider == "Simulated" && x.Channel == ChargeChannel.Link, ct);
        if (c is null || c.Status != ChargeStatus.Pending) return null;
        c.ProviderTransactionId = SimulatedProvider.PaidMark + c.Reference;
        c.LastCheckedAt = null;
        await _db.SaveChangesAsync(ct);
        await RefreshAsync(c, ct);
        return c.Status.ToString();
    }

    /// <summary>Background pass: pending prompts every 15 s for 2 minutes then every minute; lapsed ones for half an hour more (late approvals); pending refunds.</summary>
    public async Task<(int Checked, int Refunds)> PollAsync(CancellationToken ct)
    {
        var now = _clock.UtcNow;
        var recent = now.AddMinutes(-30);
        var due = await _db.Charges.Where(c => c.Status == ChargeStatus.Pending || (c.Status == ChargeStatus.Expired && c.ExpiresAt > recent))
            .OrderBy(c => c.LastCheckedAt).Take(50).ToListAsync(ct);
        var n = 0;
        foreach (var c in due)
        {
            var wait = c.Status == ChargeStatus.Expired ? TimeSpan.FromMinutes(3) : now - c.CreatedAt < TimeSpan.FromMinutes(2) ? TimeSpan.FromSeconds(15) : TimeSpan.FromMinutes(1);
            if (c.LastCheckedAt is { } last && now - last < wait && !(c.Status == ChargeStatus.Pending && now > c.ExpiresAt)) continue;
            await RefreshAsync(c, ct); n++;
        }
        var refunds = await _db.Refunds.Where(r => r.Status == RefundStatus.Pending).OrderBy(r => r.Id).Take(20).ToListAsync(ct);
        foreach (var r in refunds)
        {
            var charge = await _db.Charges.AsNoTracking().FirstOrDefaultAsync(c => c.Id == r.ChargeId, ct);
            var provider = charge is null ? null : _providers.Named(charge.Provider);
            if (provider is null) continue;
            try
            {
                var a = await provider.RefundStatusAsync(r, ct);
                if (a.Status == r.Status) continue;
                r.Status = a.Status;
                if (a.Status == RefundStatus.Processed) r.CompletedAt = now;
                if (a.Message.Length > 0) r.Message = a.Message.Length > 256 ? a.Message[..256] : a.Message;
                if (a.Status == RefundStatus.Failed && await _db.Charges.FirstOrDefaultAsync(c => c.Id == r.ChargeId, ct) is { } failed)
                {
                    // The provider gave up: the money is still with the provider, so the charge can be refunded again (Payments → Refunds lists it).
                    failed.Refunded = Math.Max(0, failed.Refunded - r.Amount);
                    failed.Status = failed.Refunded == 0 ? ChargeStatus.Succeeded : ChargeStatus.PartRefunded;
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { _log.LogWarning(ex, "Refund status check failed"); }
        }
        if (refunds.Count > 0) await _db.SaveChangesAsync(ct);
        return (n, refunds.Count);
    }
}
