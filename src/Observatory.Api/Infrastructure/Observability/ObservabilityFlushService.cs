using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;

namespace Observatory.Api.Infrastructure.Observability;

public sealed class ObservabilityFlushService(
    TracerProvider? tracerProvider = null,
    MeterProvider? meterProvider = null,
    LoggerProvider? loggerProvider = null,
    ILogger<ObservabilityFlushService>? logger = null) : IHostedService
{
    private static readonly TimeSpan FlushTimeout = TimeSpan.FromSeconds(5);

    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StopAsync(CancellationToken cancellationToken)
    {
        Flush(tracerProvider, "traces");
        Flush(meterProvider, "metrics");
        Flush(loggerProvider, "logs");
        return Task.CompletedTask;
    }

    private void Flush<TProvider>(TProvider? provider, string signal)
        where TProvider : class
    {
        if (provider is null)
        {
            return;
        }

        try
        {
            var flushed = provider switch
            {
                TracerProvider tracer => tracer.ForceFlush((int)FlushTimeout.TotalMilliseconds),
                MeterProvider meter => meter.ForceFlush((int)FlushTimeout.TotalMilliseconds),
                LoggerProvider log => log.ForceFlush((int)FlushTimeout.TotalMilliseconds),
                _ => true,
            };
            if (!flushed)
            {
                logger?.LogWarning(
                    "OpenTelemetry {Signal} flush did not complete within {Timeout}.",
                    signal,
                    FlushTimeout);
            }
        }
        catch (Exception exception)
        {
            logger?.LogWarning(
                exception,
                "OpenTelemetry {Signal} flush failed during shutdown.",
                signal);
        }
    }
}
