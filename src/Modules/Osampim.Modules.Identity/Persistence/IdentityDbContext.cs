using Microsoft.EntityFrameworkCore;
using Osampim.Infrastructure.Persistence;
using Osampim.Modules.Identity.Domain;

namespace Osampim.Modules.Identity.Persistence;

public sealed class IdentityDbContext : ModuleDbContext
{
    public const string SchemaName = "identity";
    public IdentityDbContext(DbContextOptions<IdentityDbContext> options) : base(options) { }
    public override string Schema => SchemaName;

    public DbSet<User> Users => Set<User>();
    public DbSet<Role> Roles => Set<Role>();
    public DbSet<UserRole> UserRoles => Set<UserRole>();
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
    public DbSet<LoginAudit> LoginAudits => Set<LoginAudit>();

    protected override void ConfigureModel(ModelBuilder mb)
    {
        mb.Entity<User>(b =>
        {
            b.ToTable("users");
            b.HasKey(x => x.Id);
            b.Property(x => x.Username).HasMaxLength(64).IsRequired();
            b.HasIndex(x => x.Username).IsUnique();
            b.Property(x => x.FullName).HasMaxLength(128).IsRequired();
            b.Property(x => x.Email).HasMaxLength(256);
            b.Property(x => x.Phone).HasMaxLength(32);
            b.Property(x => x.PasswordHash).HasMaxLength(512).IsRequired();
            b.Property(x => x.PinHash).HasMaxLength(512);
            b.Property(x => x.PreferredLanguage).HasMaxLength(8);
            b.Property(x => x.AllowedOutletIds).HasColumnType("uuid[]");
        });

        mb.Entity<Role>(b =>
        {
            b.ToTable("roles");
            b.HasKey(x => x.Id);
            b.Property(x => x.Name).HasMaxLength(64).IsRequired();
            b.HasIndex(x => x.Name).IsUnique();
            b.Property(x => x.Description).HasMaxLength(256);
            b.Property(x => x.Permissions).HasColumnType("text[]");
        });

        mb.Entity<UserRole>(b =>
        {
            b.ToTable("user_roles");
            b.HasKey(x => new { x.UserId, x.RoleId });
            b.HasOne(x => x.User).WithMany(u => u.Roles).HasForeignKey(x => x.UserId);
            b.HasOne(x => x.Role).WithMany(r => r.Users).HasForeignKey(x => x.RoleId);
        });

        mb.Entity<RefreshToken>(b =>
        {
            b.ToTable("refresh_tokens");
            b.HasKey(x => x.Id);
            b.Property(x => x.TokenHash).HasMaxLength(128).IsRequired();
            b.HasIndex(x => x.TokenHash).IsUnique();
            b.Property(x => x.DeviceInfo).HasMaxLength(256);
            b.HasOne(x => x.User).WithMany(u => u.RefreshTokens).HasForeignKey(x => x.UserId);
        });

        mb.Entity<LoginAudit>(b =>
        {
            b.ToTable("login_audits");
            b.HasKey(x => x.Id);
            b.Property(x => x.Username).HasMaxLength(64);
            b.Property(x => x.Method).HasMaxLength(16);
            b.Property(x => x.Reason).HasMaxLength(128);
            b.HasIndex(x => x.At);
        });
    }
}
