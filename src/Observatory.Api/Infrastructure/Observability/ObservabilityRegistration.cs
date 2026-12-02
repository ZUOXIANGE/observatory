using System.Reflection;
using System.Runtime.InteropServices;
using Npgsql;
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
        services.AddHostedService<ObservabilityFlushService>();

        var serviceInstanceId =
            Environment.GetEnvironmentVariable("POD_NAME") ??
            Environment.GetEnvironmentVariable("HOSTNAME") ??
            Environment.GetEnvironmentVariable("COMPUTERNAME") ??
            Environment.MachineName;
        var resourceBuilder = CreateResourceBuilder(
            options,
            environmentName,
            serviceInstanceId);
        var endpoint = options.Enabled ? options.GetEndpointUri() : null;

        services.AddOpenTelemetry()
            .WithTracing(tracing =>
            {
                tracing
                    .SetSampler(new ParentBasedSampler(
                        new TraceIdRatioBasedSampler(options.TraceSampleRatio)))
                    .SetResourceBuilder(resourceBuilder)
                    .AddSource(PlatformActivitySource.Name)
                    .AddSource("Quartz")
                    .AddProcessor(new RedactDbStatementProcessor(options))
                    .AddNpgsql()
                    .AddAspNetCoreInstrumentation(instrumentation =>
                    {
                        instrumentation.RecordException = true;
                        instrumentation.Filter = context =>
                            !IsExcludedPath(context.Request.Path);
                    })
                    .AddHttpClientInstrumentation(instrumentation =>
                    {
                        instrumentation.FilterHttpRequestMessage = message =>
                            message.RequestUri is null ||
                            !IsExcludedPath(message.RequestUri.AbsolutePath);
                    });

                if (options.Enabled)
                {
                    tracing.AddOtlpExporter(exporter =>
                        ConfigureOtlpExporter(exporter, options, endpoint!));
                }
            })
            .WithMetrics(metrics =>
            {
                metrics
                    .SetResourceBuilder(resourceBuilder)
                    .AddAspNetCoreInstrumentation()
                    .AddHttpClientInstrumentation()
                    .AddRuntimeInstrumentation()
                    .AddMeter(PlatformMetrics.MeterName)
                    .AddNpgsqlInstrumentation(_ => { })
                    .AddPrometheusExporter();

                if (options.Enabled)
                {
                    metrics.AddOtlpExporter((exporter, reader) =>
                    {
                        ConfigureOtlpExporter(exporter, options, endpoint!);
                        reader.PeriodicExportingMetricReaderOptions
                            .ExportIntervalMilliseconds =
                            options.MetricExportIntervalMilliseconds;
                        reader.PeriodicExportingMetricReaderOptions
                            .ExportTimeoutMilliseconds =
                            Math.Min(
                                options.MetricExportIntervalMilliseconds,
                                10_000);
                    });
                }
            });

        if (options.Enabled && options.ExportLogs)
        {
            services.AddLogging(logging =>
            {
                logging.AddOpenTelemetry(otlp =>
                {
                    otlp.SetResourceBuilder(resourceBuilder);
                    otlp.IncludeFormattedMessage = true;
                    otlp.IncludeScopes = true;
                    otlp.ParseStateValues = true;
                    otlp.AddOtlpExporter(exporter =>
                        ConfigureOtlpExporter(exporter, options, endpoint!));
                });
            });
        }

        return services;
    }

    private static ResourceBuilder CreateResourceBuilder(
        ObservabilityOptions options,
        string environmentName,
        string serviceInstanceId)
    {
        var attributes = new Dictionary<string, object>
        {
            ["service.namespace"] = options.ServiceNamespace,
            ["deployment.environment.name"] =
                NormalizeEnvironment(environmentName),
            ["host.name"] = Environment.MachineName,
            ["host.arch"] = RuntimeInformation.OSArchitecture
                .ToString()
                .ToLowerInvariant(),
            ["process.pid"] = Environment.ProcessId,
            ["process.runtime.name"] = RuntimeInformation.FrameworkDescription,
            ["process.runtime.version"] = Environment.Version.ToString(),
            ["tenant_id"] = options.TenantId,
            ["observatory.telemetry_scope"] = "platform",
        };
        AddIfPresent(attributes, "observatory.commit_sha", options.CommitSha);
        AddIfPresent(
            attributes,
            "k8s.pod.name",
            Environment.GetEnvironmentVariable("POD_NAME"));
        AddIfPresent(
            attributes,
            "k8s.namespace.name",
            Environment.GetEnvironmentVariable("POD_NAMESPACE"));
        AddIfPresent(
            attributes,
            "k8s.node.name",
            Environment.GetEnvironmentVariable("NODE_NAME"));

        return ResourceBuilder.CreateDefault()
            .AddService(
                options.ServiceName,
                serviceNamespace: options.ServiceNamespace,
                serviceVersion: ResolveVersion(options),
                serviceInstanceId: serviceInstanceId)
            .AddAttributes(attributes)
            .AddEnvironmentVariableDetector();
    }

    private static string ResolveVersion(ObservabilityOptions options)
    {
        if (!string.IsNullOrWhiteSpace(options.ServiceVersion))
        {
            return options.ServiceVersion;
        }

        var assembly = typeof(ObservabilityRegistration).Assembly;
        return assembly
                   .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?
                   .InformationalVersion ??
               assembly.GetName().Version?.ToString() ??
               "0.0.0";
    }

    private static string NormalizeEnvironment(string environmentName) =>
        environmentName.Trim().ToLowerInvariant() switch
        {
            "development" => "development",
            "production" => "production",
            "staging" => "staging",
            "testing" => "test",
            var other when string.IsNullOrWhiteSpace(other) => "unknown",
            var other => other,
        };

    private static void AddIfPresent(
        IDictionary<string, object> attributes,
        string key,
        string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            attributes[key] = value;
        }
    }

    private static bool IsExcludedPath(PathString path) =>
        path.StartsWithSegments("/health") ||
        path.StartsWithSegments("/metrics");

    private static bool IsExcludedPath(string path) =>
        path.StartsWith("/health", StringComparison.OrdinalIgnoreCase) ||
        path.StartsWith("/metrics", StringComparison.OrdinalIgnoreCase);

    private static void ConfigureOtlpExporter(
        OtlpExporterOptions exporter,
        ObservabilityOptions options,
        Uri endpoint)
    {
        exporter.Endpoint = endpoint;
        exporter.Protocol = options.GetOtlpProtocol();
        exporter.TimeoutMilliseconds = options.OtlpTimeoutMilliseconds;
        exporter.Compression = options.GetOtlpCompression();
        exporter.BatchExportProcessorOptions.MaxQueueSize =
            options.BatchMaxQueueSize;
        exporter.BatchExportProcessorOptions.MaxExportBatchSize =
            options.BatchMaxExportBatchSize;
        exporter.BatchExportProcessorOptions.ScheduledDelayMilliseconds =
            options.BatchScheduledDelayMilliseconds;
        exporter.BatchExportProcessorOptions.ExporterTimeoutMilliseconds =
            options.BatchExportTimeoutMilliseconds;
    }
}
