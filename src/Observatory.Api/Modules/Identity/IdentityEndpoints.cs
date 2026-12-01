using System.Security.Claims;
using Observatory.Api.Contracts;
using Observatory.Api.Infrastructure.Endpoints;
using Observatory.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Observatory.Api.Modules.Identity;

public sealed class IdentityEndpoints : IEndpoint
{
    public static void MapEndpoint(IEndpointRouteBuilder app) =>
        MapAuthenticationEndpoints(app.MapGroup("/api/v1/auth"));

    private static RouteGroupBuilder MapAuthenticationEndpoints(RouteGroupBuilder group)
    {
        group.MapPost("/login", LoginAsync)
            .AllowAnonymous();
        group.MapPost("/refresh", RefreshAsync)
            .AllowAnonymous();
        group.MapPost("/logout", LogoutAsync).AllowAnonymous();
        group.MapGet("/me", MeAsync).RequireAuthorization();
        return group;
    }

    private static async Task<IResult> LoginAsync(
        LoginRequest request,
        AuthService auth,
        AuthRateLimiter rateLimiter,
        HttpContext http,
        CancellationToken cancellationToken)
    {
        if (!rateLimiter.TryAcquire(
                "login",
                AuthRateLimiter.NormalizeUserName(request.UserName)))
        {
            return RateLimited();
        }

        var result = await auth.LoginAsync(
            request.UserName,
            request.Password,
            GetDeviceFingerprint(http),
            cancellationToken);

        return Results.Ok(ApiEnvelope<AuthSession>.From(result));
    }

    private static async Task<IResult> RefreshAsync(
        RefreshRequest request,
        AuthService auth,
        AuthRateLimiter rateLimiter,
        HttpContext http,
        CancellationToken cancellationToken)
    {
        if (!rateLimiter.TryAcquire(
                "refresh",
                AuthRateLimiter.HashSecret(request.RefreshToken)))
        {
            return RateLimited();
        }

        var result = await auth.RefreshAsync(
            request.RefreshToken,
            GetDeviceFingerprint(http),
            cancellationToken);

        return Results.Ok(ApiEnvelope<AuthSession>.From(result));
    }

    private static async Task<IResult> LogoutAsync(
        RefreshRequest request,
        AuthService auth,
        CancellationToken cancellationToken)
    {
        await auth.RevokeAsync(request.RefreshToken, cancellationToken);
        return Results.Ok(new ApiEnvelope<object>(BusinessCodes.Ok, "ok", null));
    }

    private static async Task<IResult> MeAsync(
        ClaimsPrincipal principal,
        CurrentUserService currentUsers,
        PlatformDbContext db,
        CancellationToken cancellationToken)
    {
        var user = await currentUsers.ResolveAsync(principal, cancellationToken);
        if (user is null)
        {
            return Results.Ok(new ApiEnvelope<object>(
                BusinessCodes.Unauthorized,
                "会话已失效。",
                null));
        }

        var account = await db.Users.SingleAsync(
            item => item.Id == user.UserId,
            cancellationToken);
        var response = new SessionUserResponse(
            user.UserId,
            account.UserName,
            account.DisplayName,
            account.Email,
            user.IsPlatformAdmin,
            account.CreatedAt,
            user.TenantIds.OrderBy(item => item).ToArray());

        return Results.Ok(new ApiEnvelope<SessionUserResponse>(BusinessCodes.Ok, "ok", response));
    }

    private static string GetDeviceFingerprint(HttpContext context)
    {
        var userAgent = context.Request.Headers.UserAgent.ToString();
        var client = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        return $"{client}|{userAgent}";
    }

    private static IResult RateLimited() =>
        Results.Ok(new ApiEnvelope<object>(
            BusinessCodes.RateLimited,
            "请求过于频繁，请稍后重试。",
            null));
}

