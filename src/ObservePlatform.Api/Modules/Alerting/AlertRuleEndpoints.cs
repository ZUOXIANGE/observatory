using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using ObservePlatform.Api.Contracts;
using ObservePlatform.Api.Infrastructure.Persistence;
using ObservePlatform.Api.Infrastructure.Persistence.Entities;
using ObservePlatform.Api.Modules.Identity;
using ObservePlatform.Api.Modules.Tenancy;

namespace ObservePlatform.Api.Modules.Alerting;

public sealed record CreateAlertRuleRequest(
    Guid TenantId,
    string Name,
    string QueryTemplateId,
    string VariablesJson,
    string Severity,
    int PeriodSeconds);

public sealed record AlertRuleSummary(
    Guid Id,
    Guid TenantId,
    string Name,
    string QueryTemplateId,
    string VariablesJson,
    string Severity,
    int PeriodSeconds,
    bool Enabled,
    DateTimeOffset CreatedAt);

public static class AlertRuleEndpoints
{
    private static readonly HashSet<string> AllowedTemplates =
        new(StringComparer.Ordinal) { "logs.search", "traces.search", "overview.summary" };

    private static readonly HashSet<string> AllowedSeverities =
        new(StringComparer.OrdinalIgnoreCase) { "info", "warning", "critical" };

    public static RouteGroupBuilder MapAlertRuleEndpoints(this RouteGroupBuilder group)
    {
        group.MapGet("/rules", ListAsync).RequireAuthorization();
        group.MapPost("/rules", CreateAsync).RequireAuthorization();
        group.MapPatch("/rules/{ruleId:guid}/enabled", SetEnabledAsync).RequireAuthorization();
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
                item.CreatedAt))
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
        if (name.Length is < 2 or > 200 ||
            !AllowedTemplates.Contains(request.QueryTemplateId) ||
            !AllowedSeverities.Contains(request.Severity) ||
            request.PeriodSeconds is < 15 or > 86_400 ||
            !IsJsonObject(request.VariablesJson))
        {
            return Results.Ok(new ApiEnvelope<object>(
                BusinessCodes.InvalidRequest,
                "告警规则参数无效。",
                null));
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
            rule.CreatedAt);
}
