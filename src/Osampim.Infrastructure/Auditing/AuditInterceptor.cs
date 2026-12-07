using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Osampim.Infrastructure.Outbox;
using Osampim.Infrastructure.Persistence;
using Osampim.Shared.Abstractions;
using Osampim.Shared.Domain;

namespace Osampim.Infrastructure.Auditing;

/// <summary>
/// Fills audit columns, converts hard deletes of soft-deletable entities into soft deletes,
/// writes an audit_logs row per change and copies raised domain events into the outbox —
/// all inside the same SaveChanges transaction.
/// </summary>
public sealed class AuditInterceptor : SaveChangesInterceptor
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = false };

    private readonly ICurrentUser _currentUser;
    private readonly IClock _clock;
    private readonly IHttpContextAccessor _http;

    public AuditInterceptor(ICurrentUser currentUser, IClock clock, IHttpContextAccessor http)
    {
        _currentUser = currentUser;
        _clock = clock;
        _http = http;
    }

    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        if (eventData.Context is ModuleDbContext ctx) Apply(ctx);
        return base.SavingChanges(eventData, result);
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        if (eventData.Context is ModuleDbContext ctx) Apply(ctx);
        return base.SavingChangesAsync(eventData, result, cancellationToken);
    }

    private void Apply(ModuleDbContext ctx)
    {
        var now = _clock.UtcNow;
        var userId = _currentUser.UserId;
        var reason = _http.HttpContext?.Request.Headers["X-Reason"].FirstOrDefault();
        var ip = _http.HttpContext?.Connection.RemoteIpAddress?.ToString();

        var logs = new List<AuditLog>();
        var events = new List<OutboxMessage>();

        foreach (var entry in ctx.ChangeTracker.Entries().ToList())
        {
            if (entry.Entity is AuditLog or OutboxMessage) continue;

            if (entry.Entity is IAuditable auditable)
            {
                if (entry.State == EntityState.Added)
                {
                    auditable.CreatedAt = now;
                    auditable.CreatedBy = userId;
                }
                else if (entry.State == EntityState.Modified)
                {
                    auditable.UpdatedAt = now;
                    auditable.UpdatedBy = userId;
                }
            }

            var operation = entry.State switch
            {
                EntityState.Added => "Insert",
                EntityState.Modified => "Update",
                EntityState.Deleted => "Delete",
                _ => null
            };

            if (entry.State == EntityState.Deleted && entry.Entity is ISoftDeletable soft)
            {
                entry.State = EntityState.Modified;
                soft.IsDeleted = true;
                soft.DeletedAt = now;
                soft.DeletedBy = userId;
                operation = "SoftDelete";
            }

            if (operation is not null)
            {
                logs.Add(new AuditLog
                {
                    OccurredAt = now,
                    UserId = userId,
                    Username = _currentUser.Username,
                    BranchId = (entry.Entity as IBranchScoped)?.BranchId ?? _currentUser.BranchId,
                    TerminalId = _currentUser.TerminalId,
                    Module = ctx.Schema,
                    EntityType = entry.Metadata.ClrType.Name,
                    EntityId = PrimaryKey(entry),
                    Operation = operation,
                    Before = operation == "Insert" ? null : Serialize(entry, original: true),
                    After = operation == "Delete" ? null : Serialize(entry, original: false),
                    Reason = reason,
                    IpAddress = ip
                });
            }

            if (entry.Entity is Entity entity && entity.DomainEvents.Count > 0)
            {
                foreach (var ev in entity.DomainEvents)
                {
                    events.Add(new OutboxMessage
                    {
                        EventId = ev.EventId,
                        Type = ev.GetType().AssemblyQualifiedName ?? ev.GetType().FullName!,
                        Payload = JsonSerializer.Serialize(ev, ev.GetType(), Json),
                        OccurredAt = ev.OccurredAt,
                        BranchId = (entity as IBranchScoped)?.BranchId ?? _currentUser.BranchId
                    });
                }
                entity.ClearDomainEvents();
            }
        }

        if (logs.Count > 0) ctx.AuditLogs.AddRange(logs);
        if (events.Count > 0) ctx.OutboxMessages.AddRange(events);
    }

    private static string PrimaryKey(EntityEntry entry)
    {
        var key = entry.Metadata.FindPrimaryKey();
        if (key is null) return string.Empty;
        return string.Join("|", key.Properties.Select(p => entry.Property(p.Name).CurrentValue?.ToString()));
    }

    private static string Serialize(EntityEntry entry, bool original)
    {
        var dict = new Dictionary<string, object?>();
        foreach (var prop in entry.Properties)
        {
            if (prop.Metadata.IsShadowProperty()) continue;
            var name = prop.Metadata.Name;
            if (name.EndsWith("Hash", StringComparison.Ordinal)) continue; // never log secrets
            dict[name] = original ? prop.OriginalValue : prop.CurrentValue;
        }
        return JsonSerializer.Serialize(dict, Json);
    }
}
