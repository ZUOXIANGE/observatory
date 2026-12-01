using System.Diagnostics;
using OpenTelemetry.Exporter;
using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace Observatory.Api.Infrastructure.Observability;

public static class ObservabilityRegistration
{
    public static IServiceCollection AddPlatformObservability(
        this IServiceCollection services,
        IConfiguration configuration,
        string environmentName)
    {
        var options = new ObservabilityOptions();
        configuration.GetSection(ObservabilityOptions.SectionName).Bind(options);
        options.Validate();
        services.AddSingleton(options);

        if (!options.Enabled)
        {
            return services;
        }

        var serviceInstanceId =
            Environment.GetEnvironmentVariable("HOSTNAME") ??
            Environment.MachineName;
        var endpoint = options.GetEndpointUri();

        services.AddOpenTelemetry()
            .WithTracing(tracing => tracing
                .SetSampler(new ParentBasedSampler(
                    new TraceIdRatioBasedSampler(options.TraceSampleRatio)))
                .ConfigureResource(resource => AddPlatformResource(
                    resource,
                    options,
                    environmentName,
                    serviceInstanceId))
                .AddAspNetCoreInstrumentation(instrumentation =>
                {
                    instrumentation.RecordException = true;
                    instrumentation.Filter = context =>
                        !context.Request.Path.StartsWithSegments("/health") &&
                        !context.Request.Path.StartsWithSegments("/metrics");
                })
                .AddHttpClientInstrumentation()
                .AddOtlpExporter(exporter =>
                    ConfigureOtlpExporter(exporter, endpoint)))
            .WithMetrics(metrics => metrics
                .ConfigureResource(resource => AddPlatformResource(
                    resource,
                    options,
                    environmentName,
                    serviceInstanceId))
                .AddAspNetCoreInstrumentation()
                .AddHttpClientInstrumentation()
                .AddRuntimeInstrumentation()
                .AddMeter(PlatformMetrics.MeterName)
                .AddOtlpExporter((exporter, reader) =>
                {
                    ConfigureOtlpExporter(exporter, endpoint);
                    reader.PeriodicExportingMetricReaderOptions
                        .ExportIntervalMilliseconds =
                        options.MetricExportIntervalMilliseconds;
                    reader.PeriodicExportingMetricReaderOptions
                        .ExportTimeoutMilliseconds =
                        Math.Min(
                            options.MetricExportIntervalMilliseconds,
                            10_000);
                }));

        if (options.ExportLogs)
        {
            services.AddLogging(logging =>
            {
                logging.AddOpenTelemetry(otlp =>
                {
                    otlp.SetResourceBuilder(CreatePlatformResource(
                        options,
                        environmentName,
                        serviceInstanceId));
                    otlp.IncludeFormattedMessage = true;
                    otlp.IncludeScopes = true;
                    otlp.ParseStateValues = true;
                    otlp.AddOtlpExporter(exporter =>
                        ConfigureOtlpExporter(exporter, endpoint));
                });
            });
        }

        return services;
    }

    private static ResourceBuilder CreatePlatformResource(
        ObservabilityOptions options,
        string environmentName,
        string serviceInstanceId) =>
        AddPlatformResource(
            ResourceBuilder.CreateDefault(),
            options,
            environmentName,
            serviceInstanceId);

    private static ResourceBuilder AddPlatformResource(
        ResourceBuilder resource,
        ObservabilityOptions options,
        string environmentName,
        string serviceInstanceId) =>
        resource
            .AddService(
                options.ServiceName,
                serviceVersion: "0.1.0",
                serviceInstanceId: serviceInstanceId)
            .AddAttributes(new Dictionary<string, object>
            {
                ["deployment.environment.name"] = environmentName,
                ["tenant_id"] = options.TenantId,
                ["observatory.telemetry_scope"] = "platform",
            });

    private static void ConfigureOtlpExporter(
        OtlpExporterOptions exporter,
        Uri endpoint)
    {
        exporter.Endpoint = endpoint;
        exporter.Protocol = OtlpExportProtocol.Grpc;
    }
}
