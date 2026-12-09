namespace Osampim.Shared.Domain;

/// <summary>Sprint 5.3 — a time clock stopped getting in touch with the server.</summary>
public sealed record ClockWentOffline(Guid CompanyId, Guid BranchId, Guid DeviceId, string Name, DateTimeOffset? LastSeenAt) : DomainEvent;

/// <summary>Sprint 5.3 — a room key card was reported lost.</summary>
public sealed record KeyCardLost(Guid CompanyId, Guid BranchId, Guid KeyId, string RoomNumber, string GuestName, string? CardNumber) : DomainEvent;
