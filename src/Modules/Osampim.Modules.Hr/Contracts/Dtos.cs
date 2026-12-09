using Osampim.Modules.Hr.Domain;

namespace Osampim.Modules.Hr.Dtos;

public sealed record HrSettingsDto(IReadOnlyList<string> Departments, decimal SsnitEmployeePercent, decimal SsnitEmployerPercent, string PayeBands, decimal NonResidentPercent,
    decimal MonthlyHours, decimal OvertimeMultiplier, int LateGraceMinutes, string WorkDays, int MealsPerDay, decimal MealValue, int AnnualLeaveDays);
public sealed record ReasonRequest(string Reason);
public sealed record DecisionRequest(bool Approve, string? Note);

public sealed record PayItemDto(Guid ComponentId, string Code, string Name, ComponentKind Kind, decimal Amount, decimal Percent);
public sealed record EmployeeSummaryDto(Guid Id, string Number, string Name, string Department, string Position, EmploymentType EmploymentType, EmployeeStatus Status, string? Phone,
    DateOnly HireDate, bool HasPin, Guid? UserId, bool OnLeaveToday, bool ClockedIn);
public sealed record EmployeeDto(Guid Id, string Number, string FirstName, string LastName, string? OtherNames, string? Gender, DateOnly? DateOfBirth, string? Phone, string? Email,
    string? Address, string? EmergencyContact, string? GhanaCard, string? SsnitNumber, string Department, string Position, EmploymentType EmploymentType, EmployeeStatus Status,
    DateOnly HireDate, DateOnly? EndDate, string? EndReason, decimal BasicSalary, decimal HourlyRate, PayMethod PayMethod, string? BankName, string? BankAccount, string? MomoNumber,
    bool SsnitExempt, bool NonResident, int AnnualLeaveDays, Guid? UserId, string? UserName, bool HasPin, string QrToken, IReadOnlyList<PayItemDto> PayItems);
public sealed record PayItemRequest(Guid ComponentId, decimal Amount, decimal Percent);
public sealed record SaveEmployeeRequest(string FirstName, string LastName, string? OtherNames, string? Gender, DateOnly? DateOfBirth, string? Phone, string? Email, string? Address,
    string? EmergencyContact, string? GhanaCard, string? SsnitNumber, string Department, string Position, EmploymentType EmploymentType, DateOnly HireDate, decimal BasicSalary,
    decimal HourlyRate, PayMethod PayMethod, string? BankName, string? BankAccount, string? MomoNumber, bool SsnitExempt, bool NonResident, int? AnnualLeaveDays, Guid? UserId,
    List<PayItemRequest>? PayItems);
public sealed record SetPinRequest(string Pin);
public sealed record TerminateRequest(DateOnly EndDate, string Reason);
public sealed record ApplyStructureRequest(Guid StructureId);

public sealed record ComponentDto(Guid Id, string Code, string Name, ComponentKind Kind, bool Taxable, bool IsActive);
public sealed record SaveComponentRequest(string Code, string Name, ComponentKind Kind, bool Taxable, bool IsActive = true);
public sealed record StructureDto(Guid Id, string Name, decimal BasicSalary, IReadOnlyList<PayItemDto> Items, int Employees);
public sealed record SaveStructureRequest(string Name, decimal BasicSalary, List<PayItemRequest> Items);
public sealed record ShiftDto(Guid Id, string Code, string Name, TimeOnly Start, TimeOnly End, int BreakMinutes, string Color, bool IsActive);
public sealed record SaveShiftRequest(string Code, string Name, TimeOnly Start, TimeOnly End, int BreakMinutes, string? Color, bool IsActive = true);
public sealed record HolidayDto(Guid Id, DateOnly Date, string Name);
public sealed record SaveHolidayRequest(DateOnly Date, string Name);
public sealed record LeaveTypeDto(Guid Id, string Code, string Name, int DaysPerYear, bool Paid, bool CalendarDays, bool UsesEmployeeEntitlement, bool IsActive);
public sealed record SaveLeaveTypeRequest(string Code, string Name, int DaysPerYear, bool Paid, bool CalendarDays, bool UsesEmployeeEntitlement, bool IsActive = true);

public sealed record ClockRequest(string? EmployeeNumber, string? Pin, string? QrToken);
public sealed record ClockResultDto(Guid EmployeeId, string EmployeeName, string Action, DateTimeOffset At, int LateMinutes, int WorkedMinutes, int OvertimeMinutes, string? ShiftName);
public sealed record AttendanceDto(Guid Id, Guid EmployeeId, string EmployeeNumber, string EmployeeName, string Department, DateOnly Date, DateTimeOffset ClockIn, DateTimeOffset? ClockOut,
    ClockMethod Method, string? ShiftName, int LateMinutes, int WorkedMinutes, int OvertimeMinutes, bool OvertimeApproved, string? Note, string? EditReason);
public sealed record SaveAttendanceRequest(Guid Id, Guid EmployeeId, DateTimeOffset ClockIn, DateTimeOffset? ClockOut, string Reason);
public sealed record PunchRow(string EmployeeNumber, DateTime At);
public sealed record ImportPunchesRequest(List<PunchRow> Punches);
public sealed record ImportResultDto(int Records, int Skipped, IReadOnlyList<string> Unknown);
public sealed record AttendanceSummaryDto(Guid EmployeeId, string EmployeeNumber, string EmployeeName, string Department, int DaysWorked, int LateDays, int LateMinutes,
    decimal HoursWorked, decimal OvertimeHours, decimal ApprovedOvertimeHours, int RosteredDays, int Absences);

public sealed record RosterCellDto(Guid EmployeeId, DateOnly Date, Guid? ShiftTypeId, string? Note);
public sealed record RosterDto(DateOnly From, DateOnly To, IReadOnlyList<EmployeeSummaryDto> Employees, IReadOnlyList<RosterCellDto> Cells, IReadOnlyList<ShiftDto> Shifts,
    IReadOnlyList<HolidayDto> Holidays, IReadOnlyList<RosterCellDto> Leave);
public sealed record SaveRosterRequest(List<RosterCellDto> Cells, bool Clear);
public sealed record CopyRosterRequest(DateOnly FromWeek, DateOnly ToWeek);

public sealed record LeaveRequestDto(Guid Id, Guid EmployeeId, string EmployeeName, string Department, Guid LeaveTypeId, string LeaveType, bool Paid, DateOnly From, DateOnly To, decimal Days,
    string Reason, LeaveStatus Status, DateTimeOffset RequestedAt, string? DecidedByName, DateTimeOffset? DecidedAt, string? DecisionNote);
public sealed record CreateLeaveRequest(Guid Id, Guid? EmployeeId, Guid LeaveTypeId, DateOnly From, DateOnly To, string Reason);
public sealed record LeaveBalanceDto(Guid LeaveTypeId, string Code, string Name, bool Paid, decimal Entitlement, decimal Taken, decimal Pending, decimal Remaining);

public sealed record LoanDto(Guid Id, string Number, Guid EmployeeId, string EmployeeName, LoanKind Kind, decimal Amount, decimal Instalment, decimal Balance, int StartPeriod, string Reason,
    LoanStatus Status, DateTimeOffset RequestedAt, string? DecidedByName, DateTimeOffset? DecidedAt, string? DecisionNote);
public sealed record CreateLoanRequest(Guid Id, Guid? EmployeeId, LoanKind Kind, decimal Amount, decimal Instalment, int? StartPeriod, string Reason);
public sealed record DecideLoanRequest(bool Approve, string? Note, Guid? PaidFromAccountId);

public sealed record PayslipLineDto(string Kind, string Code, string Name, decimal Amount);
public sealed record PayslipDto(Guid Id, Guid RunId, int Year, int Month, PayrollStatus RunStatus, Guid EmployeeId, string EmployeeNumber, string EmployeeName, string Department,
    string Position, string? SsnitNumber, string? GhanaCard, PayMethod PayMethod, string? PayTo, decimal Basic, decimal Allowances, decimal Overtime, decimal Gross, decimal SsnitBase,
    decimal SsnitEmployee, decimal SsnitEmployer, decimal TaxableIncome, decimal Paye, decimal LoanDeductions, decimal OtherDeductions, decimal Net, decimal DaysPaid,
    decimal UnpaidLeaveDays, decimal OvertimeHours, decimal HoursWorked, IReadOnlyList<PayslipLineDto> Lines);
public sealed record PayrollRunDto(Guid Id, int Year, int Month, PayrollStatus Status, int Headcount, decimal Gross, decimal SsnitEmployee, decimal SsnitEmployer, decimal Paye,
    decimal LoanDeductions, decimal OtherDeductions, decimal Net, DateTimeOffset PreparedAt, Guid? PreparedBy, string PreparedByName, string? ApprovedByName, DateTimeOffset? ApprovedAt,
    DateTimeOffset? PaidAt, string? PaidByName, Guid? JournalId, IReadOnlyList<PayslipDto> Payslips);
public sealed record PrepareRunRequest(int Year, int Month);
public sealed record PayRunRequest(Guid PaidFromAccountId, DateOnly? Date);

public sealed record AppraisalScoreDto(string Criterion, int Score, string? Comment);
public sealed record AppraisalDto(Guid Id, Guid EmployeeId, string EmployeeName, string Period, DateOnly Date, string ReviewerName, decimal OverallScore, string? Strengths,
    string? Improvements, string? Goals, AppraisalStatus Status, string? EmployeeComment, DateTimeOffset? AcknowledgedAt, IReadOnlyList<AppraisalScoreDto> Scores);
public sealed record SaveAppraisalRequest(Guid EmployeeId, string Period, DateOnly? Date, string? Strengths, string? Improvements, string? Goals, List<AppraisalScoreDto> Scores);
public sealed record AcknowledgeRequest(string? Comment);

public sealed record MealDto(Guid Id, Guid EmployeeId, string EmployeeName, DateOnly Date, MealType Meal, decimal Value, bool Charged, string? Note, DateTimeOffset RecordedAt);
public sealed record RecordMealRequest(Guid Id, Guid? EmployeeId, string? EmployeeNumber, string? QrToken, MealType Meal, string? Note);

public sealed record MeDto(EmployeeDto Employee, IReadOnlyList<LeaveBalanceDto> Leave, IReadOnlyList<LeaveRequestDto> LeaveRequests, IReadOnlyList<AttendanceDto> Attendance,
    IReadOnlyList<RosterCellDto> Roster, IReadOnlyList<ShiftDto> Shifts, IReadOnlyList<PayslipDto> Payslips, IReadOnlyList<LoanDto> Loans, IReadOnlyList<AppraisalDto> Appraisals,
    bool ClockedIn);

// ---------- Sprint 4.4: staff portal ----------
public sealed record AnnouncementDto(Guid Id, string Title, string Body, string? Department, Guid? BranchId, bool Pinned, bool RequiresAck, DateTimeOffset PublishedAt, string PublishedByName,
    DateOnly? ExpiresOn, DateTimeOffset? ReadAt, DateTimeOffset? AcknowledgedAt, int Readers, int Acknowledged, int Audience);
public sealed record SaveAnnouncementRequest(string Title, string Body, string? Department, Guid? BranchId, bool Pinned, bool RequiresAck, DateOnly? ExpiresOn);
public sealed record AnnouncementReaderDto(Guid EmployeeId, string Name, string Department, DateTimeOffset? ReadAt, DateTimeOffset? AcknowledgedAt);

public sealed record ColleagueDto(Guid Id, string Name, string Department, string Position);
public sealed record ShiftSwapDto(Guid Id, string Kind, DateOnly Date, Guid RequesterId, string RequesterName, string? RequesterShift, Guid ColleagueId, string ColleagueName, string? ColleagueShift,
    string Department, string Reason, string Status, DateTimeOffset RequestedAt, DateTimeOffset? AnsweredAt, string? DecidedByName, DateTimeOffset? DecidedAt, string? DecisionNote);
public sealed record CreateSwapRequest(string Kind, DateOnly Date, Guid ColleagueId, string Reason);

public sealed record ProfileChangeDto(Guid Id, Guid EmployeeId, string EmployeeName, string Department, string? Phone, string? Email, string? Address, string? EmergencyContact, string? BankName,
    string? BankAccount, string? MomoNumber, string? PayMethod, string? Note, string Status, DateTimeOffset RequestedAt, string? DecidedByName, DateTimeOffset? DecidedAt, string? DecisionNote,
    IReadOnlyList<string> Changes);
/// <summary>Only the fields being changed are sent; blank ones are left as they are.</summary>
public sealed record CreateProfileChangeRequest(string? Phone, string? Email, string? Address, string? EmergencyContact, string? BankName, string? BankAccount, string? MomoNumber, string? PayMethod, string? Note);

public sealed record StaffPortalDto(IReadOnlyList<AnnouncementDto> Announcements, int Unread, IReadOnlyList<ShiftSwapDto> Swaps, IReadOnlyList<ProfileChangeDto> ProfileChanges,
    IReadOnlyList<ColleagueDto> Colleagues);
