using System.Text;
using System.Net;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Observatory.Api.Infrastructure.Persistence;
using Observatory.Api.Infrastructure.Observability;
using Observatory.Api.Contracts;
using Observatory.Api.Modules.Audit;
using Observatory.Api.Modules.Access;
using Observatory.Api.Modules.Alerting;
using Observatory.Api.Modules.Dashboard;
using Observatory.Api.Modules.Identity;
using Observatory.Api.Modules.Ingestion;
using Observatory.Api.Modules.Incidents;
using Observatory.Api.Modules.Query;
using Observatory.Api.Modules.Streams;
using Observatory.Api.Modules.Tenancy;
using Observatory.Api.Modules.TraceView;

var builder = WebApplication.CreateBuilder(args);

var forwardedHeaders = builder.Configuration.GetSection("ForwardedHeaders");
var knownNetworks = forwardedHeaders.GetSection("KnownNetworks").Get<string[]>() ?? [];
var knownProxies = forwardedHeaders.GetSection("KnownProxies").Get<string[]>() ?? [];
var useForwardedHeaders = knownNetworks.Length > 0 || knownProxies.Length > 0;
if (useForwardedHeaders)
{
    builder.Services.Configure<ForwardedHeadersOptions>(options =>
    {
        options.ForwardedHeaders =
            ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
        options.ForwardLimit = 1;
        options.KnownIPNetworks.Clear();
        options.KnownProxies.Clear();
        foreach (var network in knownNetworks)
        {
            if (System.Net.IPNetwork.TryParse(network, out var parsed))
            {
                options.KnownIPNetworks.Add(parsed);
            }
        }
        foreach (var proxy in knownProxies)
        {
            if (IPAddress.TryParse(proxy, out var parsed))
            {
                options.KnownProxies.Add(parsed);
            }
        }
    });
}

var authOptions = new AuthOptions
{
    Issuer = "observatory",
    Audience = "observatory-web",
    SigningKey = string.Empty,
};
builder.Configuration.GetSection(AuthOptions.SectionName).Bind(authOptions);

if (string.IsNullOrWhiteSpace(authOptions.SigningKey) &&
    builder.Environment.IsEnvironment("Testing"))
{
    authOptions.SigningKey = "integration-test-signing-key-at-least-thirty-two-bytes";
    authOptions.Issuer = "observatory-tests";
    authOptions.Audience = "observatory-tests";
}

if (authOptions.SigningKey.Length < 32)
{
    throw new InvalidOperationException(
        "Auth:SigningKey must be configured with at least 32 characters.");
}

builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
});
builder.Services.AddCors(options =>
{
    options.AddPolicy("local-spa", policy =>
        policy.WithOrigins("http://localhost:5173").AllowAnyHeader().AllowAnyMethod());
});
if (!builder.Environment.IsEnvironment("Testing"))
{
    builder.Services.AddDbContext<PlatformDbContext>(options =>
        options.UseNpgsql(builder.Configuration.GetConnectionString("Platform")));
}
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<PlatformMetrics>();
builder.Services.AddPlatformObservability(
    builder.Configuration,
    builder.Environment.EnvironmentName);
builder.Services.AddHttpClient("alert-notifications");
builder.Services.AddHttpClient("platform-readiness");
builder.Services.AddScoped<PlatformReadinessService>();
builder.Services.AddSingleton<IOptions<AuthOptions>>(Options.Create(authOptions));
builder.Services.AddSingleton<IPasswordHasher, Argon2PasswordHasher>();
builder.Services.AddSingleton<TelemetryTemplateCatalog>();
builder.Services.AddSingleton<SqlGuard>();
builder.Services.AddSingleton<TraceAssembler>();
builder.Services.AddSingleton<CollectorConfigRenderer>();
builder.Services.Configure<AuditOptions>(
    builder.Configuration.GetSection(AuditOptions.SectionName));
builder.Services.Configure<IngestionOptions>(
    builder.Configuration.GetSection(IngestionOptions.SectionName));
builder.Services.AddSingleton(serviceProvider =>
    serviceProvider.GetRequiredService<IOptions<AuditOptions>>().Value);
builder.Services.AddSingleton<AuditSpool>();
builder.Services.AddSingleton<AuditBuffer>();
builder.Services.AddHostedService<AuditFlushService>();
builder.Services.AddScoped<CollectorConfigVersionService>();

var telemetryOptions = new TelemetryOptions();
builder.Configuration.GetSection(TelemetryOptions.SectionName).Bind(telemetryOptions);
if (builder.Environment.IsEnvironment("Testing"))
{
    telemetryOptions.Driver = "Demo";
}
telemetryOptions.ValidateAccountSeparation();
builder.Services.AddSingleton(telemetryOptions);
if (string.Equals(telemetryOptions.Driver, "Npgsql", StringComparison.OrdinalIgnoreCase))
{
    builder.Services.AddSingleton<TelemetryDataSourcePool>();
    builder.Services.AddSingleton<ITelemetryQueryDriver, NpgsqlTelemetryQueryDriver>();
    builder.Services
        .AddHttpClient<IStreamCatalogDriver, GreptimeStreamCatalogDriver>();
}
else if (string.Equals(telemetryOptions.Driver, "Demo", StringComparison.OrdinalIgnoreCase))
{
    builder.Services.AddSingleton<ITelemetryQueryDriver, DemoTelemetryQueryDriver>();
    builder.Services.AddSingleton<IStreamCatalogDriver, DemoStreamCatalogDriver>();
}
else
{
    builder.Services
        .AddHttpClient<ITelemetryQueryDriver, GreptimeHttpTelemetryQueryDriver>();
    builder.Services
        .AddHttpClient<IStreamCatalogDriver, GreptimeStreamCatalogDriver>();
}

builder.Services.AddScoped<AuthService>();
builder.Services.AddSingleton<AuthRateLimiter>();
builder.Services.AddScoped<CurrentUserService>();
builder.Services.AddScoped<TenantAccessService>();
builder.Services.AddScoped<TenantQuotaService>();
builder.Services.AddScoped<TelemetryQueryService>();
builder.Services.AddSingleton<TenantQueryGate>();
builder.Services.AddSingleton<TenantTableCatalogCache>();
builder.Services.AddHttpClient<PromqlQueryService>();
builder.Services.AddScoped<AlertEvaluationService>();
if (!builder.Environment.IsEnvironment("Testing"))
{
    builder.Services.AddHostedService<AlertSchedulerHostedService>();
    builder.Services.AddHostedService<NotificationDeliveryWorker>();
}
if (builder.Environment.IsEnvironment("Testing"))
{
    builder.Services.AddSingleton<ITelemetryDataPlaneProvisioner, AcceptingDataPlaneProvisioner>();
    builder.Services.AddSingleton<ITenantUsageProbe, ZeroTenantUsageProbe>();
}
else
{
    builder.Services.AddHttpClient<GreptimeDataPlaneProvisioner>();
    builder.Services.AddSingleton<ITelemetryDataPlaneProvisioner>(
        serviceProvider => serviceProvider.GetRequiredService<GreptimeDataPlaneProvisioner>());
    if (string.Equals(
            telemetryOptions.Driver,
            "Demo",
            StringComparison.OrdinalIgnoreCase))
    {
        builder.Services.AddSingleton<ITenantUsageProbe, ZeroTenantUsageProbe>();
    }
    else
    {
        builder.Services.AddHttpClient<GreptimeTenantUsageProbe>();
        builder.Services.AddSingleton<ITenantUsageProbe>(
            serviceProvider => serviceProvider.GetRequiredService<GreptimeTenantUsageProbe>());
        builder.Services.AddHostedService<TenantQuotaReconcilerHostedService>();
    }
}
builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.MapInboundClaims = false;
        options.Events = new JwtBearerEvents
        {
            OnChallenge = async context =>
            {
                context.HandleResponse();
                context.Response.StatusCode = StatusCodes.Status200OK;
                context.Response.ContentType = "application/json";
                await context.Response.WriteAsJsonAsync(
                    new ApiEnvelope<object>(
                        BusinessCodes.Unauthorized,
                        "需要登录或会话已失效。",
                        null));
            },
            OnForbidden = async context =>
            {
                context.Response.StatusCode = StatusCodes.Status200OK;
                context.Response.ContentType = "application/json";
                await context.Response.WriteAsJsonAsync(
                    new ApiEnvelope<object>(
                        BusinessCodes.Forbidden,
                        "无权访问该资源。",
                        null));
            },
        };
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = authOptions.Issuer,
            ValidateAudience = true,
            ValidAudience = authOptions.Audience,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(
                Encoding.UTF8.GetBytes(authOptions.SigningKey)),
            ValidateLifetime = true,
            ClockSkew = TimeSpan.FromSeconds(15),
            NameClaimType = "sub",
        };
    });
builder.Services.AddAuthorization();
builder.Services.AddRateLimiter(options =>
{
    options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(
        context =>
        {
            var partition =
                context.User.FindFirst("sid")?.Value ??
                context.Connection.RemoteIpAddress?.ToString() ??
                "anonymous";
            return RateLimitPartition.GetFixedWindowLimiter(
                partition,
                _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = 600,
                    Window = TimeSpan.FromMinutes(1),
                    QueueLimit = 0,
                    AutoReplenishment = true,
                });
        });
    options.OnRejected = async (context, cancellationToken) =>
    {
        context.HttpContext.Response.StatusCode = StatusCodes.Status200OK;
        context.HttpContext.Response.ContentType = "application/json";
        await context.HttpContext.Response.WriteAsJsonAsync(
            new ApiEnvelope<object>(
                BusinessCodes.RateLimited,
                "请求过于频繁，请稍后重试。",
                null),
            cancellationToken);
    };
});

var app = builder.Build();

if (useForwardedHeaders)
{
    app.UseForwardedHeaders();
}

await DatabaseBootstrap.InitializeAsync(
    app.Services,
    builder.Configuration,
    app.Environment);

app.UseExceptionHandler(errorApp =>
{
    errorApp.Run(async context =>
    {
        var exception = context.Features
            .Get<Microsoft.AspNetCore.Diagnostics.IExceptionHandlerFeature>()?
            .Error;
        var logger = context.RequestServices.GetRequiredService<ILoggerFactory>()
            .CreateLogger("UnhandledException");
        logger.LogError(exception, "Unhandled request exception.");

        context.Response.StatusCode = StatusCodes.Status200OK;
        context.Response.ContentType = "application/json";
        await context.Response.WriteAsJsonAsync(
            new ApiEnvelope<object>(
                BusinessCodes.InternalError,
                "服务暂时不可用。",
                null));
    });
});

app.UseCors("local-spa");
app.Use(async (context, next) =>
{
    await next();
    context.RequestServices
        .GetRequiredService<PlatformMetrics>()
        .HttpRequestCompleted(context.Response.StatusCode);
});
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();

app.MapGet("/health/live", () => Results.Ok(new { status = "ok" }));
app.MapGet("/health/ready", async (
    PlatformReadinessService readiness,
    CancellationToken cancellationToken) =>
{
    var report = await readiness.CheckAsync(cancellationToken);
    return Results.Json(
        report,
        statusCode: report.Ready
            ? StatusCodes.Status200OK
            : StatusCodes.Status503ServiceUnavailable);
}).AllowAnonymous();
app.MapGet("/metrics", (PlatformMetrics metrics) =>
{
    return Results.Text(
        metrics.RenderPrometheus(),
        "text/plain; version=0.0.4; charset=utf-8");
}).AllowAnonymous();
app.MapGroup("/api/v1/auth").MapAuthenticationEndpoints();
app.MapGroup("/api/v1/profile").MapProfileEndpoints();
app.MapGroup("/api/v1/tenants").MapTenantEndpoints();
app.MapGroup("/api/v1").MapQueryEndpoints();
app.MapGroup("/api/v1").MapMetricEndpoints();
app.MapGroup("/api/v1").MapTokenQueryEndpoints();
app.MapGroup("/api/v1/saved-searches").MapSavedSearchEndpoints();
app.MapGroup("/api/v1").MapTelemetryEndpoints();
app.MapGroup("/api/v1/dashboards").MapDashboardEndpoints();
var alertEndpoints = app.MapGroup("/api/v1/alerts");
alertEndpoints.MapAlertRuleEndpoints();
alertEndpoints.MapAlertOperationsEndpoints();
app.MapGroup("/api/v1/incidents").MapIncidentEndpoints();
app.MapGroup("/api/v1/access").MapAccessEndpoints();
app.MapGroup("/api/v1/ingestion").MapIngestionConfigEndpoints();
app.MapGroup("/api/v1/streams").MapStreamEndpoints();
app.MapFallback("/api/{**path}", () => Results.Ok(
    new ApiEnvelope<object>(BusinessCodes.NotFound, "接口不存在。", null)));

var webRoot = new[]
    {
        Path.Combine(app.Environment.ContentRootPath, "wwwroot"),
        Path.Combine(app.Environment.ContentRootPath, "..", "Observatory.Web", "dist"),
    }
    .Select(Path.GetFullPath)
    .FirstOrDefault(Directory.Exists);
if (Directory.Exists(webRoot))
{
    var fileProvider = new PhysicalFileProvider(webRoot);
    var staticOptions = new StaticFileOptions { FileProvider = fileProvider };
    app.UseDefaultFiles(new DefaultFilesOptions { FileProvider = fileProvider });
    app.UseStaticFiles(staticOptions);
    app.MapFallbackToFile("index.html", staticOptions);
}

await app.RunAsync();

public partial class Program;

