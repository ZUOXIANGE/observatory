using Microsoft.EntityFrameworkCore;
using Observatory.Api.Infrastructure.Persistence.Entities;

namespace Observatory.Api.Infrastructure.Persistence;

public sealed class PlatformDbContext(DbContextOptions<PlatformDbContext> options) : DbContext(options)
{
    public DbSet<Tenant> Tenants => Set<Tenant>();
    public DbSet<UserAccount> Users => Set<UserAccount>();
    public DbSet<RoleBinding> RoleBindings => Set<RoleBinding>();
    public DbSet<RefreshSession> RefreshSessions => Set<RefreshSession>();
    public DbSet<Dashboard> Dashboards => Set<Dashboard>();
    public DbSet<DashboardVersion> DashboardVersions => Set<DashboardVersion>();
    public DbSet<AlertRule> AlertRules => Set<AlertRule>();
    public DbSet<Incident> Incidents => Set<Incident>();
    public DbSet<IncidentEvent> IncidentEvents => Set<IncidentEvent>();
    public DbSet<IncidentWatcher> IncidentWatchers => Set<IncidentWatcher>();
    public DbSet<ApiToken> ApiTokens => Set<ApiToken>();
    public DbSet<AccessGroup> AccessGroups => Set<AccessGroup>();
    public DbSet<AccessGroupMember> AccessGroupMembers => Set<AccessGroupMember>();
    public DbSet<AlertInstance> AlertInstances => Set<AlertInstance>();
    public DbSet<AlertSilence> AlertSilences => Set<AlertSilence>();
    public DbSet<NotificationChannel> NotificationChannels => Set<NotificationChannel>();
    public DbSet<NotificationDelivery> NotificationDeliveries => Set<NotificationDelivery>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<IngestionConfigVersion> IngestionConfigVersions => Set<IngestionConfigVersion>();
    public DbSet<StreamDefinition> StreamDefinitions => Set<StreamDefinition>();
    public DbSet<SavedSearch> SavedSearches => Set<SavedSearch>();
    public DbSet<QueryExecutionHistory> QueryExecutionHistory => Set<QueryExecutionHistory>();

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
            entity.Property(item => item.ProvisioningStatus)
                .HasMaxLength(30)
                .IsRequired();
            entity.Property(item => item.ProvisioningError).HasMaxLength(2000);
            entity.Property(item => item.QuotaStatus)
                .HasMaxLength(30)
                .IsRequired();
            entity.Property(item => item.QuotaMessage).HasMaxLength(2000);
            entity.HasIndex(item => item.Slug).IsUnique();
            entity.HasIndex(item => item.StorageDatabase).IsUnique();
            entity.HasIndex(item => item.QuotaStatus);
        });

        modelBuilder.Entity<UserAccount>(entity =>
        {
            entity.ToTable("users");
            entity.HasKey(item => item.Id);
            entity.Property(item => item.Id).ValueGeneratedNever();
            entity.Property(item => item.UserName).HasMaxLength(100).IsRequired();
            entity.Property(item => item.NormalizedUserName).HasMaxLength(100).IsRequired();
            entity.Property(item => item.DisplayName).HasMaxLength(100);
            entity.Property(item => item.Email).HasMaxLength(254);
            entity.Property(item => item.PasswordHash).HasMaxLength(512).IsRequired();
            entity.HasIndex(item => item.NormalizedUserName).IsUnique();
            entity.HasIndex(item => item.Email).IsUnique();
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
            entity.Property(item => item.Version).IsConcurrencyToken();
            entity.HasIndex(item => new { item.TenantId, item.Name }).IsUnique();
            entity.HasOne<Tenant>().WithMany().HasForeignKey(item => item.TenantId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<DashboardVersion>(entity =>
        {
            entity.ToTable("dashboard_versions");
            entity.HasKey(item => item.Id);
            entity.Property(item => item.Id).ValueGeneratedNever();
            entity.Property(item => item.Name).HasMaxLength(200).IsRequired();
            entity.Property(item => item.DefinitionJson).HasColumnType("jsonb").IsRequired();
            entity.Property(item => item.ChangeSummary).HasMaxLength(500);
            entity.HasIndex(item => new { item.DashboardId, item.Version }).IsUnique();
            entity.HasOne<Dashboard>().WithMany()
                .HasForeignKey(item => item.DashboardId)
                .OnDelete(DeleteBehavior.Cascade);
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
            entity.Property(item => item.QuerySql).HasMaxLength(20_000);
            entity.Property(item => item.Comparison).HasMaxLength(10).IsRequired();
            entity.Property(item => item.State).HasMaxLength(30).IsRequired();
            entity.Property(item => item.NoDataPolicy).HasMaxLength(20).IsRequired();
            entity.Property(item => item.LastError).HasMaxLength(1000);
            entity.Property(item => item.NotificationChannelsJson).HasColumnType("jsonb").IsRequired();
            entity.Property(item => item.LabelsJson).HasColumnType("jsonb").IsRequired();
            entity.HasIndex(item => new { item.TenantId, item.Name }).IsUnique();
            entity.HasIndex(item => new { item.Enabled, item.LastEvaluatedAt });
            entity.HasOne<Tenant>().WithMany().HasForeignKey(item => item.TenantId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Incident>(entity =>
        {
            entity.ToTable("incidents");
            entity.HasKey(item => item.Id);
            entity.Property(item => item.Id).ValueGeneratedNever();
            entity.Property(item => item.Title).HasMaxLength(200).IsRequired();
            entity.Property(item => item.Description).HasMaxLength(8000);
            entity.Property(item => item.Severity).HasMaxLength(20).IsRequired();
            entity.Property(item => item.Priority).HasMaxLength(5).IsRequired();
            entity.Property(item => item.Status).HasMaxLength(30).IsRequired();
            entity.Property(item => item.Source).HasMaxLength(30).IsRequired();
            entity.Property(item => item.LabelsJson).HasColumnType("jsonb").IsRequired();
            entity.Property(item => item.ClosedReason).HasMaxLength(2000);
            entity.Property(item => item.Postmortem).HasMaxLength(20_000);
            entity.HasIndex(item => new { item.TenantId, item.Status, item.UpdatedAt });
            entity.HasIndex(item => new { item.TenantId, item.AssigneeUserId, item.Status });
            entity.HasIndex(item => item.MergedIntoIncidentId);
            entity.HasOne<Tenant>().WithMany().HasForeignKey(item => item.TenantId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<IncidentEvent>(entity =>
        {
            entity.ToTable("incident_events");
            entity.HasKey(item => item.Id);
            entity.Property(item => item.Id).ValueGeneratedOnAdd();
            entity.Property(item => item.EventType).HasMaxLength(40).IsRequired();
            entity.Property(item => item.Message).HasMaxLength(4000).IsRequired();
            entity.HasIndex(item => new { item.IncidentId, item.CreatedAt });
            entity.HasOne<Incident>().WithMany(item => item.Events)
                .HasForeignKey(item => item.IncidentId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<IncidentWatcher>(entity =>
        {
            entity.ToTable("incident_watchers");
            entity.HasKey(item => new { item.IncidentId, item.UserId });
            entity.HasIndex(item => item.UserId);
            entity.HasOne<Incident>().WithMany(item => item.Watchers)
                .HasForeignKey(item => item.IncidentId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<UserAccount>().WithMany()
                .HasForeignKey(item => item.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ApiToken>(entity =>
        {
            entity.ToTable("api_tokens");
            entity.HasKey(item => item.Id);
            entity.Property(item => item.Id).ValueGeneratedNever();
            entity.Property(item => item.Name).HasMaxLength(120).IsRequired();
            entity.Property(item => item.Prefix).HasMaxLength(20).IsRequired();
            entity.Property(item => item.TokenHash).HasMaxLength(128).IsRequired();
            entity.HasIndex(item => item.TokenHash).IsUnique();
            entity.HasIndex(item => new { item.TenantId, item.RevokedAt });
            entity.HasOne<Tenant>().WithMany().HasForeignKey(item => item.TenantId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<AccessGroup>(entity =>
        {
            entity.ToTable("access_groups");
            entity.HasKey(item => item.Id);
            entity.Property(item => item.Id).ValueGeneratedNever();
            entity.Property(item => item.Name).HasMaxLength(120).IsRequired();
            entity.Property(item => item.Description).HasMaxLength(1000);
            entity.Property(item => item.Role).HasMaxLength(50).IsRequired();
            entity.HasIndex(item => new { item.TenantId, item.Name }).IsUnique();
            entity.HasOne<Tenant>().WithMany().HasForeignKey(item => item.TenantId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<AccessGroupMember>(entity =>
        {
            entity.ToTable("access_group_members");
            entity.HasKey(item => new { item.GroupId, item.UserId });
            entity.HasIndex(item => item.UserId);
            entity.HasOne<AccessGroup>().WithMany(item => item.Members)
                .HasForeignKey(item => item.GroupId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<UserAccount>().WithMany().HasForeignKey(item => item.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<AlertInstance>(entity =>
        {
            entity.ToTable("alert_instances");
            entity.HasKey(item => item.Id);
            entity.Property(item => item.Id).ValueGeneratedNever();
            entity.Property(item => item.Status).HasMaxLength(30).IsRequired();
            entity.Property(item => item.Summary).HasMaxLength(1000).IsRequired();
            entity.HasIndex(item => new { item.TenantId, item.Status, item.StartedAt });
            entity.HasIndex(item => new { item.RuleId, item.Status });
            entity.HasOne<Tenant>().WithMany().HasForeignKey(item => item.TenantId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<AlertRule>().WithMany().HasForeignKey(item => item.RuleId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<AlertSilence>(entity =>
        {
            entity.ToTable("alert_silences");
            entity.HasKey(item => item.Id);
            entity.Property(item => item.Id).ValueGeneratedNever();
            entity.Property(item => item.Reason).HasMaxLength(1000).IsRequired();
            entity.HasIndex(item => new { item.TenantId, item.StartsAt, item.EndsAt });
            entity.HasOne<Tenant>().WithMany().HasForeignKey(item => item.TenantId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<AlertRule>().WithMany().HasForeignKey(item => item.RuleId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<NotificationChannel>(entity =>
        {
            entity.ToTable("notification_channels");
            entity.HasKey(item => item.Id);
            entity.Property(item => item.Id).ValueGeneratedNever();
            entity.Property(item => item.Name).HasMaxLength(120).IsRequired();
            entity.Property(item => item.Type).HasMaxLength(30).IsRequired();
            entity.Property(item => item.ConfigJson).HasColumnType("jsonb").IsRequired();
            entity.HasIndex(item => new { item.TenantId, item.Name }).IsUnique();
            entity.HasOne<Tenant>().WithMany().HasForeignKey(item => item.TenantId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<NotificationDelivery>(entity =>
        {
            entity.ToTable("notification_deliveries");
            entity.HasKey(item => item.Id);
            entity.Property(item => item.Id).ValueGeneratedNever();
            entity.Property(item => item.Status).HasMaxLength(30).IsRequired();
            entity.Property(item => item.Error).HasMaxLength(1000);
            entity.Property(item => item.PayloadJson).HasColumnType("jsonb").IsRequired();
            entity.Property(item => item.GroupKey).HasMaxLength(200);
            entity.HasIndex(item => new { item.TenantId, item.AttemptedAt });
            entity.HasIndex(item => new { item.Status, item.NextAttemptAt });
            entity.HasIndex(item => new { item.GroupKey, item.ChannelId, item.Status });
            entity.HasOne<Tenant>().WithMany().HasForeignKey(item => item.TenantId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<AlertInstance>().WithMany().HasForeignKey(item => item.AlertInstanceId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<AuditLog>(entity =>
        {
            entity.ToTable("audit_logs");
            entity.HasKey(item => item.Id);
            entity.Property(item => item.Id).ValueGeneratedOnAdd();
            entity.Property(item => item.EventId).IsRequired();
            entity.HasIndex(item => item.EventId).IsUnique();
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
            entity.HasIndex(item => item.Status);
        });

        modelBuilder.Entity<StreamDefinition>(entity =>
        {
            entity.ToTable("stream_definitions");
            entity.HasKey(item => item.Id);
            entity.Property(item => item.Id).ValueGeneratedNever();
            entity.Property(item => item.Name).HasMaxLength(160).IsRequired();
            entity.Property(item => item.DisplayName).HasMaxLength(200).IsRequired();
            entity.Property(item => item.Description).HasMaxLength(2000);
            entity.Property(item => item.Signal).HasMaxLength(20);
            entity.HasIndex(item => new { item.TenantId, item.Name }).IsUnique();
            entity.HasOne<Tenant>().WithMany().HasForeignKey(item => item.TenantId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<SavedSearch>(entity =>
        {
            entity.ToTable("saved_searches");
            entity.HasKey(item => item.Id);
            entity.Property(item => item.Id).ValueGeneratedNever();
            entity.Property(item => item.Name).HasMaxLength(120).IsRequired();
            entity.Property(item => item.Signal).HasMaxLength(20).IsRequired();
            entity.Property(item => item.Visibility).HasMaxLength(20).IsRequired();
            entity.Property(item => item.DefinitionJson).HasColumnType("jsonb").IsRequired();
            entity.HasIndex(item => new { item.TenantId, item.Signal, item.Name });
            entity.HasIndex(item => new { item.CreatedByUserId, item.Visibility });
            entity.HasOne<Tenant>().WithMany().HasForeignKey(item => item.TenantId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<QueryExecutionHistory>(entity =>
        {
            entity.ToTable("query_execution_history");
            entity.HasKey(item => item.Id);
            entity.Property(item => item.Id).ValueGeneratedNever();
            entity.Property(item => item.SqlText).HasColumnType("text").IsRequired();
            entity.Property(item => item.Outcome).HasMaxLength(20).IsRequired();
            entity.Property(item => item.ErrorMessage).HasMaxLength(2000);
            entity.HasIndex(item => new { item.TenantId, item.UserId, item.ExecutedAt });
            entity.HasOne<Tenant>().WithMany().HasForeignKey(item => item.TenantId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<UserAccount>().WithMany().HasForeignKey(item => item.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });
    }
}
