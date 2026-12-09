using Microsoft.EntityFrameworkCore;
using Osampim.Infrastructure.Persistence;
using Osampim.Modules.Hr.Domain;

namespace Osampim.Modules.Hr.Persistence;

public sealed class HrDbContext : ModuleDbContext
{
    public const string SchemaName = "hr";
    public HrDbContext(DbContextOptions<HrDbContext> options) : base(options) { }
    public override string Schema => SchemaName;

    public DbSet<Employee> Employees => Set<Employee>();
    public DbSet<EmployeePayItem> PayItems => Set<EmployeePayItem>();
    public DbSet<PayComponent> Components => Set<PayComponent>();
    public DbSet<SalaryStructure> Structures => Set<SalaryStructure>();
    public DbSet<SalaryStructureItem> StructureItems => Set<SalaryStructureItem>();
    public DbSet<ShiftType> Shifts => Set<ShiftType>();
    public DbSet<RosterEntry> Roster => Set<RosterEntry>();
    public DbSet<AttendanceRecord> Attendance => Set<AttendanceRecord>();
    public DbSet<LeaveType> LeaveTypes => Set<LeaveType>();
    public DbSet<LeaveRequest> Leave => Set<LeaveRequest>();
    public DbSet<PublicHoliday> Holidays => Set<PublicHoliday>();
    public DbSet<EmployeeLoan> Loans => Set<EmployeeLoan>();
    public DbSet<PayrollRun> Runs => Set<PayrollRun>();
    public DbSet<Payslip> Payslips => Set<Payslip>();
    public DbSet<PayslipLine> PayslipLines => Set<PayslipLine>();
    public DbSet<Appraisal> Appraisals => Set<Appraisal>();
    public DbSet<AppraisalScore> AppraisalScores => Set<AppraisalScore>();
    public DbSet<StaffMeal> Meals => Set<StaffMeal>();
    public DbSet<Announcement> Announcements => Set<Announcement>();
    public DbSet<AnnouncementRead> AnnouncementReads => Set<AnnouncementRead>();
    public DbSet<ShiftSwap> Swaps => Set<ShiftSwap>();
    public DbSet<ProfileChange> ProfileChanges => Set<ProfileChange>();

    protected override void ConfigureModel(ModelBuilder mb)
    {
        mb.Entity<Employee>(b =>
        {
            b.ToTable("employees"); b.HasKey(x => x.Id);
            b.Property(x => x.Number).HasMaxLength(24).IsRequired();
            b.HasIndex(x => new { x.CompanyId, x.Number }).IsUnique();
            b.Property(x => x.FirstName).HasMaxLength(64).IsRequired();
            b.Property(x => x.LastName).HasMaxLength(64).IsRequired();
            b.Property(x => x.OtherNames).HasMaxLength(64);
            b.Property(x => x.Gender).HasMaxLength(16);
            b.Property(x => x.Phone).HasMaxLength(32);
            b.Property(x => x.Email).HasMaxLength(128);
            b.Property(x => x.Address).HasMaxLength(256);
            b.Property(x => x.EmergencyContact).HasMaxLength(256);
            b.Property(x => x.GhanaCard).HasMaxLength(32);
            b.Property(x => x.SsnitNumber).HasMaxLength(32);
            b.Property(x => x.Department).HasMaxLength(64).IsRequired();
            b.Property(x => x.Position).HasMaxLength(64).IsRequired();
            b.Property(x => x.EmploymentType).HasConversion<string>().HasMaxLength(16);
            b.Property(x => x.Status).HasConversion<string>().HasMaxLength(16);
            b.Property(x => x.EndReason).HasMaxLength(256);
            b.Property(x => x.PayMethod).HasConversion<string>().HasMaxLength(16);
            b.Property(x => x.BankName).HasMaxLength(64);
            b.Property(x => x.BankAccount).HasMaxLength(64);
            b.Property(x => x.MomoNumber).HasMaxLength(32);
            b.Property(x => x.PinHash).HasMaxLength(128);
            b.Property(x => x.QrToken).HasMaxLength(64).IsRequired();
            b.HasIndex(x => x.QrToken).IsUnique();
            b.HasIndex(x => x.UserId);
            b.HasMany(x => x.PayItems).WithOne(i => i.Employee).HasForeignKey(i => i.EmployeeId).OnDelete(DeleteBehavior.Cascade);
        });
        mb.Entity<EmployeePayItem>(b => { b.ToTable("employee_pay_items"); b.HasKey(x => x.Id); b.HasIndex(x => x.EmployeeId); });
        mb.Entity<PayComponent>(b =>
        {
            b.ToTable("pay_components"); b.HasKey(x => x.Id);
            b.Property(x => x.Code).HasMaxLength(16).IsRequired();
            b.HasIndex(x => new { x.CompanyId, x.Code }).IsUnique();
            b.Property(x => x.Name).HasMaxLength(64).IsRequired();
            b.Property(x => x.Kind).HasConversion<string>().HasMaxLength(16);
        });
        mb.Entity<SalaryStructure>(b =>
        {
            b.ToTable("salary_structures"); b.HasKey(x => x.Id);
            b.Property(x => x.Name).HasMaxLength(64).IsRequired();
            b.HasIndex(x => new { x.CompanyId, x.Name }).IsUnique();
            b.HasMany(x => x.Items).WithOne(i => i.Structure).HasForeignKey(i => i.StructureId).OnDelete(DeleteBehavior.Cascade);
        });
        mb.Entity<SalaryStructureItem>(b => { b.ToTable("salary_structure_items"); b.HasKey(x => x.Id); b.HasIndex(x => x.StructureId); });
        mb.Entity<ShiftType>(b =>
        {
            b.ToTable("shift_types"); b.HasKey(x => x.Id);
            b.Property(x => x.Code).HasMaxLength(16).IsRequired();
            b.HasIndex(x => new { x.CompanyId, x.Code }).IsUnique();
            b.Property(x => x.Name).HasMaxLength(64).IsRequired();
            b.Property(x => x.Color).HasMaxLength(16).IsRequired();
        });
        mb.Entity<RosterEntry>(b =>
        {
            b.ToTable("roster_entries"); b.HasKey(x => x.Id);
            b.Property(x => x.Note).HasMaxLength(128);
            b.HasIndex(x => new { x.EmployeeId, x.Date }).IsUnique();
            b.HasIndex(x => new { x.CompanyId, x.Date });
        });
        mb.Entity<AttendanceRecord>(b =>
        {
            b.ToTable("attendance_records"); b.HasKey(x => x.Id);
            b.Property(x => x.Method).HasConversion<string>().HasMaxLength(16);
            b.Property(x => x.Note).HasMaxLength(256);
            b.Property(x => x.EditReason).HasMaxLength(256);
            b.HasIndex(x => new { x.EmployeeId, x.Date });
            b.HasIndex(x => new { x.CompanyId, x.Date });
        });
        mb.Entity<LeaveType>(b =>
        {
            b.ToTable("leave_types"); b.HasKey(x => x.Id);
            b.Property(x => x.Code).HasMaxLength(16).IsRequired();
            b.HasIndex(x => new { x.CompanyId, x.Code }).IsUnique();
            b.Property(x => x.Name).HasMaxLength(64).IsRequired();
        });
        mb.Entity<LeaveRequest>(b =>
        {
            b.ToTable("leave_requests"); b.HasKey(x => x.Id);
            b.Property(x => x.Reason).HasMaxLength(512).IsRequired();
            b.Property(x => x.Status).HasConversion<string>().HasMaxLength(16);
            b.Property(x => x.DecidedByName).HasMaxLength(128);
            b.Property(x => x.DecisionNote).HasMaxLength(256);
            b.HasIndex(x => new { x.EmployeeId, x.From });
            b.HasIndex(x => new { x.CompanyId, x.Status });
        });
        mb.Entity<PublicHoliday>(b =>
        {
            b.ToTable("public_holidays"); b.HasKey(x => x.Id);
            b.Property(x => x.Name).HasMaxLength(64).IsRequired();
            b.HasIndex(x => new { x.CompanyId, x.Date }).IsUnique();
        });
        mb.Entity<EmployeeLoan>(b =>
        {
            b.ToTable("employee_loans"); b.HasKey(x => x.Id);
            b.Property(x => x.Number).HasMaxLength(24).IsRequired();
            b.HasIndex(x => new { x.BranchId, x.Number }).IsUnique();
            b.Property(x => x.Kind).HasConversion<string>().HasMaxLength(16);
            b.Property(x => x.Status).HasConversion<string>().HasMaxLength(16);
            b.Property(x => x.Reason).HasMaxLength(256).IsRequired();
            b.Property(x => x.DecidedByName).HasMaxLength(128);
            b.Property(x => x.DecisionNote).HasMaxLength(256);
            b.HasIndex(x => new { x.EmployeeId, x.Status });
        });
        mb.Entity<PayrollRun>(b =>
        {
            b.ToTable("payroll_runs"); b.HasKey(x => x.Id);
            b.Property(x => x.Status).HasConversion<string>().HasMaxLength(16);
            b.Property(x => x.PreparedByName).HasMaxLength(128).IsRequired();
            b.Property(x => x.ApprovedByName).HasMaxLength(128);
            b.Property(x => x.PaidByName).HasMaxLength(128);
            b.HasIndex(x => new { x.BranchId, x.Year, x.Month }).IsUnique();
            b.HasMany(x => x.Payslips).WithOne(p => p.Run).HasForeignKey(p => p.RunId).OnDelete(DeleteBehavior.Cascade);
        });
        mb.Entity<Payslip>(b =>
        {
            b.ToTable("payslips"); b.HasKey(x => x.Id);
            b.Property(x => x.EmployeeNumber).HasMaxLength(24).IsRequired();
            b.Property(x => x.EmployeeName).HasMaxLength(160).IsRequired();
            b.Property(x => x.Department).HasMaxLength(64).IsRequired();
            b.Property(x => x.Position).HasMaxLength(64).IsRequired();
            b.Property(x => x.SsnitNumber).HasMaxLength(32);
            b.Property(x => x.GhanaCard).HasMaxLength(32);
            b.Property(x => x.PayMethod).HasConversion<string>().HasMaxLength(16);
            b.Property(x => x.PayTo).HasMaxLength(128);
            b.HasIndex(x => x.RunId);
            b.HasIndex(x => x.EmployeeId);
            b.HasMany(x => x.Lines).WithOne(l => l.Payslip).HasForeignKey(l => l.PayslipId).OnDelete(DeleteBehavior.Cascade);
        });
        mb.Entity<PayslipLine>(b =>
        {
            b.ToTable("payslip_lines"); b.HasKey(x => x.Id);
            b.Property(x => x.Kind).HasMaxLength(16).IsRequired();
            b.Property(x => x.Code).HasMaxLength(16).IsRequired();
            b.Property(x => x.Name).HasMaxLength(128).IsRequired();
            b.HasIndex(x => x.PayslipId);
        });
        mb.Entity<Appraisal>(b =>
        {
            b.ToTable("appraisals"); b.HasKey(x => x.Id);
            b.Property(x => x.Period).HasMaxLength(64).IsRequired();
            b.Property(x => x.ReviewerName).HasMaxLength(128).IsRequired();
            b.Property(x => x.Strengths).HasMaxLength(1024);
            b.Property(x => x.Improvements).HasMaxLength(1024);
            b.Property(x => x.Goals).HasMaxLength(1024);
            b.Property(x => x.EmployeeComment).HasMaxLength(1024);
            b.Property(x => x.Status).HasConversion<string>().HasMaxLength(16);
            b.HasIndex(x => x.EmployeeId);
            b.HasMany(x => x.Scores).WithOne(s => s.Appraisal).HasForeignKey(s => s.AppraisalId).OnDelete(DeleteBehavior.Cascade);
        });
        mb.Entity<AppraisalScore>(b =>
        {
            b.ToTable("appraisal_scores"); b.HasKey(x => x.Id);
            b.Property(x => x.Criterion).HasMaxLength(128).IsRequired();
            b.Property(x => x.Comment).HasMaxLength(256);
            b.HasIndex(x => x.AppraisalId);
        });
        mb.Entity<StaffMeal>(b =>
        {
            b.ToTable("staff_meals"); b.HasKey(x => x.Id);
            b.Property(x => x.Meal).HasConversion<string>().HasMaxLength(16);
            b.Property(x => x.Note).HasMaxLength(128);
            b.HasIndex(x => new { x.EmployeeId, x.Date });
            b.HasIndex(x => new { x.CompanyId, x.Date });
        });
        mb.Entity<Announcement>(b =>
        {
            b.ToTable("announcements"); b.HasKey(x => x.Id);
            b.Property(x => x.Department).HasMaxLength(64);
            b.Property(x => x.Title).HasMaxLength(128).IsRequired();
            b.Property(x => x.Body).HasMaxLength(4000).IsRequired();
            b.Property(x => x.PublishedByName).HasMaxLength(128).IsRequired();
            b.HasIndex(x => new { x.CompanyId, x.PublishedAt });
        });
        mb.Entity<AnnouncementRead>(b =>
        {
            b.ToTable("announcement_reads"); b.HasKey(x => x.Id);
            b.HasIndex(x => new { x.AnnouncementId, x.EmployeeId }).IsUnique();
            b.HasIndex(x => x.EmployeeId);
        });
        mb.Entity<ShiftSwap>(b =>
        {
            b.ToTable("shift_swaps"); b.HasKey(x => x.Id);
            b.Property(x => x.Kind).HasConversion<string>().HasMaxLength(16);
            b.Property(x => x.Reason).HasMaxLength(256).IsRequired();
            b.Property(x => x.Status).HasConversion<string>().HasMaxLength(16);
            b.Property(x => x.DecidedByName).HasMaxLength(128);
            b.Property(x => x.DecisionNote).HasMaxLength(256);
            b.HasIndex(x => new { x.CompanyId, x.Status });
            b.HasIndex(x => x.RequesterId);
            b.HasIndex(x => x.ColleagueId);
        });
        mb.Entity<ProfileChange>(b =>
        {
            b.ToTable("profile_changes"); b.HasKey(x => x.Id);
            b.Property(x => x.Phone).HasMaxLength(32);
            b.Property(x => x.Email).HasMaxLength(128);
            b.Property(x => x.Address).HasMaxLength(256);
            b.Property(x => x.EmergencyContact).HasMaxLength(256);
            b.Property(x => x.BankName).HasMaxLength(64);
            b.Property(x => x.BankAccount).HasMaxLength(64);
            b.Property(x => x.MomoNumber).HasMaxLength(32);
            b.Property(x => x.PayMethod).HasMaxLength(16);
            b.Property(x => x.Note).HasMaxLength(256);
            b.Property(x => x.Status).HasConversion<string>().HasMaxLength(16);
            b.Property(x => x.DecidedByName).HasMaxLength(128);
            b.Property(x => x.DecisionNote).HasMaxLength(256);
            b.HasIndex(x => new { x.CompanyId, x.Status });
            b.HasIndex(x => x.EmployeeId);
        });
    }
}
