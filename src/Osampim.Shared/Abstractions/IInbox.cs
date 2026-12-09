namespace Osampim.Shared.Abstractions;

/// <summary>A notice for people's inbox (the bell at the top of the screen).</summary>
public sealed record InboxItem(string Title, string Body, string? Link = null, string Severity = "info", string? Source = null);

/// <summary>Sprint 5.3 — the in-app notification inbox (implemented by the Automation module). Best effort: callers never fail on it.</summary>
public interface IInbox
{
    Task SendAsync(Guid companyId, IReadOnlyCollection<Guid> userIds, InboxItem item, CancellationToken ct);
    /// <summary>To everyone holding <paramref name="permission"/> who works at <paramref name="branchId"/> (or at every branch).</summary>
    Task SendToPermissionAsync(Guid companyId, Guid? branchId, string permission, InboxItem item, CancellationToken ct);
}
