using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using ObservePlatform.Api.Infrastructure.Persistence;
using ObservePlatform.Api.Modules.Identity;

namespace ObservePlatform.IntegrationTests.Api;

public sealed class ApiWebApplicationFactory : WebApplicationFactory<Program>
{
    public const string AdminPassword = "CorrectHorseBatteryStaple!";
    private readonly string _databaseName = $"observe-platform-{Guid.NewGuid():N}";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.ConfigureAppConfiguration((_, configuration) =>
        {
            configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Auth:Issuer"] = "observe-platform-tests",
                ["Auth:Audience"] = "observe-platform-tests",
                ["Auth:SigningKey"] = "integration-test-signing-key-at-least-thirty-two-bytes",
                ["ConnectionStrings:Platform"] = "Host=localhost;Database=unused",
            });
        });
        builder.ConfigureServices(services =>
        {
            services.RemoveAll<DbContextOptions<PlatformDbContext>>();
            services.AddDbContext<PlatformDbContext>(options =>
                options.UseInMemoryDatabase(_databaseName));

        });
    }
}

