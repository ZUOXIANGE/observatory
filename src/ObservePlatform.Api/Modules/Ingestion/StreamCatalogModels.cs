using ObservePlatform.Api.Contracts;

namespace ObservePlatform.Api.Modules.Streams;

public sealed record StreamField(
    string Name,
    string DataType,
    string Key,
    bool Nullable,
    string SemanticType);

public sealed record StreamCatalogEntry(
    string Name,
    string Signal,
    int? RetentionDays,
    long? RowCount,
    long? DataBytes,
    IReadOnlyList<StreamField> Fields);

public sealed record StreamSummary(
    string Name,
    string DisplayName,
    string? Description,
    string Signal,
    int FieldCount,
    int? RetentionDays,
    long? RowCount,
    long? DataBytes,
    IReadOnlyList<StreamField> Fields,
    DateTimeOffset? UpdatedAt);

public sealed record UpdateStreamRequest(
    Guid TenantId,
    string DisplayName,
    string? Description,
    string? Signal,
    int RetentionDays);

public interface IStreamCatalogDriver
{
    Task<OperationResult<IReadOnlyList<StreamCatalogEntry>>> ListAsync(
        string storageDatabase,
        CancellationToken cancellationToken);

    Task<OperationResult<StreamCatalogEntry>> DescribeAsync(
        string storageDatabase,
        string streamName,
        CancellationToken cancellationToken);

    Task<OperationResult<bool>> SetRetentionAsync(
        string storageDatabase,
        string streamName,
        int retentionDays,
        CancellationToken cancellationToken);
}
