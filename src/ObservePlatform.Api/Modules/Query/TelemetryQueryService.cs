using ObservePlatform.Api.Contracts;
using ObservePlatform.Api.Modules.Audit;
using ObservePlatform.Api.Modules.Identity;
using ObservePlatform.Api.Modules.Tenancy;

namespace ObservePlatform.Api.Modules.Query;

public sealed class TelemetryQueryService(
    TenantAccessService tenantAccess,
    TelemetryTemplateCatalog templates,
    ITelemetryQueryDriver driver,
    SqlGuard sqlGuard,
    AuditBuffer audit)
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
        var validation = sqlGuard.Validate(request.Sql, tables);
        if (!validation.IsAllowed)
        {
            audit.Record(user.UserId, request.TenantId, "admin.query.sql", "telemetry", "rejected",
                request.Sql[..Math.Min(request.Sql.Length, 200)]);
            return OperationResult<TelemetryQueryResult>.Failure(
                BusinessCodes.QueryRejected,
                validation.Reason);
        }

        var result = await driver.ExecuteAsync(
            tenant.Value!.Tenant.StorageDatabase,
            "admin.query",
            request.Sql,
            new Dictionary<string, object?>(),
            NormalizeLimit(request.Limit, 100, 500),
            cancellationToken);
        audit.Record(user.UserId, request.TenantId, "admin.query.sql", "telemetry",
            result.IsSuccess ? "allowed" : "rejected", request.Sql[..Math.Min(request.Sql.Length, 200)]);
        return result;
    }

    private static int NormalizeLimit(int requested, int defaultValue, int maximum) =>
        requested <= 0 ? defaultValue : Math.Min(requested, maximum);
}

