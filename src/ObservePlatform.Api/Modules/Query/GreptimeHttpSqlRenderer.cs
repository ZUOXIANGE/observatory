using System.Globalization;
using System.Text.RegularExpressions;

namespace ObservePlatform.Api.Modules.Query;

public static partial class GreptimeHttpSqlRenderer
{
    public static string Render(
        string sql,
        IReadOnlyDictionary<string, object?> parameters) =>
        ParameterPattern().Replace(sql, match =>
        {
            var name = match.Groups[1].Value;
            if (!parameters.TryGetValue(name, out var value))
            {
                throw new InvalidOperationException($"Missing SQL parameter: {name}");
            }

            return ToSqlLiteral(value);
        });

    private static string ToSqlLiteral(object? value) =>
        value switch
        {
            null => "NULL",
            string text => $"'{text.Replace("'", "''", StringComparison.Ordinal)}'",
            DateTimeOffset timestamp =>
                $"TIMESTAMP '{timestamp.UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss.ffffff", CultureInfo.InvariantCulture)}'",
            DateTime timestamp =>
                $"TIMESTAMP '{timestamp.ToUniversalTime().ToString("yyyy-MM-dd HH:mm:ss.ffffff", CultureInfo.InvariantCulture)}'",
            bool boolean => boolean ? "TRUE" : "FALSE",
            byte or short or int or long or uint or ulong =>
                Convert.ToString(value, CultureInfo.InvariantCulture)!,
            float or double or decimal =>
                Convert.ToString(value, CultureInfo.InvariantCulture)!,
            _ => throw new InvalidOperationException(
                $"Unsupported SQL parameter type: {value.GetType().FullName}"),
        };

    [GeneratedRegex("@([A-Za-z_][A-Za-z0-9_]*)", RegexOptions.CultureInvariant)]
    private static partial Regex ParameterPattern();
}

