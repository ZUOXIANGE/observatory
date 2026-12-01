namespace Observatory.Api.Infrastructure.Observability;

public sealed class ObservabilityOptions
{
    public const string SectionName = "Observability";

    public bool Enabled { get; set; } = true;
    public string OtlpEndpoint { get; set; } = "http://localhost:4317";
    public string ServiceName { get; set; } = "observatory-control-plane";
    public string TenantId { get; set; } =
        "10000000-0000-0000-0000-000000000002";
    public double TraceSampleRatio { get; set; } = 1;
    public int MetricExportIntervalMilliseconds { get; set; } = 15_000;
    public bool ExportLogs { get; set; } = true;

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

    public void Validate()
    {
        if (!Enabled)
        {
            return;
        }

        _ = GetEndpointUri();

        if (string.IsNullOrWhiteSpace(ServiceName))
        {
            throw new InvalidOperationException(
                "Observability:ServiceName is required.");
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
    }
}
