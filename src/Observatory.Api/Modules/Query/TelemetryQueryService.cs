using Microsoft.EntityFrameworkCore;
using Observatory.Api.Contracts;
using Observatory.Api.Infrastructure.DependencyInjection;
using Observatory.Api.Infrastructure.Observability;
using Observatory.Api.Infrastructure.Persistence;
using Observatory.Api.Infrastructure.Persistence.Entities;
using Observatory.Api.Modules.Audit;
using Observatory.Api.Modules.Identity;
using Observatory.Api.Modules.Tenancy;

namespace Observatory.Api.Modules.Query;

[RegisterScoped]
public sealed class TelemetryQueryService(
    TenantAccessService tenantAccess,
    TelemetryTemplateCatalog templates,
    TenantTableCatalogCache tableCatalog,
    ITelemetryQueryDriver driver,
    SqlGuard sqlGuard,
    TenantQueryGate queryGate,
    AuditBuffer audit,
    PlatformMetrics metrics,
    PlatformDbContext db,
    TimeProvider clock,
    ILogger<TelemetryQueryService> logger)
{
    public async Task<OperationResult<TelemetryQueryResult>> ExecuteTemplateAsync(
        AuthenticatedUser user,
        TelemetryQueryRequest request,
        CancellationToken cancellationToken)
    {
        var tenant = await tenantAccess.ResolveAsync(user, request.TenantId, cancellationToken);
        if (!tenant.IsSuccess)
        {
            audit.Record(user.UserId, request.TenantId, "query.template", "telemetry", "denied",
                request.TemplateId);
            return OperationResult<TelemetryQueryResult>.Failure(tenant.Code, tenant.Message);
        }

        var rendered = templates.Render(
            request.TemplateId,
            request.Variables,
            request.TimeRange,
            request.Limit);
        if (!rendered.IsSuccess)
        {
            audit.Record(user.UserId, request.TenantId, "query.template", "telemetry", "rejected",
                request.TemplateId);
            return OperationResult<TelemetryQueryResult>.Failure(rendered.Code, rendered.Message);
        }

        var validation = sqlGuard.Validate(
            rendered.Value!.Sql,
            rendered.Value.AllowedTables);
        if (!validation.IsAllowed)
        {
            audit.Record(user.UserId, request.TenantId, "query.template", "telemetry", "rejected",
                request.TemplateId);
            return OperationResult<TelemetryQueryResult>.Failure(
                BusinessCodes.QueryRejected,
                validation.Reason);
        }

        var queryDecision = await queryGate.TryAcquireAsync(
            tenant.Value!.Tenant.Id,
            tenant.Value.Tenant.MaxConcurrentQueries,
            tenant.Value.Tenant.QueryRequestsPerSecond);
        if (queryDecision.Lease is null)
        {
            metrics.QueryCompleted("template", "rate_limited", 0);
            return OperationResult<TelemetryQueryResult>.Failure(
                BusinessCodes.RateLimited,
                queryDecision.Message!);
        }
        using var lease = queryDecision.Lease;

        var started = clock.GetTimestamp();
        var result = await driver.ExecuteAsync(
            tenant.Value!.Tenant.StorageDatabase,
            rendered.Value.TemplateId,
            rendered.Value.Sql,
            rendered.Value.Parameters,
            NormalizeLimit(request.Limit, 100, 2000),
            cancellationToken);
        metrics.QueryCompleted(
            "template",
            result.IsSuccess ? "succeeded" : "failed",
            clock.GetElapsedTime(started).TotalMilliseconds);
        audit.Record(user.UserId, request.TenantId, "query.template", "telemetry",
            result.IsSuccess ? "allowed" : "rejected", request.TemplateId);
        return result;
    }

    public async Task<OperationResult<TelemetryQueryResult>> ExecuteTenantSqlAsync(
        AuthenticatedUser user,
        TenantSqlRequest request,
        CancellationToken cancellationToken)
    {
        var started = clock.GetTimestamp();
        var tenant = await tenantAccess.ResolveAsync(user, request.TenantId, cancellationToken);
        if (!tenant.IsSuccess)
        {
            audit.Record(user.UserId, request.TenantId, "query.sql", "telemetry", "denied",
                TruncateSql(request.Sql));
            return OperationResult<TelemetryQueryResult>.Failure(tenant.Code, tenant.Message);
        }

        var tables = await tableCatalog.GetTablesAsync(
            tenant.Value!.Tenant.StorageDatabase,
            cancellationToken);
        if (!tables.IsSuccess)
        {
            return OperationResult<TelemetryQueryResult>.Failure(
                tables.Code,
                tables.Message);
        }

        var validation = sqlGuard.Validate(
            request.Sql,
            tables.Value!,
            requireTimeConstraint: true);
        if (!validation.IsAllowed)
        {
            await RecordHistoryAsync(
                request,
                user,
                started,
                null,
                "rejected",
                validation.Reason,
                cancellationToken);
            audit.Record(user.UserId, request.TenantId, "query.sql", "telemetry", "rejected",
                TruncateSql(request.Sql));
            return OperationResult<TelemetryQueryResult>.Failure(
                BusinessCodes.QueryRejected,
                validation.Reason);
        }

        var rowLimit = NormalizeLimit(request.Limit, 100, 1000);
        var executableSql = validation.IsSelect
            ? SqlGuard.WrapWithRowLimit(request.Sql, rowLimit)
            : request.Sql;
        var queryDecision = await queryGate.TryAcquireAsync(
            tenant.Value!.Tenant.Id,
            tenant.Value.Tenant.MaxConcurrentQueries,
            tenant.Value.Tenant.QueryRequestsPerSecond);
        if (queryDecision.Lease is null)
        {
            metrics.QueryCompleted("tenant.sql", "rate_limited", 0);
            return OperationResult<TelemetryQueryResult>.Failure(
                BusinessCodes.RateLimited,
                queryDecision.Message!);
        }
        using var lease = queryDecision.Lease;

        var result = await driver.ExecuteAsync(
            tenant.Value!.Tenant.StorageDatabase,
            "tenant.query.sql",
            executableSql,
            new Dictionary<string, object?>(),
            rowLimit,
            cancellationToken);
        metrics.QueryCompleted(
            "tenant.sql",
            result.IsSuccess ? "succeeded" : "failed",
            clock.GetElapsedTime(started).TotalMilliseconds);
        await RecordHistoryAsync(
            request,
            user,
            started,
            result.Value,
            result.IsSuccess ? "succeeded" : "failed",
            result.IsSuccess ? null : result.Message,
            cancellationToken);
        audit.Record(user.UserId, request.TenantId, "query.sql", "telemetry",
            result.IsSuccess ? "allowed" : "rejected",
            TruncateSql(request.Sql));
        return result;
    }

    public async Task<OperationResult<TenantSqlValidation>> ValidateTenantSqlAsync(
        AuthenticatedUser user,
        TenantSqlRequest request,
        CancellationToken cancellationToken)
    {
        var tenant = await tenantAccess.ResolveAsync(user, request.TenantId, cancellationToken);
        if (!tenant.IsSuccess)
        {
            return OperationResult<TenantSqlValidation>.Failure(tenant.Code, tenant.Message);
        }

        var tables = await tableCatalog.GetTablesAsync(
            tenant.Value!.Tenant.StorageDatabase,
            cancellationToken);
        if (!tables.IsSuccess)
        {
            return OperationResult<TenantSqlValidation>.Failure(
                tables.Code,
                tables.Message);
        }

        var validation = sqlGuard.Validate(
            request.Sql,
            tables.Value!,
            requireTimeConstraint: true);
        return OperationResult<TenantSqlValidation>.Success(
            new TenantSqlValidation(
                validation.IsAllowed,
                validation.Reason,
                validation.IsSelect));
    }

    public async Task<OperationResult<TelemetryQueryResult>> ExecuteAdminSqlAsync(
        AuthenticatedUser user,
        AdminSqlRequest request,
        CancellationToken cancellationToken)
    {
        if (!user.IsPlatformAdmin)
        {
            return OperationResult<TelemetryQueryResult>.Failure(
                BusinessCodes.Forbidden,
                "只有平台管理员可以执行自由 SQL。");
        }

        var tenant = await tenantAccess.ResolveAsync(user, request.TenantId, cancellationToken);
        if (!tenant.IsSuccess)
        {
            return OperationResult<TelemetryQueryResult>.Failure(tenant.Code, tenant.Message);
        }

        var catalogTables = await tableCatalog.GetTablesAsync(
            tenant.Value!.Tenant.StorageDatabase,
            cancellationToken);
        if (!catalogTables.IsSuccess)
        {
            return OperationResult<TelemetryQueryResult>.Failure(
                catalogTables.Code,
                catalogTables.Message);
        }

        var validation = sqlGuard.Validate(
            request.Sql,
            catalogTables.Value!,
            requireTimeConstraint: true);
        if (!validation.IsAllowed)
        {
            audit.Record(user.UserId, request.TenantId, "admin.query.sql", "telemetry", "rejected",
                request.Sql[..Math.Min(request.Sql.Length, 200)]);
            return OperationResult<TelemetryQueryResult>.Failure(
                BusinessCodes.QueryRejected,
                validation.Reason);
        }

        var rowLimit = NormalizeLimit(request.Limit, 100, 500);
        var executableSql = validation.IsSelect
            ? SqlGuard.WrapWithRowLimit(request.Sql, rowLimit)
            : request.Sql;
        var started = clock.GetTimestamp();
        var queryDecision = await queryGate.TryAcquireAsync(
            tenant.Value!.Tenant.Id,
            tenant.Value.Tenant.MaxConcurrentQueries,
            tenant.Value.Tenant.QueryRequestsPerSecond);
        if (queryDecision.Lease is null)
        {
            metrics.QueryCompleted("admin.sql", "rate_limited", 0);
            return OperationResult<TelemetryQueryResult>.Failure(
                BusinessCodes.RateLimited,
                queryDecision.Message!);
        }
        using var lease = queryDecision.Lease;

        var result = await driver.ExecuteAsync(
            tenant.Value!.Tenant.StorageDatabase,
            "admin.query",
            executableSql,
            new Dictionary<string, object?>(),
            rowLimit,
            cancellationToken);
        metrics.QueryCompleted(
            "admin.sql",
            result.IsSuccess ? "succeeded" : "failed",
            clock.GetElapsedTime(started).TotalMilliseconds);
        audit.Record(user.UserId, request.TenantId, "admin.query.sql", "telemetry",
            result.IsSuccess ? "allowed" : "rejected", request.Sql[..Math.Min(request.Sql.Length, 200)]);
        return result;
    }

    private static int NormalizeLimit(int requested, int defaultValue, int maximum) =>
        requested <= 0 ? defaultValue : Math.Min(requested, maximum);

    private static string TruncateSql(string sql) =>
        sql[..Math.Min(sql.Length, 200)];

    private async Task RecordHistoryAsync(
        TenantSqlRequest request,
        AuthenticatedUser user,
        long started,
        TelemetryQueryResult? result,
        string outcome,
        string? error,
        CancellationToken cancellationToken)
    {
        try
        {
            db.QueryExecutionHistory.Add(new QueryExecutionHistory
            {
                Id = Guid.NewGuid(),
                TenantId = request.TenantId,
                UserId = user.UserId,
                SqlText = request.Sql,
                RowLimit = NormalizeLimit(request.Limit, 100, 1000),
                RowCount = result?.Rows.Count ?? 0,
                Truncated = result?.Truncated ?? false,
                DurationMs = Math.Max(
                    0,
                    clock.GetElapsedTime(started).TotalMilliseconds),
                Outcome = outcome,
                ErrorMessage = string.IsNullOrWhiteSpace(error)
                    ? null
                    : error[..Math.Min(error.Length, 2000)],
                ExecutedAt = clock.GetUtcNow(),
            });
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception)
        {
            logger.LogWarning(
                exception,
                "Failed to persist query history for tenant {TenantId}.",
                request.TenantId);
        }
    }
}

