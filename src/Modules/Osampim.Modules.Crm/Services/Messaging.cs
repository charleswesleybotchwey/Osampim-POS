using System.Net.Mail;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Osampim.Modules.Accounting.Contracts;
using Osampim.Modules.Crm.Contracts;
using Osampim.Modules.Crm.Domain;
using Osampim.Modules.Crm.Persistence;
using Osampim.Modules.Organisation.Contracts;
using Osampim.Shared.Abstractions;
using Osampim.Shared.Domain;

namespace Osampim.Modules.Crm.Services;

/// <summary>
/// Message providers, from configuration (secrets stay out of the database): Messaging:Smtp:{Host,Port,User,Password,From,EnableSsl} for e-mail and
/// Messaging:Sms / Messaging:WhatsApp:{Url,ApiKey,AuthHeader,Sender,Body} for HTTP gateways (Arkesel, Hubtel, mNotify… — Body is a JSON template with {to}, {message}, {sender}).
/// </summary>
public sealed record GatewayOptions(string? Url, string? ApiKey, string AuthHeader, string? Sender, string Body)
{
    public bool Ready => !string.IsNullOrWhiteSpace(Url);
}

public sealed record MessagingOptions(string? SmtpHost, int SmtpPort, string? SmtpUser, string? SmtpPassword, string? SmtpFrom, bool SmtpSsl, GatewayOptions Sms, GatewayOptions WhatsApp)
{
    public bool EmailReady => !string.IsNullOrWhiteSpace(SmtpHost) && !string.IsNullOrWhiteSpace(SmtpFrom);
    public bool SmsReady => Sms.Ready;
    public bool WhatsAppReady => WhatsApp.Ready;

    private static GatewayOptions Gateway(IConfiguration c, string name, string body) => new(c[$"Messaging:{name}:Url"], c[$"Messaging:{name}:ApiKey"],
        c[$"Messaging:{name}:AuthHeader"] is { Length: > 0 } h ? h : "api-key", c[$"Messaging:{name}:Sender"], c[$"Messaging:{name}:Body"] is { Length: > 0 } b ? b : body);

    public static MessagingOptions From(IConfiguration c) => new(c["Messaging:Smtp:Host"], int.TryParse(c["Messaging:Smtp:Port"], out var p) ? p : 587, c["Messaging:Smtp:User"],
        c["Messaging:Smtp:Password"], c["Messaging:Smtp:From"], !string.Equals(c["Messaging:Smtp:EnableSsl"], "false", StringComparison.OrdinalIgnoreCase),
        Gateway(c, "Sms", "{\"sender\":\"{sender}\",\"message\":\"{message}\",\"recipients\":[\"{to}\"]}"),
        Gateway(c, "WhatsApp", "{\"to\":\"{to}\",\"message\":\"{message}\"}"));
}

/// <summary>Sends queued messages. Mode (Settings → System, crm.messaging.mode): live sends through the providers, simulate marks them sent without sending (training, tests), off holds them.</summary>
public sealed class MessageSender
{
    private readonly CrmDbContext _db;
    private readonly ISettingsReader _settings;
    private readonly IHttpClientFactory _http;
    private readonly IClock _clock;
    private readonly MessagingOptions _o;
    private readonly ILogger<MessageSender> _log;

    public MessageSender(CrmDbContext db, ISettingsReader settings, IHttpClientFactory http, IClock clock, IConfiguration config, ILogger<MessageSender> log)
    {
        _db = db; _settings = settings; _http = http; _clock = clock; _o = MessagingOptions.From(config); _log = log;
    }

    public async Task<int> RunAsync(CancellationToken ct)
    {
        var mode = (await _settings.GetAsync(null, "crm.messaging.mode", ct) ?? "live").Trim().ToLowerInvariant();
        if (mode == "off") return 0;
        var batch = await _db.Messages.Where(m => m.Status == MessageStatus.Queued).OrderBy(m => m.QueuedAt).Take(50).ToListAsync(ct);
        foreach (var m in batch)
        {
            m.Attempts++;
            try
            {
                var reference = mode == "simulate" ? "simulated" : await SendAsync(m, ct);
                m.Status = MessageStatus.Sent; m.SentAt = _clock.UtcNow; m.ProviderRef = LoyaltyEngine.Cut(reference, 64); m.Error = null;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                m.Error = LoyaltyEngine.Cut(ex.Message, 512);
                // Not configured: fail at once (nothing will change by retrying); network errors get five tries.
                if (ex is InvalidOperationException || m.Attempts >= 5) m.Status = MessageStatus.Failed;
                _log.LogWarning("CRM message {Id} to {Channel} failed (attempt {Attempt}): {Error}", m.Id, m.Channel, m.Attempts, ex.Message);
            }
        }
        await _db.SaveChangesAsync(ct);
        return batch.Count;
    }

    private async Task<string?> SendAsync(Message m, CancellationToken ct)
    {
        switch (m.Channel)
        {
            case MessageChannel.Email:
                if (!_o.EmailReady) throw new InvalidOperationException("E-mail is not configured (Messaging:Smtp:Host and From).");
                using (var smtp = new SmtpClient(_o.SmtpHost, _o.SmtpPort) { EnableSsl = _o.SmtpSsl })
                {
                    if (!string.IsNullOrWhiteSpace(_o.SmtpUser)) smtp.Credentials = new System.Net.NetworkCredential(_o.SmtpUser, _o.SmtpPassword);
                    using var mail = new MailMessage(_o.SmtpFrom!, m.To, m.Subject ?? "", m.Body) { BodyEncoding = Encoding.UTF8, SubjectEncoding = Encoding.UTF8 };
                    await smtp.SendMailAsync(mail, ct);
                }
                return null;
            default:
                var g = m.Channel == MessageChannel.Sms ? _o.Sms : _o.WhatsApp;
                if (!g.Ready) throw new InvalidOperationException($"{(m.Channel == MessageChannel.Sms ? "SMS" : "WhatsApp")} is not configured (Messaging:{m.Channel}:Url).");
                var body = g.Body.Replace("{to}", CrmMath.JsonEscape(m.To)).Replace("{message}", CrmMath.JsonEscape(m.Body)).Replace("{sender}", CrmMath.JsonEscape(g.Sender ?? ""));
                using (var req = new HttpRequestMessage(HttpMethod.Post, g.Url) { Content = new StringContent(body, Encoding.UTF8, "application/json") })
                {
                    if (!string.IsNullOrWhiteSpace(g.ApiKey))
                    {
                        if (g.AuthHeader.Equals("Authorization", StringComparison.OrdinalIgnoreCase)) req.Headers.TryAddWithoutValidation("Authorization", g.ApiKey);
                        else req.Headers.TryAddWithoutValidation(g.AuthHeader, g.ApiKey);
                    }
                    using var res = await _http.CreateClient("crm-messaging").SendAsync(req, ct);
                    var text = await res.Content.ReadAsStringAsync(ct);
                    if (!res.IsSuccessStatusCode) throw new HttpRequestException($"Gateway answered {(int)res.StatusCode}: {LoyaltyEngine.Cut(text, 200)}");
                    return text;
                }
        }
    }
}

/// <summary>Daily upkeep for one company: points and vouchers past their date, tiers moved by the rolling 12 months, birthday and anniversary greetings. Safe to run often.</summary>
public sealed class CrmUpkeep
{
    private readonly CrmDbContext _db;
    private readonly LoyaltyEngine _loyalty;
    private readonly CrmWallet _wallet;
    private readonly AudienceBuilder _audience;
    private readonly IJournalPoster _journals;

    public CrmUpkeep(CrmDbContext db, LoyaltyEngine loyalty, CrmWallet wallet, AudienceBuilder audience, IJournalPoster journals)
    {
        _db = db; _loyalty = loyalty; _wallet = wallet; _audience = audience; _journals = journals;
    }

    public async Task<string> RunAsync(Guid companyId, CancellationToken ct)
    {
        var expired = await _loyalty.ExpireAsync(companyId, ct);
        var vouchers = await _wallet.ExpireVouchersAsync(companyId, _journals, ct);
        var moved = 0;
        var members = await _db.Profiles.Where(p => p.CompanyId == companyId && p.MembershipNumber != null && !p.TierLocked).ToListAsync(ct);
        foreach (var p in members) { var before = p.TierId; await _loyalty.EvaluateTierAsync(p, ct); if (p.TierId != before) moved++; }
        await _db.SaveChangesAsync(ct);
        var greeted = 0;
        var today = _loyalty.Today;
        foreach (var c in await _db.Campaigns.Where(x => x.CompanyId == companyId && x.Status == CampaignStatus.Active && x.Kind != CampaignKind.Manual).ToListAsync(ct))
        {
            var people = await _audience.CelebratingAsync(companyId, c.Kind, today, 0, ct);
            var (q, s) = await _audience.QueueAsync(c, people, p => $"{c.Kind.ToString().ToLowerInvariant()}:{c.Id:N}:{p.Guest.Id:N}:{today.Year}", ct);
            c.Recipients += q; c.Skipped += s; greeted += q;
        }
        await _db.SaveChangesAsync(ct);
        return $"points expired for {expired} guest(s), {vouchers} voucher(s) expired, {moved} tier change(s), {greeted} greeting(s) queued";
    }
}

/// <summary>Sends queued messages every half minute and runs the daily upkeep every hour.</summary>
public sealed class CrmWorker : BackgroundService
{
    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<CrmWorker> _log;
    public CrmWorker(IServiceScopeFactory scopes, ILogger<CrmWorker> log) { _scopes = scopes; _log = log; }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Delay(TimeSpan.FromSeconds(20), stoppingToken);
        var lastUpkeep = DateTimeOffset.MinValue;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = _scopes.CreateScope();
                await scope.ServiceProvider.GetRequiredService<MessageSender>().RunAsync(stoppingToken);
                if (DateTimeOffset.UtcNow - lastUpkeep > TimeSpan.FromHours(1))
                {
                    lastUpkeep = DateTimeOffset.UtcNow;
                    foreach (var company in (await scope.ServiceProvider.GetRequiredService<IBranchDirectory>().ListAsync(stoppingToken)).Select(b => b.CompanyId).Distinct())
                    {
                        using var s2 = _scopes.CreateScope();
                        _log.LogInformation("CRM upkeep: {Summary}", await s2.ServiceProvider.GetRequiredService<CrmUpkeep>().RunAsync(company, stoppingToken));
                    }
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { _log.LogError(ex, "CRM worker failed"); }
            await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken);
        }
    }
}

/// <summary>Visits and spend from the front desk, POS and events; coupon uses from POS.</summary>
public sealed class CrmEventsHandler : IDomainEventHandler<CustomerActivity>, IDomainEventHandler<CouponRedeemed>
{
    private readonly LoyaltyEngine _loyalty;
    private readonly CrmWallet _wallet;
    public CrmEventsHandler(LoyaltyEngine loyalty, CrmWallet wallet) { _loyalty = loyalty; _wallet = wallet; }
    public Task HandleAsync(CustomerActivity e, CancellationToken ct) => _loyalty.RecordAsync(e, ct);
    public Task HandleAsync(CouponRedeemed e, CancellationToken ct) => _wallet.RecordCouponAsync(e, ct);
}
