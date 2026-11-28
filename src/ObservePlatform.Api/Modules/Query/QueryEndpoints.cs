using System.Security.Claims;
using ObservePlatform.Api.Contracts;
using ObservePlatform.Api.Modules.Identity;

namespace ObservePlatform.Api.Modules.Query;

public static class QueryEndpoints
{
    public static RouteGroupBuilder MapQueryEndpoints(this RouteGroupBuilder group)
    {
        group.MapPost("/query", ExecuteTemplateAsync).RequireAuthorization();
        group.MapPost("/admin/query/sql", ExecuteAdminSqlAsync).RequireAuthorization();
        return group;
    }

    private static async Task<IResult> ExecuteTemplateAsync(
        TelemetryQueryRequest request,
        ClaimsPrincipal principal,
        CurrentUserService currentUsers,
        TelemetryQueryService queryService,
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

        var result = await queryService.ExecuteTemplateAsync(user, request, cancellationToken);
        return Results.Ok(ApiEnvelope<TelemetryQueryResult>.From(result));
    }

    private static async Task<IResult> ExecuteAdminSqlAsync(
        AdminSqlRequest request,
        ClaimsPrincipal principal,
        CurrentUserService currentUsers,
        TelemetryQueryService queryService,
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

        var result = await queryService.ExecuteAdminSqlAsync(user, request, cancellationToken);
        return Results.Ok(ApiEnvelope<TelemetryQueryResult>.From(result));
    }
}

