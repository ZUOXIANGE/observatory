using System.Globalization;
using System.Text.Json;
using Observatory.Api.Contracts;

namespace Observatory.Api.Modules.Query;

public static class LogAttributeFilterParser
{
    public const int MaximumFilters = 6;
    public const int MaximumValuesPerFilter = 12;
    public const int MaximumSerializedLength = 8_000;
    public const int MaximumKeyLength = 200;
    public const int MaximumValueLength = 240;

    private static readonly HashSet<string> ComparisonOperators =
        new(StringComparer.OrdinalIgnoreCase) { "gt", "gte", "lt", "lte" };

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    public static OperationResult<IReadOnlyList<LogAttributeFilter>> Parse(
        string? raw,
        string? legacyKey = null,
        string? legacyValue = null)
    {
        if (!string.IsNullOrWhiteSpace(raw) && raw.Length > MaximumSerializedLength)
        {
            return Failure("属性筛选条件过长。");
        }

        if (string.IsNullOrWhiteSpace(raw))
        {
            return ParseLegacy(legacyKey, legacyValue);
        }

        List<AttributeFilterRequest>? request;
        try
        {
            request = JsonSerializer.Deserialize<List<AttributeFilterRequest>>(raw, JsonOptions);
        }
        catch (JsonException)
        {
            return Failure("属性筛选条件格式无效。");
        }

        if (request is null || request.Count == 0)
        {
            return ParseLegacy(legacyKey, legacyValue);
        }
        if (request.Count > MaximumFilters)
        {
            return Failure($"最多支持 {MaximumFilters} 个属性字段条件。");
        }

        var result = new List<LogAttributeFilter>(request.Count);
        var uniqueKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in request)
        {
            var key = item.Key?.Trim();
            if (string.IsNullOrEmpty(key) ||
                key.Length > MaximumKeyLength ||
                key.Any(char.IsControl))
            {
                return Failure("属性字段名无效。");
            }
            if (!uniqueKeys.Add(key))
            {
                return Failure("同一属性字段只能有一个条件。");
            }

            var normalizedOperator = NormalizeOperator(item.Operator);
            if (normalizedOperator is null)
            {
                return Failure("属性筛选操作符无效。");
            }

            var values = item.Values?
                .Select(value => value?.Trim() ?? "")
                .Where(value => value.Length > 0)
                .Distinct(StringComparer.Ordinal)
                .ToList() ?? [];
            if (values.Count == 0 ||
                values.Count > MaximumValuesPerFilter ||
                values.Any(value => value.Length > MaximumValueLength))
            {
                return Failure(
                    $"每个属性条件需要 1 到 {MaximumValuesPerFilter} 个值，单值最多 {MaximumValueLength} 个字符。");
            }
            if (ComparisonOperators.Contains(normalizedOperator) &&
                (values.Count != 1 ||
                 !double.TryParse(
                     values[0],
                     NumberStyles.Float,
                     CultureInfo.InvariantCulture,
                     out _)))
            {
                return Failure("数值比较条件必须提供一个有效数字。");
            }

            result.Add(new LogAttributeFilter(key, normalizedOperator, values));
        }

        return OperationResult<IReadOnlyList<LogAttributeFilter>>.Success(result);
    }

    private static OperationResult<IReadOnlyList<LogAttributeFilter>> ParseLegacy(
        string? legacyKey,
        string? legacyValue)
    {
        var key = legacyKey?.Trim();
        var value = legacyValue?.Trim();
        if (string.IsNullOrEmpty(key) || string.IsNullOrEmpty(value))
        {
            return OperationResult<IReadOnlyList<LogAttributeFilter>>.Success(
                Array.Empty<LogAttributeFilter>());
        }
        if (key.Length > MaximumKeyLength || value.Length > MaximumValueLength)
        {
            return Failure("属性筛选条件过长。");
        }

        return OperationResult<IReadOnlyList<LogAttributeFilter>>.Success(
            [new LogAttributeFilter(key, "eq", [value])]);
    }

    private static string? NormalizeOperator(string? value) =>
        value?.Trim().ToLowerInvariant() switch
        {
            "=" or "==" or "eq" => "eq",
            "!=" or "ne" => "ne",
            "contains" or "like" => "contains",
            ">" or "gt" => "gt",
            ">=" or "gte" => "gte",
            "<" or "lt" => "lt",
            "<=" or "lte" => "lte",
            _ => null,
        };

    private static OperationResult<IReadOnlyList<LogAttributeFilter>> Failure(string message) =>
        OperationResult<IReadOnlyList<LogAttributeFilter>>.Failure(
            BusinessCodes.InvalidRequest,
            message);

    private sealed record AttributeFilterRequest(
        string? Key,
        string? Operator,
        IReadOnlyList<string>? Values);
}
