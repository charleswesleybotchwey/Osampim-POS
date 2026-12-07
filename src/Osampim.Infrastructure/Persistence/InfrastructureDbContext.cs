using Microsoft.EntityFrameworkCore;
using Osampim.Infrastructure.Auditing;
using Osampim.Infrastructure.Outbox;
using Osampim.Infrastructure.Sync;

namespace Osampim.Infrastructure.Persistence;

/// <summary>Owns the migrations for the shared audit, outbox and idempotency tables.</summary>
public sealed class InfrastructureDbContext : DbContext
{
    public InfrastructureDbContext(DbContextOptions<InfrastructureDbContext> options) : base(options) { }

    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();
    public DbSet<IdempotencyRecord> IdempotencyRecords => Set<IdempotencyRecord>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema("infra");
        ModuleDbContextShared.Configure(modelBuilder);
        modelBuilder.Entity<IdempotencyRecord>(b =>
        {
            b.ToTable("idempotency_records", "infra");
            b.HasKey(x => x.Key);
            b.Property(x => x.Key).HasMaxLength(64);
            b.Property(x => x.Method).HasMaxLength(8);
            b.Property(x => x.Path).HasMaxLength(256);
            b.Property(x => x.ContentType).HasMaxLength(128);
            b.HasIndex(x => x.CreatedAt);
        });
    }
}

internal static class ModuleDbContextShared
{
    public static void Configure(ModelBuilder modelBuilder)
    {
        // Same mapping as ModuleDbContext.ConfigureSharedTables but included in migrations.
        modelBuilder.Entity<AuditLog>(b =>
        {
            b.ToTable("audit_logs", "audit");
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
            b.ToTable("outbox_messages", "infra");
            b.HasKey(x => x.Id);
            b.Property(x => x.Type).HasMaxLength(512);
            b.Property(x => x.Payload).HasColumnType("jsonb");
            b.HasIndex(x => x.ProcessedAt);
            b.HasIndex(x => x.EventId).IsUnique();
        });
    }
}
