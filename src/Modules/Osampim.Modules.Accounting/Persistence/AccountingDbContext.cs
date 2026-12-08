using Microsoft.EntityFrameworkCore;
using Osampim.Infrastructure.Persistence;
using Osampim.Modules.Accounting.Domain;

namespace Osampim.Modules.Accounting.Persistence;

public sealed class AccountingDbContext : ModuleDbContext
{
    public const string SchemaName = "accounting";
    public AccountingDbContext(DbContextOptions<AccountingDbContext> options) : base(options) { }
    public override string Schema => SchemaName;

    public DbSet<Account> Accounts => Set<Account>();
    public DbSet<AccountMapping> Mappings => Set<AccountMapping>();
    public DbSet<FiscalPeriod> Periods => Set<FiscalPeriod>();
    public DbSet<JournalEntry> Journals => Set<JournalEntry>();
    public DbSet<JournalLine> JournalLines => Set<JournalLine>();
    public DbSet<Supplier> Suppliers => Set<Supplier>();
    public DbSet<SupplierBill> Bills => Set<SupplierBill>();
    public DbSet<SupplierBillLine> BillLines => Set<SupplierBillLine>();
    public DbSet<BillPayment> BillPayments => Set<BillPayment>();
    public DbSet<PettyCashVoucher> Vouchers => Set<PettyCashVoucher>();
    public DbSet<BankStatementLine> StatementLines => Set<BankStatementLine>();
    public DbSet<BankReconciliation> Reconciliations => Set<BankReconciliation>();
    public DbSet<AutoPostState> AutoPostStates => Set<AutoPostState>();
    public DbSet<CostCentre> CostCentres => Set<CostCentre>();
    public DbSet<Budget> Budgets => Set<Budget>();
    public DbSet<YearClosing> YearClosings => Set<YearClosing>();

    protected override void ConfigureModel(ModelBuilder mb)
    {
        mb.Entity<Account>(b =>
        {
            b.ToTable("accounts"); b.HasKey(x => x.Id);
            b.Property(x => x.Code).HasMaxLength(16).IsRequired();
            b.HasIndex(x => new { x.CompanyId, x.Code }).IsUnique();
            b.Property(x => x.Name).HasMaxLength(128).IsRequired();
            b.Property(x => x.Type).HasConversion<string>().HasMaxLength(16);
            b.Property(x => x.SubType).HasConversion<string>().HasMaxLength(16);
            b.Property(x => x.Description).HasMaxLength(256);
        });
        mb.Entity<AccountMapping>(b =>
        {
            b.ToTable("account_mappings"); b.HasKey(x => x.Id);
            b.Property(x => x.Key).HasMaxLength(96).IsRequired();
            b.HasIndex(x => new { x.CompanyId, x.Key }).IsUnique();
        });
        mb.Entity<FiscalPeriod>(b =>
        {
            b.ToTable("fiscal_periods"); b.HasKey(x => x.Id);
            b.Property(x => x.Status).HasConversion<string>().HasMaxLength(16);
            b.Property(x => x.Note).HasMaxLength(256);
            b.HasIndex(x => new { x.CompanyId, x.Year, x.Month }).IsUnique();
        });
        mb.Entity<JournalEntry>(b =>
        {
            b.ToTable("journal_entries"); b.HasKey(x => x.Id);
            b.Property(x => x.Number).HasMaxLength(24).IsRequired();
            b.HasIndex(x => new { x.BranchId, x.Number }).IsUnique();
            b.Property(x => x.Source).HasMaxLength(24).IsRequired();
            b.Property(x => x.SourceKey).HasMaxLength(128);
            b.HasIndex(x => new { x.CompanyId, x.Source, x.SourceKey }).IsUnique();
            b.Property(x => x.Description).HasMaxLength(256).IsRequired();
            b.Property(x => x.Reference).HasMaxLength(64);
            b.Property(x => x.Status).HasConversion<string>().HasMaxLength(16);
            b.HasIndex(x => new { x.CompanyId, x.Date });
            b.HasMany(x => x.Lines).WithOne(l => l.Entry).HasForeignKey(l => l.EntryId).OnDelete(DeleteBehavior.Cascade);
        });
        mb.Entity<JournalLine>(b =>
        {
            b.ToTable("journal_lines"); b.HasKey(x => x.Id);
            b.Property(x => x.Description).HasMaxLength(256);
            b.Property(x => x.PartyType).HasMaxLength(16);
            b.Property(x => x.PartyName).HasMaxLength(128);
            b.HasIndex(x => x.EntryId);
            b.HasIndex(x => x.AccountId);
            b.HasIndex(x => new { x.PartyType, x.PartyId });
            b.HasIndex(x => x.BankLineId);
            b.HasIndex(x => x.CostCentreId);
        });
        mb.Entity<Supplier>(b =>
        {
            b.ToTable("suppliers"); b.HasKey(x => x.Id);
            b.Property(x => x.Code).HasMaxLength(16).IsRequired();
            b.HasIndex(x => new { x.CompanyId, x.Code }).IsUnique();
            b.Property(x => x.Name).HasMaxLength(128).IsRequired();
            b.Property(x => x.Tin).HasMaxLength(32);
            b.Property(x => x.ContactName).HasMaxLength(128);
            b.Property(x => x.Phone).HasMaxLength(32);
            b.Property(x => x.Email).HasMaxLength(128);
            b.Property(x => x.Address).HasMaxLength(256);
            b.Property(x => x.MomoNumber).HasMaxLength(32);
            b.Property(x => x.BankDetails).HasMaxLength(256);
            b.Property(x => x.Notes).HasMaxLength(512);
        });
        mb.Entity<SupplierBill>(b =>
        {
            b.ToTable("supplier_bills"); b.HasKey(x => x.Id);
            b.Property(x => x.Number).HasMaxLength(24).IsRequired();
            b.HasIndex(x => new { x.BranchId, x.Number }).IsUnique();
            b.Property(x => x.SupplierName).HasMaxLength(128).IsRequired();
            b.Property(x => x.SupplierRef).HasMaxLength(64);
            b.Property(x => x.Status).HasConversion<string>().HasMaxLength(16);
            b.Property(x => x.Notes).HasMaxLength(512);
            b.Property(x => x.VoidReason).HasMaxLength(256);
            b.HasIndex(x => x.SupplierId);
            b.HasMany(x => x.Lines).WithOne(l => l.Bill).HasForeignKey(l => l.BillId).OnDelete(DeleteBehavior.Cascade);
            b.HasMany(x => x.Payments).WithOne(l => l.Bill).HasForeignKey(l => l.BillId).OnDelete(DeleteBehavior.Cascade);
        });
        mb.Entity<SupplierBillLine>(b =>
        {
            b.ToTable("supplier_bill_lines"); b.HasKey(x => x.Id);
            b.Property(x => x.Description).HasMaxLength(256).IsRequired();
            b.HasIndex(x => x.BillId);
        });
        mb.Entity<BillPayment>(b =>
        {
            b.ToTable("bill_payments"); b.HasKey(x => x.Id);
            b.Property(x => x.Reference).HasMaxLength(64);
            b.HasIndex(x => x.BillId);
        });
        mb.Entity<PettyCashVoucher>(b =>
        {
            b.ToTable("petty_cash_vouchers"); b.HasKey(x => x.Id);
            b.Property(x => x.Number).HasMaxLength(24).IsRequired();
            b.HasIndex(x => new { x.BranchId, x.Number }).IsUnique();
            b.Property(x => x.Payee).HasMaxLength(128).IsRequired();
            b.Property(x => x.Description).HasMaxLength(256).IsRequired();
            b.Property(x => x.ReceiptRef).HasMaxLength(64);
            b.Property(x => x.Status).HasConversion<string>().HasMaxLength(16);
            b.Property(x => x.RejectReason).HasMaxLength(256);
            b.HasIndex(x => new { x.FundAccountId, x.Status });
        });
        mb.Entity<BankStatementLine>(b =>
        {
            b.ToTable("bank_statement_lines"); b.HasKey(x => x.Id);
            b.Property(x => x.Description).HasMaxLength(256).IsRequired();
            b.Property(x => x.Reference).HasMaxLength(64);
            b.HasIndex(x => new { x.AccountId, x.Date });
        });
        mb.Entity<BankReconciliation>(b =>
        {
            b.ToTable("bank_reconciliations"); b.HasKey(x => x.Id);
            b.HasIndex(x => new { x.AccountId, x.StatementDate });
        });
        mb.Entity<AutoPostState>(b =>
        {
            b.ToTable("auto_post_states"); b.HasKey(x => x.Key);
            b.Property(x => x.Key).HasMaxLength(128);
        });
        mb.Entity<CostCentre>(b =>
        {
            b.ToTable("cost_centres"); b.HasKey(x => x.Id);
            b.Property(x => x.Code).HasMaxLength(16).IsRequired();
            b.Property(x => x.Name).HasMaxLength(128).IsRequired();
            b.Property(x => x.Sources).HasMaxLength(256);
            b.Property(x => x.Notes).HasMaxLength(512);
            b.HasIndex(x => new { x.CompanyId, x.Code }).IsUnique();
        });
        mb.Entity<Budget>(b => { b.ToTable("budgets"); b.HasKey(x => x.Id); b.HasIndex(x => new { x.CompanyId, x.Year, x.AccountId }); });
        mb.Entity<YearClosing>(b =>
        {
            b.ToTable("year_closings"); b.HasKey(x => x.Id);
            b.Property(x => x.Status).HasConversion<string>().HasMaxLength(16);
            b.Property(x => x.ClosedByName).HasMaxLength(128).IsRequired();
            b.Property(x => x.ReopenedByName).HasMaxLength(128);
            b.Property(x => x.ReopenReason).HasMaxLength(256);
            b.HasIndex(x => new { x.CompanyId, x.Year });
        });
    }
}
