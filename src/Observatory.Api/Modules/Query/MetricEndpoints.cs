using System.Security.Claims;
using System.Text.RegularExpressions;
using Observatory.Api.Contracts;
using Observatory.Api.Infrastructure.Endpoints;
using Observatory.Api.Modules.Identity;

namespace Observatory.Api.Modules.Query;

public sealed record MetricCatalogItem(
    string Table,
    string Name,
    string Group,
    string Type,
    string Unit,
    string PromqlHint);

public sealed record MetricTagValue(string Value, int Count);

public sealed record MetricMetadata(
    MetricCatalogItem Metric,
    IReadOnlyList<string> Columns,
    IReadOnlyList<string> TagKeys,
    IReadOnlyList<string> SuggestedQueries);

public sealed partial class MetricEndpoints : IEndpoint
{
    public static void MapEndpoint(IEndpointRouteBuilder app) =>
        MapMetricEndpoints(app.MapGroup("/api/v1"));

    private static readonly HashSet<string> TelemetryTables =
        new(StringComparer.OrdinalIgnoreCase)
        {
            "opentelemetry_logs",
            "opentelemetry_traces",
            "opentelemetry_traces_operations",
            "opentelemetry_traces_services",
        };

    private static RouteGroupBuilder MapMetricEndpoints(RouteGroupBuilder group)
    {
        group.MapGet("/metrics/catalog", CatalogAsync).RequireAuthorization();
        group.MapGet("/metrics/{table}/metadata", MetadataAsync).RequireAuthorization();
        group.MapGet("/metrics/{table}/tags", TagValuesAsync).RequireAuthorization();
        return group;
    }

    private static async Task<IResult> CatalogAsync(
        Guid tenantId,
        string? search,
        string? groupName,
        ClaimsPrincipal principal,
        CurrentUserService currentUsers,
        TelemetryQueryService queries,
        CancellationToken cancellationToken)
    {
        var user = await currentUsers.ResolveAsync(principal, cancellationToken);
        if (user is null)
        {
            return Unauthorized();
        }

        var result = await queries.ExecuteTenantSqlAsync(
            user,
            new TenantSqlRequest(tenantId, "SHOW TABLES", 2000),
            cancellationToken);
        if (!result.IsSuccess)
        {
            return Results.Ok(new ApiEnvelope<IReadOnlyList<MetricCatalogItem>>(
                result.Code,
                result.Message,
                null));
        }

        var normalizedSearch = search?.Trim().ToLowerInvariant();
        var normalizedGroup = groupName?.Trim().ToLowerInvariant();
        var metrics = result.Value!.Rows
            .Select(row => Convert.ToString(ObjectValues(row).FirstOrDefault() ?? "") ?? "")
            .Where(table =>
                table.Length > 0 &&
                !table.StartsWith("greptime_", StringComparison.OrdinalIgnoreCase) &&
                !TelemetryTables.Contains(table))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(Describe)
            .Where(item =>
                (string.IsNullOrEmpty(normalizedSearch) ||
                 item.Table.Contains(normalizedSearch, StringComparison.OrdinalIgnoreCase) ||
                 item.Name.Contains(normalizedSearch, StringComparison.OrdinalIgnoreCase)) &&
                (string.IsNullOrEmpty(normalizedGroup) ||
                 item.Group.Equals(normalizedGroup, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(item => item.Group, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        return Results.Ok(new ApiEnvelope<IReadOnlyList<MetricCatalogItem>>(
            BusinessCodes.Ok,
            "ok",
            metrics));
    }

    private static async Task<IResult> MetadataAsync(
        string table,
        Guid tenantId,
        ClaimsPrincipal principal,
        CurrentUserService currentUsers,
        TelemetryQueryService queries,
        CancellationToken cancellationToken)
    {
        if (!SafeIdentifier().IsMatch(table))
        {
            return Invalid("指标表名无效。");
        }

        var user = await currentUsers.ResolveAsync(principal, cancellationToken);
        if (user is null)
        {
            return Unauthorized();
        }

        var schema = await queries.ExecuteTenantSqlAsync(
            user,
            new TenantSqlRequest(tenantId, $"DESCRIBE {table}", 500),
            cancellationToken);
        if (!schema.IsSuccess)
        {
            return Results.Ok(new ApiEnvelope<MetricMetadata>(
                schema.Code,
                schema.Message,
                null));
        }

        var columns = schema.Value!.Rows
            .Select(row =>
            {
                var values = ObjectValues(row).ToList();
                return Convert.ToString(values.FirstOrDefault() ?? "") ?? "";
            })
            .Where(column => column.Length > 0)
            .ToList();
        var tagKeys = schema.Value.Rows
            .Where(row =>
            {
                var values = ObjectValues(row).ToList();
                return values.Count >= 6 &&
                       string.Equals(
                           Convert.ToString(values[5]) ?? "",
                           "TAG",
                           StringComparison.OrdinalIgnoreCase);
            })
            .Select(row =>
            {
                var values = ObjectValues(row).ToList();
                return Convert.ToString(values[0]) ?? "";
            })
            .Where(value => value.Length > 0)
            .ToList();
        var metric = Describe(table);
        var suggestions = BuildSuggestions(metric, columns, tagKeys);
        return Results.Ok(new ApiEnvelope<MetricMetadata>(
            BusinessCodes.Ok,
            "ok",
            new MetricMetadata(metric, columns, tagKeys, suggestions)));
    }

    private static async Task<IResult> TagValuesAsync(
        string table,
        string tag,
        Guid tenantId,
        int? hours,
        ClaimsPrincipal principal,
        CurrentUserService currentUsers,
        TelemetryQueryService queries,
        CancellationToken cancellationToken)
    {
        if (!SafeIdentifier().IsMatch(table) || !SafeIdentifier().IsMatch(tag))
        {
            return Invalid("指标表名或标签名无效。");
        }

        var user = await currentUsers.ResolveAsync(principal, cancellationToken);
        if (user is null)
        {
            return Unauthorized();
        }

        var schema = await queries.ExecuteTenantSqlAsync(
            user,
            new TenantSqlRequest(tenantId, $"DESCRIBE {table}", 500),
            cancellationToken);
        if (!schema.IsSuccess)
        {
            return Results.Ok(new ApiEnvelope<IReadOnlyList<MetricTagValue>>(
                schema.Code,
                schema.Message,
                null));
        }

        var columns = schema.Value!.Rows
            .Select(row => Convert.ToString(ObjectValues(row).FirstOrDefault() ?? "") ?? "")
            .Where(value => value.Length > 0)
            .ToList();
        if (!columns.Contains(tag, StringComparer.OrdinalIgnoreCase))
        {
            return Invalid("标签字段不存在。");
        }

        var timeColumn =
            columns.FirstOrDefault(column =>
                column.Equals("greptime_timestamp", StringComparison.OrdinalIgnoreCase)) ??
            columns.FirstOrDefault(column =>
                column.Equals("timestamp", StringComparison.OrdinalIgnoreCase)) ??
            columns.FirstOrDefault(column =>
                column.Equals("ts", StringComparison.OrdinalIgnoreCase));
        if (timeColumn is null)
        {
            return Invalid("指标表没有可识别的时间字段。");
        }

        var windowHours = Math.Clamp(hours ?? 24, 1, 168);
        var sql = $"""
            SELECT {tag} AS tag_value, COUNT(*) AS total
            FROM {table}
            WHERE {timeColumn} >= now() - INTERVAL '{windowHours} hour'
              AND {tag} IS NOT NULL
            GROUP BY {tag}
            ORDER BY total DESC
            LIMIT 200
            """;
        var values = await queries.ExecuteTenantSqlAsync(
            user,
            new TenantSqlRequest(tenantId, sql, 200),
            cancellationToken);
        if (!values.IsSuccess)
        {
            return Results.Ok(new ApiEnvelope<IReadOnlyList<MetricTagValue>>(
                values.Code,
                values.Message,
                null));
        }

        return Results.Ok(new ApiEnvelope<IReadOnlyList<MetricTagValue>>(
            BusinessCodes.Ok,
            "ok",
            values.Value!.Rows
                .Select(row => new MetricTagValue(
                    Convert.ToString(row.GetValueOrDefault("tag_value") ?? "") ?? "",
                    Convert.ToInt32(row.GetValueOrDefault("total") ?? 0)))
                .Where(item => item.Value.Length > 0)
                .ToList()));
    }

    private static MetricCatalogItem Describe(string table)
    {
        var normalized = table.Trim().ToLowerInvariant();
        var type =
            normalized.EndsWith("_total", StringComparison.Ordinal) ||
            normalized.EndsWith("_count", StringComparison.Ordinal) ||
            normalized.EndsWith("_sum", StringComparison.Ordinal)
                ? "counter"
                : normalized.Contains("duration", StringComparison.Ordinal) ||
                  normalized.Contains("latency", StringComparison.Ordinal)
                    ? "histogram"
                    : "gauge";
        var unit =
            normalized.Contains("_milliseconds", StringComparison.Ordinal)
                ? "ms"
                : normalized.Contains("_seconds", StringComparison.Ordinal)
                    ? "s"
                    : normalized.Contains("_bytes", StringComparison.Ordinal)
                        ? "bytes"
                        : normalized.Contains("_percent", StringComparison.Ordinal)
                            ? "%"
                            : "count";
        var group = normalized.Split('_', StringSplitOptions.RemoveEmptyEntries)
            .FirstOrDefault() ?? "other";
        var name = Humanize(normalized);
        var selector = normalized;
        var promql = type switch
        {
            "counter" => $"sum(rate({selector}[5m]))",
            "histogram" => $"histogram_quantile(0.95, sum by (le) (rate({selector}_bucket[5m])))",
            _ => $"avg({selector})",
        };
        return new MetricCatalogItem(normalized, name, group, type, unit, promql);
    }

    private static IReadOnlyList<string> BuildSuggestions(
        MetricCatalogItem metric,
        IReadOnlyList<string> columns,
        IReadOnlyList<string> tagKeys)
    {
        var suggestions = new List<string> { metric.PromqlHint };
        var timeColumn =
            columns.FirstOrDefault(column =>
                column.Equals("greptime_timestamp", StringComparison.OrdinalIgnoreCase)) ??
            columns.FirstOrDefault(column =>
                column.Equals("timestamp", StringComparison.OrdinalIgnoreCase)) ??
            columns.FirstOrDefault(column =>
                column.Equals("ts", StringComparison.OrdinalIgnoreCase)) ??
            columns.FirstOrDefault(column =>
                column.StartsWith("greptime_", StringComparison.OrdinalIgnoreCase) &&
                column.Contains("timestamp", StringComparison.OrdinalIgnoreCase));
        if (timeColumn is not null)
        {
            suggestions.Add(
                $"SELECT * FROM {metric.Table} WHERE {timeColumn} >= now() - INTERVAL '24 hour' ORDER BY {timeColumn} DESC LIMIT 500");
            foreach (var tag in tagKeys.Take(3))
            {
                suggestions.Add(
                    $"SELECT {tag}, COUNT(*) AS total FROM {metric.Table} WHERE {timeColumn} >= now() - INTERVAL '24 hour' GROUP BY {tag} ORDER BY total DESC LIMIT 200");
            }
        }
        return suggestions;
    }

    private static IEnumerable<object?> ObjectValues(IReadOnlyDictionary<string, object?> row) =>
        row.Values;

    private static string Humanize(string value) =>
        string.Join(
            ' ',
            value.Split('_', StringSplitOptions.RemoveEmptyEntries)
                .Select(part => char.ToUpperInvariant(part[0]) + part[1..]));

    private static IResult Invalid(string message) =>
        Results.Ok(new ApiEnvelope<object>(
            BusinessCodes.InvalidRequest,
            message,
            null));

    private static IResult Unauthorized() =>
        Results.Ok(new ApiEnvelope<object>(
            BusinessCodes.Unauthorized,
            "会话已失效。",
            null));

    [GeneratedRegex("^[A-Za-z_][A-Za-z0-9_]*$", RegexOptions.CultureInvariant)]
    private static partial Regex SafeIdentifier();
}
