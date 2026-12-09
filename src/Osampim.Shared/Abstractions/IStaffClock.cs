namespace Osampim.Shared.Abstractions;

/// <summary>A punch from a time clock: the staff number and the clock's local time.</summary>
public sealed record DevicePunch(string EmployeeNumber, DateTime LocalTime);

/// <summary>Recorded: clock-ins and clock-outs made. Repeats: punches already covered. Unknown: staff numbers not found or not active.</summary>
public sealed record PunchOutcome(int Recorded, int Repeats, IReadOnlyList<string> Unknown);

public sealed record ClockStaff(string Number, string Name, Guid BranchId);

/// <summary>Sprint 5.3 — attendance from biometric time clocks (implemented by the HR module).</summary>
public interface IStaffClock
{
    /// <summary>Records punches in time order: a punch clocks in, or out when a shift is open. Punches that arrive late from a clock that was offline still count.</summary>
    Task<PunchOutcome> RecordAsync(Guid companyId, IReadOnlyList<DevicePunch> punches, CancellationToken ct);
    Task<IReadOnlyList<ClockStaff>> ActiveStaffAsync(Guid companyId, CancellationToken ct);
}
