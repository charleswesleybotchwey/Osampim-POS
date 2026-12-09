using Osampim.Shared.Domain;

namespace Osampim.Modules.Devices.Domain;

public enum ClockStatus { Pending = 1, Active = 2, Disabled = 3 }
public enum CommandStatus { Queued = 1, Sent = 2, Done = 3, Failed = 4 }
public enum KeyStatus { Active = 1, Returned = 2, Lost = 3, Voided = 4, Expired = 5 }

/// <summary>
/// Sprint 5.3 — a ZKTeco time clock (fingerprint, face or card) that pushes punches to the server over the network (ADMS "iclock" protocol).
/// A clock that calls in for the first time waits as Pending until a manager accepts it; only accepted clocks may send punches.
/// </summary>
public sealed class ClockDevice : Entity
{
    public ClockDevice() { }
    public ClockDevice(Guid id) : base(id) { }
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public string SerialNumber { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public ClockStatus Status { get; set; } = ClockStatus.Pending;
    /// <summary>Only accept calls from the address the clock had when it was accepted.</summary>
    public bool LockToIp { get; set; }
    public string? AllowedIp { get; set; }
    public DateTimeOffset? LastSeenAt { get; set; }
    public string? LastIp { get; set; }
    /// <summary>Where the clock is in its punch log, so it only sends new punches.</summary>
    public string? AttLogStamp { get; set; }
    public string? OperLogStamp { get; set; }
    public int PunchCount { get; set; }
    public DateTimeOffset? LastPunchAt { get; set; }
    /// <summary>When managers were last told the clock is offline (once per outage).</summary>
    public DateTimeOffset? OfflineAlertedAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    /// <summary>Punches older than the day before this are history from before Osampim and are kept but not counted.</summary>
    public DateTimeOffset? AcceptedAt { get; set; }
    public string? AcceptedByName { get; set; }
}

/// <summary>A staff member's number on the time clocks (clocks know people by a number, not by the staff number).</summary>
public sealed class ClockUser
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CompanyId { get; set; }
    public int Pin { get; set; }
    public string EmployeeNumber { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>A command waiting for a clock to collect it (add or remove a person). Seq is the command number the clock reports back.</summary>
public sealed class ClockCommand
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CompanyId { get; set; }
    public Guid DeviceId { get; set; }
    public int Seq { get; set; }
    public string Command { get; set; } = string.Empty;
    public CommandStatus Status { get; set; } = CommandStatus.Queued;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? SentAt { get; set; }
    public DateTimeOffset? DoneAt { get; set; }
    public int? ReturnCode { get; set; }
}

/// <summary>Every punch a clock sent, kept once (clocks resend after a lost answer). Outcome: in, out, repeat or unknown.</summary>
public sealed class ClockPunch
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CompanyId { get; set; }
    public Guid DeviceId { get; set; }
    public int Pin { get; set; }
    public DateTimeOffset PunchedAt { get; set; }
    public int State { get; set; }
    public int Verify { get; set; }
    public string Outcome { get; set; } = string.Empty;
    public DateTimeOffset ReceivedAt { get; set; }
}

/// <summary>A room key card cut for a stay, from issue until it is handed back, lost, voided or the guest leaves the room.</summary>
public sealed class KeyCard : Entity
{
    public KeyCard() { }
    public KeyCard(Guid id) : base(id) { }
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public Guid StayId { get; set; }
    public Guid ReservationId { get; set; }
    public Guid RoomId { get; set; }
    public string RoomNumber { get; set; } = string.Empty;
    public string GuestName { get; set; } = string.Empty;
    public string? CardNumber { get; set; }
    public DateTimeOffset ValidFrom { get; set; }
    public DateTimeOffset ValidUntil { get; set; }
    public KeyStatus Status { get; set; } = KeyStatus.Active;
    /// <summary>Encoder: cut by the lock encoder through the desktop app. Manual: cut on the lock vendor's own program and recorded here.</summary>
    public string Method { get; set; } = "Manual";
    public DateTimeOffset IssuedAt { get; set; }
    public string IssuedByName { get; set; } = string.Empty;
    public string? Terminal { get; set; }
    public DateTimeOffset? ClosedAt { get; set; }
    public string? ClosedByName { get; set; }
    public string? ClosedReason { get; set; }
}
