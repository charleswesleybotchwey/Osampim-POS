using Microsoft.EntityFrameworkCore;
using Osampim.Infrastructure.Persistence;
using Osampim.Modules.Organisation.Domain;

namespace Osampim.Modules.Organisation.Persistence;

public sealed class OrganisationDbContext : ModuleDbContext
{
    public const string SchemaName = "org";
    public OrganisationDbContext(DbContextOptions<OrganisationDbContext> options) : base(options) { }
    public override string Schema => SchemaName;

    public DbSet<Company> Companies => Set<Company>();
    public DbSet<Branch> Branches => Set<Branch>();
    public DbSet<Outlet> Outlets => Set<Outlet>();
    public DbSet<Terminal> Terminals => Set<Terminal>();
    public DbSet<TaxComponent> TaxComponents => Set<TaxComponent>();
    public DbSet<Setting> Settings => Set<Setting>();
    public DbSet<NumberSequence> NumberSequences => Set<NumberSequence>();

    protected override void ConfigureModel(ModelBuilder mb)
    {
        mb.Entity<Company>(b =>
        {
            b.ToTable("companies"); b.HasKey(x => x.Id);
            b.Property(x => x.Name).HasMaxLength(128).IsRequired();
            b.Property(x => x.TradingName).HasMaxLength(128);
            b.Property(x => x.TinNumber).HasMaxLength(32);
            b.Property(x => x.VatRegistrationNumber).HasMaxLength(32);
            b.Property(x => x.Currency).HasMaxLength(3);
            b.Property(x => x.TimeZone).HasMaxLength(64);
            b.HasMany(x => x.Branches).WithOne(br => br.Company).HasForeignKey(br => br.CompanyId);
        });
        mb.Entity<Branch>(b =>
        {
            b.ToTable("branches"); b.HasKey(x => x.Id);
            b.Property(x => x.Code).HasMaxLength(16).IsRequired();
            b.HasIndex(x => new { x.CompanyId, x.Code }).IsUnique();
            b.Property(x => x.Name).HasMaxLength(128).IsRequired();
            b.Property(x => x.Currency).HasMaxLength(3);
            b.Property(x => x.TimeZone).HasMaxLength(64);
            b.HasMany(x => x.Outlets).WithOne(o => o.Branch).HasForeignKey(o => o.BranchId);
        });
        mb.Entity<Outlet>(b =>
        {
            b.ToTable("outlets"); b.HasKey(x => x.Id);
            b.Property(x => x.Code).HasMaxLength(16).IsRequired();
            b.HasIndex(x => new { x.BranchId, x.Code }).IsUnique();
            b.Property(x => x.Name).HasMaxLength(128).IsRequired();
            b.Property(x => x.Type).HasConversion<string>().HasMaxLength(32);
            b.HasMany(x => x.Terminals).WithOne(t => t.Outlet).HasForeignKey(t => t.OutletId);
        });
        mb.Entity<Terminal>(b =>
        {
            b.ToTable("terminals"); b.HasKey(x => x.Id);
            b.Property(x => x.Code).HasMaxLength(16).IsRequired();
            b.HasIndex(x => new { x.BranchId, x.Code }).IsUnique();
            b.Property(x => x.Name).HasMaxLength(128).IsRequired();
            b.Property(x => x.DeviceKeyHash).HasMaxLength(128).IsRequired();
            b.HasIndex(x => x.DeviceKeyHash).IsUnique();
            b.Property(x => x.Platform).HasMaxLength(16);
            b.Property(x => x.AppVersion).HasMaxLength(32);
            b.Property(x => x.LastIpAddress).HasMaxLength(64);
            b.Property(x => x.ReceiptPrinter).HasMaxLength(128);
            b.Property(x => x.HardwareJson).HasMaxLength(2000);
        });
        mb.Entity<TaxComponent>(b =>
        {
            b.ToTable("tax_components"); b.HasKey(x => x.Id);
            b.Property(x => x.Code).HasMaxLength(16).IsRequired();
            b.HasIndex(x => new { x.CompanyId, x.Code }).IsUnique();
            b.Property(x => x.Name).HasMaxLength(64).IsRequired();
            b.Property(x => x.Rate).HasColumnType("numeric(9,6)");
            b.Property(x => x.Mode).HasConversion<string>().HasMaxLength(16);
        });
        mb.Entity<Setting>(b =>
        {
            b.ToTable("settings"); b.HasKey(x => x.Id);
            b.Property(x => x.Key).HasMaxLength(128).IsRequired();
            b.HasIndex(x => new { x.BranchId, x.Key }).IsUnique();
            b.Property(x => x.Description).HasMaxLength(256);
        });
        mb.Entity<NumberSequence>(b =>
        {
            b.ToTable("number_sequences");
            b.HasKey(x => new { x.BranchId, x.Kind });
            b.Property(x => x.Kind).HasMaxLength(32);
            b.Property(x => x.Prefix).HasMaxLength(16);
        });
    }
}
