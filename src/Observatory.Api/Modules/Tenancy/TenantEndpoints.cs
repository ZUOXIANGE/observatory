using System.Security.Claims;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Observatory.Api.Contracts;
using Observatory.Api.Infrastructure.Endpoints;
using Observatory.Api.Infrastructure.Observability;
using Observatory.Api.Infrastructure.Persistence;
using Observatory.Api.Infrastructure.Persistence.Entities;
using Observatory.Api.Modules.Audit;
using Observatory.Api.Modules.Identity;
using Observatory.Api.Modules.Ingestion;

namespace Observatory.Api.Modules.Tenancy;

public sealed record TenantSummary(
    Guid Id,
    string Name,
    string Slug,
    bool IsActive,
    int TraceSamplePercent,
    string ProvisioningStatus,
    string? ProvisioningError,
    int QueryRequestsPerSecond,
    int MaxConcurrentQueries,
    int IngestRowsPerSecondLimit,
    long DailyIngestRowsLimit,
    long StorageBytesLimit,
    long MetricSeriesLimit,
    bool QuotaEnforcementEnabled,
    string QuotaStatus,
    string? QuotaMessage,
    DateTimeOffset? UsageUpdatedAt,
    double ObservedIngestRowsPerSecond,
    long ObservedDailyIngestRows,
    long ObservedStorageBytes,
    long ObservedMetricSeries);

public sealed record CreateTenantRequest(string Name, string Slug);

public sealed record UpdateTenantQuotaRequest(
    int QueryRequestsPerSecond,
    int MaxConcurrentQueries,
    int IngestRowsPerSecondLimit,
    long DailyIngestRowsLimit,
    long StorageBytesLimit,
    long MetricSeriesLimit,
    bool QuotaEnforcementEnabled);

public sealed record IngestCheckStep(string Step, bool Passed, string Message);

public sealed record IngestCheckResponse(
    Guid TenantId,
    IReadOnlyList<IngestCheckStep> Steps);

public sealed partial class TenantEndpoints : IEndpoint
{
    public static void MapEndpoint(IEndpointRouteBuilder app) =>
        MapTenantEndpoints(app.MapGroup("/api/v1/tenants"));

    private static RouteGroupBuilder MapTenantEndpoints(RouteGroupBuilder group)
    {
        group.MapGet("/", ListAsync).RequireAuthorization();
        group.MapPost("/", CreateAsync).RequireAuthorization();
        group.MapPost("/{tenantId:guid}/provision", ProvisionAsync).RequireAuthorization();
        group.MapPatch("/{tenantId:guid}/quota", UpdateQuotaAsync).RequireAuthorization();
        group.MapPost("/{tenantId:guid}/usage/refresh", RefreshUsageAsync).RequireAuthorization();
        group.MapGet("/{tenantId:guid}/ingest-check", IngestCheckAsync).RequireAuthorization();
        return group;
    }

    private static async Task<IResult> ListAsync(
        ClaimsPrincipal principal,
        CurrentUserService currentUsers,
        PlatformDbContext db,
        CancellationToken cancellationToken)
    {
        var user = await currentUsers.ResolveAsync(principal, cancellationToken);
        if (user is null)
        {
            return Results.Ok(new ApiEnvelope<object>(
                BusinessCodes.Unauthorized,
                "会话已失效。",
                null));
        }

        var query = db.Tenants.AsNoTracking().Where(item => item.IsActive);
        if (!user.IsPlatformAdmin)
        {
            var tenantIds = user.TenantIds.ToArray();
            query = query.Where(item => tenantIds.Contains(item.Id));
        }

        var tenants = await query
            .OrderBy(item => item.Name)
            .Select(item => new TenantSummary(
                item.Id,
                item.Name,
                item.Slug,
                item.IsActive,
                item.TraceSamplePercent,
                item.ProvisioningStatus,
                item.ProvisioningError,
                item.QueryRequestsPerSecond,
                item.MaxConcurrentQueries,
                item.IngestRowsPerSecondLimit,
                item.DailyIngestRowsLimit,
                item.StorageBytesLimit,
                item.MetricSeriesLimit,
                item.QuotaEnforcementEnabled,
                item.QuotaStatus,
                item.QuotaMessage,
                item.UsageUpdatedAt,
                item.ObservedIngestRowsPerSecond,
                item.ObservedDailyIngestRows,
                item.ObservedStorageBytes,
                item.ObservedMetricSeries))
            .ToListAsync(cancellationToken);

        return Results.Ok(new ApiEnvelope<IReadOnlyList<TenantSummary>>(
            BusinessCodes.Ok,
            "ok",
            tenants));
    }

    private static async Task<IResult> CreateAsync(
        CreateTenantRequest request,
        ClaimsPrincipal principal,
        CurrentUserService currentUsers,
        PlatformDbContext db,
        ITelemetryDataPlaneProvisioner provisioner,
        CollectorConfigVersionService configVersions,
        AuditBuffer audit,
        PlatformMetrics metrics,
        TimeProvider clock,
        CancellationToken cancellationToken)
    {
        var user = await currentUsers.ResolveAsync(principal, cancellationToken);
        if (user is null)
        {
            return Results.Ok(new ApiEnvelope<object>(
                BusinessCodes.Unauthorized,
                "会话已失效。",
                null));
        }

        if (!user.IsPlatformAdmin)
        {
            return Results.Ok(new ApiEnvelope<object>(
                BusinessCodes.Forbidden,
                "只有平台管理员可以创建租户。",
                null));
        }

        var name = request.Name.Trim();
        var slug = request.Slug.Trim().ToLowerInvariant();
        if (name.Length is < 2 or > 200 || !SlugPattern().IsMatch(slug))
        {
            return Results.Ok(new ApiEnvelope<object>(
                BusinessCodes.InvalidRequest,
                "租户名称或标识格式不正确。",
                null));
        }

        if (await db.Tenants.AnyAsync(item => item.Slug == slug, cancellationToken))
        {
            return Results.Ok(new ApiEnvelope<object>(
                BusinessCodes.Conflict,
                "租户标识已存在。",
                null));
        }

        var id = Guid.NewGuid();
        var tenant = new Tenant
        {
            Id = id,
            Name = name,
            Slug = slug,
            StorageDatabase = $"t_{id:N}"[..14],
            IsActive = true,
            ProvisioningStatus = "provisioning",
            CreatedAt = clock.GetUtcNow(),
        };
        db.Tenants.Add(tenant);
        await db.SaveChangesAsync(cancellationToken);

        return await ProvisionAndPublishAsync(
            tenant,
            user.UserId,
            db,
            provisioner,
            configVersions,
            audit,
            metrics,
            cancellationToken);
    }

    private static async Task<IResult> ProvisionAsync(
        Guid tenantId,
        ClaimsPrincipal principal,
        CurrentUserService currentUsers,
        PlatformDbContext db,
        ITelemetryDataPlaneProvisioner provisioner,
        CollectorConfigVersionService configVersions,
        AuditBuffer audit,
        PlatformMetrics metrics,
        CancellationToken cancellationToken)
    {
        var user = await currentUsers.ResolveAsync(principal, cancellationToken);
        if (user is null)
        {
            return Results.Ok(new ApiEnvelope<object>(
                BusinessCodes.Unauthorized,
                "会话已失效。",
                null));
        }
        if (!user.IsPlatformAdmin)
        {
            return Results.Ok(new ApiEnvelope<object>(
                BusinessCodes.Forbidden,
                "只有平台管理员可以重新执行租户开通。",
                null));
        }

        var tenant = await db.Tenants.SingleOrDefaultAsync(
            item => item.Id == tenantId,
            cancellationToken);
        if (tenant is null)
        {
            return Results.Ok(new ApiEnvelope<object>(
                BusinessCodes.NotFound,
                "租户不存在。",
                null));
        }
        tenant.ProvisioningStatus = "provisioning";
        tenant.ProvisioningError = null;
        await db.SaveChangesAsync(cancellationToken);

        return await ProvisionAndPublishAsync(
            tenant,
            user.UserId,
            db,
            provisioner,
            configVersions,
            audit,
            metrics,
            cancellationToken);
    }

    private static async Task<IResult> IngestCheckAsync(
        Guid tenantId,
        ClaimsPrincipal principal,
        CurrentUserService currentUsers,
        TenantAccessService tenantAccess,
        ITelemetryDataPlaneProvisioner provisioner,
        CollectorConfigVersionService configVersions,
        CancellationToken cancellationToken)
    {
        var user = await currentUsers.ResolveAsync(principal, cancellationToken);
        if (user is null)
        {
            return Results.Ok(new ApiEnvelope<object>(
                BusinessCodes.Unauthorized,
                "会话已失效。",
                null));
        }

        var access = await tenantAccess.ResolveAsync(user, tenantId, cancellationToken);
        if (!access.IsSuccess)
        {
            return Results.Ok(new ApiEnvelope<object>(
                access.Code,
                access.Message,
                null));
        }

        var steps = new List<IngestCheckStep>
        {
            new(
                "tenant",
                access.Value!.Tenant.IsActive,
                access.Value.Tenant.IsActive
                    ? "tenant_id 已登记且租户处于启用状态。"
                    : "租户已停用。"),
            new(
                "quota",
                !access.Value.Tenant.QuotaEnforcementEnabled ||
                access.Value.Tenant.QuotaStatus != "exceeded",
                !access.Value.Tenant.QuotaEnforcementEnabled
                    ? "配额治理已关闭。"
                    : access.Value.Tenant.QuotaStatus == "exceeded"
                        ? access.Value.Tenant.QuotaMessage ?? "租户已超过写入配额，当前路由到隔离队列。"
                        : "租户写入配额正常。"),
        };
        var dataPlane = await provisioner.CheckAsync(
            access.Value.Tenant.StorageDatabase,
            cancellationToken);
        if (dataPlane.Value is not null)
        {
            steps.AddRange(dataPlane.Value.Steps.Select(item =>
                new IngestCheckStep(item.Step, item.Passed, item.Message)));
        }
        else
        {
            steps.Add(new IngestCheckStep(
                "storage",
                false,
                dataPlane.Message));
        }

        var activeConfig = await configVersions.GetActiveContentAsync(cancellationToken);
        var collectorRouted = activeConfig is not null &&
                              activeConfig.Value.Content.Contains(
                                  tenantId.ToString(),
                                  StringComparison.Ordinal);
        steps.Add(new IngestCheckStep(
            "collector_config",
            collectorRouted,
            collectorRouted
                ? "当前 Collector 配置已包含该租户。"
                : "当前 Collector 配置尚未包含该租户。"));

        return Results.Ok(new ApiEnvelope<IngestCheckResponse>(
            BusinessCodes.Ok,
            "ok",
            new IngestCheckResponse(tenantId, steps)));
    }

    private static async Task<IResult> UpdateQuotaAsync(
        Guid tenantId,
        UpdateTenantQuotaRequest request,
        ClaimsPrincipal principal,
        CurrentUserService currentUsers,
        PlatformDbContext db,
        CollectorConfigVersionService configVersions,
        AuditBuffer audit,
        CancellationToken cancellationToken)
    {
        var user = await currentUsers.ResolveAsync(principal, cancellationToken);
        if (user is null)
        {
            return Results.Ok(new ApiEnvelope<object>(
                BusinessCodes.Unauthorized,
                "会话已失效。",
                null));
        }
        if (!user.IsPlatformAdmin)
        {
            return Results.Ok(new ApiEnvelope<object>(
                BusinessCodes.Forbidden,
                "只有平台管理员可以修改租户配额。",
                null));
        }

        if (request.QueryRequestsPerSecond is < 1 or > 10_000 ||
            request.MaxConcurrentQueries is < 1 or > 256 ||
            request.IngestRowsPerSecondLimit is < 1 or > 1_000_000_000 ||
            request.DailyIngestRowsLimit is < 1 or > 1_000_000_000_000_000 ||
            request.StorageBytesLimit is < 1024 * 1024 or > 1_000_000_000_000_000 ||
            request.MetricSeriesLimit is < 1 or > 1_000_000_000_000)
        {
            return Results.Ok(new ApiEnvelope<object>(
                BusinessCodes.InvalidRequest,
                "配额值超出允许范围。",
                null));
        }

        var tenant = await db.Tenants.SingleOrDefaultAsync(
            item => item.Id == tenantId,
            cancellationToken);
        if (tenant is null)
        {
            return Results.Ok(new ApiEnvelope<object>(
                BusinessCodes.NotFound,
                "租户不存在。",
                null));
        }

        tenant.QueryRequestsPerSecond = request.QueryRequestsPerSecond;
        tenant.MaxConcurrentQueries = request.MaxConcurrentQueries;
        tenant.IngestRowsPerSecondLimit = request.IngestRowsPerSecondLimit;
        tenant.DailyIngestRowsLimit = request.DailyIngestRowsLimit;
        tenant.StorageBytesLimit = request.StorageBytesLimit;
        tenant.MetricSeriesLimit = request.MetricSeriesLimit;
        tenant.QuotaEnforcementEnabled = request.QuotaEnforcementEnabled;
        var evaluation = TenantQuotaEvaluator.Evaluate(
            tenant,
            new TenantUsageSnapshot(
                tenant.ObservedIngestRowsPerSecond,
                tenant.ObservedDailyIngestRows,
                tenant.ObservedStorageBytes,
                tenant.ObservedMetricSeries,
                true));
        tenant.QuotaStatus = evaluation.Status;
        tenant.QuotaMessage = evaluation.Message;
        await db.SaveChangesAsync(cancellationToken);
        audit.Record(
            user.UserId,
            tenant.Id,
            "tenant.quota.update",
            "tenant",
            "allowed",
            $"qps={tenant.QueryRequestsPerSecond};concurrency={tenant.MaxConcurrentQueries};status={tenant.QuotaStatus}");

        var published = await configVersions.PublishCurrentAsync(
            user.UserId,
            cancellationToken);
        return Results.Ok(new ApiEnvelope<TenantSummary>(
            published.IsSuccess ? BusinessCodes.Ok : published.Code,
            published.IsSuccess
                ? "ok"
                : $"配额已保存，但 Collector 配置发布失败：{published.Message}",
            ToSummary(tenant)));
    }

    private static async Task<IResult> RefreshUsageAsync(
        Guid tenantId,
        ClaimsPrincipal principal,
        CurrentUserService currentUsers,
        TenantQuotaService quotaService,
        CancellationToken cancellationToken)
    {
        var user = await currentUsers.ResolveAsync(principal, cancellationToken);
        if (user is null)
        {
            return Results.Ok(new ApiEnvelope<object>(
                BusinessCodes.Unauthorized,
                "会话已失效。",
                null));
        }
        if (!user.IsPlatformAdmin)
        {
            return Results.Ok(new ApiEnvelope<object>(
                BusinessCodes.Forbidden,
                "只有平台管理员可以刷新租户用量。",
                null));
        }

        var result = await quotaService.RefreshAsync(
            tenantId,
            user.UserId,
            publishCollectorConfig: true,
            cancellationToken);
        return Results.Ok(result.Value is null
            ? new ApiEnvelope<object>(result.Code, result.Message, null)
            : new ApiEnvelope<TenantSummary>(
                result.Code,
                result.Message,
                ToSummary(result.Value)));
    }

    private static async Task<IResult> ProvisionAndPublishAsync(
        Tenant tenant,
        Guid actorUserId,
        PlatformDbContext db,
        ITelemetryDataPlaneProvisioner provisioner,
        CollectorConfigVersionService configVersions,
        AuditBuffer audit,
        PlatformMetrics metrics,
        CancellationToken cancellationToken)
    {
        using var activity = PlatformActivitySource.Start(
            "tenant.provision",
            "tenant.provision",
            tenant.Id.ToString());
        activity?.SetTag("tenant.database", tenant.StorageDatabase);
        var provisioned = await provisioner.ProvisionAsync(
            tenant.StorageDatabase,
            cancellationToken);
        if (!provisioned.IsSuccess)
        {
            PlatformActivitySource.Complete(activity, "failed");
            tenant.ProvisioningStatus = "failed";
            tenant.ProvisioningError = provisioned.Message.Length > 2000
                ? provisioned.Message[..2000]
                : provisioned.Message;
            await db.SaveChangesAsync(cancellationToken);
            audit.Record(
                actorUserId,
                tenant.Id,
                "tenant.provision",
                "tenant",
                "failed",
                tenant.ProvisioningError);
            metrics.TenantProvisioned("failed");
            return Results.Ok(new ApiEnvelope<TenantSummary>(
                provisioned.Code,
                provisioned.Message,
                ToSummary(tenant)));
        }

        tenant.ProvisioningStatus = "ready";
        tenant.ProvisioningError = null;
        await db.SaveChangesAsync(cancellationToken);

        var published = await configVersions.PublishCurrentAsync(
            actorUserId,
            cancellationToken);
        PlatformActivitySource.Complete(
            activity,
            published.IsSuccess ? "succeeded" : "partially_succeeded");
        audit.Record(
            actorUserId,
            tenant.Id,
            "tenant.provision",
            "tenant",
            "allowed",
            tenant.StorageDatabase);
        metrics.TenantProvisioned("ready");
        return published.IsSuccess
            ? Results.Ok(new ApiEnvelope<TenantSummary>(
                BusinessCodes.Ok,
                "ok",
                ToSummary(tenant)))
            : Results.Ok(new ApiEnvelope<TenantSummary>(
                published.Code,
                $"租户数据面已就绪，但 Collector 配置发布失败：{published.Message}",
                ToSummary(tenant)));
    }

    private static TenantSummary ToSummary(Tenant tenant) =>
        new(
            tenant.Id,
            tenant.Name,
            tenant.Slug,
            tenant.IsActive,
            tenant.TraceSamplePercent,
            tenant.ProvisioningStatus,
            tenant.ProvisioningError,
            tenant.QueryRequestsPerSecond,
            tenant.MaxConcurrentQueries,
            tenant.IngestRowsPerSecondLimit,
            tenant.DailyIngestRowsLimit,
            tenant.StorageBytesLimit,
            tenant.MetricSeriesLimit,
            tenant.QuotaEnforcementEnabled,
            tenant.QuotaStatus,
            tenant.QuotaMessage,
            tenant.UsageUpdatedAt,
            tenant.ObservedIngestRowsPerSecond,
            tenant.ObservedDailyIngestRows,
            tenant.ObservedStorageBytes,
            tenant.ObservedMetricSeries);

    [GeneratedRegex("^[a-z][a-z0-9-]{1,39}$", RegexOptions.CultureInvariant)]
    private static partial Regex SlugPattern();
}
