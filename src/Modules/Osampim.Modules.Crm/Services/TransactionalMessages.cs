using Microsoft.EntityFrameworkCore;
using Osampim.Modules.Crm.Contracts;
using Osampim.Modules.Crm.Domain;
using Osampim.Modules.Crm.Persistence;
using Osampim.Shared.Abstractions;

namespace Osampim.Modules.Crm.Services;

/// <summary>Service messages ride the same queue and senders as campaigns (MessageSender), keyed so a retry never sends twice.</summary>
public sealed class TransactionalMessages : ITransactionalMessages
{
    private readonly CrmDbContext _db;
    private readonly IClock _clock;
    public TransactionalMessages(CrmDbContext db, IClock clock) { _db = db; _clock = clock; }

    public async Task<bool> QueueAsync(TransactionalMessage m, CancellationToken ct)
    {
        if (!Enum.TryParse<MessageChannel>(m.Channel, true, out var channel)) return false;
        var to = channel == MessageChannel.Email ? m.To?.Trim() : CrmMath.InternationalPhone(m.To);
        if (string.IsNullOrWhiteSpace(to) || (channel == MessageChannel.Email && !to.Contains('@')) || to.Length > 128) return false;
        var key = m.Key.Length > 96 ? m.Key[..96] : m.Key;
        if (await _db.Messages.AnyAsync(x => x.CompanyId == m.CompanyId && x.Key == key, ct)) return true;
        var body = m.Body.Length > 2000 ? m.Body[..1997] + "…" : m.Body;
        var subject = m.Subject is { Length: > 128 } s ? s[..128] : m.Subject;
        _db.Messages.Add(new Message { CompanyId = m.CompanyId, GuestId = m.GuestId, Channel = channel, To = to, Subject = subject, Body = body, Key = key, QueuedAt = _clock.UtcNow });
        await _db.SaveChangesAsync(ct);
        return true;
    }
}
