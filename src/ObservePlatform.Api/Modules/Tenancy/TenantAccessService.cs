using Microsoft.EntityFrameworkCore;
using ObservePlatform.Api.Contracts;
using ObservePlatform.Api.Infrastructure.Persistence;
using ObservePlatform.Api.Modules.Identity;

namespace ObservePlatform.Api.Modules.Tenancy;

public sealed record TenantAccess(TenantRecord Tenant);

public sealed record TenantRecord(
    Guid Id,
    string Name,
    string Slug,
    string StorageDatabase,
    bool IsActive);

public sealed class TenantAccessService(PlatformDbContext db)
{
    public async Task<OperationResult<TenantAccess>> ResolveAsync(
        AuthenticatedUser user,
        Guid? requestedTenantId,
        CancellationToken cancellationToken)
    {
        Guid tenantId;
        if (requestedTenantId is not null)
        {
            tenantId = requestedTenantId.Value;
        }
        else if (user.IsPlatformAdmin)
        {
            return OperationResult<TenantAccess>.Failure(
                BusinessCodes.QueryShapeRequired,
                "平台管理员必须显式选择租户。");
        }
        else if (user.TenantIds.Count == 1)
        {
            tenantId = user.TenantIds.Single();
        }
        else
        {
            return OperationResult<TenantAccess>.Failure(
                BusinessCodes.QueryShapeRequired,
                "请显式选择租户。");
        }

        if (!TenantAccessPolicy.CanAccess(user, tenantId))
        {
            return OperationResult<TenantAccess>.Failure(
                BusinessCodes.TenantForbidden,
                "无权访问该租户。");
        }

        var tenant = await db.Tenants.SingleOrDefaultAsync(
            item => item.Id == tenantId && item.IsActive,
            cancellationToken);
        if (tenant is null)
        {
            return OperationResult<TenantAccess>.Failure(
                BusinessCodes.TenantForbidden,
                "租户不存在或已停用。");
        }

        return OperationResult<TenantAccess>.Success(
            new TenantAccess(new TenantRecord(
                tenant.Id,
                tenant.Name,
                tenant.Slug,
                tenant.StorageDatabase,
                tenant.IsActive)));
    }
}

