using Microsoft.EntityFrameworkCore;
using Observatory.Api.Infrastructure.Persistence;
using Observatory.Api.Infrastructure.Persistence.Entities;

namespace Observatory.IntegrationTests.Metadata;

public sealed class ModelMappingTests
{
    [Fact]
    public void Tenant_storage_database_is_required_and_unique()
    {
        using var context = CreateContext();

        var property = context.Model.FindEntityType(typeof(Tenant))!
            .FindProperty(nameof(Tenant.StorageDatabase))!;

        Assert.False(property.IsNullable);
        Assert.Contains(property.GetContainingIndexes(), index => index.IsUnique);
    }

    [Fact]
    public void User_name_is_required_and_unique()
    {
        using var context = CreateContext();

        var property = context.Model.FindEntityType(typeof(UserAccount))!
            .FindProperty(nameof(UserAccount.NormalizedUserName))!;

        Assert.False(property.IsNullable);
        Assert.Contains(property.GetContainingIndexes(), index => index.IsUnique);
    }

    private static PlatformDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<PlatformDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        return new PlatformDbContext(options);
    }
}
