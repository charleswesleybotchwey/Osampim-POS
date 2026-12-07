using Microsoft.EntityFrameworkCore;
using Osampim.Infrastructure.Persistence;
using Osampim.Modules.Catalogue.Domain;

namespace Osampim.Modules.Catalogue.Persistence;

public sealed class CatalogueDbContext : ModuleDbContext
{
    public const string SchemaName = "catalogue";
    public CatalogueDbContext(DbContextOptions<CatalogueDbContext> options) : base(options) { }
    public override string Schema => SchemaName;

    public DbSet<Category> Categories => Set<Category>();
    public DbSet<Product> Products => Set<Product>();
    public DbSet<Price> Prices => Set<Price>();
    public DbSet<ModifierGroup> ModifierGroups => Set<ModifierGroup>();
    public DbSet<Modifier> Modifiers => Set<Modifier>();
    public DbSet<ProductModifierGroup> ProductModifierGroups => Set<ProductModifierGroup>();

    protected override void ConfigureModel(ModelBuilder mb)
    {
        mb.Entity<Category>(b =>
        {
            b.ToTable("categories"); b.HasKey(x => x.Id);
            b.Property(x => x.Name).HasMaxLength(64).IsRequired();
            b.HasIndex(x => new { x.CompanyId, x.Name }).IsUnique();
            b.Property(x => x.Station).HasMaxLength(32);
            b.Property(x => x.Color).HasMaxLength(16);
            b.HasMany(x => x.Products).WithOne(p => p.Category).HasForeignKey(p => p.CategoryId);
        });
        mb.Entity<Product>(b =>
        {
            b.ToTable("products"); b.HasKey(x => x.Id);
            b.Property(x => x.Sku).HasMaxLength(32).IsRequired();
            b.HasIndex(x => new { x.CompanyId, x.Sku }).IsUnique();
            b.Property(x => x.Name).HasMaxLength(128).IsRequired();
            b.HasIndex(x => x.Name);
            b.Property(x => x.ShortName).HasMaxLength(24);
            b.Property(x => x.Kind).HasConversion<string>().HasMaxLength(16);
            b.Property(x => x.Station).HasMaxLength(32);
            b.Property(x => x.Barcodes).HasColumnType("text[]");
            b.HasIndex(x => x.Barcodes).HasMethod("gin");
            b.Property(x => x.OutletIds).HasColumnType("uuid[]");
            b.HasMany(x => x.Prices).WithOne(p => p.Product).HasForeignKey(p => p.ProductId);
            b.HasMany(x => x.ModifierGroups).WithOne(p => p.Product).HasForeignKey(p => p.ProductId);
        });
        mb.Entity<Price>(b =>
        {
            b.ToTable("prices"); b.HasKey(x => x.Id);
            b.Property(x => x.Level).HasConversion<string>().HasMaxLength(16);
            b.HasIndex(x => new { x.ProductId, x.Level, x.OutletId });
        });
        mb.Entity<ModifierGroup>(b =>
        {
            b.ToTable("modifier_groups"); b.HasKey(x => x.Id);
            b.Property(x => x.Name).HasMaxLength(64).IsRequired();
            b.HasMany(x => x.Modifiers).WithOne(m => m.Group).HasForeignKey(m => m.GroupId);
        });
        mb.Entity<Modifier>(b =>
        {
            b.ToTable("modifiers"); b.HasKey(x => x.Id);
            b.Property(x => x.Name).HasMaxLength(64).IsRequired();
        });
        mb.Entity<ProductModifierGroup>(b =>
        {
            b.ToTable("product_modifier_groups");
            b.HasKey(x => new { x.ProductId, x.GroupId });
            b.HasOne(x => x.Group).WithMany().HasForeignKey(x => x.GroupId);
        });
    }
}
