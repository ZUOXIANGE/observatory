using System.Text;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using ObservePlatform.Api.Infrastructure.Persistence;
using ObservePlatform.Api.Contracts;
using ObservePlatform.Api.Modules.Audit;
using ObservePlatform.Api.Modules.Access;
using ObservePlatform.Api.Modules.Alerting;
using ObservePlatform.Api.Modules.Dashboard;
using ObservePlatform.Api.Modules.Identity;
using ObservePlatform.Api.Modules.Ingestion;
using ObservePlatform.Api.Modules.Incidents;
using ObservePlatform.Api.Modules.Query;
using ObservePlatform.Api.Modules.Streams;
using ObservePlatform.Api.Modules.Tenancy;
using ObservePlatform.Api.Modules.TraceView;

var builder = WebApplication.CreateBuilder(args);

var authOptions = new AuthOptions
{
    Issuer = "observe-platform",
    Audience = "observe-platform-web",
    SigningKey = string.Empty,
};
builder.Configuration.GetSection(AuthOptions.SectionName).Bind(authOptions);

if (string.IsNullOrWhiteSpace(authOptions.SigningKey) &&
    builder.Environment.IsEnvironment("Testing"))
{
    authOptions.SigningKey = "integration-test-signing-key-at-least-thirty-two-bytes";
    authOptions.Issuer = "observe-platform-tests";
    authOptions.Audience = "observe-platform-tests";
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
builder.Services.AddHttpClient("alert-notifications");
builder.Services.AddSingleton<IOptions<AuthOptions>>(Options.Create(authOptions));
builder.Services.AddSingleton<IPasswordHasher, Argon2PasswordHasher>();
builder.Services.AddSingleton<TelemetryTemplateCatalog>();
builder.Services.AddSingleton<SqlGuard>();
builder.Services.AddSingleton<TraceAssembler>();
builder.Services.AddSingleton<CollectorConfigRenderer>();
builder.Services.AddSingleton<AuditBuffer>();
builder.Services.AddHostedService<AuditFlushService>();

var telemetryOptions = new TelemetryOptions();
builder.Configuration.GetSection(TelemetryOptions.SectionName).Bind(telemetryOptions);
if (builder.Environment.IsEnvironment("Testing"))
{
    telemetryOptions.Driver = "Demo";
}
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
builder.Services.AddScoped<CurrentUserService>();
builder.Services.AddScoped<TenantAccessService>();
builder.Services.AddScoped<TelemetryQueryService>();
builder.Services.AddHttpClient<PromqlQueryService>();
builder.Services.AddScoped<AlertEvaluationService>();
if (!builder.Environment.IsEnvironment("Testing"))
{
    builder.Services.AddHostedService<AlertSchedulerHostedService>();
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

var app = builder.Build();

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
app.UseAuthentication();
app.UseAuthorization();

app.MapGet("/health/live", () => Results.Ok(new { status = "ok" }));
app.MapGroup("/api/v1/auth").MapAuthenticationEndpoints();
app.MapGroup("/api/v1/tenants").MapTenantEndpoints();
app.MapGroup("/api/v1").MapQueryEndpoints();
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
        Path.Combine(app.Environment.ContentRootPath, "..", "ObservePlatform.Web", "dist"),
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

