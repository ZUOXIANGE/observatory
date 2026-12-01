using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Observatory.Api.Contracts;
using Observatory.Api.Infrastructure.Persistence;
using Observatory.Api.Infrastructure.Persistence.Entities;
using Observatory.Api.Modules.Audit;
using Observatory.Api.Modules.Identity;
using Observatory.Api.Infrastructure.Endpoints;
using Observatory.Api.Modules.Tenancy;

namespace Observatory.Api.Modules.Incidents;

public sealed record CreateIncidentRequest(
    Guid TenantId,
    string Title,
    string? Description,
    string Severity,
    string? LabelsJson = null,
    string Priority = "P3");

public sealed record ChangeIncidentStatusRequest(
    Guid TenantId,
    string Status,
    string? Message = null,
    string? ClosedReason = null);

public sealed record AddIncidentCommentRequest(Guid TenantId, string Message);

public sealed record UpdateIncidentCollaborationRequest(
    Guid TenantId,
    Guid? AssigneeUserId,
    string Priority,
    IReadOnlyList<Guid> WatcherUserIds,
    string? Postmortem,
    string? ClosedReason);

public sealed record MergeIncidentRequest(
    Guid TenantId,
    Guid TargetIncidentId,
    string? Message = null);

public sealed record IncidentMemberSummary(
    Guid UserId,
    string UserName,
    string? DisplayName,
    string? Email);

public sealed record IncidentEventSummary(
    long Id,
    string EventType,
    string Message,
    Guid ActorUserId,
    DateTimeOffset CreatedAt);

public sealed record IncidentSummary(
    Guid Id,
    Guid TenantId,
    string Title,
    string Severity,
    string Priority,
    string Status,
    string Source,
    string LabelsJson,
    int EventCount,
    Guid? AssigneeUserId,
    int WatcherCount,
    Guid? MergedIntoIncidentId,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    DateTimeOffset? AcknowledgedAt,
    DateTimeOffset? ResolvedAt);

public sealed record IncidentDetail(
    Guid Id,
    Guid TenantId,
    string Title,
    string? Description,
    string Severity,
    string Priority,
    string Status,
    string Source,
    string LabelsJson,
    Guid CreatedByUserId,
    Guid? AcknowledgedByUserId,
    Guid? ResolvedByUserId,
    Guid? AssigneeUserId,
    Guid? MergedIntoIncidentId,
    string? ClosedReason,
    string? Postmortem,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    DateTimeOffset? AcknowledgedAt,
    DateTimeOffset? ResolvedAt,
    IReadOnlyList<IncidentMemberSummary> Watchers,
    IReadOnlyList<IncidentEventSummary> Events);

public sealed class IncidentEndpoints : IEndpoint
{
    public static void MapEndpoint(IEndpointRouteBuilder app) =>
        MapIncidentEndpoints(app.MapGroup("/api/v1/incidents"));

    private static readonly HashSet<string> Severities =
        new(StringComparer.OrdinalIgnoreCase) { "info", "warning", "critical" };

    private static readonly HashSet<string> Statuses =
        new(StringComparer.OrdinalIgnoreCase) { "open", "acknowledged", "resolved" };

    private static readonly HashSet<string> Priorities =
        new(StringComparer.OrdinalIgnoreCase) { "P1", "P2", "P3", "P4" };

    private static RouteGroupBuilder MapIncidentEndpoints(RouteGroupBuilder group)
    {
        group.MapGet("/", ListAsync).RequireAuthorization();
        group.MapGet("/{incidentId:guid}", GetAsync).RequireAuthorization();
        group.MapPost("/", CreateAsync).RequireAuthorization();
        group.MapPatch("/{incidentId:guid}/status", ChangeStatusAsync).RequireAuthorization();
        group.MapPatch("/{incidentId:guid}/collaboration", UpdateCollaborationAsync)
            .RequireAuthorization();
        group.MapPost("/{incidentId:guid}/merge", MergeAsync).RequireAuthorization();
        group.MapPost("/{incidentId:guid}/comments", AddCommentAsync).RequireAuthorization();
        group.MapGet("/members", ListMembersAsync).RequireAuthorization();
        return group;
    }

    private static async Task<IResult> ListAsync(
        Guid? tenantId,
        string? status,
        string? severity,
        string? priority,
        Guid? assigneeUserId,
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

        var query = db.Incidents
            .AsNoTracking()
            .Where(item => item.TenantId == context.Tenant!.Tenant.Id);
        if (!string.IsNullOrWhiteSpace(status))
        {
            var normalized = status.Trim().ToLowerInvariant();
            query = query.Where(item => item.Status == normalized);
        }
        if (!string.IsNullOrWhiteSpace(severity))
        {
            var normalized = severity.Trim().ToLowerInvariant();
            query = query.Where(item => item.Severity == normalized);
        }
        if (!string.IsNullOrWhiteSpace(priority))
        {
            var normalized = priority.Trim().ToUpperInvariant();
            query = query.Where(item => item.Priority == normalized);
        }
        if (assigneeUserId is not null)
        {
            query = query.Where(item => item.AssigneeUserId == assigneeUserId);
        }

        var incidents = await query
            .OrderByDescending(item => item.UpdatedAt)
            .Select(item => new IncidentSummary(
                item.Id,
                item.TenantId,
                item.Title,
                item.Severity,
                item.Priority,
                item.Status,
                item.Source,
                item.LabelsJson,
                item.Events.Count,
                item.AssigneeUserId,
                item.Watchers.Count,
                item.MergedIntoIncidentId,
                item.CreatedAt,
                item.UpdatedAt,
                item.AcknowledgedAt,
                item.ResolvedAt))
            .ToListAsync(cancellationToken);

        return Results.Ok(new ApiEnvelope<IReadOnlyList<IncidentSummary>>(
            BusinessCodes.Ok,
            "ok",
            incidents));
    }

    private static async Task<IResult> GetAsync(
        Guid incidentId,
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

        var incident = await db.Incidents
            .AsNoTracking()
            .Include(item => item.Events)
            .Include(item => item.Watchers)
            .SingleOrDefaultAsync(
                item => item.Id == incidentId &&
                        item.TenantId == context.Tenant!.Tenant.Id,
                cancellationToken);
        if (incident is null)
        {
            return NotFound();
        }

        return Results.Ok(new ApiEnvelope<IncidentDetail>(
            BusinessCodes.Ok,
            "ok",
            ToDetail(incident)));
    }

    private static async Task<IResult> CreateAsync(
        CreateIncidentRequest request,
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
        if (!context.User!.CanWriteTenant(request.TenantId))
        {
            return Results.Ok(new ApiEnvelope<object>(
                BusinessCodes.Forbidden,
                "需要租户管理员权限。",
                null));
        }

        var title = request.Title.Trim();
        var description = string.IsNullOrWhiteSpace(request.Description)
            ? null
            : request.Description.Trim();
        var severity = request.Severity.Trim().ToLowerInvariant();
        var priority = string.IsNullOrWhiteSpace(request.Priority)
            ? "P3"
            : request.Priority.Trim().ToUpperInvariant();
        var labelsJson = string.IsNullOrWhiteSpace(request.LabelsJson) ? "{}" : request.LabelsJson;
        if (title.Length is < 2 or > 200 ||
            description?.Length > 8000 ||
            !Severities.Contains(severity) ||
            !Priorities.Contains(priority) ||
            !IsJsonObject(labelsJson))
        {
            return Results.Ok(new ApiEnvelope<object>(
                BusinessCodes.InvalidRequest,
                "事件参数无效。",
                null));
        }

        var now = clock.GetUtcNow();
        var incident = new Incident
        {
            Id = Guid.NewGuid(),
            TenantId = request.TenantId,
            Title = title,
            Description = description,
            Severity = severity,
            Priority = priority,
            Status = "open",
            Source = "manual",
            LabelsJson = labelsJson,
            CreatedByUserId = context.User.UserId,
            CreatedAt = now,
            UpdatedAt = now,
        };
        incident.Events.Add(new IncidentEvent
        {
            IncidentId = incident.Id,
            EventType = "created",
            Message = "事件已创建。",
            ActorUserId = context.User.UserId,
            CreatedAt = now,
        });
        db.Incidents.Add(incident);
        await db.SaveChangesAsync(cancellationToken);
        audit.Record(context.User.UserId, request.TenantId, "incident.create", "incident",
            "allowed", incident.Id.ToString());

        return Results.Ok(new ApiEnvelope<IncidentDetail>(
            BusinessCodes.Ok,
            "ok",
            ToDetail(incident)));
    }

    private static async Task<IResult> ChangeStatusAsync(
        Guid incidentId,
        ChangeIncidentStatusRequest request,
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
        var user = context.User!;

        var nextStatus = request.Status.Trim().ToLowerInvariant();
        if (!Statuses.Contains(nextStatus))
        {
            return Results.Ok(new ApiEnvelope<object>(
                BusinessCodes.InvalidRequest,
                "事件状态无效。",
                null));
        }
        if (nextStatus == "resolved" && !user.CanWriteTenant(request.TenantId))
        {
            return Results.Ok(new ApiEnvelope<object>(
                BusinessCodes.Forbidden,
                "需要租户管理员权限才能解决事件。",
                null));
        }

        var incident = await db.Incidents
            .Include(item => item.Events)
            .Include(item => item.Watchers)
            .SingleOrDefaultAsync(
                item => item.Id == incidentId &&
                        item.TenantId == request.TenantId,
                cancellationToken);
        if (incident is null)
        {
            return NotFound();
        }

        var now = clock.GetUtcNow();
        incident.Status = nextStatus;
        incident.UpdatedAt = now;
        if (nextStatus == "acknowledged")
        {
            incident.AcknowledgedAt = now;
            incident.AcknowledgedByUserId = user.UserId;
            incident.ResolvedAt = null;
            incident.ResolvedByUserId = null;
        }
        else if (nextStatus == "resolved")
        {
            incident.ResolvedAt = now;
            incident.ResolvedByUserId = user.UserId;
            incident.ClosedReason = string.IsNullOrWhiteSpace(request.ClosedReason)
                ? request.Message?.Trim()
                : request.ClosedReason.Trim();
        }
        else
        {
            incident.AcknowledgedAt = null;
            incident.AcknowledgedByUserId = null;
            incident.ResolvedAt = null;
            incident.ResolvedByUserId = null;
        }

        incident.Events.Add(new IncidentEvent
        {
            IncidentId = incident.Id,
            EventType = $"status.{nextStatus}",
            Message = string.IsNullOrWhiteSpace(request.Message)
                ? StatusMessage(nextStatus)
                : request.Message.Trim(),
            ActorUserId = user.UserId,
            CreatedAt = now,
        });
        await db.SaveChangesAsync(cancellationToken);
        audit.Record(user.UserId, request.TenantId, $"incident.{nextStatus}", "incident",
            "allowed", incident.Id.ToString());

        return Results.Ok(new ApiEnvelope<IncidentDetail>(
            BusinessCodes.Ok,
            "ok",
            ToDetail(incident)));
    }

    private static async Task<IResult> UpdateCollaborationAsync(
        Guid incidentId,
        UpdateIncidentCollaborationRequest request,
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
        if (!context.User!.CanWriteTenant(request.TenantId))
        {
            return Results.Ok(new ApiEnvelope<object>(
                BusinessCodes.Forbidden,
                "需要租户管理员权限才能调整事件协作信息。",
                null));
        }

        var priority = request.Priority.Trim().ToUpperInvariant();
        if (!Priorities.Contains(priority) ||
            request.Postmortem?.Length > 20_000 ||
            request.ClosedReason?.Length > 2000)
        {
            return Results.Ok(new ApiEnvelope<object>(
                BusinessCodes.InvalidRequest,
                "事件协作参数无效。",
                null));
        }

        var validUserIds = await db.RoleBindings
            .AsNoTracking()
            .Where(item => item.TenantId == request.TenantId)
            .Select(item => item.UserId)
            .Union(
                db.AccessGroupMembers
                    .Where(item =>
                        db.AccessGroups.Any(group =>
                            group.Id == item.GroupId &&
                            group.TenantId == request.TenantId))
                    .Select(item => item.UserId))
            .ToHashSetAsync(cancellationToken);
        if (request.AssigneeUserId is not null &&
            !validUserIds.Contains(request.AssigneeUserId.Value))
        {
            return Results.Ok(new ApiEnvelope<object>(
                BusinessCodes.InvalidRequest,
                "负责人不属于该租户。",
                null));
        }
        if (request.WatcherUserIds.Any(id => !validUserIds.Contains(id)))
        {
            return Results.Ok(new ApiEnvelope<object>(
                BusinessCodes.InvalidRequest,
                "关注人必须属于该租户。",
                null));
        }

        var incident = await db.Incidents
            .Include(item => item.Events)
            .Include(item => item.Watchers)
            .SingleOrDefaultAsync(
                item => item.Id == incidentId && item.TenantId == request.TenantId,
                cancellationToken);
        if (incident is null)
        {
            return NotFound();
        }

        var now = clock.GetUtcNow();
        incident.AssigneeUserId = request.AssigneeUserId;
        incident.Priority = priority;
        incident.Postmortem = string.IsNullOrWhiteSpace(request.Postmortem)
            ? null
            : request.Postmortem.Trim();
        incident.ClosedReason = string.IsNullOrWhiteSpace(request.ClosedReason)
            ? incident.ClosedReason
            : request.ClosedReason.Trim();
        var desiredWatchers = request.WatcherUserIds.Distinct().ToHashSet();
        var existingWatchers = incident.Watchers.Select(item => item.UserId).ToHashSet();
        incident.Watchers.RemoveAll(item => !desiredWatchers.Contains(item.UserId));
        foreach (var userId in desiredWatchers.Except(existingWatchers))
        {
            incident.Watchers.Add(new IncidentWatcher
            {
                IncidentId = incident.Id,
                UserId = userId,
                CreatedAt = now,
            });
        }
        incident.UpdatedAt = now;
        incident.Events.Add(new IncidentEvent
        {
            IncidentId = incident.Id,
            EventType = "collaboration.updated",
            Message = $"优先级 {priority}，负责人和关注人已更新。",
            ActorUserId = context.User.UserId,
            CreatedAt = now,
        });
        await db.SaveChangesAsync(cancellationToken);
        audit.Record(
            context.User.UserId,
            request.TenantId,
            "incident.collaboration",
            "incident",
            "allowed",
            incident.Id.ToString());
        return Results.Ok(new ApiEnvelope<IncidentDetail>(
            BusinessCodes.Ok,
            "ok",
            ToDetail(incident)));
    }

    private static async Task<IResult> MergeAsync(
        Guid incidentId,
        MergeIncidentRequest request,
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
        if (!context.User!.CanWriteTenant(request.TenantId))
        {
            return Results.Ok(new ApiEnvelope<object>(
                BusinessCodes.Forbidden,
                "需要租户管理员权限才能合并事件。",
                null));
        }
        if (incidentId == request.TargetIncidentId)
        {
            return Results.Ok(new ApiEnvelope<object>(
                BusinessCodes.InvalidRequest,
                "不能把事件合并到自身。",
                null));
        }

        var incidents = await db.Incidents
            .Include(item => item.Events)
            .Where(item =>
                item.TenantId == request.TenantId &&
                (item.Id == incidentId || item.Id == request.TargetIncidentId))
            .ToListAsync(cancellationToken);
        var source = incidents.SingleOrDefault(item => item.Id == incidentId);
        var target = incidents.SingleOrDefault(item => item.Id == request.TargetIncidentId);
        if (source is null || target is null)
        {
            return NotFound();
        }

        var now = clock.GetUtcNow();
        source.MergedIntoIncidentId = target.Id;
        source.Status = "resolved";
        source.ResolvedAt = now;
        source.ResolvedByUserId = context.User.UserId;
        source.ClosedReason = $"Merged into {target.Id}";
        source.UpdatedAt = now;
        target.UpdatedAt = now;
        var message = string.IsNullOrWhiteSpace(request.Message)
            ? $"事件已合并到 {target.Id}。"
            : request.Message.Trim();
        source.Events.Add(new IncidentEvent
        {
            IncidentId = source.Id,
            EventType = "merged",
            Message = message,
            ActorUserId = context.User.UserId,
            CreatedAt = now,
        });
        target.Events.Add(new IncidentEvent
        {
            IncidentId = target.Id,
            EventType = "merge.received",
            Message = $"已合并事件 {source.Id}：{message}",
            ActorUserId = context.User.UserId,
            CreatedAt = now,
        });
        await db.SaveChangesAsync(cancellationToken);
        audit.Record(
            context.User.UserId,
            request.TenantId,
            "incident.merge",
            "incident",
            "allowed",
            source.Id.ToString());
        return Results.Ok(new ApiEnvelope<IncidentDetail>(
            BusinessCodes.Ok,
            "ok",
            ToDetail(target)));
    }

    private static async Task<IResult> ListMembersAsync(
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

        var userIds = await db.RoleBindings
            .AsNoTracking()
            .Where(item => item.TenantId == context.Tenant!.Tenant.Id)
            .Select(item => item.UserId)
            .Union(
                db.AccessGroupMembers
                    .Where(item =>
                        db.AccessGroups.Any(group =>
                            group.Id == item.GroupId &&
                            group.TenantId == context.Tenant!.Tenant.Id))
                    .Select(item => item.UserId))
            .Distinct()
            .ToListAsync(cancellationToken);
        var members = await db.Users
            .AsNoTracking()
            .Where(item => userIds.Contains(item.Id))
            .OrderBy(item => item.UserName)
            .Select(item => new IncidentMemberSummary(
                item.Id,
                item.UserName,
                item.DisplayName,
                item.Email))
            .ToListAsync(cancellationToken);
        return Results.Ok(new ApiEnvelope<IReadOnlyList<IncidentMemberSummary>>(
            BusinessCodes.Ok,
            "ok",
            members));
    }

    private static async Task<IResult> AddCommentAsync(
        Guid incidentId,
        AddIncidentCommentRequest request,
        ClaimsPrincipal principal,
        CurrentUserService currentUsers,
        TenantAccessService tenantAccess,
        PlatformDbContext db,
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
        var user = context.User!;

        var message = request.Message.Trim();
        if (message.Length is < 1 or > 4000)
        {
            return Results.Ok(new ApiEnvelope<object>(
                BusinessCodes.InvalidRequest,
                "评论内容不能为空且不能超过 4000 字。",
                null));
        }

        var incident = await db.Incidents
            .Include(item => item.Events)
            .Include(item => item.Watchers)
            .SingleOrDefaultAsync(
                item => item.Id == incidentId &&
                        item.TenantId == request.TenantId,
                cancellationToken);
        if (incident is null)
        {
            return NotFound();
        }

        var now = clock.GetUtcNow();
        incident.UpdatedAt = now;
        incident.Events.Add(new IncidentEvent
        {
            IncidentId = incident.Id,
            EventType = "comment",
            Message = message,
            ActorUserId = user.UserId,
            CreatedAt = now,
        });
        await db.SaveChangesAsync(cancellationToken);

        return Results.Ok(new ApiEnvelope<IncidentDetail>(
            BusinessCodes.Ok,
            "ok",
            ToDetail(incident)));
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

    private static IncidentDetail ToDetail(Incident incident) =>
        new(
            incident.Id,
            incident.TenantId,
            incident.Title,
            incident.Description,
            incident.Severity,
            incident.Priority,
            incident.Status,
            incident.Source,
            incident.LabelsJson,
            incident.CreatedByUserId,
            incident.AcknowledgedByUserId,
            incident.ResolvedByUserId,
            incident.AssigneeUserId,
            incident.MergedIntoIncidentId,
            incident.ClosedReason,
            incident.Postmortem,
            incident.CreatedAt,
            incident.UpdatedAt,
            incident.AcknowledgedAt,
            incident.ResolvedAt,
            incident.Watchers
                .OrderBy(item => item.CreatedAt)
                .Select(item => new IncidentMemberSummary(
                    item.UserId,
                    "",
                    null,
                    null))
                .ToList(),
            incident.Events
                .OrderBy(item => item.CreatedAt)
                .ThenBy(item => item.Id)
                .Select(item => new IncidentEventSummary(
                    item.Id,
                    item.EventType,
                    item.Message,
                    item.ActorUserId,
                    item.CreatedAt))
                .ToList());

    private static IResult NotFound() =>
        Results.Ok(new ApiEnvelope<object>(
            BusinessCodes.NotFound,
            "事件不存在。",
            null));

    private static bool IsJsonObject(string value)
    {
        try
        {
            using var document = JsonDocument.Parse(value);
            return document.RootElement.ValueKind == JsonValueKind.Object;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static string StatusMessage(string status) =>
        status switch
        {
            "acknowledged" => "事件已确认。",
            "resolved" => "事件已解决。",
            _ => "事件已重新打开。",
        };
}
