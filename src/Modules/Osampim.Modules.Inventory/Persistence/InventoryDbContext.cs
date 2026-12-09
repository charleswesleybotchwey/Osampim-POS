using Microsoft.EntityFrameworkCore;
using Osampim.Infrastructure.Persistence;
using Osampim.Modules.Inventory.Domain;

namespace Osampim.Modules.Inventory.Persistence;

public sealed class InventoryDbContext : ModuleDbContext
{
    public const string SchemaName = "inventory";
    public InventoryDbContext(DbContextOptions<InventoryDbContext> options) : base(options) { }
    public override string Schema => SchemaName;

    public DbSet<Location> Locations => Set<Location>();
    public DbSet<Item> Items => Set<Item>();
    public DbSet<ItemUnit> ItemUnits => Set<ItemUnit>();
    public DbSet<ReorderLevel> ReorderLevels => Set<ReorderLevel>();
    public DbSet<StockLevel> StockLevels => Set<StockLevel>();
    public DbSet<StockLayer> StockLayers => Set<StockLayer>();
    public DbSet<StockMovement> StockMovements => Set<StockMovement>();
    public DbSet<StockDocument> Documents => Set<StockDocument>();
    public DbSet<Transfer> Transfers => Set<Transfer>();
    public DbSet<TransferLine> TransferLines => Set<TransferLine>();
    public DbSet<StockCount> Counts => Set<StockCount>();
    public DbSet<StockCountLine> CountLines => Set<StockCountLine>();
    public DbSet<RecipeLine> RecipeLines => Set<RecipeLine>();
    public DbSet<SaleCost> SaleCosts => Set<SaleCost>();
    public DbSet<ReturnableContainer> ReturnableContainers => Set<ReturnableContainer>();
    public DbSet<ContainerMovement> ContainerMovements => Set<ContainerMovement>();

    protected override void ConfigureModel(ModelBuilder mb)
    {
        mb.Entity<Location>(b =>
        {
            b.ToTable("locations"); b.HasKey(x => x.Id);
            b.Property(x => x.Code).HasMaxLength(16).IsRequired();
            b.HasIndex(x => new { x.BranchId, x.Code }).IsUnique();
            b.Property(x => x.Name).HasMaxLength(64).IsRequired();
            b.Property(x => x.Kind).HasConversion<string>().HasMaxLength(16);
            b.HasIndex(x => x.OutletId);
        });
        mb.Entity<Item>(b =>
        {
            b.ToTable("items"); b.HasKey(x => x.Id);
            b.Property(x => x.Sku).HasMaxLength(32).IsRequired();
            b.HasIndex(x => new { x.CompanyId, x.Sku }).IsUnique();
            b.Property(x => x.Name).HasMaxLength(128).IsRequired();
            b.Property(x => x.Group).HasMaxLength(64);
            b.Property(x => x.BaseUnit).HasMaxLength(16).IsRequired();
            b.Property(x => x.Costing).HasConversion<string>().HasMaxLength(16);
            b.Property(x => x.Barcode).HasMaxLength(64);
            b.HasIndex(x => x.ProductId);
            b.HasMany(x => x.Units).WithOne(u => u.Item).HasForeignKey(u => u.ItemId);
            b.HasMany(x => x.ReorderLevels).WithOne(r => r.Item).HasForeignKey(r => r.ItemId);
        });
        mb.Entity<ItemUnit>(b => { b.ToTable("item_units"); b.HasKey(x => x.Id); b.Property(x => x.Name).HasMaxLength(16).IsRequired(); b.HasIndex(x => new { x.ItemId, x.Name }).IsUnique(); });
        mb.Entity<ReorderLevel>(b => { b.ToTable("reorder_levels"); b.HasKey(x => x.Id); b.HasIndex(x => new { x.ItemId, x.LocationId }).IsUnique(); });
        mb.Entity<StockLevel>(b => { b.ToTable("stock_levels"); b.HasKey(x => x.Id); b.HasIndex(x => new { x.ItemId, x.LocationId }).IsUnique(); b.HasIndex(x => x.LocationId); });
        mb.Entity<StockLayer>(b =>
        {
            b.ToTable("stock_layers"); b.HasKey(x => x.Id);
            b.Property(x => x.Lot).HasMaxLength(32);
            b.HasIndex(x => new { x.ItemId, x.LocationId, x.QtyRemaining });
            b.HasIndex(x => x.Expiry);
        });
        mb.Entity<StockMovement>(b =>
        {
            b.ToTable("stock_movements"); b.HasKey(x => x.Id);
            b.Property(x => x.Kind).HasConversion<string>().HasMaxLength(16);
            b.Property(x => x.Lot).HasMaxLength(32);
            b.Property(x => x.RefType).HasMaxLength(16);
            b.Property(x => x.RefNumber).HasMaxLength(24);
            b.Property(x => x.Reason).HasMaxLength(256);
            b.HasIndex(x => new { x.ItemId, x.LocationId, x.At });
            b.HasIndex(x => new { x.RefType, x.RefId });
            b.HasIndex(x => x.At);
        });
        mb.Entity<SaleCost>(b =>
        {
            b.ToTable("sale_costs"); b.HasKey(x => x.Id);
            b.Property(x => x.RefType).HasMaxLength(16);
            b.Property(x => x.RefNumber).HasMaxLength(24);
            b.HasIndex(x => new { x.CompanyId, x.At });
            b.HasIndex(x => new { x.RefType, x.RefId });
        });
        mb.Entity<StockDocument>(b =>
        {
            b.ToTable("documents"); b.HasKey(x => x.Id);
            b.Property(x => x.Type).HasConversion<string>().HasMaxLength(16);
            b.Property(x => x.Kind).HasConversion<string>().HasMaxLength(16);
            b.Property(x => x.Number).HasMaxLength(24).IsRequired();
            b.HasIndex(x => new { x.BranchId, x.Number }).IsUnique();
            b.Property(x => x.Supplier).HasMaxLength(128);
            b.Property(x => x.Reference).HasMaxLength(64);
            b.Property(x => x.Reason).HasMaxLength(256);
            b.Property(x => x.Notes).HasMaxLength(512);
            b.HasIndex(x => x.PostedAt);
        });
        mb.Entity<Transfer>(b =>
        {
            b.ToTable("transfers"); b.HasKey(x => x.Id);
            b.Property(x => x.Number).HasMaxLength(24).IsRequired();
            b.HasIndex(x => new { x.BranchId, x.Number }).IsUnique();
            b.Property(x => x.Status).HasConversion<string>().HasMaxLength(16);
            b.Property(x => x.Notes).HasMaxLength(512);
            b.Property(x => x.RejectReason).HasMaxLength(256);
            b.HasMany(x => x.Lines).WithOne(l => l.Transfer).HasForeignKey(l => l.TransferId);
            b.HasIndex(x => x.ToBranchId);
        });
        mb.Entity<TransferLine>(b => { b.ToTable("transfer_lines"); b.HasKey(x => x.Id); b.Property(x => x.Note).HasMaxLength(256); });
        mb.Entity<StockCount>(b =>
        {
            b.ToTable("counts"); b.HasKey(x => x.Id);
            b.Property(x => x.Number).HasMaxLength(24).IsRequired();
            b.HasIndex(x => new { x.BranchId, x.Number }).IsUnique();
            b.Property(x => x.Status).HasConversion<string>().HasMaxLength(16);
            b.Property(x => x.Group).HasMaxLength(64);
            b.Property(x => x.Notes).HasMaxLength(512);
            b.HasMany(x => x.Lines).WithOne(l => l.StockCount).HasForeignKey(l => l.StockCountId);
        });
        mb.Entity<StockCountLine>(b => { b.ToTable("count_lines"); b.HasKey(x => x.Id); });
        mb.Entity<RecipeLine>(b =>
        {
            b.ToTable("recipe_lines"); b.HasKey(x => x.Id);
            b.HasIndex(x => new { x.CompanyId, x.ProductId });
            b.HasIndex(x => new { x.CompanyId, x.ModifierId });
            b.Property(x => x.YieldPct).HasColumnType("numeric(9,4)");
        });
        mb.Entity<ReturnableContainer>(b =>
        {
            b.ToTable("returnable_containers"); b.HasKey(x => x.Id);
            b.Property(x => x.Code).HasMaxLength(16).IsRequired();
            b.Property(x => x.Name).HasMaxLength(64).IsRequired();
            b.HasIndex(x => new { x.CompanyId, x.Code }).IsUnique();
        });
        mb.Entity<ContainerMovement>(b =>
        {
            b.ToTable("container_movements"); b.HasKey(x => x.Id);
            b.Property(x => x.Supplier).HasMaxLength(128).IsRequired();
            b.Property(x => x.Kind).HasMaxLength(16).IsRequired();
            b.Property(x => x.Reference).HasMaxLength(64);
            b.Property(x => x.Note).HasMaxLength(256);
            b.Property(x => x.ByName).HasMaxLength(128).IsRequired();
            b.HasIndex(x => new { x.CompanyId, x.ContainerId });
            b.HasIndex(x => new { x.CompanyId, x.At });
        });
    }
}
