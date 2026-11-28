using ObservePlatform.Api.Contracts;

namespace ObservePlatform.Api.Modules.Streams;

public sealed class DemoStreamCatalogDriver : IStreamCatalogDriver
{
    private static readonly IReadOnlyList<StreamCatalogEntry> Streams =
    [
        new(
            "opentelemetry_logs",
            "logs",
            30,
            12,
            27_339,
            [
                Field("timestamp", "timestamp(9)", "TIME INDEX", false, "TIMESTAMP"),
                Field("trace_id", "string", string.Empty, true, "FIELD"),
                Field("span_id", "string", string.Empty, true, "FIELD"),
                Field("severity_text", "string", string.Empty, true, "FIELD"),
                Field("severity_number", "int", string.Empty, true, "FIELD"),
                Field("body", "string", string.Empty, true, "FIELD"),
                Field("log_attributes", "json", string.Empty, true, "FIELD"),
                Field("service_name", "string", "PRI", true, "TAG"),
                Field("scope_name", "string", "PRI", true, "TAG"),
                Field("resource_attributes", "json", string.Empty, true, "FIELD"),
            ]),
        new(
            "opentelemetry_traces",
            "traces",
            7,
            6,
            40_716,
            [
                Field("timestamp", "timestamp(9)", "TIME INDEX", false, "TIMESTAMP"),
                Field("trace_id", "string", "PRI", true, "TAG"),
                Field("span_id", "string", "PRI", true, "TAG"),
                Field("parent_span_id", "string", string.Empty, true, "FIELD"),
                Field("span_name", "string", "PRI", true, "TAG"),
                Field("service_name", "string", "PRI", true, "TAG"),
                Field("span_kind", "string", string.Empty, true, "FIELD"),
                Field("duration_nano", "int64", string.Empty, true, "FIELD"),
                Field("status_code", "string", string.Empty, true, "FIELD"),
                Field("span_attributes", "json", string.Empty, true, "FIELD"),
            ]),
        new(
            "http_server_request_duration_milliseconds_count",
            "metrics",
            90,
            0,
            0,
            [
                Field("greptime_timestamp", "timestamp(9)", "TIME INDEX", false, "TIMESTAMP"),
                Field("greptime_value", "float64", string.Empty, true, "FIELD"),
                Field("service_name", "string", "PRI", true, "TAG"),
                Field("http_method", "string", "PRI", true, "TAG"),
            ]),
    ];

    public Task<OperationResult<IReadOnlyList<StreamCatalogEntry>>> ListAsync(
        string storageDatabase,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(
            OperationResult<IReadOnlyList<StreamCatalogEntry>>.Success(Streams));
    }

    public Task<OperationResult<StreamCatalogEntry>> DescribeAsync(
        string storageDatabase,
        string streamName,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var stream = Streams.FirstOrDefault(item =>
            string.Equals(item.Name, streamName, StringComparison.OrdinalIgnoreCase));
        return Task.FromResult(stream is null
            ? OperationResult<StreamCatalogEntry>.Failure(
                BusinessCodes.NotFound,
                "数据流不存在。")
            : OperationResult<StreamCatalogEntry>.Success(stream));
    }

    public Task<OperationResult<bool>> SetRetentionAsync(
        string storageDatabase,
        string streamName,
        int retentionDays,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(OperationResult<bool>.Success(true));
    }

    private static StreamField Field(
        string name,
        string dataType,
        string key,
        bool nullable,
        string semanticType) =>
        new(name, dataType, key, nullable, semanticType);
}
