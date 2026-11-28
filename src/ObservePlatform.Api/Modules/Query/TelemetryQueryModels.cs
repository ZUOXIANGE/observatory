using ObservePlatform.Api.Contracts;

namespace ObservePlatform.Api.Modules.Query;

public sealed record TelemetryQueryRequest(
    string TemplateId,
    Guid? TenantId,
    QueryVariables Variables,
    QueryTimeRange TimeRange,
    int Limit = 100);

public sealed record TenantSqlRequest(Guid TenantId, string Sql, int Limit = 100);

public sealed record AdminSqlRequest(Guid TenantId, string Sql, int Limit = 100);

public sealed record TelemetryQueryResult(
    string TemplateId,
    IReadOnlyList<string> Columns,
    IReadOnlyList<IReadOnlyDictionary<string, object?>> Rows,
    bool Truncated,
    string? Notice = null);

public interface ITelemetryQueryDriver
{
    Task<OperationResult<TelemetryQueryResult>> ExecuteAsync(
        string storageDatabase,
        string templateId,
        string sql,
        IReadOnlyDictionary<string, object?> parameters,
        int rowLimit,
        CancellationToken cancellationToken);
}

