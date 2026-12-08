using Microsoft.EntityFrameworkCore;
using Osampim.Infrastructure.Persistence;
using Osampim.Modules.Procurement.Domain;

namespace Osampim.Modules.Procurement.Persistence;

public sealed class ProcurementDbContext : ModuleDbContext
{
    public const string SchemaName = "procurement";
    public ProcurementDbContext(DbContextOptions<ProcurementDbContext> options) : base(options) { }
    public override string Schema => SchemaName;

    public DbSet<Requisition> Requisitions => Set<Requisition>();
    public DbSet<RequisitionLine> RequisitionLines => Set<RequisitionLine>();
    public DbSet<Rfq> Rfqs => Set<Rfq>();
    public DbSet<RfqLine> RfqLines => Set<RfqLine>();
    public DbSet<SupplierQuote> Quotes => Set<SupplierQuote>();
    public DbSet<SupplierQuoteLine> QuoteLines => Set<SupplierQuoteLine>();
    public DbSet<PurchaseOrder> Orders => Set<PurchaseOrder>();
    public DbSet<PurchaseOrderLine> OrderLines => Set<PurchaseOrderLine>();
    public DbSet<GoodsReceipt> Receipts => Set<GoodsReceipt>();
    public DbSet<GoodsReceiptLine> ReceiptLines => Set<GoodsReceiptLine>();
    public DbSet<SupplierReturn> Returns => Set<SupplierReturn>();
    public DbSet<SupplierReturnLine> ReturnLines => Set<SupplierReturnLine>();
    public DbSet<SupplierInvoice> Invoices => Set<SupplierInvoice>();
    public DbSet<SupplierInvoiceLine> InvoiceLines => Set<SupplierInvoiceLine>();
    public DbSet<PaymentRequest> PaymentRequests => Set<PaymentRequest>();
    public DbSet<Budget> Budgets => Set<Budget>();
    public DbSet<SupplierProfile> Profiles => Set<SupplierProfile>();

    protected override void ConfigureModel(ModelBuilder mb)
    {
        mb.Entity<Requisition>(b =>
        {
            b.ToTable("requisitions"); b.HasKey(x => x.Id);
            b.Property(x => x.Number).HasMaxLength(24).IsRequired();
            b.HasIndex(x => new { x.BranchId, x.Number }).IsUnique();
            b.Property(x => x.Department).HasMaxLength(64).IsRequired();
            b.Property(x => x.Purpose).HasMaxLength(256).IsRequired();
            b.Property(x => x.Status).HasConversion<string>().HasMaxLength(16);
            b.Property(x => x.RequestedByName).HasMaxLength(128).IsRequired();
            b.Property(x => x.DecidedByName).HasMaxLength(128);
            b.Property(x => x.DecisionNote).HasMaxLength(256);
            b.HasIndex(x => new { x.CompanyId, x.Status });
            b.HasMany(x => x.Lines).WithOne(l => l.Requisition).HasForeignKey(l => l.RequisitionId).OnDelete(DeleteBehavior.Cascade);
        });
        mb.Entity<RequisitionLine>(b =>
        {
            b.ToTable("requisition_lines"); b.HasKey(x => x.Id);
            b.Property(x => x.Description).HasMaxLength(256).IsRequired();
            b.Property(x => x.Unit).HasMaxLength(16).IsRequired();
            b.HasIndex(x => x.RequisitionId);
        });
        mb.Entity<Rfq>(b =>
        {
            b.ToTable("rfqs"); b.HasKey(x => x.Id);
            b.Property(x => x.Number).HasMaxLength(24).IsRequired();
            b.HasIndex(x => new { x.BranchId, x.Number }).IsUnique();
            b.Property(x => x.Title).HasMaxLength(128).IsRequired();
            b.Property(x => x.Department).HasMaxLength(64).IsRequired();
            b.Property(x => x.Status).HasConversion<string>().HasMaxLength(16);
            b.Property(x => x.AwardNote).HasMaxLength(256);
            b.HasIndex(x => x.RequisitionId);
            b.HasMany(x => x.Lines).WithOne(l => l.Rfq).HasForeignKey(l => l.RfqId).OnDelete(DeleteBehavior.Cascade);
            b.HasMany(x => x.Quotes).WithOne(q => q.Rfq).HasForeignKey(q => q.RfqId).OnDelete(DeleteBehavior.Cascade);
        });
        mb.Entity<RfqLine>(b =>
        {
            b.ToTable("rfq_lines"); b.HasKey(x => x.Id);
            b.Property(x => x.Description).HasMaxLength(256).IsRequired();
            b.Property(x => x.Unit).HasMaxLength(16).IsRequired();
            b.HasIndex(x => x.RfqId);
        });
        mb.Entity<SupplierQuote>(b =>
        {
            b.ToTable("supplier_quotes"); b.HasKey(x => x.Id);
            b.Property(x => x.SupplierName).HasMaxLength(128).IsRequired();
            b.Property(x => x.Reference).HasMaxLength(64);
            b.Property(x => x.Notes).HasMaxLength(512);
            b.HasIndex(x => new { x.RfqId, x.SupplierId }).IsUnique();
            b.HasMany(x => x.Lines).WithOne(l => l.Quote).HasForeignKey(l => l.QuoteId).OnDelete(DeleteBehavior.Cascade);
        });
        mb.Entity<SupplierQuoteLine>(b => { b.ToTable("supplier_quote_lines"); b.HasKey(x => x.Id); b.HasIndex(x => x.QuoteId); });
        mb.Entity<PurchaseOrder>(b =>
        {
            b.ToTable("purchase_orders"); b.HasKey(x => x.Id);
            b.Property(x => x.Number).HasMaxLength(24).IsRequired();
            b.HasIndex(x => new { x.BranchId, x.Number }).IsUnique();
            b.Property(x => x.SupplierName).HasMaxLength(128).IsRequired();
            b.Property(x => x.Department).HasMaxLength(64).IsRequired();
            b.Property(x => x.Status).HasConversion<string>().HasMaxLength(16);
            b.Property(x => x.Terms).HasMaxLength(512);
            b.Property(x => x.Notes).HasMaxLength(512);
            b.Property(x => x.SingleSourceReason).HasMaxLength(256);
            b.Property(x => x.ApprovedByName).HasMaxLength(128);
            b.Property(x => x.DecisionNote).HasMaxLength(256);
            b.HasIndex(x => new { x.CompanyId, x.Status });
            b.HasIndex(x => x.SupplierId);
            b.HasMany(x => x.Lines).WithOne(l => l.Order).HasForeignKey(l => l.OrderId).OnDelete(DeleteBehavior.Cascade);
        });
        mb.Entity<PurchaseOrderLine>(b =>
        {
            b.ToTable("purchase_order_lines"); b.HasKey(x => x.Id);
            b.Property(x => x.Description).HasMaxLength(256).IsRequired();
            b.Property(x => x.Unit).HasMaxLength(16).IsRequired();
            b.HasIndex(x => x.OrderId);
            b.HasIndex(x => x.ItemId);
        });
        mb.Entity<GoodsReceipt>(b =>
        {
            b.ToTable("goods_receipts"); b.HasKey(x => x.Id);
            b.Property(x => x.Number).HasMaxLength(24).IsRequired();
            b.HasIndex(x => new { x.BranchId, x.Number }).IsUnique();
            b.Property(x => x.OrderNumber).HasMaxLength(24).IsRequired();
            b.Property(x => x.SupplierName).HasMaxLength(128).IsRequired();
            b.Property(x => x.DeliveryNote).HasMaxLength(64);
            b.Property(x => x.Notes).HasMaxLength(512);
            b.Property(x => x.ReceivedByName).HasMaxLength(128).IsRequired();
            b.HasIndex(x => x.OrderId);
            b.HasMany(x => x.Lines).WithOne(l => l.Receipt).HasForeignKey(l => l.ReceiptId).OnDelete(DeleteBehavior.Cascade);
        });
        mb.Entity<GoodsReceiptLine>(b =>
        {
            b.ToTable("goods_receipt_lines"); b.HasKey(x => x.Id);
            b.Property(x => x.RejectReason).HasMaxLength(256);
            b.Property(x => x.Lot).HasMaxLength(64);
            b.HasIndex(x => x.ReceiptId);
        });
        mb.Entity<SupplierReturn>(b =>
        {
            b.ToTable("supplier_returns"); b.HasKey(x => x.Id);
            b.Property(x => x.Number).HasMaxLength(24).IsRequired();
            b.HasIndex(x => new { x.BranchId, x.Number }).IsUnique();
            b.Property(x => x.SupplierName).HasMaxLength(128).IsRequired();
            b.Property(x => x.Reason).HasMaxLength(256).IsRequired();
            b.Property(x => x.ReturnedByName).HasMaxLength(128).IsRequired();
            b.HasIndex(x => x.OrderId);
            b.HasMany(x => x.Lines).WithOne(l => l.Return).HasForeignKey(l => l.ReturnId).OnDelete(DeleteBehavior.Cascade);
        });
        mb.Entity<SupplierReturnLine>(b => { b.ToTable("supplier_return_lines"); b.HasKey(x => x.Id); b.HasIndex(x => x.ReturnId); });
        mb.Entity<SupplierInvoice>(b =>
        {
            b.ToTable("supplier_invoices"); b.HasKey(x => x.Id);
            b.Property(x => x.Number).HasMaxLength(24).IsRequired();
            b.HasIndex(x => new { x.BranchId, x.Number }).IsUnique();
            b.Property(x => x.OrderNumber).HasMaxLength(24).IsRequired();
            b.Property(x => x.SupplierName).HasMaxLength(128).IsRequired();
            b.Property(x => x.SupplierRef).HasMaxLength(64).IsRequired();
            b.Property(x => x.Status).HasConversion<string>().HasMaxLength(16);
            b.Property(x => x.HoldReasons).HasMaxLength(1024);
            b.Property(x => x.BillNumber).HasMaxLength(24);
            b.Property(x => x.VerifiedByName).HasMaxLength(128).IsRequired();
            b.Property(x => x.ReleasedByName).HasMaxLength(128);
            b.Property(x => x.ReleaseNote).HasMaxLength(256);
            b.HasIndex(x => x.OrderId);
            b.HasIndex(x => new { x.SupplierId, x.SupplierRef });
            b.HasMany(x => x.Lines).WithOne(l => l.Invoice).HasForeignKey(l => l.InvoiceId).OnDelete(DeleteBehavior.Cascade);
        });
        mb.Entity<SupplierInvoiceLine>(b => { b.ToTable("supplier_invoice_lines"); b.HasKey(x => x.Id); b.HasIndex(x => x.InvoiceId); });
        mb.Entity<PaymentRequest>(b =>
        {
            b.ToTable("payment_requests"); b.HasKey(x => x.Id);
            b.Property(x => x.Number).HasMaxLength(24).IsRequired();
            b.HasIndex(x => new { x.BranchId, x.Number }).IsUnique();
            b.Property(x => x.BillNumber).HasMaxLength(24).IsRequired();
            b.Property(x => x.SupplierName).HasMaxLength(128).IsRequired();
            b.Property(x => x.Reference).HasMaxLength(64);
            b.Property(x => x.Note).HasMaxLength(256);
            b.Property(x => x.Status).HasConversion<string>().HasMaxLength(16);
            b.Property(x => x.RequestedByName).HasMaxLength(128).IsRequired();
            b.Property(x => x.DecidedByName).HasMaxLength(128);
            b.Property(x => x.RejectReason).HasMaxLength(256);
            b.HasIndex(x => new { x.CompanyId, x.Status });
            b.HasIndex(x => x.BillId);
        });
        mb.Entity<Budget>(b =>
        {
            b.ToTable("budgets"); b.HasKey(x => x.Id);
            b.Property(x => x.Department).HasMaxLength(64).IsRequired();
            b.Property(x => x.Notes).HasMaxLength(256);
            b.HasIndex(x => new { x.CompanyId, x.Year, x.Department });
        });
        mb.Entity<SupplierProfile>(b =>
        {
            b.ToTable("supplier_profiles"); b.HasKey(x => x.Id);
            b.Property(x => x.Categories).HasMaxLength(256);
            b.Property(x => x.BlockReason).HasMaxLength(256);
            b.Property(x => x.Notes).HasMaxLength(1024);
            b.HasIndex(x => new { x.CompanyId, x.SupplierId }).IsUnique();
        });
    }
}
