using Observatory.Api.Contracts;

namespace Observatory.Api.Modules.Query;

public sealed record TelemetryQueryRequest(
    string TemplateId,
    int? TenantId,
    QueryVariables Variables,
    QueryTimeRange TimeRange,
    int Limit = 100);

public sealed record TenantSqlRequest(int TenantId, string Sql, int Limit = 100);

public sealed record TenantSqlValidation(
    bool Allowed,
    string Reason,
    bool IsSelect);

public sealed record AdminSqlRequest(int TenantId, string Sql, int Limit = 100);

public sealed record TelemetryQueryResult(
    string TemplateId,
    IReadOnlyList<string> Columns,
    IReadOnlyList<IReadOnlyDictionary<string, object?>> Rows,
    bool Truncated,
    string? Notice = null,
    string? NextCursor = null);

public sealed record LogAttributeFilter(
    string Key,
    string Operator,
    IReadOnlyList<string> Values);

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

