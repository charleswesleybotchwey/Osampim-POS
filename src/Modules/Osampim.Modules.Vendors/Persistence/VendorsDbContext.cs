using Microsoft.EntityFrameworkCore;
using Osampim.Infrastructure.Persistence;
using Osampim.Modules.Vendors.Domain;

namespace Osampim.Modules.Vendors.Persistence;

public sealed class VendorsDbContext : ModuleDbContext
{
    public const string SchemaName = "vendors";
    public VendorsDbContext(DbContextOptions<VendorsDbContext> options) : base(options) { }
    public override string Schema => SchemaName;

    public DbSet<Vendor> Vendors => Set<Vendor>();
    public DbSet<VendorOutlet> Outlets => Set<VendorOutlet>();
    public DbSet<VendorUser> Users => Set<VendorUser>();
    public DbSet<VendorContract> Contracts => Set<VendorContract>();
    public DbSet<VendorDocument> Documents => Set<VendorDocument>();
    public DbSet<Meter> Meters => Set<Meter>();
    public DbSet<MeterReading> Readings => Set<MeterReading>();
    public DbSet<VendorCharge> Charges => Set<VendorCharge>();
    public DbSet<VendorStatement> Statements => Set<VendorStatement>();
    public DbSet<StatementLine> StatementLines => Set<StatementLine>();
    public DbSet<Settlement> Settlements => Set<Settlement>();

    protected override void ConfigureModel(ModelBuilder mb)
    {
        mb.Entity<Vendor>(b =>
        {
            b.ToTable("vendors"); b.HasKey(x => x.Id);
            b.Property(x => x.Code).HasMaxLength(16).IsRequired();
            b.HasIndex(x => new { x.CompanyId, x.Code }).IsUnique();
            b.Property(x => x.Name).HasMaxLength(128).IsRequired();
            b.Property(x => x.BusinessType).HasMaxLength(64).IsRequired();
            b.Property(x => x.ContactName).HasMaxLength(128);
            b.Property(x => x.Phone).HasMaxLength(32);
            b.Property(x => x.Email).HasMaxLength(128);
            b.Property(x => x.Tin).HasMaxLength(32);
            b.Property(x => x.BankName).HasMaxLength(64);
            b.Property(x => x.BankAccount).HasMaxLength(64);
            b.Property(x => x.MomoNumber).HasMaxLength(32);
            b.Property(x => x.Notes).HasMaxLength(1024);
        });
        mb.Entity<VendorOutlet>(b => { b.ToTable("vendor_outlets"); b.HasKey(x => x.Id); b.HasIndex(x => x.OutletId).IsUnique(); b.HasIndex(x => x.VendorId); });
        mb.Entity<VendorUser>(b => { b.ToTable("vendor_users"); b.HasKey(x => x.Id); b.HasIndex(x => x.UserId).IsUnique(); b.HasIndex(x => x.VendorId); });
        mb.Entity<VendorContract>(b =>
        {
            b.ToTable("vendor_contracts"); b.HasKey(x => x.Id);
            b.Property(x => x.Number).HasMaxLength(24).IsRequired();
            b.HasIndex(x => new { x.CompanyId, x.Number }).IsUnique();
            b.Property(x => x.RentPeriod).HasConversion<string>().HasMaxLength(16);
            b.Property(x => x.Status).HasConversion<string>().HasMaxLength(16);
            b.Property(x => x.Notes).HasMaxLength(1024);
            b.HasIndex(x => x.VendorId);
        });
        mb.Entity<VendorDocument>(b =>
        {
            b.ToTable("vendor_documents"); b.HasKey(x => x.Id);
            b.Property(x => x.Name).HasMaxLength(128).IsRequired();
            b.Property(x => x.Kind).HasMaxLength(64).IsRequired();
            b.Property(x => x.ContentType).HasMaxLength(128).IsRequired();
            b.Property(x => x.Data).IsRequired();
            b.HasIndex(x => x.VendorId);
        });
        mb.Entity<Meter>(b =>
        {
            b.ToTable("meters"); b.HasKey(x => x.Id);
            b.Property(x => x.Kind).HasConversion<string>().HasMaxLength(16);
            b.Property(x => x.Serial).HasMaxLength(64).IsRequired();
            b.Property(x => x.Unit).HasMaxLength(16).IsRequired();
            b.HasIndex(x => new { x.CompanyId, x.Serial }).IsUnique();
            b.HasIndex(x => x.VendorId);
        });
        mb.Entity<MeterReading>(b =>
        {
            b.ToTable("meter_readings"); b.HasKey(x => x.Id);
            b.Property(x => x.Note).HasMaxLength(256);
            b.HasIndex(x => new { x.MeterId, x.Date });
            b.HasIndex(x => new { x.VendorId, x.StatementId });
        });
        mb.Entity<VendorCharge>(b =>
        {
            b.ToTable("vendor_charges"); b.HasKey(x => x.Id);
            b.Property(x => x.Description).HasMaxLength(256).IsRequired();
            b.HasIndex(x => new { x.VendorId, x.StatementId });
        });
        mb.Entity<VendorStatement>(b =>
        {
            b.ToTable("vendor_statements"); b.HasKey(x => x.Id);
            b.Property(x => x.Number).HasMaxLength(24).IsRequired();
            b.HasIndex(x => new { x.BranchId, x.Number }).IsUnique();
            b.Property(x => x.VendorName).HasMaxLength(128).IsRequired();
            b.Property(x => x.Status).HasConversion<string>().HasMaxLength(16);
            b.Property(x => x.PreparedByName).HasMaxLength(128).IsRequired();
            b.Property(x => x.IssuedByName).HasMaxLength(128);
            b.HasIndex(x => new { x.VendorId, x.PeriodFrom });
            b.HasMany(x => x.Lines).WithOne(l => l.Statement).HasForeignKey(l => l.StatementId).OnDelete(DeleteBehavior.Cascade);
        });
        mb.Entity<StatementLine>(b =>
        {
            b.ToTable("statement_lines"); b.HasKey(x => x.Id);
            b.Property(x => x.Kind).HasMaxLength(16).IsRequired();
            b.Property(x => x.Description).HasMaxLength(256).IsRequired();
            b.HasIndex(x => x.StatementId);
        });
        mb.Entity<Settlement>(b =>
        {
            b.ToTable("settlements"); b.HasKey(x => x.Id);
            b.Property(x => x.Number).HasMaxLength(24).IsRequired();
            b.HasIndex(x => new { x.BranchId, x.Number }).IsUnique();
            b.Property(x => x.Reference).HasMaxLength(64);
            b.Property(x => x.RecordedByName).HasMaxLength(128).IsRequired();
            b.HasIndex(x => x.StatementId);
        });
    }
}
