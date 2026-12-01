using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Observatory.Api.Contracts;
using Observatory.Api.Infrastructure.Persistence;
using Observatory.Api.Infrastructure.Persistence.Entities;
using Observatory.Api.Modules.Identity;
using Observatory.Api.Modules.Query;
using Observatory.Api.Infrastructure.Endpoints;
using Observatory.Api.Modules.Tenancy;

namespace Observatory.Api.Modules.Alerting;

public sealed record CreateAlertRuleRequest(
    Guid TenantId,
    string Name,
    string QueryTemplateId,
    string VariablesJson,
    string Severity,
    int PeriodSeconds,
    string? QuerySql = null,
    string Comparison = "gt",
    double Threshold = 0,
    int ForSeconds = 0,
    string? NotificationChannelsJson = null,
    string? LabelsJson = null,
    int RepeatIntervalSeconds = 300,
    bool NotifyOnResolve = true,
    string NoDataPolicy = "notify");

public sealed record AlertRuleSummary(
    Guid Id,
    Guid TenantId,
    string Name,
    string QueryTemplateId,
    string VariablesJson,
    string Severity,
    int PeriodSeconds,
    bool Enabled,
    DateTimeOffset CreatedAt,
    string State,
    DateTimeOffset? StateChangedAt,
    DateTimeOffset? LastEvaluatedAt,
    double? LastValue,
    string? LastError,
    string? QuerySql,
    string Comparison,
    double Threshold,
    int ForSeconds,
    int RepeatIntervalSeconds,
    bool NotifyOnResolve,
    string NotificationChannelsJson,
    string LabelsJson,
    string NoDataPolicy);

public sealed class AlertRuleEndpoints : IEndpoint
{
    public static void MapEndpoint(IEndpointRouteBuilder app) =>
        MapAlertRuleEndpoints(app.MapGroup("/api/v1/alerts"));

    private static readonly HashSet<string> AllowedTemplates =
        new(StringComparer.Ordinal)
        {
            "custom.sql",
            "logs.search",
            "traces.search",
        };

    private static readonly HashSet<string> AllowedSeverities =
        new(StringComparer.OrdinalIgnoreCase) { "info", "warning", "critical" };

    private static readonly HashSet<string> AllowedComparisons =
        new(StringComparer.OrdinalIgnoreCase) { "gt", "gte", "lt", "lte", "eq", "neq" };

    private static readonly HashSet<string> NoDataPolicies =
        new(StringComparer.OrdinalIgnoreCase) { "ignore", "notify", "resolve" };

    private static RouteGroupBuilder MapAlertRuleEndpoints(RouteGroupBuilder group)
    {
        group.MapGet("/rules", ListAsync).RequireAuthorization();
        group.MapPost("/rules", CreateAsync).RequireAuthorization();
        group.MapPut("/rules/{ruleId:guid}", UpdateAsync).RequireAuthorization();
        group.MapPost("/rules/{ruleId:guid}/dry-run", DryRunSavedAsync).RequireAuthorization();
        group.MapPost("/rules/dry-run", DryRunAsync).RequireAuthorization();
        group.MapPatch("/rules/{ruleId:guid}/enabled", SetEnabledAsync).RequireAuthorization();
        group.MapDelete("/rules/{ruleId:guid}", DeleteAsync).RequireAuthorization();
        return group;
    }

    private static async Task<IResult> ListAsync(
        Guid? tenantId,
        ClaimsPrincipal principal,
        CurrentUserService currentUsers,
        TenantAccessService tenantAccess,
        PlatformDbContext db,
        CancellationToken cancellationToken)
    {
        var context = await ResolveContextAsync(
            principal,
            tenantId,
            currentUsers,
            tenantAccess,
            cancellationToken);
        if (context.Error is not null)
        {
            return context.Error;
        }

        var rules = await db.AlertRules
            .AsNoTracking()
            .Where(item => item.TenantId == context.Tenant!.Tenant.Id)
            .OrderBy(item => item.Name)
            .Select(item => new AlertRuleSummary(
                item.Id,
                item.TenantId,
                item.Name,
                item.QueryTemplateId,
                item.VariablesJson,
                item.Severity,
                item.PeriodSeconds,
                item.Enabled,
                item.CreatedAt,
                item.State,
                item.StateChangedAt,
                item.LastEvaluatedAt,
                item.LastValue,
                item.LastError,
                item.QuerySql,
                item.Comparison,
                item.Threshold,
                item.ForSeconds,
                item.RepeatIntervalSeconds,
                item.NotifyOnResolve,
                item.NotificationChannelsJson,
                item.LabelsJson,
                item.NoDataPolicy))
            .ToListAsync(cancellationToken);
        return Results.Ok(new ApiEnvelope<IReadOnlyList<AlertRuleSummary>>(
            BusinessCodes.Ok,
            "ok",
            rules));
    }

    private static async Task<IResult> CreateAsync(
        CreateAlertRuleRequest request,
        ClaimsPrincipal principal,
        CurrentUserService currentUsers,
        TenantAccessService tenantAccess,
        PlatformDbContext db,
        SqlGuard sqlGuard,
        TenantTableCatalogCache tableCatalog,
        CancellationToken cancellationToken)
    {
        var context = await ResolveContextAsync(
            principal,
            request.TenantId,
            currentUsers,
            tenantAccess,
            cancellationToken);
        if (context.Error is not null)
        {
            return context.Error;
        }

        if (!context.User!.CanWriteTenant(request.TenantId))
        {
            return Results.Ok(new ApiEnvelope<object>(
                BusinessCodes.Forbidden,
                "需要租户管理员权限。",
                null));
        }

        var name = request.Name.Trim();
        var comparison = request.Comparison.Trim().ToLowerInvariant();
        var notificationChannelsJson = string.IsNullOrWhiteSpace(request.NotificationChannelsJson)
            ? "[]"
            : request.NotificationChannelsJson;
        var labelsJson = string.IsNullOrWhiteSpace(request.LabelsJson)
            ? "{}"
            : request.LabelsJson;
        var noDataPolicy = NormalizeNoDataPolicy(request.NoDataPolicy);
        if (name.Length is < 2 or > 200 ||
            !AllowedTemplates.Contains(request.QueryTemplateId) ||
            !AllowedSeverities.Contains(request.Severity) ||
            request.PeriodSeconds is < 15 or > 86_400 ||
            request.ForSeconds is < 0 or > 86_400 ||
            request.RepeatIntervalSeconds is < 60 or > 86_400 ||
            !NoDataPolicies.Contains(noDataPolicy) ||
            !AllowedComparisons.Contains(comparison) ||
            !IsJsonObject(request.VariablesJson) ||
            !IsJsonArray(notificationChannelsJson) ||
            !IsJsonObject(labelsJson))
        {
            return Results.Ok(new ApiEnvelope<object>(
                BusinessCodes.InvalidRequest,
                "告警规则参数无效。",
                null));
        }
        if (!string.IsNullOrWhiteSpace(request.QuerySql))
        {
            var tables = await tableCatalog.GetTablesAsync(
                context.Tenant!.Tenant.StorageDatabase,
                cancellationToken);
            if (!tables.IsSuccess)
            {
                return Results.Ok(new ApiEnvelope<object>(
                    tables.Code,
                    tables.Message,
                    null));
            }
            var validation = sqlGuard.Validate(
                request.QuerySql,
                tables.Value!,
                requireTimeConstraint: true);
            if (!validation.IsAllowed)
            {
                return Results.Ok(new ApiEnvelope<object>(
                    BusinessCodes.QueryRejected,
                    validation.Reason,
                    null));
            }
        }

        if (await db.AlertRules.AnyAsync(
                item => item.TenantId == request.TenantId && item.Name == name,
                cancellationToken))
        {
            return Results.Ok(new ApiEnvelope<object>(
                BusinessCodes.Conflict,
                "同名告警规则已存在。",
                null));
        }

        var rule = new Infrastructure.Persistence.Entities.AlertRule
        {
            Id = Guid.NewGuid(),
            TenantId = request.TenantId,
            Name = name,
            QueryTemplateId = request.QueryTemplateId,
            VariablesJson = request.VariablesJson,
            Severity = request.Severity.ToLowerInvariant(),
            PeriodSeconds = request.PeriodSeconds,
            QuerySql = string.IsNullOrWhiteSpace(request.QuerySql)
                ? null
                : request.QuerySql.Trim(),
            Comparison = comparison,
            Threshold = request.Threshold,
            ForSeconds = request.ForSeconds,
            RepeatIntervalSeconds = request.RepeatIntervalSeconds,
            NotifyOnResolve = request.NotifyOnResolve,
            NoDataPolicy = noDataPolicy,
            State = "ok",
            NotificationChannelsJson = notificationChannelsJson,
            LabelsJson = labelsJson,
            Enabled = true,
            CreatedAt = DateTimeOffset.UtcNow,
        };
        db.AlertRules.Add(rule);
        await db.SaveChangesAsync(cancellationToken);
        return Results.Ok(new ApiEnvelope<AlertRuleSummary>(
            BusinessCodes.Ok,
            "ok",
            ToSummary(rule)));
    }

    private static async Task<IResult> UpdateAsync(
        Guid ruleId,
        CreateAlertRuleRequest request,
        ClaimsPrincipal principal,
        CurrentUserService currentUsers,
        TenantAccessService tenantAccess,
        PlatformDbContext db,
        SqlGuard sqlGuard,
        TenantTableCatalogCache tableCatalog,
        CancellationToken cancellationToken)
    {
        var context = await ResolveContextAsync(
            principal,
            request.TenantId,
            currentUsers,
            tenantAccess,
            cancellationToken);
        if (context.Error is not null)
        {
            return context.Error;
        }
        if (!context.User!.CanWriteTenant(request.TenantId))
        {
            return Forbidden();
        }

        var validated = await ValidateRequestAsync(
            request,
            context.Tenant!.Tenant.StorageDatabase,
            sqlGuard,
            tableCatalog,
            cancellationToken);
        if (validated.Error is not null)
        {
            return Results.Ok(new ApiEnvelope<object>(
                validated.Code,
                validated.Error,
                null));
        }
        var rule = await db.AlertRules.SingleOrDefaultAsync(
            item => item.Id == ruleId && item.TenantId == request.TenantId,
            cancellationToken);
        if (rule is null)
        {
            return Results.Ok(new ApiEnvelope<object>(
                BusinessCodes.NotFound,
                "告警规则不存在。",
                null));
        }
        if (await db.AlertRules.AnyAsync(
                item =>
                    item.Id != ruleId &&
                    item.TenantId == request.TenantId &&
                    item.Name == validated.Name,
                cancellationToken))
        {
            return Results.Ok(new ApiEnvelope<object>(
                BusinessCodes.Conflict,
                "同名告警规则已存在。",
                null));
        }

        rule.Name = validated.Name!;
        rule.QueryTemplateId = request.QueryTemplateId;
        rule.VariablesJson = request.VariablesJson;
        rule.Severity = request.Severity.ToLowerInvariant();
        rule.PeriodSeconds = request.PeriodSeconds;
        rule.QuerySql = string.IsNullOrWhiteSpace(request.QuerySql)
            ? null
            : request.QuerySql.Trim();
        rule.Comparison = validated.Comparison!;
        rule.Threshold = request.Threshold;
        rule.ForSeconds = request.ForSeconds;
        rule.RepeatIntervalSeconds = request.RepeatIntervalSeconds;
        rule.NotifyOnResolve = request.NotifyOnResolve;
        rule.NoDataPolicy = validated.NoDataPolicy!;
        rule.NotificationChannelsJson = validated.NotificationChannelsJson!;
        rule.LabelsJson = validated.LabelsJson!;
        await db.SaveChangesAsync(cancellationToken);
        return Results.Ok(new ApiEnvelope<AlertRuleSummary>(
            BusinessCodes.Ok,
            "ok",
            ToSummary(rule)));
    }

    private static async Task<IResult> DryRunAsync(
        CreateAlertRuleRequest request,
        ClaimsPrincipal principal,
        CurrentUserService currentUsers,
        TenantAccessService tenantAccess,
        AlertEvaluationService evaluation,
        CancellationToken cancellationToken)
    {
        var context = await ResolveContextAsync(
            principal,
            request.TenantId,
            currentUsers,
            tenantAccess,
            cancellationToken);
        if (context.Error is not null)
        {
            return context.Error;
        }

        var rule = new Infrastructure.Persistence.Entities.AlertRule
        {
            Id = Guid.NewGuid(),
            TenantId = request.TenantId,
            Name = request.Name.Trim(),
            QueryTemplateId = request.QueryTemplateId,
            VariablesJson = request.VariablesJson,
            Severity = request.Severity.ToLowerInvariant(),
            PeriodSeconds = request.PeriodSeconds,
            QuerySql = string.IsNullOrWhiteSpace(request.QuerySql)
                ? null
                : request.QuerySql.Trim(),
            Comparison = request.Comparison.ToLowerInvariant(),
            Threshold = request.Threshold,
            ForSeconds = request.ForSeconds,
            RepeatIntervalSeconds = request.RepeatIntervalSeconds,
            NotifyOnResolve = request.NotifyOnResolve,
            NoDataPolicy = NormalizeNoDataPolicy(request.NoDataPolicy),
            NotificationChannelsJson = string.IsNullOrWhiteSpace(request.NotificationChannelsJson)
                ? "[]"
                : request.NotificationChannelsJson,
            LabelsJson = string.IsNullOrWhiteSpace(request.LabelsJson)
                ? "{}"
                : request.LabelsJson,
            Enabled = true,
            CreatedAt = DateTimeOffset.UtcNow,
        };
        var result = await evaluation.DryRunAsync(
            rule,
            request.TenantId,
            cancellationToken);
        return Results.Ok(ApiEnvelope<AlertDryRunResult>.From(result));
    }

    private static async Task<IResult> DryRunSavedAsync(
        Guid ruleId,
        Guid tenantId,
        ClaimsPrincipal principal,
        CurrentUserService currentUsers,
        TenantAccessService tenantAccess,
        PlatformDbContext db,
        AlertEvaluationService evaluation,
        CancellationToken cancellationToken)
    {
        var context = await ResolveContextAsync(
            principal,
            tenantId,
            currentUsers,
            tenantAccess,
            cancellationToken);
        if (context.Error is not null)
        {
            return context.Error;
        }

        var rule = await db.AlertRules
            .AsNoTracking()
            .SingleOrDefaultAsync(
                item => item.Id == ruleId && item.TenantId == tenantId,
                cancellationToken);
        if (rule is null)
        {
            return Results.Ok(new ApiEnvelope<object>(
                BusinessCodes.NotFound,
                "告警规则不存在。",
                null));
        }
        var result = await evaluation.DryRunAsync(rule, tenantId, cancellationToken);
        return Results.Ok(ApiEnvelope<AlertDryRunResult>.From(result));
    }

    private static async Task<IResult> SetEnabledAsync(
        Guid ruleId,
        bool enabled,
        Guid tenantId,
        ClaimsPrincipal principal,
        CurrentUserService currentUsers,
        TenantAccessService tenantAccess,
        PlatformDbContext db,
        CancellationToken cancellationToken)
    {
        var context = await ResolveContextAsync(
            principal,
            tenantId,
            currentUsers,
            tenantAccess,
            cancellationToken);
        if (context.Error is not null)
        {
            return context.Error;
        }

        if (!context.User!.CanWriteTenant(tenantId))
        {
            return Results.Ok(new ApiEnvelope<object>(
                BusinessCodes.Forbidden,
                "需要租户管理员权限。",
                null));
        }

        var rule = await db.AlertRules.SingleOrDefaultAsync(
            item => item.Id == ruleId && item.TenantId == tenantId,
            cancellationToken);
        if (rule is null)
        {
            return Results.Ok(new ApiEnvelope<object>(
                BusinessCodes.NotFound,
                "告警规则不存在。",
                null));
        }

        rule.Enabled = enabled;
        await db.SaveChangesAsync(cancellationToken);
        return Results.Ok(new ApiEnvelope<AlertRuleSummary>(
            BusinessCodes.Ok,
            "ok",
            ToSummary(rule)));
    }

    private static async Task<IResult> DeleteAsync(
        Guid ruleId,
        Guid tenantId,
        ClaimsPrincipal principal,
        CurrentUserService currentUsers,
        TenantAccessService tenantAccess,
        PlatformDbContext db,
        CancellationToken cancellationToken)
    {
        var context = await ResolveContextAsync(
            principal,
            tenantId,
            currentUsers,
            tenantAccess,
            cancellationToken);
        if (context.Error is not null)
        {
            return context.Error;
        }
        if (!context.User!.CanWriteTenant(tenantId))
        {
            return Results.Ok(new ApiEnvelope<object>(
                BusinessCodes.Forbidden,
                "需要租户管理员权限。",
                null));
        }

        var rule = await db.AlertRules.SingleOrDefaultAsync(
            item => item.Id == ruleId && item.TenantId == tenantId,
            cancellationToken);
        if (rule is null)
        {
            return Results.Ok(new ApiEnvelope<object>(
                BusinessCodes.NotFound,
                "告警规则不存在。",
                null));
        }

        db.AlertRules.Remove(rule);
        await db.SaveChangesAsync(cancellationToken);
        return Results.Ok(new ApiEnvelope<object>(BusinessCodes.Ok, "ok", new { ruleId }));
    }

    private static async Task<RuleValidation> ValidateRequestAsync(
        CreateAlertRuleRequest request,
        string storageDatabase,
        SqlGuard sqlGuard,
        TenantTableCatalogCache tableCatalog,
        CancellationToken cancellationToken)
    {
        var name = request.Name.Trim();
        var comparison = request.Comparison.Trim().ToLowerInvariant();
        var notificationChannelsJson = string.IsNullOrWhiteSpace(request.NotificationChannelsJson)
            ? "[]"
            : request.NotificationChannelsJson;
        var labelsJson = string.IsNullOrWhiteSpace(request.LabelsJson)
            ? "{}"
            : request.LabelsJson;
        var noDataPolicy = NormalizeNoDataPolicy(request.NoDataPolicy);
        if (name.Length is < 2 or > 200 ||
            !AllowedTemplates.Contains(request.QueryTemplateId) ||
            !AllowedSeverities.Contains(request.Severity) ||
            request.PeriodSeconds is < 15 or > 86_400 ||
            request.ForSeconds is < 0 or > 86_400 ||
            request.RepeatIntervalSeconds is < 60 or > 86_400 ||
            !AllowedComparisons.Contains(comparison) ||
            !NoDataPolicies.Contains(noDataPolicy) ||
            !IsJsonObject(request.VariablesJson) ||
            !IsJsonArray(notificationChannelsJson) ||
            !IsJsonObject(labelsJson))
        {
            return new RuleValidation(
                BusinessCodes.InvalidRequest,
                "告警规则参数无效。",
                null,
                null,
                null,
                null,
                null);
        }
        if (!string.IsNullOrWhiteSpace(request.QuerySql))
        {
            var tables = await tableCatalog.GetTablesAsync(storageDatabase, cancellationToken);
            if (!tables.IsSuccess)
            {
                return new RuleValidation(
                    tables.Code,
                    tables.Message,
                    null,
                    null,
                    null,
                    null,
                    null);
            }
            var validation = sqlGuard.Validate(
                request.QuerySql,
                tables.Value!,
                requireTimeConstraint: true);
            if (!validation.IsAllowed)
            {
                return new RuleValidation(
                    BusinessCodes.QueryRejected,
                    validation.Reason,
                    null,
                    null,
                    null,
                    null,
                    null);
            }
        }

        return new RuleValidation(
            BusinessCodes.Ok,
            null,
            name,
            comparison,
            notificationChannelsJson,
            labelsJson,
            noDataPolicy);
    }

    private static async Task<(AuthenticatedUser? User, TenantAccess? Tenant, IResult? Error)>
        ResolveContextAsync(
            ClaimsPrincipal principal,
            Guid? tenantId,
            CurrentUserService currentUsers,
            TenantAccessService tenantAccess,
            CancellationToken cancellationToken)
    {
        var user = await currentUsers.ResolveAsync(principal, cancellationToken);
        if (user is null)
        {
            return (null, null, Results.Ok(new ApiEnvelope<object>(
                BusinessCodes.Unauthorized,
                "会话已失效。",
                null)));
        }

        var tenant = await tenantAccess.ResolveAsync(user, tenantId, cancellationToken);
        return tenant.IsSuccess
            ? (user, tenant.Value, null)
            : (user, null, Results.Ok(new ApiEnvelope<object>(
                tenant.Code,
                tenant.Message,
                null)));
    }

    private static bool IsJsonObject(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            return document.RootElement.ValueKind == JsonValueKind.Object;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static bool IsJsonArray(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            return document.RootElement.ValueKind == JsonValueKind.Array;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static string NormalizeNoDataPolicy(string? value) =>
        string.IsNullOrWhiteSpace(value)
            ? "notify"
            : value.Trim().ToLowerInvariant();

    private static IResult Forbidden() =>
        Results.Ok(new ApiEnvelope<object>(
            BusinessCodes.Forbidden,
            "需要租户管理员权限。",
            null));

    private static AlertRuleSummary ToSummary(
        Infrastructure.Persistence.Entities.AlertRule rule) =>
        new(
            rule.Id,
            rule.TenantId,
            rule.Name,
            rule.QueryTemplateId,
            rule.VariablesJson,
            rule.Severity,
            rule.PeriodSeconds,
            rule.Enabled,
            rule.CreatedAt,
            rule.State,
            rule.StateChangedAt,
            rule.LastEvaluatedAt,
            rule.LastValue,
            rule.LastError,
            rule.QuerySql,
            rule.Comparison,
            rule.Threshold,
            rule.ForSeconds,
            rule.RepeatIntervalSeconds,
            rule.NotifyOnResolve,
            rule.NotificationChannelsJson,
            rule.LabelsJson,
            rule.NoDataPolicy);

    private sealed record RuleValidation(
        string Code,
        string? Error,
        string? Name,
        string? Comparison,
        string? NotificationChannelsJson,
        string? LabelsJson,
        string? NoDataPolicy);
}
