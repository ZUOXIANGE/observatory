using Microsoft.EntityFrameworkCore;
using ObservePlatform.Api.Infrastructure.Persistence.Entities;
using ObservePlatform.Api.Modules.Identity;

namespace ObservePlatform.Api.Infrastructure.Persistence;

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

        if (!configuration.GetValue<bool>("Seed:Enabled"))
        {
            return;
        }

        if (await db.Users.AnyAsync(cancellationToken))
        {
            return;
        }

        var password = configuration["Seed:AdminPassword"];
        if (string.IsNullOrWhiteSpace(password) || password.Length < 12)
        {
            throw new InvalidOperationException(
                "Seed:AdminPassword must contain at least 12 characters when seeding is enabled.");
        }

        var now = DateTimeOffset.UtcNow;
        var demoCommerceId = Guid.Parse("10000000-0000-0000-0000-000000000001");
        var platformId = Guid.Parse("10000000-0000-0000-0000-000000000002");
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
            Id = demoCommerceId,
            Name = "Demo Commerce",
            Slug = "demo-commerce",
            StorageDatabase = "t_demo_commerce",
            TraceSamplePercent = 15,
            CreatedAt = now,
        };
        var platformTenant = new Tenant
        {
            Id = platformId,
            Name = "Platform",
            Slug = "platform",
            StorageDatabase = "t_platform",
            TraceSamplePercent = 100,
            CreatedAt = now,
        };

        db.Users.Add(admin);
        db.Tenants.AddRange(demoTenant, platformTenant);
        db.Dashboards.Add(new Infrastructure.Persistence.Entities.Dashboard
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
        db.AlertRules.Add(new Infrastructure.Persistence.Entities.AlertRule
        {
            Id = Guid.NewGuid(),
            TenantId = demoTenant.Id,
            Name = "Checkout error logs",
            QueryTemplateId = "logs.search",
            VariablesJson = """{"service":"checkout","severity":"error"}""",
            Severity = "critical",
            PeriodSeconds = 60,
            Enabled = true,
            CreatedAt = now,
        });

        await db.SaveChangesAsync(cancellationToken);
    }
}
