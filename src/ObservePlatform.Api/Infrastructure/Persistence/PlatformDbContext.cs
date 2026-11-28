using Microsoft.EntityFrameworkCore;
using ObservePlatform.Api.Infrastructure.Persistence.Entities;

namespace ObservePlatform.Api.Infrastructure.Persistence;

public sealed class PlatformDbContext(DbContextOptions<PlatformDbContext> options) : DbContext(options)
{
    public DbSet<Tenant> Tenants => Set<Tenant>();
    public DbSet<UserAccount> Users => Set<UserAccount>();
    public DbSet<RoleBinding> RoleBindings => Set<RoleBinding>();
    public DbSet<RefreshSession> RefreshSessions => Set<RefreshSession>();
    public DbSet<Dashboard> Dashboards => Set<Dashboard>();
    public DbSet<AlertRule> AlertRules => Set<AlertRule>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<IngestionConfigVersion> IngestionConfigVersions => Set<IngestionConfigVersion>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Tenant>(entity =>
        {
            entity.ToTable("tenants");
            entity.HasKey(item => item.Id);
            entity.Property(item => item.Id).ValueGeneratedNever();
            entity.Property(item => item.Name).HasMaxLength(200).IsRequired();
            entity.Property(item => item.Slug).HasMaxLength(80).IsRequired();
            entity.Property(item => item.StorageDatabase).HasMaxLength(80).IsRequired();
            entity.HasIndex(item => item.Slug).IsUnique();
            entity.HasIndex(item => item.StorageDatabase).IsUnique();
        });

        modelBuilder.Entity<UserAccount>(entity =>
        {
            entity.ToTable("users");
            entity.HasKey(item => item.Id);
            entity.Property(item => item.Id).ValueGeneratedNever();
            entity.Property(item => item.UserName).HasMaxLength(100).IsRequired();
            entity.Property(item => item.NormalizedUserName).HasMaxLength(100).IsRequired();
            entity.Property(item => item.PasswordHash).HasMaxLength(512).IsRequired();
            entity.HasIndex(item => item.NormalizedUserName).IsUnique();
        });

        modelBuilder.Entity<RoleBinding>(entity =>
        {
            entity.ToTable("role_bindings");
            entity.HasKey(item => item.Id);
            entity.Property(item => item.Id).ValueGeneratedNever();
            entity.Property(item => item.Role).HasMaxLength(50).IsRequired();
            entity.HasIndex(item => new { item.UserId, item.TenantId, item.Role }).IsUnique();
            entity.HasOne<UserAccount>().WithMany().HasForeignKey(item => item.UserId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<Tenant>().WithMany().HasForeignKey(item => item.TenantId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<RefreshSession>(entity =>
        {
            entity.ToTable("refresh_sessions");
            entity.HasKey(item => item.Id);
            entity.Property(item => item.Id).ValueGeneratedNever();
            entity.Property(item => item.TokenHash).HasMaxLength(128).IsRequired();
            entity.Property(item => item.DeviceFingerprintHash).HasMaxLength(128).IsRequired();
            entity.HasIndex(item => item.TokenHash).IsUnique();
            entity.HasIndex(item => item.ExpiresAt);
            entity.HasOne<UserAccount>().WithMany().HasForeignKey(item => item.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Dashboard>(entity =>
        {
            entity.ToTable("dashboards");
            entity.HasKey(item => item.Id);
            entity.Property(item => item.Id).ValueGeneratedNever();
            entity.Property(item => item.Name).HasMaxLength(200).IsRequired();
            entity.Property(item => item.DefinitionJson).HasColumnType("jsonb").IsRequired();
            entity.HasIndex(item => new { item.TenantId, item.Name }).IsUnique();
            entity.HasOne<Tenant>().WithMany().HasForeignKey(item => item.TenantId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<AlertRule>(entity =>
        {
            entity.ToTable("alert_rules");
            entity.HasKey(item => item.Id);
            entity.Property(item => item.Id).ValueGeneratedNever();
            entity.Property(item => item.Name).HasMaxLength(200).IsRequired();
            entity.Property(item => item.QueryTemplateId).HasMaxLength(100).IsRequired();
            entity.Property(item => item.VariablesJson).HasColumnType("jsonb").IsRequired();
            entity.Property(item => item.Severity).HasMaxLength(20).IsRequired();
            entity.HasIndex(item => new { item.TenantId, item.Name }).IsUnique();
            entity.HasOne<Tenant>().WithMany().HasForeignKey(item => item.TenantId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<AuditLog>(entity =>
        {
            entity.ToTable("audit_logs");
            entity.HasKey(item => item.Id);
            entity.Property(item => item.Id).ValueGeneratedOnAdd();
            entity.Property(item => item.Action).HasMaxLength(100).IsRequired();
            entity.Property(item => item.ResourceType).HasMaxLength(100).IsRequired();
            entity.Property(item => item.ResourceId).HasMaxLength(200);
            entity.Property(item => item.Outcome).HasMaxLength(30).IsRequired();
            entity.Property(item => item.TraceId).HasMaxLength(64);
            entity.Property(item => item.DetailJson).HasColumnType("jsonb");
            entity.HasIndex(item => item.CreatedAt);
            entity.HasIndex(item => new { item.TenantId, item.CreatedAt });
        });

        modelBuilder.Entity<IngestionConfigVersion>(entity =>
        {
            entity.ToTable("collector_configs");
            entity.HasKey(item => item.Id);
            entity.Property(item => item.Id).ValueGeneratedNever();
            entity.Property(item => item.Content).HasColumnType("text").IsRequired();
            entity.Property(item => item.Checksum).HasMaxLength(128).IsRequired();
            entity.Property(item => item.Status).HasMaxLength(30).IsRequired();
            entity.HasIndex(item => item.Version).IsUnique();
        });
    }
}
