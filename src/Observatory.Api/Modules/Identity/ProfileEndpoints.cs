using System.Net.Mail;
using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Observatory.Api.Contracts;
using Observatory.Api.Infrastructure.Endpoints;
using Observatory.Api.Infrastructure.Persistence;
using Observatory.Api.Modules.Audit;

namespace Observatory.Api.Modules.Identity;

public sealed record UserTenantMembershipResponse(
    Guid TenantId,
    string TenantName,
    string Role,
    string AccessSource);

public sealed record UserProfileResponse(
    Guid UserId,
    string UserName,
    string? DisplayName,
    string? Email,
    bool IsPlatformAdmin,
    bool IsActive,
    DateTimeOffset CreatedAt,
    IReadOnlyList<UserTenantMembershipResponse> TenantMemberships);

public sealed record UpdateProfileRequest(string? DisplayName, string? Email);

public sealed record ChangePasswordRequest(string CurrentPassword, string NewPassword);

public sealed record ChangePasswordResponse(int RevokedSessions);

public sealed class ProfileEndpoints : IEndpoint
{
    public static void MapEndpoint(IEndpointRouteBuilder app) =>
        MapProfileEndpoints(app.MapGroup("/api/v1/profile"));

    private static RouteGroupBuilder MapProfileEndpoints(RouteGroupBuilder group)
    {
        group.MapGet("/", GetAsync).RequireAuthorization();
        group.MapPatch("/", UpdateAsync).RequireAuthorization();
        group.MapPost("/password", ChangePasswordAsync).RequireAuthorization();
        return group;
    }

    private static async Task<IResult> GetAsync(
        ClaimsPrincipal principal,
        CurrentUserService currentUsers,
        PlatformDbContext db,
        CancellationToken cancellationToken)
    {
        var resolved = await currentUsers.ResolveAsync(principal, cancellationToken);
        if (resolved is null)
        {
            return Unauthorized();
        }

        return Results.Ok(new ApiEnvelope<UserProfileResponse>(
            BusinessCodes.Ok,
            "ok",
            await BuildProfileAsync(resolved.UserId, db, cancellationToken)));
    }

    private static async Task<IResult> UpdateAsync(
        UpdateProfileRequest request,
        ClaimsPrincipal principal,
        CurrentUserService currentUsers,
        PlatformDbContext db,
        AuditBuffer audit,
        CancellationToken cancellationToken)
    {
        var resolved = await currentUsers.ResolveAsync(principal, cancellationToken);
        if (resolved is null)
        {
            return Unauthorized();
        }

        var displayName = string.IsNullOrWhiteSpace(request.DisplayName)
            ? null
            : request.DisplayName.Trim();
        if (displayName is { Length: > 100 })
        {
            return Invalid("显示名称不能超过 100 个字符。");
        }

        var email = string.IsNullOrWhiteSpace(request.Email)
            ? null
            : request.Email.Trim().ToLowerInvariant();
        if (email is not null &&
            (email.Length > 254 || !MailAddress.TryCreate(email, out _)))
        {
            return Invalid("邮箱格式无效。");
        }

        var account = await db.Users.SingleAsync(
            item => item.Id == resolved.UserId,
            cancellationToken);
        if (email is not null &&
            await db.Users.AnyAsync(
                item => item.Id != account.Id && item.Email == email,
                cancellationToken))
        {
            return Results.Ok(new ApiEnvelope<object>(
                BusinessCodes.Conflict,
                "该邮箱已被其他账号使用。",
                null));
        }

        account.DisplayName = displayName;
        account.Email = email;
        await db.SaveChangesAsync(cancellationToken);
        audit.Record(
            resolved.UserId,
            null,
            "profile.update",
            "user",
            "allowed",
            account.Id.ToString());

        return Results.Ok(new ApiEnvelope<UserProfileResponse>(
            BusinessCodes.Ok,
            "ok",
            await BuildProfileAsync(resolved.UserId, db, cancellationToken)));
    }

    private static async Task<IResult> ChangePasswordAsync(
        ChangePasswordRequest request,
        ClaimsPrincipal principal,
        CurrentUserService currentUsers,
        PlatformDbContext db,
        IPasswordHasher passwordHasher,
        AuditBuffer audit,
        TimeProvider clock,
        CancellationToken cancellationToken)
    {
        var resolved = await currentUsers.ResolveAsync(principal, cancellationToken);
        if (resolved is null)
        {
            return Unauthorized();
        }

        if (string.IsNullOrWhiteSpace(request.CurrentPassword) ||
            string.IsNullOrWhiteSpace(request.NewPassword) ||
            request.NewPassword.Length is < 12 or > 200)
        {
            return Invalid("新密码长度必须为 12 到 200 个字符。");
        }

        var account = await db.Users.SingleAsync(
            item => item.Id == resolved.UserId,
            cancellationToken);
        if (!passwordHasher.Verify(account.PasswordHash, request.CurrentPassword))
        {
            return Invalid("当前密码不正确。");
        }
        if (passwordHasher.Verify(account.PasswordHash, request.NewPassword))
        {
            return Invalid("新密码不能与当前密码相同。");
        }

        var currentSessionId = Guid.TryParse(
            principal.FindFirstValue("sid"),
            out var parsedSessionId)
            ? parsedSessionId
            : Guid.Empty;
        var now = clock.GetUtcNow();
        var otherSessions = await db.RefreshSessions
            .Where(item =>
                item.UserId == account.Id &&
                item.Id != currentSessionId &&
                item.RevokedAt == null)
            .ToListAsync(cancellationToken);
        foreach (var session in otherSessions)
        {
            session.RevokedAt = now;
        }

        account.PasswordHash = passwordHasher.Hash(request.NewPassword);
        account.SecurityStamp++;
        await db.SaveChangesAsync(cancellationToken);
        audit.Record(
            resolved.UserId,
            null,
            "profile.password.change",
            "user",
            "allowed",
            account.Id.ToString());

        return Results.Ok(new ApiEnvelope<ChangePasswordResponse>(
            BusinessCodes.Ok,
            "ok",
            new ChangePasswordResponse(otherSessions.Count)));
    }

    private static async Task<UserProfileResponse> BuildProfileAsync(
        Guid userId,
        PlatformDbContext db,
        CancellationToken cancellationToken)
    {
        var account = await db.Users
            .AsNoTracking()
            .SingleAsync(item => item.Id == userId, cancellationToken);
        var direct = await (
            from binding in db.RoleBindings.AsNoTracking()
            join tenant in db.Tenants.AsNoTracking() on binding.TenantId equals tenant.Id
            where binding.UserId == userId
            select new MembershipCandidate(
                tenant.Id,
                tenant.Name,
                binding.Role,
                false))
            .ToListAsync(cancellationToken);
        var throughGroups = await (
            from member in db.AccessGroupMembers.AsNoTracking()
            join accessGroup in db.AccessGroups.AsNoTracking()
                on member.GroupId equals accessGroup.Id
            join tenant in db.Tenants.AsNoTracking()
                on accessGroup.TenantId equals tenant.Id
            where member.UserId == userId
            select new MembershipCandidate(
                tenant.Id,
                tenant.Name,
                accessGroup.Role,
                true))
            .ToListAsync(cancellationToken);

        var memberships = direct
            .Concat(throughGroups)
            .GroupBy(item => new { item.TenantId, item.TenantName })
            .Select(group =>
            {
                var role = group
                    .OrderByDescending(item => RoleRank(item.Role))
                    .First()
                    .Role;
                var sources = group
                    .Select(item => item.ViaGroup ? "用户组" : "直接授权")
                    .Distinct()
                    .OrderBy(item => item, StringComparer.Ordinal)
                    .ToArray();
                return new UserTenantMembershipResponse(
                    group.Key.TenantId,
                    group.Key.TenantName,
                    role,
                    string.Join(" / ", sources));
            })
            .OrderBy(item => item.TenantName, StringComparer.Ordinal)
            .ToArray();

        return new UserProfileResponse(
            account.Id,
            account.UserName,
            account.DisplayName,
            account.Email,
            account.IsPlatformAdmin,
            account.IsActive,
            account.CreatedAt,
            memberships);
    }

    private static int RoleRank(string role) =>
        role switch
        {
            "TenantAdmin" => 3,
            "TenantEditor" => 2,
            "TenantViewer" => 1,
            _ => 0,
        };

    private static IResult Unauthorized() =>
        Results.Ok(new ApiEnvelope<object>(
            BusinessCodes.Unauthorized,
            "会话已失效。",
            null));

    private static IResult Invalid(string message) =>
        Results.Ok(new ApiEnvelope<object>(
            BusinessCodes.InvalidRequest,
            message,
            null));

    private sealed record MembershipCandidate(
        Guid TenantId,
        string TenantName,
        string Role,
        bool ViaGroup);
}
