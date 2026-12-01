using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Observatory.Api.Infrastructure.Persistence;
using Observatory.Api.Modules.Identity;

namespace Observatory.IntegrationTests.Api;

public sealed class ApiWebApplicationFactory : WebApplicationFactory<Program>
{
    public const string AdminPassword = "CorrectHorseBatteryStaple!";
    private readonly string _databaseName = $"observatory-{Guid.NewGuid():N}";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.ConfigureLogging(logging => logging.ClearProviders());
        builder.ConfigureAppConfiguration((_, configuration) =>
        {
            configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Auth:Issuer"] = "observatory-tests",
                ["Auth:Audience"] = "observatory-tests",
                ["Auth:SigningKey"] = "integration-test-signing-key-at-least-thirty-two-bytes",
                ["ConnectionStrings:Platform"] = "Host=localhost;Database=unused",
                ["Observability:Enabled"] = "false",
                ["Audit:SpoolDirectory"] =
                    Path.Combine(Path.GetTempPath(), "observatory-tests", _databaseName),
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

