using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using ObservePlatform.Api.Contracts;
using ObservePlatform.Api.Infrastructure.Persistence;
using ObservePlatform.Api.Infrastructure.Persistence.Entities;
using ObservePlatform.Api.Modules.Audit;
using ObservePlatform.Api.Modules.Identity;
using ObservePlatform.Api.Modules.Tenancy;

namespace ObservePlatform.Api.Modules.Incidents;

public sealed record CreateIncidentRequest(
    Guid TenantId,
    string Title,
    string? Description,
    string Severity,
    string? LabelsJson = null);

public sealed record ChangeIncidentStatusRequest(
    Guid TenantId,
    string Status,
    string? Message = null);

public sealed record AddIncidentCommentRequest(Guid TenantId, string Message);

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
    string Status,
    string Source,
    string LabelsJson,
    int EventCount,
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
    string Status,
    string Source,
    string LabelsJson,
    Guid CreatedByUserId,
    Guid? AcknowledgedByUserId,
    Guid? ResolvedByUserId,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    DateTimeOffset? AcknowledgedAt,
    DateTimeOffset? ResolvedAt,
    IReadOnlyList<IncidentEventSummary> Events);

public static class IncidentEndpoints
{
    private static readonly HashSet<string> Severities =
        new(StringComparer.OrdinalIgnoreCase) { "info", "warning", "critical" };

    private static readonly HashSet<string> Statuses =
        new(StringComparer.OrdinalIgnoreCase) { "open", "acknowledged", "resolved" };

    public static RouteGroupBuilder MapIncidentEndpoints(this RouteGroupBuilder group)
    {
        group.MapGet("/", ListAsync).RequireAuthorization();
        group.MapGet("/{incidentId:guid}", GetAsync).RequireAuthorization();
        group.MapPost("/", CreateAsync).RequireAuthorization();
        group.MapPatch("/{incidentId:guid}/status", ChangeStatusAsync).RequireAuthorization();
        group.MapPost("/{incidentId:guid}/comments", AddCommentAsync).RequireAuthorization();
        return group;
    }

    private static async Task<IResult> ListAsync(
        Guid? tenantId,
        string? status,
        string? severity,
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

        var incidents = await query
            .OrderByDescending(item => item.UpdatedAt)
            .Select(item => new IncidentSummary(
                item.Id,
                item.TenantId,
                item.Title,
                item.Severity,
                item.Status,
                item.Source,
                item.LabelsJson,
                item.Events.Count,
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
        var labelsJson = string.IsNullOrWhiteSpace(request.LabelsJson) ? "{}" : request.LabelsJson;
        if (title.Length is < 2 or > 200 ||
            description?.Length > 8000 ||
            !Severities.Contains(severity) ||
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
            incident.Status,
            incident.Source,
            incident.LabelsJson,
            incident.CreatedByUserId,
            incident.AcknowledgedByUserId,
            incident.ResolvedByUserId,
            incident.CreatedAt,
            incident.UpdatedAt,
            incident.AcknowledgedAt,
            incident.ResolvedAt,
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
