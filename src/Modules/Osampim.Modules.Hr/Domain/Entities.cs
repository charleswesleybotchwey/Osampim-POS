using Osampim.Shared.Domain;

namespace Osampim.Modules.Hr.Domain;

public enum EmploymentType { Permanent = 1, Contract = 2, Casual = 3, Intern = 4 }
public enum EmployeeStatus { Active = 1, Suspended = 2, Terminated = 3 }
public enum PayMethod { Bank = 1, MobileMoney = 2, Cash = 3 }
public enum ClockMethod { Pin = 1, Qr = 2, Biometric = 3, Manual = 4 }
public enum LeaveStatus { Pending = 1, Approved = 2, Rejected = 3, Cancelled = 4 }
public enum ComponentKind { Earning = 1, Deduction = 2 }
public enum LoanKind { Loan = 1, Advance = 2 }
public enum LoanStatus { Pending = 1, Active = 2, Settled = 3, Rejected = 4 }
public enum PayrollStatus { Draft = 1, Approved = 2, Paid = 3 }
public enum AppraisalStatus { Draft = 1, Shared = 2, Acknowledged = 3 }
public enum MealType { Breakfast = 1, Lunch = 2, Supper = 3 }

public sealed class Employee : AuditableEntity, IBranchScoped
{
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public string Number { get; set; } = string.Empty;
    public string FirstName { get; set; } = string.Empty;
    public string LastName { get; set; } = string.Empty;
    public string? OtherNames { get; set; }
    public string? Gender { get; set; }
    public DateOnly? DateOfBirth { get; set; }
    public string? Phone { get; set; }
    public string? Email { get; set; }
    public string? Address { get; set; }
    public string? EmergencyContact { get; set; }
    /// <summary>Ghana Card number, which is also the TIN for PAYE.</summary>
    public string? GhanaCard { get; set; }
    public string? SsnitNumber { get; set; }
    public string Department { get; set; } = string.Empty;
    public string Position { get; set; } = string.Empty;
    public EmploymentType EmploymentType { get; set; } = EmploymentType.Permanent;
    public EmployeeStatus Status { get; set; } = EmployeeStatus.Active;
    public DateOnly HireDate { get; set; }
    public DateOnly? EndDate { get; set; }
    public string? EndReason { get; set; }
    /// <summary>Monthly basic salary (permanent and contract staff).</summary>
    public decimal BasicSalary { get; set; }
    /// <summary>Hourly rate for casual staff, paid on hours clocked.</summary>
    public decimal HourlyRate { get; set; }
    public PayMethod PayMethod { get; set; } = PayMethod.Bank;
    public string? BankName { get; set; }
    public string? BankAccount { get; set; }
    public string? MomoNumber { get; set; }
    /// <summary>No SSNIT contributions (e.g. a pensioner still working, or casual staff where agreed).</summary>
    public bool SsnitExempt { get; set; }
    /// <summary>Non-residents pay PAYE at the flat non-resident rate.</summary>
    public bool NonResident { get; set; }
    public int AnnualLeaveDays { get; set; }
    /// <summary>Login linked for the self-service portal.</summary>
    public Guid? UserId { get; set; }
    /// <summary>Hash of the clock-in PIN.</summary>
    public string? PinHash { get; set; }
    /// <summary>Printed on the staff badge as a QR code.</summary>
    public string QrToken { get; set; } = string.Empty;
    public List<EmployeePayItem> PayItems { get; set; } = new();
}

/// <summary>A recurring allowance or deduction on an employee: a fixed monthly amount or a percentage of basic.</summary>
public sealed class EmployeePayItem
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid EmployeeId { get; set; }
    public Employee Employee { get; set; } = null!;
    public Guid ComponentId { get; set; }
    public decimal Amount { get; set; }
    public decimal Percent { get; set; }
}

/// <summary>An allowance or deduction type (transport, rent, welfare dues…).</summary>
public sealed class PayComponent : AuditableEntity
{
    public Guid CompanyId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public ComponentKind Kind { get; set; }
    /// <summary>Earnings: counts towards PAYE. Deductions ignore it.</summary>
    public bool Taxable { get; set; } = true;
    public bool IsActive { get; set; } = true;
}

/// <summary>A named pay package (grade): basic salary and recurring items, applied to employees.</summary>
public sealed class SalaryStructure : AuditableEntity
{
    public Guid CompanyId { get; set; }
    public string Name { get; set; } = string.Empty;
    public decimal BasicSalary { get; set; }
    public List<SalaryStructureItem> Items { get; set; } = new();
}

public sealed class SalaryStructureItem
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid StructureId { get; set; }
    public SalaryStructure Structure { get; set; } = null!;
    public Guid ComponentId { get; set; }
    public decimal Amount { get; set; }
    public decimal Percent { get; set; }
}

public sealed class ShiftType : AuditableEntity
{
    public Guid CompanyId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public TimeOnly Start { get; set; }
    public TimeOnly End { get; set; }
    public int BreakMinutes { get; set; }
    public string Color { get; set; } = "#64748b";
    public bool IsActive { get; set; } = true;
}

/// <summary>One employee on one day: a shift, or off when ShiftTypeId is null.</summary>
public sealed class RosterEntry
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CompanyId { get; set; }
    public Guid EmployeeId { get; set; }
    public DateOnly Date { get; set; }
    public Guid? ShiftTypeId { get; set; }
    public string? Note { get; set; }
}

public sealed class AttendanceRecord : Entity
{
    public AttendanceRecord() { }
    public AttendanceRecord(Guid id) : base(id) { }
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public Guid EmployeeId { get; set; }
    /// <summary>Business date of the shift (the clock-in's local date).</summary>
    public DateOnly Date { get; set; }
    public DateTimeOffset ClockIn { get; set; }
    public DateTimeOffset? ClockOut { get; set; }
    public ClockMethod Method { get; set; }
    public Guid? ShiftTypeId { get; set; }
    public int LateMinutes { get; set; }
    public int WorkedMinutes { get; set; }
    public int OvertimeMinutes { get; set; }
    public bool OvertimeApproved { get; set; }
    public string? Note { get; set; }
    public Guid? EditedBy { get; set; }
    public string? EditReason { get; set; }
}

public sealed class LeaveType : AuditableEntity
{
    public Guid CompanyId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    /// <summary>Days per year; 0 = taken from the employee (annual leave) or unlimited for unpaid.</summary>
    public int DaysPerYear { get; set; }
    public bool Paid { get; set; } = true;
    /// <summary>Counted in calendar days (maternity) instead of working days.</summary>
    public bool CalendarDays { get; set; }
    public bool UsesEmployeeEntitlement { get; set; }
    public bool IsActive { get; set; } = true;
}

public sealed class LeaveRequest : Entity
{
    public LeaveRequest() { }
    public LeaveRequest(Guid id) : base(id) { }
    public Guid CompanyId { get; set; }
    public Guid EmployeeId { get; set; }
    public Guid LeaveTypeId { get; set; }
    public DateOnly From { get; set; }
    public DateOnly To { get; set; }
    public decimal Days { get; set; }
    public string Reason { get; set; } = string.Empty;
    public LeaveStatus Status { get; set; } = LeaveStatus.Pending;
    public DateTimeOffset RequestedAt { get; set; }
    public Guid? RequestedBy { get; set; }
    public Guid? DecidedBy { get; set; }
    public string? DecidedByName { get; set; }
    public DateTimeOffset? DecidedAt { get; set; }
    public string? DecisionNote { get; set; }
}

public sealed class PublicHoliday
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CompanyId { get; set; }
    public DateOnly Date { get; set; }
    public string Name { get; set; } = string.Empty;
}

public sealed class EmployeeLoan : Entity
{
    public EmployeeLoan() { }
    public EmployeeLoan(Guid id) : base(id) { }
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public string Number { get; set; } = string.Empty;
    public Guid EmployeeId { get; set; }
    public LoanKind Kind { get; set; }
    public decimal Amount { get; set; }
    public decimal Instalment { get; set; }
    public decimal Balance { get; set; }
    /// <summary>First payroll month that deducts it (yyyy*100+mm).</summary>
    public int StartPeriod { get; set; }
    public string Reason { get; set; } = string.Empty;
    public LoanStatus Status { get; set; } = LoanStatus.Pending;
    public DateTimeOffset RequestedAt { get; set; }
    public Guid? RequestedBy { get; set; }
    public Guid? DecidedBy { get; set; }
    public string? DecidedByName { get; set; }
    public DateTimeOffset? DecidedAt { get; set; }
    public string? DecisionNote { get; set; }
    public Guid? PaidFromAccountId { get; set; }
    public Guid? JournalId { get; set; }
}

public sealed class PayrollRun : Entity, IBranchScoped
{
    public PayrollRun() { }
    public PayrollRun(Guid id) : base(id) { }
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public int Year { get; set; }
    public int Month { get; set; }
    public PayrollStatus Status { get; set; } = PayrollStatus.Draft;
    public int Headcount { get; set; }
    public decimal Gross { get; set; }
    public decimal SsnitEmployee { get; set; }
    public decimal SsnitEmployer { get; set; }
    public decimal Paye { get; set; }
    public decimal LoanDeductions { get; set; }
    public decimal OtherDeductions { get; set; }
    public decimal Net { get; set; }
    public DateTimeOffset PreparedAt { get; set; }
    public Guid? PreparedBy { get; set; }
    public string PreparedByName { get; set; } = string.Empty;
    public Guid? ApprovedBy { get; set; }
    public string? ApprovedByName { get; set; }
    public DateTimeOffset? ApprovedAt { get; set; }
    public Guid? JournalId { get; set; }
    public DateTimeOffset? PaidAt { get; set; }
    public string? PaidByName { get; set; }
    public Guid? PaidFromAccountId { get; set; }
    public Guid? PaymentJournalId { get; set; }
    public List<Payslip> Payslips { get; set; } = new();
}

public sealed class Payslip
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid RunId { get; set; }
    public PayrollRun Run { get; set; } = null!;
    public Guid EmployeeId { get; set; }
    public string EmployeeNumber { get; set; } = string.Empty;
    public string EmployeeName { get; set; } = string.Empty;
    public string Department { get; set; } = string.Empty;
    public string Position { get; set; } = string.Empty;
    public string? SsnitNumber { get; set; }
    public string? GhanaCard { get; set; }
    public PayMethod PayMethod { get; set; }
    public string? PayTo { get; set; }
    public decimal Basic { get; set; }
    public decimal Allowances { get; set; }
    public decimal Overtime { get; set; }
    public decimal Gross { get; set; }
    public decimal SsnitBase { get; set; }
    public decimal SsnitEmployee { get; set; }
    public decimal SsnitEmployer { get; set; }
    public decimal TaxableIncome { get; set; }
    public decimal Paye { get; set; }
    public decimal LoanDeductions { get; set; }
    public decimal OtherDeductions { get; set; }
    public decimal Net { get; set; }
    public decimal DaysPaid { get; set; }
    public decimal UnpaidLeaveDays { get; set; }
    public decimal OvertimeHours { get; set; }
    public decimal HoursWorked { get; set; }
    public List<PayslipLine> Lines { get; set; } = new();
}

public sealed class PayslipLine
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid PayslipId { get; set; }
    public Payslip Payslip { get; set; } = null!;
    /// <summary>Earning, Deduction, Statutory or Employer (employer cost, not deducted).</summary>
    public string Kind { get; set; } = string.Empty;
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public Guid? LoanId { get; set; }
    public int SortOrder { get; set; }
}

public sealed class Appraisal : AuditableEntity
{
    public Guid CompanyId { get; set; }
    public Guid EmployeeId { get; set; }
    public string Period { get; set; } = string.Empty;
    public DateOnly Date { get; set; }
    public Guid? ReviewerId { get; set; }
    public string ReviewerName { get; set; } = string.Empty;
    public decimal OverallScore { get; set; }
    public string? Strengths { get; set; }
    public string? Improvements { get; set; }
    public string? Goals { get; set; }
    public AppraisalStatus Status { get; set; } = AppraisalStatus.Draft;
    public string? EmployeeComment { get; set; }
    public DateTimeOffset? AcknowledgedAt { get; set; }
    public List<AppraisalScore> Scores { get; set; } = new();
}

public sealed class AppraisalScore
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid AppraisalId { get; set; }
    public Appraisal Appraisal { get; set; } = null!;
    public string Criterion { get; set; } = string.Empty;
    public int Score { get; set; }
    public string? Comment { get; set; }
    public int SortOrder { get; set; }
}

/// <summary>A meal given to staff. Beyond the daily allowance it is charged and deducted at payroll.</summary>
public sealed class StaffMeal : Entity
{
    public StaffMeal() { }
    public StaffMeal(Guid id) : base(id) { }
    public Guid CompanyId { get; set; }
    public Guid EmployeeId { get; set; }
    public DateOnly Date { get; set; }
    public MealType Meal { get; set; }
    public decimal Value { get; set; }
    public bool Charged { get; set; }
    public string? Note { get; set; }
    public DateTimeOffset RecordedAt { get; set; }
    public Guid? RecordedBy { get; set; }
}

// ======================= Sprint 4.4: staff portal =======================

public enum SwapKind { Swap = 1, Cover = 2 }
/// <summary>Requested → Accepted by the colleague → Approved by a manager (roster changed); or Declined / Rejected / Cancelled.</summary>
public enum SwapStatus { Requested = 1, Accepted = 2, Declined = 3, Approved = 4, Rejected = 5, Cancelled = 6 }
public enum ChangeStatus { Pending = 1, Approved = 2, Rejected = 3, Cancelled = 4 }

/// <summary>A notice for staff: everyone, one branch or one department; some must be acknowledged.</summary>
public sealed class Announcement : AuditableEntity
{
    public Guid CompanyId { get; set; }
    public Guid? BranchId { get; set; }
    public string? Department { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Body { get; set; } = string.Empty;
    public bool Pinned { get; set; }
    public bool RequiresAck { get; set; }
    public DateTimeOffset PublishedAt { get; set; }
    public string PublishedByName { get; set; } = string.Empty;
    public DateOnly? ExpiresOn { get; set; }
}

public sealed class AnnouncementRead
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid AnnouncementId { get; set; }
    public Guid EmployeeId { get; set; }
    public DateTimeOffset ReadAt { get; set; }
    public DateTimeOffset? AcknowledgedAt { get; set; }
}

/// <summary>
/// Swap: two colleagues exchange their shifts on a day. Cover: the colleague (off that day) works the requester's shift.
/// The colleague agrees first, then a manager approves and the roster changes.
/// </summary>
public sealed class ShiftSwap : Entity
{
    public ShiftSwap() { }
    public ShiftSwap(Guid id) : base(id) { }
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public SwapKind Kind { get; set; }
    public DateOnly Date { get; set; }
    public Guid RequesterId { get; set; }
    public Guid? RequesterShiftId { get; set; }
    public Guid ColleagueId { get; set; }
    public Guid? ColleagueShiftId { get; set; }
    public string Reason { get; set; } = string.Empty;
    public SwapStatus Status { get; set; } = SwapStatus.Requested;
    public DateTimeOffset RequestedAt { get; set; }
    public DateTimeOffset? AnsweredAt { get; set; }
    public Guid? DecidedBy { get; set; }
    public string? DecidedByName { get; set; }
    public DateTimeOffset? DecidedAt { get; set; }
    public string? DecisionNote { get; set; }
}

/// <summary>Contact or payment details an employee asks HR to change; applied when approved.</summary>
public sealed class ProfileChange : Entity
{
    public ProfileChange() { }
    public ProfileChange(Guid id) : base(id) { }
    public Guid CompanyId { get; set; }
    public Guid EmployeeId { get; set; }
    public string? Phone { get; set; }
    public string? Email { get; set; }
    public string? Address { get; set; }
    public string? EmergencyContact { get; set; }
    public string? BankName { get; set; }
    public string? BankAccount { get; set; }
    public string? MomoNumber { get; set; }
    public string? PayMethod { get; set; }
    public string? Note { get; set; }
    public ChangeStatus Status { get; set; } = ChangeStatus.Pending;
    public DateTimeOffset RequestedAt { get; set; }
    public Guid? DecidedBy { get; set; }
    public string? DecidedByName { get; set; }
    public DateTimeOffset? DecidedAt { get; set; }
    public string? DecisionNote { get; set; }
}
