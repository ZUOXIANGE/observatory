using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Observatory.Api.Contracts;
using Observatory.Api.Infrastructure.Endpoints;
using Observatory.Api.Infrastructure.Persistence;
using Observatory.Api.Infrastructure.Persistence.Entities;
using Observatory.Api.Modules.Audit;
using Observatory.Api.Modules.Identity;
using Observatory.Api.Modules.Tenancy;

namespace Observatory.Api.Modules.Access;

public sealed record CreateAccessUserRequest(
    Guid TenantId,
    string UserName,
    string Password,
    string Role);

public sealed record ChangeAccessRoleRequest(Guid TenantId, string Role);

public sealed record CreateAccessGroupRequest(
    Guid TenantId,
    string Name,
    string? Description,
    string Role);

public sealed record AddGroupMemberRequest(Guid TenantId, Guid UserId);

public sealed record CreateApiTokenRequest(Guid TenantId, string Name, int? ExpiresInDays);

public sealed record ApiTokenCreated(
    Guid Id,
    string Name,
    string Prefix,
    string Token,
    DateTimeOffset CreatedAt,
    DateTimeOffset? ExpiresAt);

public sealed record ApiTokenSummary(
    Guid Id,
    string Name,
    string Prefix,
    DateTimeOffset CreatedAt,
    DateTimeOffset? ExpiresAt,
    DateTimeOffset? LastUsedAt,
    DateTimeOffset? RevokedAt);

public sealed record AccessUserSummary(
    Guid Id,
    string UserName,
    bool IsActive,
    bool IsPlatformAdmin,
    string Role,
    IReadOnlyList<string> Groups,
    DateTimeOffset CreatedAt);

public sealed record AccessGroupSummary(
    Guid Id,
    Guid TenantId,
    string Name,
    string? Description,
    string Role,
    int MemberCount,
    IReadOnlyList<AccessGroupMemberSummary> Members,
    DateTimeOffset CreatedAt);

public sealed record AccessGroupMemberSummary(
    Guid UserId,
    string UserName,
    DateTimeOffset JoinedAt);

public sealed record AuditLogSummary(
    long Id,
    Guid? UserId,
    string? UserName,
    string Action,
    string ResourceType,
    string? ResourceId,
    string Outcome,
    string? DetailJson,
    DateTimeOffset CreatedAt);

public sealed partial class AccessEndpoints : IEndpoint
{
    public static void MapEndpoint(IEndpointRouteBuilder app) =>
        MapAccessEndpoints(app.MapGroup("/api/v1/access"));

    private static RouteGroupBuilder MapAccessEndpoints(RouteGroupBuilder group)
    {
        group.MapGet("/users", ListUsersAsync).RequireAuthorization();
        group.MapPost("/users", CreateUserAsync).RequireAuthorization();
        group.MapPatch("/users/{userId:guid}/role", ChangeRoleAsync).RequireAuthorization();
        group.MapDelete("/users/{userId:guid}", RemoveUserAsync).RequireAuthorization();
        group.MapGet("/groups", ListGroupsAsync).RequireAuthorization();
        group.MapPost("/groups", CreateGroupAsync).RequireAuthorization();
        group.MapPatch("/groups/{groupId:guid}", ChangeGroupRoleAsync).RequireAuthorization();
        group.MapDelete("/groups/{groupId:guid}", DeleteGroupAsync).RequireAuthorization();
        group.MapPost("/groups/{groupId:guid}/members", AddGroupMemberAsync)
            .RequireAuthorization();
        group.MapDelete("/groups/{groupId:guid}/members/{userId:guid}", RemoveGroupMemberAsync)
            .RequireAuthorization();
        group.MapGet("/tokens", ListTokensAsync).RequireAuthorization();
        group.MapPost("/tokens", CreateTokenAsync).RequireAuthorization();
        group.MapDelete("/tokens/{tokenId:guid}", RevokeTokenAsync).RequireAuthorization();
        group.MapGet("/audit", ListAuditAsync).RequireAuthorization();
        return group;
    }

    private static async Task<IResult> ListUsersAsync(
        Guid? tenantId,
        ClaimsPrincipal principal,
        CurrentUserService currentUsers,
        TenantAccessService tenantAccess,
        PlatformDbContext db,
        CancellationToken cancellationToken)
    {
        var context = await ResolveAdminContextAsync(
            principal,
            tenantId,
            currentUsers,
            tenantAccess,
            cancellationToken);
        if (context.Error is not null)
        {
            return context.Error;
        }

        var tenant = context.Tenant!.Tenant;
        var bindings = await db.RoleBindings
            .AsNoTracking()
            .Where(item => item.TenantId == tenant.Id)
            .ToListAsync(cancellationToken);
        var groups = await db.AccessGroups
            .AsNoTracking()
            .Include(item => item.Members)
            .Where(item => item.TenantId == tenant.Id)
            .ToListAsync(cancellationToken);
        var userIds = bindings.Select(item => item.UserId)
            .Concat(groups.SelectMany(item => item.Members).Select(item => item.UserId))
            .Distinct()
            .ToHashSet();
        var users = await db.Users
            .AsNoTracking()
            .Where(item =>
                userIds.Contains(item.Id) ||
                (item.IsPlatformAdmin && item.IsActive))
            .OrderBy(item => item.UserName)
            .ToListAsync(cancellationToken);
        var groupNames = groups
            .SelectMany(item => item.Members.Select(member => new
            {
                member.UserId,
                item.Name,
            }))
            .GroupBy(item => item.UserId)
            .ToDictionary(
                group => group.Key,
                group => group.Select(item => item.Name)
                    .OrderBy(name => name, StringComparer.Ordinal)
                    .ToList());
        var roles = bindings
            .GroupBy(item => item.UserId)
            .ToDictionary(
                group => group.Key,
                group => group.MaxBy(item => RoleRank(item.Role))!.Role);

        var result = users.Select(user => new AccessUserSummary(
            user.Id,
            user.UserName,
            user.IsActive,
            user.IsPlatformAdmin,
            user.IsPlatformAdmin
                ? TenantRoleNames.Admin
                : roles.GetValueOrDefault(user.Id, string.Empty),
            groupNames.GetValueOrDefault(user.Id) ?? [],
            user.CreatedAt)).ToList();
        return Results.Ok(new ApiEnvelope<IReadOnlyList<AccessUserSummary>>(
            BusinessCodes.Ok,
            "ok",
            result));
    }

    private static async Task<IResult> CreateUserAsync(
        CreateAccessUserRequest request,
        ClaimsPrincipal principal,
        CurrentUserService currentUsers,
        TenantAccessService tenantAccess,
        PlatformDbContext db,
        IPasswordHasher passwordHasher,
        AuditBuffer audit,
        TimeProvider clock,
        CancellationToken cancellationToken)
    {
        var context = await ResolveAdminContextAsync(
            principal,
            request.TenantId,
            currentUsers,
            tenantAccess,
            cancellationToken);
        if (context.Error is not null)
        {
            return context.Error;
        }

        var userName = request.UserName.Trim();
        var role = TenantRoleNames.Normalize(request.Role);
        if (userName.Length is < 3 or > 100 ||
            !UserNamePattern().IsMatch(userName) ||
            request.Password.Length is < 12 or > 200 ||
            !TenantRoleNames.Allowed.Contains(role))
        {
            return Results.Ok(new ApiEnvelope<object>(
                BusinessCodes.InvalidRequest,
                "用户名称、密码或角色无效。",
                null));
        }

        var normalized = userName.ToUpperInvariant();
        if (await db.Users.AnyAsync(
                item => item.NormalizedUserName == normalized,
                cancellationToken))
        {
            return Results.Ok(new ApiEnvelope<object>(
                BusinessCodes.Conflict,
                "用户名已存在。",
                null));
        }

        var now = clock.GetUtcNow();
        var user = new UserAccount
        {
            Id = Guid.NewGuid(),
            UserName = userName,
            NormalizedUserName = normalized,
            PasswordHash = passwordHasher.Hash(request.Password),
            CreatedAt = now,
        };
        db.Users.Add(user);
        db.RoleBindings.Add(new RoleBinding
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            TenantId = request.TenantId,
            Role = role,
        });
        await db.SaveChangesAsync(cancellationToken);
        audit.Record(context.User!.UserId, request.TenantId, "access.user.create", "user",
            "allowed", user.Id.ToString());

        return Results.Ok(new ApiEnvelope<AccessUserSummary>(
            BusinessCodes.Ok,
            "ok",
            new AccessUserSummary(
                user.Id,
                user.UserName,
                user.IsActive,
                user.IsPlatformAdmin,
                role,
                [],
                user.CreatedAt)));
    }

    private static async Task<IResult> ChangeRoleAsync(
        Guid userId,
        ChangeAccessRoleRequest request,
        ClaimsPrincipal principal,
        CurrentUserService currentUsers,
        TenantAccessService tenantAccess,
        PlatformDbContext db,
        AuditBuffer audit,
        CancellationToken cancellationToken)
    {
        var context = await ResolveAdminContextAsync(
            principal,
            request.TenantId,
            currentUsers,
            tenantAccess,
            cancellationToken);
        if (context.Error is not null)
        {
            return context.Error;
        }
        var role = TenantRoleNames.Normalize(request.Role);
        if (!TenantRoleNames.Allowed.Contains(role))
        {
            return Results.Ok(new ApiEnvelope<object>(
                BusinessCodes.InvalidRequest,
                "租户角色无效。",
                null));
        }

        if (await db.Users.AnyAsync(
                item => item.Id == userId && item.IsPlatformAdmin,
                cancellationToken))
        {
            return Results.Ok(new ApiEnvelope<object>(
                BusinessCodes.InvalidRequest,
                "平台管理员拥有全部租户访问权限，角色由平台管理员身份决定。",
                null));
        }

        var binding = await db.RoleBindings.SingleOrDefaultAsync(
            item => item.UserId == userId && item.TenantId == request.TenantId,
            cancellationToken);
        if (binding is null)
        {
            return Results.Ok(new ApiEnvelope<object>(
                BusinessCodes.NotFound,
                "该用户不属于当前租户。",
                null));
        }

        if (userId == context.User!.UserId &&
            role != TenantRoleNames.Admin &&
            !context.User.IsPlatformAdmin)
        {
            return Results.Ok(new ApiEnvelope<object>(
                BusinessCodes.InvalidRequest,
                "不能移除自己的租户管理员角色。",
                null));
        }

        binding.Role = role;
        await db.SaveChangesAsync(cancellationToken);
        audit.Record(context.User.UserId, request.TenantId, "access.user.role", "user",
            "allowed", userId.ToString());
        return Results.Ok(new ApiEnvelope<object>(
            BusinessCodes.Ok,
            "ok",
            new { userId, role }));
    }

    private static async Task<IResult> RemoveUserAsync(
        Guid userId,
        Guid tenantId,
        ClaimsPrincipal principal,
        CurrentUserService currentUsers,
        TenantAccessService tenantAccess,
        PlatformDbContext db,
        AuditBuffer audit,
        CancellationToken cancellationToken)
    {
        var context = await ResolveAdminContextAsync(
            principal,
            tenantId,
            currentUsers,
            tenantAccess,
            cancellationToken);
        if (context.Error is not null)
        {
            return context.Error;
        }
        if (userId == context.User!.UserId && !context.User.IsPlatformAdmin)
        {
            return Results.Ok(new ApiEnvelope<object>(
                BusinessCodes.InvalidRequest,
                "不能移除自己的租户访问权限。",
                null));
        }
        if (await db.Users.AnyAsync(
                item => item.Id == userId && item.IsPlatformAdmin,
                cancellationToken))
        {
            return Results.Ok(new ApiEnvelope<object>(
                BusinessCodes.InvalidRequest,
                "平台管理员拥有全部租户访问权限，不能从单个租户中移除。",
                null));
        }

        var bindings = await db.RoleBindings
            .Where(item => item.TenantId == tenantId && item.UserId == userId)
            .ToListAsync(cancellationToken);
        var tenantGroupIds = await db.AccessGroups
            .Where(item => item.TenantId == tenantId)
            .Select(item => item.Id)
            .ToListAsync(cancellationToken);
        var memberships = await db.AccessGroupMembers
            .Where(item => item.UserId == userId && tenantGroupIds.Contains(item.GroupId))
            .ToListAsync(cancellationToken);
        if (bindings.Count == 0 && memberships.Count == 0)
        {
            return Results.Ok(new ApiEnvelope<object>(
                BusinessCodes.NotFound,
                "该用户不属于当前租户。",
                null));
        }

        db.RoleBindings.RemoveRange(bindings);
        db.AccessGroupMembers.RemoveRange(memberships);
        await db.SaveChangesAsync(cancellationToken);
        audit.Record(context.User.UserId, tenantId, "access.user.remove", "user",
            "allowed", userId.ToString());
        return Results.Ok(new ApiEnvelope<object>(BusinessCodes.Ok, "ok", new { userId }));
    }

    private static async Task<IResult> ListGroupsAsync(
        Guid? tenantId,
        ClaimsPrincipal principal,
        CurrentUserService currentUsers,
        TenantAccessService tenantAccess,
        PlatformDbContext db,
        CancellationToken cancellationToken)
    {
        var context = await ResolveAdminContextAsync(
            principal,
            tenantId,
            currentUsers,
            tenantAccess,
            cancellationToken);
        if (context.Error is not null)
        {
            return context.Error;
        }

        var groups = await db.AccessGroups
            .AsNoTracking()
            .Include(item => item.Members)
            .Where(item => item.TenantId == context.Tenant!.Tenant.Id)
            .OrderBy(item => item.Name)
            .ToListAsync(cancellationToken);
        var userIds = groups.SelectMany(item => item.Members)
            .Select(item => item.UserId)
            .Distinct()
            .ToHashSet();
        var users = await db.Users
            .AsNoTracking()
            .Where(item => userIds.Contains(item.Id))
            .ToDictionaryAsync(item => item.Id, item => item.UserName, cancellationToken);

        var result = groups.Select(group => new AccessGroupSummary(
            group.Id,
            group.TenantId,
            group.Name,
            group.Description,
            group.Role,
            group.Members.Count,
            group.Members
                .OrderBy(item => item.CreatedAt)
                .Select(item => new AccessGroupMemberSummary(
                    item.UserId,
                    users.GetValueOrDefault(item.UserId, item.UserId.ToString()),
                    item.CreatedAt))
                .ToList(),
            group.CreatedAt)).ToList();
        return Results.Ok(new ApiEnvelope<IReadOnlyList<AccessGroupSummary>>(
            BusinessCodes.Ok,
            "ok",
            result));
    }

    private static async Task<IResult> CreateGroupAsync(
        CreateAccessGroupRequest request,
        ClaimsPrincipal principal,
        CurrentUserService currentUsers,
        TenantAccessService tenantAccess,
        PlatformDbContext db,
        AuditBuffer audit,
        TimeProvider clock,
        CancellationToken cancellationToken)
    {
        var context = await ResolveAdminContextAsync(
            principal,
            request.TenantId,
            currentUsers,
            tenantAccess,
            cancellationToken);
        if (context.Error is not null)
        {
            return context.Error;
        }

        var name = request.Name.Trim();
        var role = TenantRoleNames.Normalize(request.Role);
        var description = string.IsNullOrWhiteSpace(request.Description)
            ? null
            : request.Description.Trim();
        if (name.Length is < 2 or > 120 ||
            description?.Length > 1000 ||
            !TenantRoleNames.Allowed.Contains(role))
        {
            return Results.Ok(new ApiEnvelope<object>(
                BusinessCodes.InvalidRequest,
                "用户组参数无效。",
                null));
        }
        if (await db.AccessGroups.AnyAsync(
                item => item.TenantId == request.TenantId && item.Name == name,
                cancellationToken))
        {
            return Results.Ok(new ApiEnvelope<object>(
                BusinessCodes.Conflict,
                "同名用户组已存在。",
                null));
        }

        var group = new AccessGroup
        {
            Id = Guid.NewGuid(),
            TenantId = request.TenantId,
            Name = name,
            Description = description,
            Role = role,
            CreatedAt = clock.GetUtcNow(),
        };
        db.AccessGroups.Add(group);
        await db.SaveChangesAsync(cancellationToken);
        audit.Record(context.User!.UserId, request.TenantId, "access.group.create", "group",
            "allowed", group.Id.ToString());
        return Results.Ok(new ApiEnvelope<AccessGroupSummary>(
            BusinessCodes.Ok,
            "ok",
            new AccessGroupSummary(
                group.Id,
                group.TenantId,
                group.Name,
                group.Description,
                group.Role,
                0,
                [],
                group.CreatedAt)));
    }

    private static async Task<IResult> ChangeGroupRoleAsync(
        Guid groupId,
        ChangeAccessRoleRequest request,
        ClaimsPrincipal principal,
        CurrentUserService currentUsers,
        TenantAccessService tenantAccess,
        PlatformDbContext db,
        AuditBuffer audit,
        CancellationToken cancellationToken)
    {
        var context = await ResolveAdminContextAsync(
            principal,
            request.TenantId,
            currentUsers,
            tenantAccess,
            cancellationToken);
        if (context.Error is not null)
        {
            return context.Error;
        }

        var role = TenantRoleNames.Normalize(request.Role);
        if (!TenantRoleNames.Allowed.Contains(role))
        {
            return Results.Ok(new ApiEnvelope<object>(
                BusinessCodes.InvalidRequest,
                "用户组角色无效。",
                null));
        }
        var group = await db.AccessGroups.SingleOrDefaultAsync(
            item => item.Id == groupId && item.TenantId == request.TenantId,
            cancellationToken);
        if (group is null)
        {
            return Results.Ok(new ApiEnvelope<object>(
                BusinessCodes.NotFound,
                "用户组不存在。",
                null));
        }

        group.Role = role;
        await db.SaveChangesAsync(cancellationToken);
        audit.Record(context.User!.UserId, request.TenantId, "access.group.role", "group",
            "allowed", group.Id.ToString());
        return Results.Ok(new ApiEnvelope<object>(
            BusinessCodes.Ok,
            "ok",
            new { groupId, role }));
    }

    private static async Task<IResult> DeleteGroupAsync(
        Guid groupId,
        Guid tenantId,
        ClaimsPrincipal principal,
        CurrentUserService currentUsers,
        TenantAccessService tenantAccess,
        PlatformDbContext db,
        AuditBuffer audit,
        CancellationToken cancellationToken)
    {
        var context = await ResolveAdminContextAsync(
            principal,
            tenantId,
            currentUsers,
            tenantAccess,
            cancellationToken);
        if (context.Error is not null)
        {
            return context.Error;
        }
        var group = await db.AccessGroups.SingleOrDefaultAsync(
            item => item.Id == groupId && item.TenantId == tenantId,
            cancellationToken);
        if (group is null)
        {
            return Results.Ok(new ApiEnvelope<object>(
                BusinessCodes.NotFound,
                "用户组不存在。",
                null));
        }

        db.AccessGroups.Remove(group);
        await db.SaveChangesAsync(cancellationToken);
        audit.Record(context.User!.UserId, tenantId, "access.group.delete", "group",
            "allowed", groupId.ToString());
        return Results.Ok(new ApiEnvelope<object>(BusinessCodes.Ok, "ok", new { groupId }));
    }

    private static async Task<IResult> AddGroupMemberAsync(
        Guid groupId,
        AddGroupMemberRequest request,
        ClaimsPrincipal principal,
        CurrentUserService currentUsers,
        TenantAccessService tenantAccess,
        PlatformDbContext db,
        AuditBuffer audit,
        TimeProvider clock,
        CancellationToken cancellationToken)
    {
        var context = await ResolveAdminContextAsync(
            principal,
            request.TenantId,
            currentUsers,
            tenantAccess,
            cancellationToken);
        if (context.Error is not null)
        {
            return context.Error;
        }
        var group = await db.AccessGroups.SingleOrDefaultAsync(
            item => item.Id == groupId && item.TenantId == request.TenantId,
            cancellationToken);
        if (group is null)
        {
            return Results.Ok(new ApiEnvelope<object>(
                BusinessCodes.NotFound,
                "用户组不存在。",
                null));
        }
        if (!await db.Users.AnyAsync(
                item => item.Id == request.UserId && item.IsActive,
                cancellationToken))
        {
            return Results.Ok(new ApiEnvelope<object>(
                BusinessCodes.NotFound,
                "用户不存在或已停用。",
                null));
        }
        if (await db.AccessGroupMembers.AnyAsync(
                item => item.GroupId == groupId && item.UserId == request.UserId,
                cancellationToken))
        {
            return Results.Ok(new ApiEnvelope<object>(
                BusinessCodes.Conflict,
                "用户已在该组中。",
                null));
        }

        db.AccessGroupMembers.Add(new AccessGroupMember
        {
            GroupId = groupId,
            UserId = request.UserId,
            CreatedAt = clock.GetUtcNow(),
        });
        await db.SaveChangesAsync(cancellationToken);
        audit.Record(context.User!.UserId, request.TenantId, "access.group.member.add", "group",
            "allowed", $"{groupId}:{request.UserId}");
        return Results.Ok(new ApiEnvelope<object>(
            BusinessCodes.Ok,
            "ok",
            new { groupId, request.UserId }));
    }

    private static async Task<IResult> RemoveGroupMemberAsync(
        Guid groupId,
        Guid userId,
        Guid tenantId,
        ClaimsPrincipal principal,
        CurrentUserService currentUsers,
        TenantAccessService tenantAccess,
        PlatformDbContext db,
        AuditBuffer audit,
        CancellationToken cancellationToken)
    {
        var context = await ResolveAdminContextAsync(
            principal,
            tenantId,
            currentUsers,
            tenantAccess,
            cancellationToken);
        if (context.Error is not null)
        {
            return context.Error;
        }
        var groupExists = await db.AccessGroups.AnyAsync(
            item => item.Id == groupId && item.TenantId == tenantId,
            cancellationToken);
        if (!groupExists)
        {
            return Results.Ok(new ApiEnvelope<object>(
                BusinessCodes.NotFound,
                "用户组不存在。",
                null));
        }
        var member = await db.AccessGroupMembers.SingleOrDefaultAsync(
            item => item.GroupId == groupId && item.UserId == userId,
            cancellationToken);
        if (member is null)
        {
            return Results.Ok(new ApiEnvelope<object>(
                BusinessCodes.NotFound,
                "成员不存在。",
                null));
        }
        db.AccessGroupMembers.Remove(member);
        await db.SaveChangesAsync(cancellationToken);
        audit.Record(context.User!.UserId, tenantId, "access.group.member.remove", "group",
            "allowed", $"{groupId}:{userId}");
        return Results.Ok(new ApiEnvelope<object>(
            BusinessCodes.Ok,
            "ok",
            new { groupId, userId }));
    }

    private static async Task<IResult> ListAuditAsync(
        Guid? tenantId,
        int? limit,
        ClaimsPrincipal principal,
        CurrentUserService currentUsers,
        TenantAccessService tenantAccess,
        PlatformDbContext db,
        CancellationToken cancellationToken)
    {
        var context = await ResolveAdminContextAsync(
            principal,
            tenantId,
            currentUsers,
            tenantAccess,
            cancellationToken);
        if (context.Error is not null)
        {
            return context.Error;
        }
        var take = Math.Clamp(limit ?? 100, 1, 500);
        var rows = await db.AuditLogs
            .AsNoTracking()
            .Where(item => item.TenantId == context.Tenant!.Tenant.Id)
            .OrderByDescending(item => item.CreatedAt)
            .Take(take)
            .ToListAsync(cancellationToken);
        var userIds = rows
            .Where(item => item.UserId is not null)
            .Select(item => item.UserId!.Value)
            .Distinct()
            .ToHashSet();
        var users = await db.Users
            .AsNoTracking()
            .Where(item => userIds.Contains(item.Id))
            .ToDictionaryAsync(item => item.Id, item => item.UserName, cancellationToken);
        var result = rows.Select(item => new AuditLogSummary(
            item.Id,
            item.UserId,
            item.UserId is null ? null : users.GetValueOrDefault(item.UserId.Value),
            item.Action,
            item.ResourceType,
            item.ResourceId,
            item.Outcome,
            item.DetailJson,
            item.CreatedAt)).ToList();
        return Results.Ok(new ApiEnvelope<IReadOnlyList<AuditLogSummary>>(
            BusinessCodes.Ok,
            "ok",
            result));
    }

    private static async Task<IResult> ListTokensAsync(
        Guid? tenantId,
        ClaimsPrincipal principal,
        CurrentUserService currentUsers,
        TenantAccessService tenantAccess,
        PlatformDbContext db,
        CancellationToken cancellationToken)
    {
        var context = await ResolveAdminContextAsync(
            principal,
            tenantId,
            currentUsers,
            tenantAccess,
            cancellationToken);
        if (context.Error is not null)
        {
            return context.Error;
        }

        var tokens = await db.ApiTokens
            .AsNoTracking()
            .Where(item => item.TenantId == context.Tenant!.Tenant.Id)
            .OrderByDescending(item => item.CreatedAt)
            .Select(item => new ApiTokenSummary(
                item.Id,
                item.Name,
                item.Prefix,
                item.CreatedAt,
                item.ExpiresAt,
                item.LastUsedAt,
                item.RevokedAt))
            .ToListAsync(cancellationToken);
        return Results.Ok(new ApiEnvelope<IReadOnlyList<ApiTokenSummary>>(
            BusinessCodes.Ok,
            "ok",
            tokens));
    }

    private static async Task<IResult> CreateTokenAsync(
        CreateApiTokenRequest request,
        ClaimsPrincipal principal,
        CurrentUserService currentUsers,
        TenantAccessService tenantAccess,
        PlatformDbContext db,
        AuditBuffer audit,
        TimeProvider clock,
        CancellationToken cancellationToken)
    {
        var context = await ResolveAdminContextAsync(
            principal,
            request.TenantId,
            currentUsers,
            tenantAccess,
            cancellationToken);
        if (context.Error is not null)
        {
            return context.Error;
        }
        var name = request.Name.Trim();
        if (name.Length is < 2 or > 120 ||
            request.ExpiresInDays is < 1 or > 365)
        {
            return Results.Ok(new ApiEnvelope<object>(
                BusinessCodes.InvalidRequest,
                "Token 名称或有效期无效。",
                null));
        }

        var raw = $"obsy_{Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant()}";
        var now = clock.GetUtcNow();
        var token = new ApiToken
        {
            Id = Guid.NewGuid(),
            TenantId = request.TenantId,
            Name = name,
            Prefix = raw[..12],
            TokenHash = HashToken(raw),
            CreatedByUserId = context.User!.UserId,
            CreatedAt = now,
            ExpiresAt = request.ExpiresInDays is null
                ? null
                : now.AddDays(request.ExpiresInDays.Value),
        };
        db.ApiTokens.Add(token);
        await db.SaveChangesAsync(cancellationToken);
        audit.Record(context.User.UserId, request.TenantId, "access.token.create", "api_token",
            "allowed", token.Id.ToString());
        return Results.Ok(new ApiEnvelope<ApiTokenCreated>(
            BusinessCodes.Ok,
            "ok",
            new ApiTokenCreated(
                token.Id,
                token.Name,
                token.Prefix,
                raw,
                token.CreatedAt,
                token.ExpiresAt)));
    }

    private static async Task<IResult> RevokeTokenAsync(
        Guid tokenId,
        Guid tenantId,
        ClaimsPrincipal principal,
        CurrentUserService currentUsers,
        TenantAccessService tenantAccess,
        PlatformDbContext db,
        AuditBuffer audit,
        TimeProvider clock,
        CancellationToken cancellationToken)
    {
        var context = await ResolveAdminContextAsync(
            principal,
            tenantId,
            currentUsers,
            tenantAccess,
            cancellationToken);
        if (context.Error is not null)
        {
            return context.Error;
        }
        var token = await db.ApiTokens.SingleOrDefaultAsync(
            item => item.Id == tokenId && item.TenantId == tenantId,
            cancellationToken);
        if (token is null)
        {
            return Results.Ok(new ApiEnvelope<object>(
                BusinessCodes.NotFound,
                "Token 不存在。",
                null));
        }
        token.RevokedAt ??= clock.GetUtcNow();
        await db.SaveChangesAsync(cancellationToken);
        audit.Record(context.User!.UserId, tenantId, "access.token.revoke", "api_token",
            "allowed", tokenId.ToString());
        return Results.Ok(new ApiEnvelope<object>(BusinessCodes.Ok, "ok", new { tokenId }));
    }

    private static async Task<(AuthenticatedUser? User, TenantAccess? Tenant, IResult? Error)>
        ResolveAdminContextAsync(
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
        if (!tenant.IsSuccess)
        {
            return (user, null, Results.Ok(new ApiEnvelope<object>(
                tenant.Code,
                tenant.Message,
                null)));
        }
        if (!user.CanWriteTenant(tenant.Value!.Tenant.Id))
        {
            return (user, tenant.Value, Results.Ok(new ApiEnvelope<object>(
                BusinessCodes.Forbidden,
                "需要租户管理员权限。",
                null)));
        }
        return (user, tenant.Value, null);
    }

    private static int RoleRank(string role) =>
        role switch
        {
            TenantRoleNames.Admin => 3,
            TenantRoleNames.Editor => 2,
            TenantRoleNames.Viewer => 1,
            _ => 0,
        };

    [GeneratedRegex("^[a-zA-Z0-9][a-zA-Z0-9._-]{2,99}$", RegexOptions.CultureInvariant)]
    private static partial Regex UserNamePattern();

    private static string HashToken(string token) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token))).ToLowerInvariant();
}
