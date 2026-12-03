using Microsoft.EntityFrameworkCore;
using Observatory.Api.Infrastructure.Persistence.Entities;
using Observatory.Api.Modules.Identity;
using Observatory.Api.Modules.Ingestion;

namespace Observatory.Api.Infrastructure.Persistence;

public static class DatabaseBootstrap
{
    public static async Task InitializeAsync(
        IServiceProvider services,
        IConfiguration configuration,
        IHostEnvironment environment,
        CancellationToken cancellationToken = default)
    {
        if (environment.IsEnvironment("Testing"))
        {
            return;
        }

        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        await db.Database.MigrateAsync(cancellationToken);
        await NormalizeAlertRuleDefaultsAsync(db, cancellationToken);

        if (configuration.GetValue<bool>("Seed:Enabled") &&
            !await db.Users.AnyAsync(cancellationToken))
        {
            var password = configuration["Seed:AdminPassword"];
            if (string.IsNullOrWhiteSpace(password) || password.Length < 12)
            {
                throw new InvalidOperationException(
                    "Seed:AdminPassword must contain at least 12 characters when seeding is enabled.");
            }

            var now = DateTimeOffset.UtcNow;
            var admin = new UserAccount
            {
                Id = Guid.NewGuid(),
                UserName = "admin",
                NormalizedUserName = "ADMIN",
                PasswordHash = scope.ServiceProvider
                    .GetRequiredService<IPasswordHasher>()
                    .Hash(password),
                IsPlatformAdmin = true,
                CreatedAt = now,
            };
            var demoTenant = new Tenant
            {
                Name = "Demo Commerce",
                Slug = "demo-commerce",
                StorageDatabase = "t_demo_commerce",
                TraceSamplePercent = 15,
                ProvisioningStatus = "ready",
                CreatedAt = now,
            };
            var platformTenant = new Tenant
            {
                Name = "Platform",
                Slug = "platform",
                StorageDatabase = "t_platform",
                TraceSamplePercent = 100,
                ProvisioningStatus = "ready",
                CreatedAt = now,
            };

            await using var transaction =
                await db.Database.BeginTransactionAsync(cancellationToken);

            db.Users.Add(admin);
            db.Tenants.Add(platformTenant);
            await db.SaveChangesAsync(cancellationToken);
            db.Tenants.Add(demoTenant);
            await db.SaveChangesAsync(cancellationToken);

            db.Dashboards.Add(new Dashboard
            {
                Id = Guid.NewGuid(),
                TenantId = demoTenant.Id,
                Name = "Tenant overview",
                DefinitionJson = """
                    {"apiVersion":"perses.dev/v1alpha1","kind":"Dashboard","metadata":{"name":"tenant-overview"},"spec":{"panels":[]}}
                    """,
                Version = 1,
                CreatedAt = now,
                UpdatedAt = now,
            });
            db.AlertRules.Add(new AlertRule
            {
                Id = Guid.NewGuid(),
                TenantId = demoTenant.Id,
                Name = "Checkout error logs",
                QueryTemplateId = "logs.search",
                VariablesJson = """{"service":"checkout","severity":"error"}""",
                Severity = "critical",
                PeriodSeconds = 60,
                Comparison = "gt",
                Threshold = 0,
                ForSeconds = 0,
                RepeatIntervalSeconds = 300,
                NotifyOnResolve = true,
                State = "ok",
                NotificationChannelsJson = "[]",
                LabelsJson = "{}",
                Enabled = true,
                CreatedAt = now,
            });

            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }

        await EnsureCollectorConfigAsync(scope, cancellationToken);
    }

    private static async Task NormalizeAlertRuleDefaultsAsync(
        PlatformDbContext db,
        CancellationToken cancellationToken)
    {
        await db.Database.ExecuteSqlRawAsync(
            """
            UPDATE alert_rules
            SET "State" = CASE
                    WHEN "State" IS NULL OR "State" = '' THEN 'ok'
                    ELSE "State"
                END,
                "Comparison" = CASE
                    WHEN "Comparison" IS NULL OR "Comparison" = '' THEN 'gt'
                    ELSE "Comparison"
                END,
                "RepeatIntervalSeconds" = CASE
                    WHEN "RepeatIntervalSeconds" < 60
                         OR "RepeatIntervalSeconds" > 86400
                    THEN 300
                    ELSE "RepeatIntervalSeconds"
                END,
                "NotificationChannelsJson" = CASE
                    WHEN "NotificationChannelsJson" IS NULL
                         OR jsonb_typeof("NotificationChannelsJson") <> 'array'
                    THEN '[]'::jsonb
                    ELSE "NotificationChannelsJson"
                END,
                "LabelsJson" = CASE
                    WHEN "LabelsJson" IS NULL
                         OR jsonb_typeof("LabelsJson") <> 'object'
                    THEN '{{}}'::jsonb
                    ELSE "LabelsJson"
                END
            WHERE "State" IS NULL
               OR "State" = ''
               OR "Comparison" IS NULL
               OR "Comparison" = ''
               OR "RepeatIntervalSeconds" < 60
               OR "RepeatIntervalSeconds" > 86400
               OR "NotificationChannelsJson" IS NULL
               OR jsonb_typeof("NotificationChannelsJson") <> 'array'
               OR "LabelsJson" IS NULL
               OR jsonb_typeof("LabelsJson") <> 'object';
            """,
            cancellationToken);
    }

    private static async Task EnsureCollectorConfigAsync(
        AsyncServiceScope scope,
        CancellationToken cancellationToken)
    {
        var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        if (await db.IngestionConfigVersions.AnyAsync(
                item => item.Status == "active",
                cancellationToken))
        {
            return;
        }

        var admin = await db.Users
            .Where(item => item.IsPlatformAdmin && item.IsActive)
            .OrderBy(item => item.CreatedAt)
            .FirstOrDefaultAsync(cancellationToken);
        if (admin is null)
        {
            return;
        }

        var versions = scope.ServiceProvider
            .GetRequiredService<CollectorConfigVersionService>();
        await versions.PublishCurrentAsync(admin.Id, cancellationToken);
    }
}
