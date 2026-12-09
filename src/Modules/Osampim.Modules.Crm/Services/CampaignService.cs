using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Osampim.Modules.Crm.Contracts;
using Osampim.Modules.Crm.Domain;
using Osampim.Modules.Crm.Persistence;
using Osampim.Modules.FrontDesk.Contracts;
using Osampim.Shared.Results;

namespace Osampim.Modules.Crm.Services;

/// <summary>Marketing messages: campaigns to a filtered audience and automatic birthday/anniversary greetings. Only guests who consented to the channel are messaged.</summary>
public sealed class CampaignService
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly CrmDbContext _db;
    private readonly CrmContext _ctx;
    private readonly AudienceBuilder _audience;
    private readonly IConfiguration _config;
    public CampaignService(CrmDbContext db, CrmContext ctx, AudienceBuilder audience, IConfiguration config) { _db = db; _ctx = ctx; _audience = audience; _config = config; }
    private Guid CompanyId => _ctx.CompanyId;

    public static AudienceFilter Filter(string? json) => string.IsNullOrWhiteSpace(json) ? new AudienceFilter() : JsonSerializer.Deserialize<AudienceFilter>(json, Json) ?? new AudienceFilter();
    public static MessageDto ToDto(Message m, string? guestName) => new(m.Id, m.Channel, m.To, m.Subject, m.Body, m.Status, m.Error, m.QueuedAt, m.SentAt, m.GuestId, guestName, m.CampaignId);

    private async Task<CampaignDto> DtoAsync(Campaign c, CancellationToken ct)
    {
        var counts = await _db.Messages.AsNoTracking().Where(m => m.CampaignId == c.Id).GroupBy(m => m.Status).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N, ct);
        return new CampaignDto(c.Id, c.Name, c.Kind, c.Channel, c.Subject, c.Body, Filter(c.Audience), c.Status, c.SentAt, c.Recipients, c.Skipped,
            counts.GetValueOrDefault(MessageStatus.Sent), counts.GetValueOrDefault(MessageStatus.Failed), counts.GetValueOrDefault(MessageStatus.Queued), c.CreatedByName, c.CreatedAt);
    }

    public async Task<IReadOnlyList<CampaignDto>> ListAsync(CancellationToken ct)
    {
        var list = await _db.Campaigns.AsNoTracking().Where(c => c.CompanyId == CompanyId).OrderByDescending(c => c.CreatedAt).Take(200).ToListAsync(ct);
        var result = new List<CampaignDto>();
        foreach (var c in list) result.Add(await DtoAsync(c, ct));
        return result;
    }

    public async Task<Result<CampaignDto>> GetAsync(Guid id, CancellationToken ct)
    {
        var c = await _db.Campaigns.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == CompanyId, ct);
        return c is null ? Error.NotFound("Campaign") : await DtoAsync(c, ct);
    }

    private static string? Problem(SaveCampaignRequest r)
    {
        if (string.IsNullOrWhiteSpace(r.Name)) return "Name the campaign.";
        if (string.IsNullOrWhiteSpace(r.Body)) return "Write the message.";
        if (r.Channel == MessageChannel.Email && string.IsNullOrWhiteSpace(r.Subject)) return "E-mails need a subject.";
        if (r.Channel != MessageChannel.Email && r.Body.Length > 640) return "Keep SMS and WhatsApp messages to 640 characters (4 SMS).";
        if (r.Body.Length > 2000) return "The message is too long (2,000 characters at most).";
        return null;
    }

    public async Task<Result<CampaignDto>> SaveAsync(Guid? id, SaveCampaignRequest r, CancellationToken ct)
    {
        if (Problem(r) is { } p) return Error.Validation(p);
        var c = id is null ? new Campaign { CompanyId = CompanyId, CreatedByName = await _ctx.UserNameAsync(ct) } : await _db.Campaigns.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == CompanyId, ct);
        if (c is null) return Error.NotFound("Campaign");
        if (c.Status == CampaignStatus.Sent) return Error.Conflict("The campaign has been sent; copy it to send again.");
        if (id is null) _db.Campaigns.Add(c);
        else if (c.Kind != r.Kind) return Error.Conflict("The kind of campaign cannot change.");
        c.Name = LoyaltyEngine.Cut(r.Name.Trim(), 128); c.Kind = r.Kind; c.Channel = r.Channel; c.Subject = string.IsNullOrWhiteSpace(r.Subject) ? null : LoyaltyEngine.Cut(r.Subject.Trim(), 128);
        c.Body = r.Body.Trim(); c.Audience = JsonSerializer.Serialize(r.Audience ?? new AudienceFilter(), Json);
        await _db.SaveChangesAsync(ct);
        return await DtoAsync(c, ct);
    }

    public async Task<Result<AudiencePreviewDto>> PreviewAsync(Guid id, CancellationToken ct)
    {
        var c = await _db.Campaigns.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == CompanyId, ct);
        if (c is null) return Error.NotFound("Campaign");
        var people = c.Kind == CampaignKind.Manual ? await _audience.BuildAsync(CompanyId, Filter(c.Audience), ct) : await _audience.CelebratingAsync(CompanyId, c.Kind, _ctx.Today, 30, ct);
        var reach = people.Select(x => (x, CrmMath.Reach(c.Channel, x.Profile, x.Guest.Phone, x.Guest.Email))).ToList();
        var ok = reach.Where(x => x.Item2.To != null).ToList();
        var sample = ok.FirstOrDefault().x ?? people.FirstOrDefault();
        var cfg = await _audience.ValuesAsync(ct);
        return new AudiencePreviewDto(people.Count, ok.Count, reach.Count(x => x.Item2.Reason is "no consent" or "unsubscribed"), reach.Count(x => x.Item2.Reason == "no address"),
            ok.Take(8).Select(x => x.x.Guest.FullName).ToList(), sample is null ? CrmMath.Render(c.Body, AudienceBuilder.Values(null, null, cfg)) : CrmMath.Render(c.Body, AudienceBuilder.Values(sample.Guest, sample.Profile, cfg)));
    }

    /// <summary>Queues the campaign for everyone in the audience who consented to the channel (manual campaigns), once each.</summary>
    public async Task<Result<CampaignDto>> SendAsync(Guid id, CancellationToken ct)
    {
        var c = await _db.Campaigns.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == CompanyId, ct);
        if (c is null) return Error.NotFound("Campaign");
        if (c.Kind != CampaignKind.Manual) return Error.Conflict("Birthday and anniversary greetings are switched on, not sent.");
        if (c.Status == CampaignStatus.Sent) return await DtoAsync(c, ct);
        var people = await _audience.BuildAsync(CompanyId, Filter(c.Audience), ct);
        var (queued, skipped) = await _audience.QueueAsync(c, people, p => $"camp:{c.Id:N}:{p.Guest.Id:N}", ct);
        if (queued == 0) return Error.Conflict($"Nobody in the audience can be reached by {c.Channel}: {skipped} have no consent or no address.");
        c.Status = CampaignStatus.Sent; c.SentAt = _ctx.Now; c.Recipients = queued; c.Skipped = skipped;
        await _db.SaveChangesAsync(ct);
        return await DtoAsync(c, ct);
    }

    public async Task<Result<CampaignDto>> SwitchAsync(Guid id, bool on, CancellationToken ct)
    {
        var c = await _db.Campaigns.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == CompanyId, ct);
        if (c is null) return Error.NotFound("Campaign");
        if (c.Kind == CampaignKind.Manual) return Error.Conflict("Only birthday and anniversary greetings are switched on and off.");
        c.Status = on ? CampaignStatus.Active : CampaignStatus.Paused;
        await _db.SaveChangesAsync(ct);
        return await DtoAsync(c, ct);
    }

    /// <summary>Sends the campaign's message to one address (to check how it looks); no consent needed, it is the sender's own address.</summary>
    public async Task<Result<MessageDto>> TestAsync(Guid id, string to, CancellationToken ct)
    {
        var c = await _db.Campaigns.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == CompanyId, ct);
        if (c is null) return Error.NotFound("Campaign");
        var address = c.Channel == MessageChannel.Email ? to?.Trim() : CrmMath.InternationalPhone(to);
        if (string.IsNullOrWhiteSpace(address) || (c.Channel == MessageChannel.Email && !address.Contains('@'))) return Error.Validation("Enter a valid address to send the test to.");
        var cfg = await _audience.ValuesAsync(ct);
        var m = new Message { CompanyId = CompanyId, CampaignId = null, Channel = c.Channel, To = address, Subject = c.Subject is null ? null : "[Test] " + c.Subject,
            Body = CrmMath.Render(c.Body, AudienceBuilder.Values(null, null, cfg)), Key = $"test:{Guid.NewGuid():N}", QueuedAt = _ctx.Now };
        _db.Messages.Add(m);
        await _db.SaveChangesAsync(ct);
        return ToDto(m, null);
    }

    public async Task<IReadOnlyList<MessageDto>> MessagesAsync(Guid? campaignId, MessageStatus? status, CancellationToken ct)
    {
        var q = _db.Messages.AsNoTracking().Where(m => m.CompanyId == CompanyId);
        if (campaignId is { } c) q = q.Where(m => m.CampaignId == c);
        if (status is { } s) q = q.Where(m => m.Status == s);
        var list = await q.OrderByDescending(m => m.QueuedAt).Take(300).ToListAsync(ct);
        var names = await _ctx.Guests.GetAsync(CompanyId, list.Where(m => m.GuestId != null).Select(m => m.GuestId!.Value).Distinct().ToList(), ct);
        return list.Select(m => ToDto(m, m.GuestId is { } g ? names.GetValueOrDefault(g)?.FullName : null)).ToList();
    }

    public async Task<Result<MessageDto>> RetryAsync(Guid id, CancellationToken ct)
    {
        var m = await _db.Messages.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == CompanyId, ct);
        if (m is null) return Error.NotFound("Message");
        if (m.Status != MessageStatus.Failed) return Error.Conflict("Only failed messages are sent again.");
        m.Status = MessageStatus.Queued; m.Attempts = 0; m.Error = null;
        await _db.SaveChangesAsync(ct);
        return ToDto(m, null);
    }

    public async Task<MessagingStatusDto> StatusAsync(CancellationToken ct)
    {
        var mode = (await _ctx.Settings.GetAsync(null, "crm.messaging.mode", ct) ?? "live").Trim().ToLowerInvariant();
        var since = _ctx.Now.AddHours(-24);
        var o = MessagingOptions.From(_config);
        return new MessagingStatusDto(mode, o.EmailReady, o.SmsReady, o.WhatsAppReady,
            await _db.Messages.CountAsync(m => m.CompanyId == CompanyId && m.Status == MessageStatus.Queued, ct),
            await _db.Messages.CountAsync(m => m.CompanyId == CompanyId && m.Status == MessageStatus.Failed && m.QueuedAt >= since, ct));
    }
}

/// <summary>Finds the guests a campaign goes to and queues their messages. Works for an explicit company (also used by the daily worker).</summary>
public sealed class AudienceBuilder
{
    private readonly CrmDbContext _db;
    private readonly IGuestDirectory _guests;
    private readonly Organisation.Contracts.ISettingsReader _settings;
    private readonly LoyaltyEngine _loyalty;
    private readonly Osampim.Shared.Abstractions.IClock _clock;

    public AudienceBuilder(CrmDbContext db, IGuestDirectory guests, Organisation.Contracts.ISettingsReader settings, LoyaltyEngine loyalty, Osampim.Shared.Abstractions.IClock clock)
    {
        _db = db; _guests = guests; _settings = settings; _loyalty = loyalty; _clock = clock;
    }

    public sealed record Person(GuestInfo Guest, CustomerProfile Profile);
    public sealed record TemplateConfig(string Hotel, decimal PointValue, string? PublicUrl, IReadOnlyDictionary<Guid, string> Tiers);

    public async Task<TemplateConfig> ValuesAsync(CancellationToken ct) => new(
        await _settings.GetAsync(null, "crm.messaging.sender_name", ct) is { Length: > 0 } h ? h : "our hotel", (await _loyalty.SettingsAsync(ct)).PointValue,
        await _settings.GetAsync(null, "crm.messaging.public_url", ct) is { Length: > 0 } u ? u.TrimEnd('/') : null,
        await _db.Tiers.AsNoTracking().ToDictionaryAsync(t => t.Id, t => t.Name, ct));

    public static IReadOnlyDictionary<string, string> Values(GuestInfo? g, CustomerProfile? p, TemplateConfig cfg) => new Dictionary<string, string>
    {
        ["name"] = g?.FullName ?? "Ama Mensah", ["first_name"] = g is null ? "Ama" : CrmMath.FirstName(g.FullName),
        ["points"] = (p?.PointsBalance ?? 1250).ToString("N0"), ["points_value"] = $"GH₵{CrmMath.ValueOf(p?.PointsBalance ?? 1250, cfg.PointValue):N2}",
        ["tier"] = p?.TierId is { } t ? cfg.Tiers.GetValueOrDefault(t, "") : "", ["membership"] = p?.MembershipNumber ?? "", ["hotel"] = cfg.Hotel,
        ["unsubscribe"] = cfg.PublicUrl is null || p is null ? "" : $"{cfg.PublicUrl}/api/public/crm/unsubscribe?t={p.UnsubscribeToken}",
    };

    private async Task<List<Person>> PeopleAsync(List<CustomerProfile> profiles, CancellationToken ct)
    {
        var result = new List<Person>();
        foreach (var chunk in profiles.Chunk(500))
        {
            if (chunk.Length == 0) continue;
            var guests = await _guests.GetAsync(chunk[0].CompanyId, chunk.Select(p => p.Id).ToList(), ct);
            result.AddRange(chunk.Where(p => guests.ContainsKey(p.Id)).Select(p => new Person(guests[p.Id], p)));
        }
        return result;
    }

    public async Task<List<Person>> BuildAsync(Guid companyId, AudienceFilter f, CancellationToken ct)
    {
        var profiles = await _db.Profiles.AsNoTracking().Where(p => p.CompanyId == companyId).ToListAsync(ct);
        var since = _clock.UtcNow.AddDays(-365);
        var spend = f.MinSpend is null ? new Dictionary<Guid, decimal>()
            : await _db.Activities.AsNoTracking().Where(a => a.CompanyId == companyId && a.OccurredAt >= since).GroupBy(a => a.GuestId).Select(g => new { g.Key, S = g.Sum(x => x.Amount) })
                .ToDictionaryAsync(x => x.Key, x => x.S, ct);
        var today = _loyalty.Today;
        return await PeopleAsync(profiles.Where(p => CrmMath.Matches(f, p, spend.GetValueOrDefault(p.Id), today)).ToList(), ct);
    }

    /// <summary>Guests whose birthday (or anniversary) falls within <paramref name="days"/> days from <paramref name="from"/> (0 = that day only).</summary>
    public async Task<List<Person>> CelebratingAsync(Guid companyId, CampaignKind kind, DateOnly from, int days, CancellationToken ct)
    {
        var profiles = await _db.Profiles.AsNoTracking().Where(p => p.CompanyId == companyId && (kind == CampaignKind.Birthday ? p.Birthday != null : p.Anniversary != null)).ToListAsync(ct);
        return await PeopleAsync(profiles.Where(p => CrmMath.DaysUntil((kind == CampaignKind.Birthday ? p.Birthday : p.Anniversary)!.Value, from) <= days).ToList(), ct);
    }

    public async Task<(int Queued, int Skipped)> QueueAsync(Campaign c, IEnumerable<Person> people, Func<Person, string> key, CancellationToken ct)
    {
        var cfg = await ValuesAsync(ct);
        int queued = 0, skipped = 0;
        var keys = new HashSet<string>(await _db.Messages.AsNoTracking().Where(m => m.CampaignId == c.Id).Select(m => m.Key).ToListAsync(ct));
        foreach (var person in people)
        {
            var (to, _) = CrmMath.Reach(c.Channel, person.Profile, person.Guest.Phone, person.Guest.Email);
            if (to is null) { skipped++; continue; }
            var k = key(person);
            if (!keys.Add(k)) continue;
            var values = Values(person.Guest, person.Profile, cfg);
            var body = CrmMath.Render(c.Body, values);
            if (c.Channel == MessageChannel.Email && !c.Body.Contains("{unsubscribe}") && values["unsubscribe"] is { Length: > 0 } link)
                body += $"\n\n—\nYou receive this because you agreed to hear from {cfg.Hotel}. Unsubscribe: {link}";
            _db.Messages.Add(new Message { CompanyId = c.CompanyId, GuestId = person.Guest.Id, CampaignId = c.Id, Channel = c.Channel, To = LoyaltyEngine.Cut(to, 128),
                Subject = c.Subject is null ? null : LoyaltyEngine.Cut(CrmMath.Render(c.Subject, values), 128), Body = LoyaltyEngine.Cut(body, 2000), Key = k, QueuedAt = _clock.UtcNow });
            queued++;
        }
        await _db.SaveChangesAsync(ct);
        return (queued, skipped);
    }
}
