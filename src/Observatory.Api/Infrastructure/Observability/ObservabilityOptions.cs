using OpenTelemetry.Exporter;

namespace Observatory.Api.Infrastructure.Observability;

public sealed class ObservabilityOptions
{
    public const string SectionName = "Observability";

    public bool Enabled { get; set; } = true;
    public string OtlpEndpoint { get; set; } = "http://localhost:4317";
    public string OtlpProtocol { get; set; } = "Grpc";
    public string OtlpCompression { get; set; } = "none";
    public int OtlpTimeoutMilliseconds { get; set; } = 10_000;
    public string ServiceName { get; set; } = "observatory-control-plane";
    public string ServiceNamespace { get; set; } = "observatory";
    public string ServiceVersion { get; set; } = string.Empty;
    public string CommitSha { get; set; } = string.Empty;
    public string TenantId { get; set; } =
        "10000000-0000-0000-0000-000000000002";
    public double TraceSampleRatio { get; set; } = 1;
    public int MetricExportIntervalMilliseconds { get; set; } = 15_000;
    public bool ExportLogs { get; set; } = true;
    public bool RecordDbStatement { get; set; }
    public int BatchMaxQueueSize { get; set; } = 2_048;
    public int BatchMaxExportBatchSize { get; set; } = 512;
    public int BatchScheduledDelayMilliseconds { get; set; } = 5_000;
    public int BatchExportTimeoutMilliseconds { get; set; } = 30_000;

    public Uri GetEndpointUri()
    {
        if (!Uri.TryCreate(OtlpEndpoint, UriKind.Absolute, out var endpoint) ||
            endpoint.Scheme is not ("http" or "https"))
        {
            throw new InvalidOperationException(
                "Observability:OtlpEndpoint must be an absolute HTTP or HTTPS URI.");
        }

        return endpoint;
    }

    public OtlpExportProtocol GetOtlpProtocol() =>
        OtlpProtocol.Trim().ToLowerInvariant() switch
        {
            "grpc" => OtlpExportProtocol.Grpc,
            "httpprotobuf" or "http/protobuf" or "http" =>
                OtlpExportProtocol.HttpProtobuf,
            _ => throw new InvalidOperationException(
                "Observability:OtlpProtocol must be Grpc or HttpProtobuf."),
        };

    public OtlpExportCompression GetOtlpCompression() =>
        OtlpCompression.Trim().ToLowerInvariant() switch
        {
            "none" or "" => OtlpExportCompression.None,
            "gzip" => OtlpExportCompression.GZip,
            _ => throw new InvalidOperationException(
                "Observability:OtlpCompression must be none or gzip."),
        };

    public void Validate()
    {
        if (!Enabled)
        {
            return;
        }

        _ = GetEndpointUri();
        _ = GetOtlpProtocol();
        _ = GetOtlpCompression();

        if (string.IsNullOrWhiteSpace(ServiceName))
        {
            throw new InvalidOperationException(
                "Observability:ServiceName is required.");
        }

        if (string.IsNullOrWhiteSpace(ServiceNamespace))
        {
            throw new InvalidOperationException(
                "Observability:ServiceNamespace is required.");
        }

        if (!Guid.TryParse(TenantId, out _))
        {
            throw new InvalidOperationException(
                "Observability:TenantId must be a GUID.");
        }

        if (TraceSampleRatio is < 0 or > 1)
        {
            throw new InvalidOperationException(
                "Observability:TraceSampleRatio must be between 0 and 1.");
        }

        if (MetricExportIntervalMilliseconds is < 1_000 or > 300_000)
        {
            throw new InvalidOperationException(
                "Observability:MetricExportIntervalMilliseconds must be between 1000 and 300000.");
        }

        if (OtlpTimeoutMilliseconds is < 1_000 or > 120_000)
        {
            throw new InvalidOperationException(
                "Observability:OtlpTimeoutMilliseconds must be between 1000 and 120000.");
        }

        if (BatchMaxQueueSize is < 64 or > 65_536)
        {
            throw new InvalidOperationException(
                "Observability:BatchMaxQueueSize must be between 64 and 65536.");
        }

        if (BatchMaxExportBatchSize is < 1 or > 4_096)
        {
            throw new InvalidOperationException(
                "Observability:BatchMaxExportBatchSize must be between 1 and 4096.");
        }

        if (BatchMaxExportBatchSize > BatchMaxQueueSize)
        {
            throw new InvalidOperationException(
                "Observability:BatchMaxExportBatchSize must not exceed BatchMaxQueueSize.");
        }

        if (BatchScheduledDelayMilliseconds is < 100 or > 60_000)
        {
            throw new InvalidOperationException(
                "Observability:BatchScheduledDelayMilliseconds must be between 100 and 60000.");
        }

        if (BatchExportTimeoutMilliseconds is < 1_000 or > 120_000)
        {
            throw new InvalidOperationException(
                "Observability:BatchExportTimeoutMilliseconds must be between 1000 and 120000.");
        }
    }
}
