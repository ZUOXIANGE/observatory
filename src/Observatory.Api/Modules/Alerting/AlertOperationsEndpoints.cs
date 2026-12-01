using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Observatory.Api.Contracts;
using Observatory.Api.Infrastructure.Endpoints;
using Observatory.Api.Infrastructure.Persistence;
using Observatory.Api.Infrastructure.Persistence.Entities;
using Observatory.Api.Modules.Alerting.Notifications;
using Observatory.Api.Modules.Audit;
using Observatory.Api.Modules.Identity;
using Observatory.Api.Modules.Tenancy;

namespace Observatory.Api.Modules.Alerting;

public sealed record CreateNotificationChannelRequest(
    Guid TenantId,
    string Name,
    string Type,
    string ConfigJson);

public sealed record UpdateNotificationChannelRequest(
    Guid TenantId,
    string Name,
    string Type,
    string ConfigJson);

public sealed record TestNotificationChannelRequest(string? Message);

public sealed record NotificationChannelSummary(
    Guid Id,
    Guid TenantId,
    string Name,
    string Type,
    string ConfigJson,
    bool Enabled,
    DateTimeOffset CreatedAt);

public sealed record CreateAlertSilenceRequest(
    Guid TenantId,
    Guid? RuleId,
    string Reason,
    DateTimeOffset StartsAt,
    DateTimeOffset EndsAt);

public sealed record AlertSilenceSummary(
    Guid Id,
    Guid TenantId,
    Guid? RuleId,
    string? RuleName,
    string Reason,
    DateTimeOffset StartsAt,
    DateTimeOffset EndsAt,
    Guid CreatedByUserId,
    DateTimeOffset CreatedAt,
    bool Active);

public sealed record AlertInstanceSummary(
    Guid Id,
    Guid TenantId,
    Guid RuleId,
    string RuleName,
    string Severity,
    string Status,
    double Value,
    string Summary,
    DateTimeOffset StartedAt,
    DateTimeOffset? ResolvedAt,
    DateTimeOffset UpdatedAt);

public sealed record NotificationDeliverySummary(
    Guid Id,
    string RuleName,
    string? ChannelName,
    string Status,
    string? Error,
    int AttemptCount,
    DateTimeOffset AttemptedAt,
    DateTimeOffset? NextAttemptAt,
    DateTimeOffset? DeliveredAt,
    DateTimeOffset? DeadLetteredAt,
    Guid? GroupedIntoDeliveryId);

public sealed class AlertOperationsEndpoints : IEndpoint
{
    public static void MapEndpoint(IEndpointRouteBuilder app) =>
        MapAlertOperationsEndpoints(app.MapGroup("/api/v1/alerts"));

    private static RouteGroupBuilder MapAlertOperationsEndpoints(RouteGroupBuilder group)
    {
        group.MapPost("/rules/{ruleId:guid}/evaluate", EvaluateAsync).RequireAuthorization();
        group.MapGet("/instances", ListInstancesAsync).RequireAuthorization();
        group.MapGet("/deliveries", ListDeliveriesAsync).RequireAuthorization();
        group.MapGet("/channels", ListChannelsAsync).RequireAuthorization();
        group.MapGet("/channels/{channelId:guid}", GetChannelAsync).RequireAuthorization();
        group.MapPost("/channels", CreateChannelAsync).RequireAuthorization();
        group.MapPut("/channels/{channelId:guid}", UpdateChannelAsync).RequireAuthorization();
        group.MapPatch("/channels/{channelId:guid}/enabled", SetChannelEnabledAsync)
            .RequireAuthorization();
        group.MapPost("/channels/{channelId:guid}/test", TestChannelAsync)
            .RequireAuthorization();
        group.MapDelete("/channels/{channelId:guid}", DeleteChannelAsync).RequireAuthorization();
        group.MapGet("/silences", ListSilencesAsync).RequireAuthorization();
        group.MapPost("/silences", CreateSilenceAsync).RequireAuthorization();
        group.MapDelete("/silences/{silenceId:guid}", DeleteSilenceAsync).RequireAuthorization();
        return group;
    }

    private static async Task<IResult> EvaluateAsync(
        Guid ruleId,
        Guid tenantId,
        ClaimsPrincipal principal,
        CurrentUserService currentUsers,
        TenantAccessService tenantAccess,
        AlertEvaluationService evaluator,
        AuditBuffer audit,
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
        if (!context.User!.CanEditTenant(tenantId))
        {
            return Forbidden("需要租户编辑权限才能执行告警。");
        }

        var result = await evaluator.EvaluateRuleAsync(ruleId, tenantId, cancellationToken);
        audit.Record(context.User.UserId, tenantId, "alert.evaluate", "alert_rule",
            result.IsSuccess ? "allowed" : "rejected", ruleId.ToString());
        return Results.Ok(ApiEnvelope<AlertEvaluationResult>.From(result));
    }

    private static async Task<IResult> ListInstancesAsync(
        Guid? tenantId,
        int? limit,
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
        var currentTenant = context.Tenant!.Tenant.Id;
        var take = Math.Clamp(limit ?? 100, 1, 500);
        var instances = await (
                from instance in db.AlertInstances.AsNoTracking()
                join rule in db.AlertRules.AsNoTracking() on instance.RuleId equals rule.Id
                where instance.TenantId == currentTenant
                orderby instance.StartedAt descending
                select new AlertInstanceSummary(
                    instance.Id,
                    instance.TenantId,
                    instance.RuleId,
                    rule.Name,
                    rule.Severity,
                    instance.Status,
                    instance.Value,
                    instance.Summary,
                    instance.StartedAt,
                    instance.ResolvedAt,
                    instance.UpdatedAt))
            .Take(take)
            .ToListAsync(cancellationToken);
        return Results.Ok(new ApiEnvelope<IReadOnlyList<AlertInstanceSummary>>(
            BusinessCodes.Ok,
            "ok",
            instances));
    }

    private static async Task<IResult> ListDeliveriesAsync(
        Guid? tenantId,
        int? limit,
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
        var currentTenant = context.Tenant!.Tenant.Id;
        var take = Math.Clamp(limit ?? 100, 1, 500);
        var rows = await (
                from delivery in db.NotificationDeliveries.AsNoTracking()
                join instance in db.AlertInstances.AsNoTracking()
                    on delivery.AlertInstanceId equals instance.Id
                join rule in db.AlertRules.AsNoTracking() on instance.RuleId equals rule.Id
                join channel in db.NotificationChannels.AsNoTracking()
                    on delivery.ChannelId equals channel.Id into channels
                from channel in channels.DefaultIfEmpty()
                where delivery.TenantId == currentTenant
                orderby delivery.AttemptedAt descending
                select new NotificationDeliverySummary(
                    delivery.Id,
                    rule.Name,
                    channel == null ? null : channel.Name,
                    delivery.Status,
                    delivery.Error,
                    delivery.AttemptCount,
                    delivery.AttemptedAt,
                    delivery.NextAttemptAt,
                    delivery.DeliveredAt,
                    delivery.DeadLetteredAt,
                    delivery.GroupedIntoDeliveryId))
            .Take(take)
            .ToListAsync(cancellationToken);
        return Results.Ok(new ApiEnvelope<IReadOnlyList<NotificationDeliverySummary>>(
            BusinessCodes.Ok,
            "ok",
            rows));
    }

    private static async Task<IResult> ListChannelsAsync(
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
        if (!context.User!.CanEditTenant(context.Tenant!.Tenant.Id))
        {
            return Forbidden("需要租户编辑权限。");
        }
        var channels = await db.NotificationChannels
            .AsNoTracking()
            .Where(item => item.TenantId == context.Tenant.Tenant.Id)
            .OrderBy(item => item.Name)
            .Select(item => new NotificationChannelSummary(
                item.Id,
                item.TenantId,
                item.Name,
                item.Type,
                item.ConfigJson,
                item.Enabled,
                item.CreatedAt))
            .ToListAsync(cancellationToken);
        return Results.Ok(new ApiEnvelope<IReadOnlyList<NotificationChannelSummary>>(
            BusinessCodes.Ok,
            "ok",
            channels));
    }

    private static async Task<IResult> CreateChannelAsync(
        CreateNotificationChannelRequest request,
        ClaimsPrincipal principal,
        CurrentUserService currentUsers,
        TenantAccessService tenantAccess,
        PlatformDbContext db,
        NotificationChannelRegistry notificationChannels,
        AuditBuffer audit,
        TimeProvider clock,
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
        if (!context.User!.CanEditTenant(request.TenantId))
        {
            return Forbidden("需要租户编辑权限。");
        }

        var name = request.Name.Trim();
        var type = request.Type.Trim().ToLowerInvariant();
        if (name.Length is < 2 or > 120 ||
            !notificationChannels.Validate(type, request.ConfigJson))
        {
            return Results.Ok(new ApiEnvelope<object>(
                BusinessCodes.InvalidRequest,
                "通知渠道参数无效。",
                null));
        }
        if (await db.NotificationChannels.AnyAsync(
                item => item.TenantId == request.TenantId && item.Name == name,
                cancellationToken))
        {
            return Results.Ok(new ApiEnvelope<object>(
                BusinessCodes.Conflict,
                "同名通知渠道已存在。",
                null));
        }

        var channel = new NotificationChannel
        {
            Id = Guid.NewGuid(),
            TenantId = request.TenantId,
            Name = name,
            Type = type,
            ConfigJson = request.ConfigJson,
            Enabled = true,
            CreatedAt = clock.GetUtcNow(),
        };
        db.NotificationChannels.Add(channel);
        await db.SaveChangesAsync(cancellationToken);
        audit.Record(context.User.UserId, request.TenantId, "alert.channel.create", "channel",
            "allowed", channel.Id.ToString());
        return Results.Ok(new ApiEnvelope<NotificationChannelSummary>(
            BusinessCodes.Ok,
            "ok",
            new NotificationChannelSummary(
                channel.Id,
                channel.TenantId,
                channel.Name,
                channel.Type,
                channel.ConfigJson,
                channel.Enabled,
                channel.CreatedAt)));
    }

    private static async Task<IResult> GetChannelAsync(
        Guid channelId,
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
        if (!context.User!.CanEditTenant(tenantId))
        {
            return Forbidden("需要租户编辑权限。");
        }
        var channel = await db.NotificationChannels
            .AsNoTracking()
            .SingleOrDefaultAsync(
                item => item.Id == channelId && item.TenantId == tenantId,
                cancellationToken);
        if (channel is null)
        {
            return Results.Ok(new ApiEnvelope<object>(
                BusinessCodes.NotFound,
                "通知渠道不存在。",
                null));
        }
        return Results.Ok(new ApiEnvelope<NotificationChannelSummary>(
            BusinessCodes.Ok,
            "ok",
            new NotificationChannelSummary(
                channel.Id,
                channel.TenantId,
                channel.Name,
                channel.Type,
                channel.ConfigJson,
                channel.Enabled,
                channel.CreatedAt)));
    }

    private static async Task<IResult> UpdateChannelAsync(
        Guid channelId,
        UpdateNotificationChannelRequest request,
        ClaimsPrincipal principal,
        CurrentUserService currentUsers,
        TenantAccessService tenantAccess,
        PlatformDbContext db,
        NotificationChannelRegistry notificationChannels,
        AuditBuffer audit,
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
        if (!context.User!.CanEditTenant(request.TenantId))
        {
            return Forbidden("需要租户编辑权限。");
        }

        var channel = await db.NotificationChannels.SingleOrDefaultAsync(
            item => item.Id == channelId && item.TenantId == request.TenantId,
            cancellationToken);
        if (channel is null)
        {
            return Results.Ok(new ApiEnvelope<object>(
                BusinessCodes.NotFound,
                "通知渠道不存在。",
                null));
        }

        var name = request.Name.Trim();
        var type = request.Type.Trim().ToLowerInvariant();
        if (name.Length is < 2 or > 120 ||
            !notificationChannels.Validate(type, request.ConfigJson))
        {
            return Results.Ok(new ApiEnvelope<object>(
                BusinessCodes.InvalidRequest,
                "通知渠道参数无效。",
                null));
        }
        if (await db.NotificationChannels.AnyAsync(
                item =>
                    item.TenantId == request.TenantId &&
                    item.Name == name &&
                    item.Id != channelId,
                cancellationToken))
        {
            return Results.Ok(new ApiEnvelope<object>(
                BusinessCodes.Conflict,
                "同名通知渠道已存在。",
                null));
        }

        channel.Name = name;
        channel.Type = type;
        channel.ConfigJson = MergeChannelConfig(
            type,
            channel.ConfigJson,
            request.ConfigJson);
        await db.SaveChangesAsync(cancellationToken);
        audit.Record(context.User.UserId, request.TenantId, "alert.channel.update", "channel",
            "allowed", channelId.ToString());
        return Results.Ok(new ApiEnvelope<NotificationChannelSummary>(
            BusinessCodes.Ok,
            "ok",
            new NotificationChannelSummary(
                channel.Id,
                channel.TenantId,
                channel.Name,
                channel.Type,
                channel.ConfigJson,
                channel.Enabled,
                channel.CreatedAt)));
    }

    private static async Task<IResult> DeleteChannelAsync(
        Guid channelId,
        Guid tenantId,
        ClaimsPrincipal principal,
        CurrentUserService currentUsers,
        TenantAccessService tenantAccess,
        PlatformDbContext db,
        AuditBuffer audit,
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
        if (!context.User!.CanEditTenant(tenantId))
        {
            return Forbidden("需要租户编辑权限。");
        }
        var channel = await db.NotificationChannels.SingleOrDefaultAsync(
            item => item.Id == channelId && item.TenantId == tenantId,
            cancellationToken);
        if (channel is null)
        {
            return Results.Ok(new ApiEnvelope<object>(
                BusinessCodes.NotFound,
                "通知渠道不存在。",
                null));
        }
        db.NotificationChannels.Remove(channel);
        await db.SaveChangesAsync(cancellationToken);
        audit.Record(context.User.UserId, tenantId, "alert.channel.delete", "channel",
            "allowed", channelId.ToString());
        return Results.Ok(new ApiEnvelope<object>(BusinessCodes.Ok, "ok", new { channelId }));
    }

    private static async Task<IResult> SetChannelEnabledAsync(
        Guid channelId,
        bool enabled,
        Guid tenantId,
        ClaimsPrincipal principal,
        CurrentUserService currentUsers,
        TenantAccessService tenantAccess,
        PlatformDbContext db,
        AuditBuffer audit,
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
        if (!context.User!.CanEditTenant(tenantId))
        {
            return Forbidden("需要租户编辑权限。");
        }
        var channel = await db.NotificationChannels.SingleOrDefaultAsync(
            item => item.Id == channelId && item.TenantId == tenantId,
            cancellationToken);
        if (channel is null)
        {
            return Results.Ok(new ApiEnvelope<object>(
                BusinessCodes.NotFound,
                "通知渠道不存在。",
                null));
        }

        channel.Enabled = enabled;
        await db.SaveChangesAsync(cancellationToken);
        audit.Record(context.User.UserId, tenantId, "alert.channel.enabled", "channel",
            "allowed", $"channelId={channelId};enabled={enabled}");
        return Results.Ok(new ApiEnvelope<object>(
            BusinessCodes.Ok,
            "ok",
            new { channelId, enabled }));
    }

    private static async Task<IResult> TestChannelAsync(
        Guid channelId,
        Guid tenantId,
        HttpRequest http,
        ClaimsPrincipal principal,
        CurrentUserService currentUsers,
        TenantAccessService tenantAccess,
        PlatformDbContext db,
        AlertEvaluationService dispatcher,
        AuditBuffer audit,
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
        if (!context.User!.CanEditTenant(tenantId))
        {
            return Forbidden("需要租户编辑权限。");
        }
        var channel = await db.NotificationChannels
            .AsNoTracking()
            .SingleOrDefaultAsync(
                item => item.Id == channelId && item.TenantId == tenantId,
                cancellationToken);
        if (channel is null)
        {
            return Results.Ok(new ApiEnvelope<object>(
                BusinessCodes.NotFound,
                "通知渠道不存在。",
                null));
        }
        if (!channel.Enabled)
        {
            return Results.Ok(new ApiEnvelope<object>(
                BusinessCodes.InvalidRequest,
                "通知渠道已停用，请先启用后再发送测试消息。",
                null));
        }

        TestNotificationChannelRequest? request = null;
        using (var reader = new StreamReader(http.Body))
        {
            var body = await reader.ReadToEndAsync(cancellationToken);
            if (!string.IsNullOrWhiteSpace(body))
            {
                try
                {
                    request = JsonSerializer.Deserialize<TestNotificationChannelRequest>(
                        body,
                        JsonSerializerOptions.Web);
                }
                catch (JsonException)
                {
                    return Results.Ok(new ApiEnvelope<object>(
                        BusinessCodes.InvalidRequest,
                        "测试消息参数无效。",
                        null));
                }
            }
        }
        var message = request?.Message?.Trim();
        if (message is { Length: > 500 })
        {
            return Results.Ok(new ApiEnvelope<object>(
                BusinessCodes.InvalidRequest,
                "自定义消息内容不能超过 500 个字符。",
                null));
        }

        try
        {
            await dispatcher.SendTestAsync(channel, tenantId, message, cancellationToken);
        }
        catch (Exception exception) when (
            exception is HttpRequestException or
            JsonException or
            InvalidOperationException or
            System.Net.Mail.SmtpException or
            System.IO.IOException)
        {
            audit.Record(context.User.UserId, tenantId, "alert.channel.test", "channel",
                "rejected", channelId.ToString());
            return Results.Ok(new ApiEnvelope<object>(
                BusinessCodes.InvalidRequest,
                $"测试消息发送失败：{exception.Message}",
                null));
        }

        audit.Record(context.User.UserId, tenantId, "alert.channel.test", "channel",
            "allowed", channelId.ToString());
        return Results.Ok(new ApiEnvelope<object>(
            BusinessCodes.Ok,
            "测试消息已发送，请检查渠道是否收到。",
            new { channelId }));
    }

    private static async Task<IResult> ListSilencesAsync(
        Guid? tenantId,
        ClaimsPrincipal principal,
        CurrentUserService currentUsers,
        TenantAccessService tenantAccess,
        PlatformDbContext db,
        TimeProvider clock,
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
        var now = clock.GetUtcNow();
        var currentTenant = context.Tenant!.Tenant.Id;
        var rows = await (
                from silence in db.AlertSilences.AsNoTracking()
                join rule in db.AlertRules.AsNoTracking()
                    on silence.RuleId equals rule.Id into rules
                from rule in rules.DefaultIfEmpty()
                where silence.TenantId == currentTenant
                orderby silence.CreatedAt descending
                select new AlertSilenceSummary(
                    silence.Id,
                    silence.TenantId,
                    silence.RuleId,
                    rule == null ? null : rule.Name,
                    silence.Reason,
                    silence.StartsAt,
                    silence.EndsAt,
                    silence.CreatedByUserId,
                    silence.CreatedAt,
                    silence.StartsAt <= now && silence.EndsAt > now))
            .Take(200)
            .ToListAsync(cancellationToken);
        return Results.Ok(new ApiEnvelope<IReadOnlyList<AlertSilenceSummary>>(
            BusinessCodes.Ok,
            "ok",
            rows));
    }

    private static async Task<IResult> CreateSilenceAsync(
        CreateAlertSilenceRequest request,
        ClaimsPrincipal principal,
        CurrentUserService currentUsers,
        TenantAccessService tenantAccess,
        PlatformDbContext db,
        AuditBuffer audit,
        TimeProvider clock,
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
        if (!context.User!.CanEditTenant(request.TenantId))
        {
            return Forbidden("需要租户编辑权限。");
        }
        var reason = request.Reason.Trim();
        var now = clock.GetUtcNow();
        if (reason.Length is < 2 or > 1000 ||
            request.EndsAt <= request.StartsAt ||
            request.EndsAt <= now ||
            request.EndsAt - request.StartsAt > TimeSpan.FromDays(30))
        {
            return Results.Ok(new ApiEnvelope<object>(
                BusinessCodes.InvalidRequest,
                "静默时间窗或原因无效。",
                null));
        }
        if (request.RuleId is not null &&
            !await db.AlertRules.AnyAsync(
                item => item.Id == request.RuleId && item.TenantId == request.TenantId,
                cancellationToken))
        {
            return Results.Ok(new ApiEnvelope<object>(
                BusinessCodes.NotFound,
                "告警规则不存在。",
                null));
        }

        var silence = new AlertSilence
        {
            Id = Guid.NewGuid(),
            TenantId = request.TenantId,
            RuleId = request.RuleId,
            Reason = reason,
            StartsAt = request.StartsAt,
            EndsAt = request.EndsAt,
            CreatedByUserId = context.User.UserId,
            CreatedAt = now,
        };
        db.AlertSilences.Add(silence);
        await db.SaveChangesAsync(cancellationToken);
        audit.Record(context.User.UserId, request.TenantId, "alert.silence.create", "silence",
            "allowed", silence.Id.ToString());
        return Results.Ok(new ApiEnvelope<AlertSilenceSummary>(
            BusinessCodes.Ok,
            "ok",
            new AlertSilenceSummary(
                silence.Id,
                silence.TenantId,
                silence.RuleId,
                null,
                silence.Reason,
                silence.StartsAt,
                silence.EndsAt,
                silence.CreatedByUserId,
                silence.CreatedAt,
                silence.StartsAt <= now && silence.EndsAt > now)));
    }

    private static async Task<IResult> DeleteSilenceAsync(
        Guid silenceId,
        Guid tenantId,
        ClaimsPrincipal principal,
        CurrentUserService currentUsers,
        TenantAccessService tenantAccess,
        PlatformDbContext db,
        AuditBuffer audit,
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
        if (!context.User!.CanEditTenant(tenantId))
        {
            return Forbidden("需要租户编辑权限。");
        }
        var silence = await db.AlertSilences.SingleOrDefaultAsync(
            item => item.Id == silenceId && item.TenantId == tenantId,
            cancellationToken);
        if (silence is null)
        {
            return Results.Ok(new ApiEnvelope<object>(
                BusinessCodes.NotFound,
                "静默规则不存在。",
                null));
        }
        db.AlertSilences.Remove(silence);
        await db.SaveChangesAsync(cancellationToken);
        audit.Record(context.User.UserId, tenantId, "alert.silence.delete", "silence",
            "allowed", silenceId.ToString());
        return Results.Ok(new ApiEnvelope<object>(BusinessCodes.Ok, "ok", new { silenceId }));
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

    private static IResult Forbidden(string message) =>
        Results.Ok(new ApiEnvelope<object>(BusinessCodes.Forbidden, message, null));

    private static string MergeChannelConfig(
        string type,
        string existingJson,
        string incomingJson)
    {
        var incoming = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(incomingJson);
        if (incoming is null)
        {
            return incomingJson;
        }
        var existing = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(existingJson);
        foreach (var key in SecretKeysFor(type))
        {
            if (existing is null || !existing.TryGetValue(key, out var preserved))
            {
                continue;
            }
            if (!incoming.TryGetValue(key, out var value) ||
                value.ValueKind == JsonValueKind.Null ||
                (value.ValueKind == JsonValueKind.String &&
                 (string.IsNullOrWhiteSpace(value.GetString()) || value.GetString() == "***")))
            {
                incoming[key] = preserved;
            }
        }
        return JsonSerializer.Serialize(incoming);
    }

    private static IReadOnlyList<string> SecretKeysFor(string type) =>
        type switch
        {
            "email" => ["username", "password"],
            "dingtalk" or "feishu" => ["secret"],
            "webhook" => ["signingSecret"],
            _ => [],
        };
}
