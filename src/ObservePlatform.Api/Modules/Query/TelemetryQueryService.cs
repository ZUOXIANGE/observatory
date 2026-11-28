using Microsoft.EntityFrameworkCore;
using ObservePlatform.Api.Contracts;
using ObservePlatform.Api.Infrastructure.Persistence;
using ObservePlatform.Api.Infrastructure.Persistence.Entities;
using ObservePlatform.Api.Modules.Audit;
using ObservePlatform.Api.Modules.Identity;
using ObservePlatform.Api.Modules.Tenancy;

namespace ObservePlatform.Api.Modules.Query;

public sealed class TelemetryQueryService(
    TenantAccessService tenantAccess,
    TelemetryTemplateCatalog templates,
    ITelemetryQueryDriver driver,
    SqlGuard sqlGuard,
    AuditBuffer audit,
    PlatformDbContext db,
    TimeProvider clock,
    ILogger<TelemetryQueryService> logger)
{
    private static readonly HashSet<string> TenantQueryTables =
        new(StringComparer.OrdinalIgnoreCase)
        {
            "opentelemetry_logs",
            "opentelemetry_traces",
        };

    private static readonly HashSet<string> TenantQueryTablePrefixes =
        new(StringComparer.OrdinalIgnoreCase)
        {
            "opentelemetry_",
            "http_",
        };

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

        var result = await driver.ExecuteAsync(
            tenant.Value!.Tenant.StorageDatabase,
            rendered.Value.TemplateId,
            rendered.Value.Sql,
            rendered.Value.Parameters,
            NormalizeLimit(request.Limit, 100, 2000),
            cancellationToken);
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

        var validation = sqlGuard.Validate(
            request.Sql,
            TenantQueryTables,
            TenantQueryTablePrefixes);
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
        var result = await driver.ExecuteAsync(
            tenant.Value!.Tenant.StorageDatabase,
            "tenant.query.sql",
            executableSql,
            new Dictionary<string, object?>(),
            rowLimit,
            cancellationToken);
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

        var tables = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "opentelemetry_logs",
            "opentelemetry_traces",
        };
        var validation = sqlGuard.Validate(request.Sql, tables, TenantQueryTablePrefixes);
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
        var result = await driver.ExecuteAsync(
            tenant.Value!.Tenant.StorageDatabase,
            "admin.query",
            executableSql,
            new Dictionary<string, object?>(),
            rowLimit,
            cancellationToken);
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

