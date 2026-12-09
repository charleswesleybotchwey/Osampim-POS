using Microsoft.EntityFrameworkCore;
using Osampim.Infrastructure.Persistence;
using Osampim.Modules.Sales.Domain;

namespace Osampim.Modules.Sales.Persistence;

public sealed class SalesDbContext : ModuleDbContext
{
    public const string SchemaName = "sales";
    public SalesDbContext(DbContextOptions<SalesDbContext> options) : base(options) { }
    public override string Schema => SchemaName;

    public DbSet<Order> Orders => Set<Order>();
    public DbSet<OrderLine> OrderLines => Set<OrderLine>();
    public DbSet<Payment> Payments => Set<Payment>();
    public DbSet<Refund> Refunds => Set<Refund>();
    public DbSet<CashSession> CashSessions => Set<CashSession>();
    public DbSet<CashMovement> CashMovements => Set<CashMovement>();
    public DbSet<DiningArea> DiningAreas => Set<DiningArea>();
    public DbSet<DiningTable> DiningTables => Set<DiningTable>();
    public DbSet<KitchenTicket> KitchenTickets => Set<KitchenTicket>();
    public DbSet<KitchenTicketItem> KitchenTicketItems => Set<KitchenTicketItem>();
    public DbSet<HappyHour> HappyHours => Set<HappyHour>();

    protected override void ConfigureModel(ModelBuilder mb)
    {
        mb.Entity<Order>(b =>
        {
            b.ToTable("orders"); b.HasKey(x => x.Id);
            b.Property(x => x.Number).HasMaxLength(24).IsRequired();
            b.HasIndex(x => new { x.BranchId, x.Number }).IsUnique();
            b.Property(x => x.LocalNumber).HasMaxLength(24);
            b.HasIndex(x => new { x.OutletId, x.Status });
            b.HasIndex(x => x.OpenedAt);
            b.Property(x => x.Type).HasConversion<string>().HasMaxLength(16);
            b.Property(x => x.Status).HasConversion<string>().HasMaxLength(16);
            b.Property(x => x.PriceLevel).HasConversion<string>().HasMaxLength(16);
            b.Property(x => x.DiscountType).HasConversion<string>().HasMaxLength(16);
            b.Property(x => x.CustomerName).HasMaxLength(128);
            b.Property(x => x.TableName).HasMaxLength(32);
            b.Property(x => x.DiscountReason).HasMaxLength(256);
            b.Property(x => x.VoidReason).HasMaxLength(256);
            b.Property(x => x.TaxLinesJson).HasColumnType("jsonb");
            b.Property(x => x.ServiceChargeRate).HasColumnType("numeric(9,6)");
            b.Property(x => x.CustomerPhone).HasMaxLength(32);
            b.Property(x => x.CouponCode).HasMaxLength(24);
            b.Property(x => x.DeliveryAddress).HasMaxLength(256);
            b.Property(x => x.DeliveryStatus).HasConversion<string>().HasMaxLength(16);
            b.Property(x => x.RiderName).HasMaxLength(64);
            b.Property(x => x.RoomNumber).HasMaxLength(16);
            b.HasIndex(x => x.TableId);
            b.Property(x => x.TabLimit).HasColumnType("numeric(18,4)");
            b.Ignore(x => x.Balance);
            b.HasMany(x => x.Lines).WithOne(l => l.Order).HasForeignKey(l => l.OrderId);
            b.HasMany(x => x.Payments).WithOne(p => p.Order).HasForeignKey(p => p.OrderId);
            b.HasMany(x => x.Refunds).WithOne(r => r.Order).HasForeignKey(r => r.OrderId);
        });
        mb.Entity<OrderLine>(b =>
        {
            b.ToTable("order_lines"); b.HasKey(x => x.Id);
            b.Property(x => x.Sku).HasMaxLength(32);
            b.Property(x => x.Name).HasMaxLength(128);
            b.Property(x => x.Station).HasMaxLength(32);
            b.Property(x => x.PriceLevel).HasConversion<string>().HasMaxLength(16);
            b.Property(x => x.DiscountType).HasConversion<string>().HasMaxLength(16);
            b.Property(x => x.Notes).HasMaxLength(256);
            b.Property(x => x.VoidReason).HasMaxLength(256);
            b.Property(x => x.PromoName).HasMaxLength(64);
            b.Property(x => x.CompReason).HasMaxLength(256);
            b.HasIndex(x => x.ProductId);
            b.HasMany(x => x.Modifiers).WithOne(m => m.OrderLine).HasForeignKey(m => m.OrderLineId);
        });
        mb.Entity<OrderLineModifier>(b =>
        {
            b.ToTable("order_line_modifiers"); b.HasKey(x => x.Id);
            b.Property(x => x.Name).HasMaxLength(64);
        });
        mb.Entity<Payment>(b =>
        {
            b.ToTable("payments"); b.HasKey(x => x.Id);
            b.Property(x => x.Method).HasConversion<string>().HasMaxLength(16);
            b.Property(x => x.Status).HasConversion<string>().HasMaxLength(16);
            b.Property(x => x.Reference).HasMaxLength(64);
            b.Property(x => x.Provider).HasMaxLength(32);
            b.Property(x => x.Note).HasMaxLength(256);
            b.HasIndex(x => x.ReceivedAt);
            b.HasIndex(x => x.CashSessionId);
            b.HasIndex(x => x.GatewayChargeId);
            b.Property(x => x.ReversalReason).HasMaxLength(256);
        });
        mb.Entity<Refund>(b =>
        {
            b.ToTable("refunds"); b.HasKey(x => x.Id);
            b.Property(x => x.Number).HasMaxLength(24).IsRequired();
            b.HasIndex(x => new { x.BranchId, x.Number }).IsUnique();
            b.Property(x => x.Method).HasConversion<string>().HasMaxLength(16);
            b.Property(x => x.Reason).HasMaxLength(256).IsRequired();
            b.Property(x => x.Reference).HasMaxLength(64);
            b.HasIndex(x => x.RefundedAt);
            b.HasMany(x => x.Lines).WithOne(l => l.Refund).HasForeignKey(l => l.RefundId);
        });
        mb.Entity<RefundLine>(b =>
        {
            b.ToTable("refund_lines"); b.HasKey(x => x.Id);
            b.Property(x => x.Name).HasMaxLength(128);
        });
        mb.Entity<CashSession>(b =>
        {
            b.ToTable("cash_sessions"); b.HasKey(x => x.Id);
            b.Property(x => x.Number).HasMaxLength(24).IsRequired();
            b.HasIndex(x => new { x.BranchId, x.Number }).IsUnique();
            b.Property(x => x.Status).HasConversion<string>().HasMaxLength(16);
            b.Property(x => x.CashierName).HasMaxLength(128);
            b.Property(x => x.VarianceReason).HasMaxLength(256);
            b.Property(x => x.Notes).HasMaxLength(512);
            b.HasIndex(x => new { x.TerminalId, x.Status });
            b.HasIndex(x => new { x.CashierId, x.Status });
            b.HasMany(x => x.Movements).WithOne(m => m.CashSession).HasForeignKey(m => m.CashSessionId);
        });
        mb.Entity<CashMovement>(b =>
        {
            b.ToTable("cash_movements"); b.HasKey(x => x.Id);
            b.Property(x => x.Kind).HasConversion<string>().HasMaxLength(16);
            b.Property(x => x.Reason).HasMaxLength(256).IsRequired();
        });
        mb.Entity<KitchenTicket>(b =>
        {
            b.ToTable("kitchen_tickets"); b.HasKey(x => x.Id);
            b.Property(x => x.OrderNumber).HasMaxLength(32).IsRequired();
            b.Property(x => x.Number).HasMaxLength(32).IsRequired();
            b.Property(x => x.Station).HasMaxLength(32).IsRequired();
            b.Property(x => x.OrderType).HasConversion<string>().HasMaxLength(16);
            b.Property(x => x.Status).HasConversion<string>().HasMaxLength(16);
            b.Property(x => x.TableName).HasMaxLength(64);
            b.Property(x => x.CustomerName).HasMaxLength(128);
            b.Property(x => x.WaiterName).HasMaxLength(128);
            b.HasIndex(x => new { x.OutletId, x.Status });
            b.HasIndex(x => x.OrderId);
            b.HasMany(x => x.Items).WithOne(i => i.Ticket).HasForeignKey(i => i.TicketId).OnDelete(DeleteBehavior.Cascade);
        });
        mb.Entity<KitchenTicketItem>(b =>
        {
            b.ToTable("kitchen_ticket_items"); b.HasKey(x => x.Id);
            b.Property(x => x.Name).HasMaxLength(128).IsRequired();
            b.Property(x => x.Modifiers).HasMaxLength(512);
            b.Property(x => x.Notes).HasMaxLength(256);
            b.HasIndex(x => x.TicketId);
        });
        mb.Entity<HappyHour>(b =>
        {
            b.ToTable("happy_hours"); b.HasKey(x => x.Id);
            b.Property(x => x.Name).HasMaxLength(64).IsRequired();
            b.Property(x => x.DiscountPct).HasColumnType("numeric(9,4)");
            b.HasIndex(x => x.CompanyId);
        });
        mb.Entity<DiningArea>(b =>
        {
            b.ToTable("dining_areas"); b.HasKey(x => x.Id);
            b.Property(x => x.Name).HasMaxLength(64).IsRequired();
            b.HasIndex(x => x.OutletId);
        });
        mb.Entity<DiningTable>(b =>
        {
            b.ToTable("dining_tables"); b.HasKey(x => x.Id);
            b.Property(x => x.Name).HasMaxLength(32).IsRequired();
            b.Property(x => x.Shape).HasConversion<string>().HasMaxLength(16);
            b.HasIndex(x => x.OutletId);
            b.HasIndex(x => x.AreaId);
        });
    }
}
