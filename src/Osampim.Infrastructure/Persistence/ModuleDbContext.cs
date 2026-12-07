using Microsoft.EntityFrameworkCore;
using Osampim.Infrastructure.Auditing;
using Osampim.Infrastructure.Outbox;
using Osampim.Shared.Domain;

namespace Osampim.Infrastructure.Persistence;

/// <summary>
/// Base DbContext for every module. Each module gets its own PostgreSQL schema and its own migrations.
/// The shared audit and outbox tables are mapped here (so the interceptor can write to them in the same
/// transaction) but excluded from each module's migrations; <see cref="InfrastructureDbContext"/> owns them.
/// </summary>
public abstract class ModuleDbContext : DbContext
{
    protected ModuleDbContext(DbContextOptions options) : base(options) { }

    public abstract string Schema { get; }

    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();

    /// <summary>Module entity configuration. Runs before the shared conventions are applied.</summary>
    protected abstract void ConfigureModel(ModelBuilder modelBuilder);

    protected sealed override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        ConfigureModel(modelBuilder);
        ConfigureSharedTables(modelBuilder, excludeFromMigrations: true);
        ApplyConventions(modelBuilder);
        base.OnModelCreating(modelBuilder);
    }

    protected static void ConfigureSharedTables(ModelBuilder modelBuilder, bool excludeFromMigrations)
    {
        modelBuilder.Entity<AuditLog>(b =>
        {
            b.ToTable("audit_logs", "audit", t => { if (excludeFromMigrations) t.ExcludeFromMigrations(); });
            b.HasKey(x => x.Id);
            b.Property(x => x.Module).HasMaxLength(64);
            b.Property(x => x.EntityType).HasMaxLength(128);
            b.Property(x => x.EntityId).HasMaxLength(256);
            b.Property(x => x.Operation).HasMaxLength(16);
            b.Property(x => x.Before).HasColumnType("jsonb");
            b.Property(x => x.After).HasColumnType("jsonb");
            b.HasIndex(x => new { x.EntityType, x.EntityId });
            b.HasIndex(x => x.OccurredAt);
        });
        modelBuilder.Entity<OutboxMessage>(b =>
        {
            b.ToTable("outbox_messages", "infra", t => { if (excludeFromMigrations) t.ExcludeFromMigrations(); });
            b.HasKey(x => x.Id);
            b.Property(x => x.Type).HasMaxLength(512);
            b.Property(x => x.Payload).HasColumnType("jsonb");
            b.HasIndex(x => x.ProcessedAt);
            b.HasIndex(x => x.EventId).IsUnique();
        });
    }

    /// <summary>snake_case tables/columns, decimal(18,4) money, soft-delete filter, xmin concurrency.</summary>
    protected static void ApplyConventions(ModelBuilder modelBuilder)
    {
        foreach (var entity in modelBuilder.Model.GetEntityTypes())
        {
            if (entity.ClrType == typeof(AuditLog) || entity.ClrType == typeof(OutboxMessage)) continue;

            entity.SetTableName(ToSnake(entity.GetTableName() ?? entity.ClrType.Name));
            foreach (var property in entity.GetProperties())
            {
                property.SetColumnName(ToSnake(property.GetColumnName()));
                if ((property.ClrType == typeof(decimal) || property.ClrType == typeof(decimal?))
                    && property.FindAnnotation(Microsoft.EntityFrameworkCore.Metadata.RelationalAnnotationNames.ColumnType) is null)
                    property.SetColumnType("numeric(18,4)");
            }
            foreach (var key in entity.GetKeys()) key.SetName(ToSnake(key.GetName() ?? "pk"));
            // Guid ids are always set by the application (often by the client, for offline replay). Telling EF so means a new
            // child added to a tracked parent's collection is inserted, not mistaken for an existing row and updated.
            if (entity.FindPrimaryKey() is { Properties.Count: 1 } pk && pk.Properties[0].ClrType == typeof(Guid))
                pk.Properties[0].ValueGenerated = Microsoft.EntityFrameworkCore.Metadata.ValueGenerated.Never;
            foreach (var fk in entity.GetForeignKeys()) fk.SetConstraintName(ToSnake(fk.GetConstraintName() ?? "fk"));
            foreach (var ix in entity.GetIndexes()) ix.SetDatabaseName(ToSnake(ix.GetDatabaseName() ?? "ix"));

            if (typeof(ISoftDeletable).IsAssignableFrom(entity.ClrType) && entity.BaseType is null)
            {
                var parameter = System.Linq.Expressions.Expression.Parameter(entity.ClrType, "e");
                var body = System.Linq.Expressions.Expression.Equal(
                    System.Linq.Expressions.Expression.Property(parameter, nameof(ISoftDeletable.IsDeleted)),
                    System.Linq.Expressions.Expression.Constant(false));
                entity.SetQueryFilter(System.Linq.Expressions.Expression.Lambda(body, parameter));
            }

            if (typeof(Entity).IsAssignableFrom(entity.ClrType) && entity.BaseType is null)
            {
                // PostgreSQL system column for optimistic concurrency, no extra storage.
                entity.AddProperty("xmin", typeof(uint)).SetColumnName("xmin");
                var xmin = entity.FindProperty("xmin")!;
                xmin.IsConcurrencyToken = true;
                xmin.ValueGenerated = Microsoft.EntityFrameworkCore.Metadata.ValueGenerated.OnAddOrUpdate;
                xmin.SetColumnType("xid");
            }
        }
    }

    public static string ToSnake(string name)
    {
        if (string.IsNullOrEmpty(name)) return name;
        var sb = new System.Text.StringBuilder(name.Length + 8);
        for (var i = 0; i < name.Length; i++)
        {
            var c = name[i];
            if (char.IsUpper(c))
            {
                if (i > 0 && (char.IsLower(name[i - 1]) || (i + 1 < name.Length && char.IsLower(name[i + 1]) && name[i - 1] != '_')))
                    sb.Append('_');
                sb.Append(char.ToLowerInvariant(c));
            }
            else sb.Append(c);
        }
        return sb.ToString();
    }
}
