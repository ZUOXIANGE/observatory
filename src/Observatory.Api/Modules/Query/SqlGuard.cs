using SqlParser;
using SqlParser.Ast;
using SqlParser.Dialects;
using System.Globalization;
using System.Text.RegularExpressions;
using Observatory.Api.Infrastructure.DependencyInjection;

namespace Observatory.Api.Modules.Query;

public sealed record SqlValidationResult(bool IsAllowed, string Reason, bool IsSelect = false)
{
    public static SqlValidationResult Allow(bool isSelect = false) =>
        new(true, string.Empty, isSelect);

    public static SqlValidationResult Reject(string reason) => new(false, reason);
}

[RegisterSingleton]
public sealed partial class SqlGuard
{
    private const int MaxSqlLength = 20_000;
    private static readonly TimeSpan MaximumLookback = TimeSpan.FromDays(7);
    private static readonly TimeSpan MaximumFutureSkew = TimeSpan.FromMinutes(5);
    private static readonly HashSet<string> TimeColumnNames =
        new(StringComparer.OrdinalIgnoreCase)
        {
            "timestamp",
            "ts",
            "time",
            "greptime_timestamp",
        };
    private readonly TimeProvider _clock;

    public SqlGuard(TimeProvider? clock = null)
    {
        _clock = clock ?? TimeProvider.System;
    }

    public SqlValidationResult Validate(
        string sql,
        IReadOnlySet<string> allowedTables,
        IReadOnlySet<string>? allowedTablePrefixes = null,
        bool requireTimeConstraint = false)
    {
        if (string.IsNullOrWhiteSpace(sql) || sql.Length > MaxSqlLength)
        {
            return SqlValidationResult.Reject("SQL 为空或超过长度限制。");
        }

        Sequence<Statement> statements;
        try
        {
            statements = new SqlQueryParser().Parse(sql, new PostgreSqlDialect());
        }
        catch (Exception)
        {
            return SqlValidationResult.Reject("SQL 解析失败。");
        }

        if (statements.Count != 1)
        {
            return SqlValidationResult.Reject("只允许单条语句。");
        }

        var statement = statements[0];
        if (!IsReadOnlyStatement(statement))
        {
            return SqlValidationResult.Reject("只允许 SELECT、SHOW 或 DESCRIBE。");
        }

        if (statement is Statement.Select select &&
            select.Query is { } query &&
            (query.Locks?.Count > 0 ||
             query.Body is SetExpression.SelectExpression body &&
             body.Select.Into is not null))
        {
            return SqlValidationResult.Reject(
                "查询不允许使用 SELECT INTO 或行锁子句。");
        }

        if (requireTimeConstraint &&
            statement is Statement.Select &&
            !HasTimeConstraint(statement))
        {
            return SqlValidationResult.Reject(
                "查询必须包含 timestamp、ts、time 或 greptime_timestamp 时间范围条件。");
        }

        var visitor = new QueryGuardVisitor(allowedTables, allowedTablePrefixes);
        ((IElement)statement).Visit(visitor);
        return visitor.Reason is null
            ? SqlValidationResult.Allow(statement is Statement.Select)
            : SqlValidationResult.Reject(visitor.Reason);
    }

    public static string WrapWithRowLimit(string sql, int rowLimit)
    {
        var inner = sql.Trim().TrimEnd(';');
        return $"SELECT * FROM ({inner}) AS observatory_query LIMIT {Math.Max(rowLimit + 1, 2)}";
    }

    private bool HasTimeConstraint(Statement statement) =>
        statement is Statement.Select select &&
        HasTimeConstraint(select.Query.Body);

    private bool HasTimeConstraint(SetExpression expression) =>
        expression switch
        {
            SetExpression.SelectExpression select =>
                HasTimeConstraint(select.Select.Selection),
            SetExpression.QueryExpression query =>
                HasTimeConstraint(query.Query.Body),
            SetExpression.SetOperation set =>
                HasTimeConstraint(set.Left) && HasTimeConstraint(set.Right),
            _ => false,
        };

    private bool HasTimeConstraint(Expression? expression) =>
        expression switch
        {
            null => false,
            Expression.BinaryOp { Op: BinaryOperator.And } binary =>
                HasTimeConstraint(binary.Left) || HasTimeConstraint(binary.Right),
            Expression.BinaryOp
            {
                Op: BinaryOperator.Gt
                    or BinaryOperator.GtEq
                    or BinaryOperator.Lt
                    or BinaryOperator.LtEq,
            } binary => IsValidLowerTimeBound(binary),
            Expression.BinaryOp
            {
                Op: BinaryOperator.Eq,
            } binary => IsValidPointComparison(binary),
            _ => false,
        };

    private bool IsValidLowerTimeBound(Expression.BinaryOp comparison)
    {
        if (IsTimeIdentifier(comparison.Left) &&
            comparison.Op is BinaryOperator.Gt or BinaryOperator.GtEq)
        {
            return IsTemporalBound(comparison.Right);
        }

        return IsTimeIdentifier(comparison.Right) &&
               comparison.Op is BinaryOperator.Lt or BinaryOperator.LtEq &&
               IsTemporalBound(comparison.Left);
    }

    private bool IsValidPointComparison(Expression.BinaryOp comparison)
    {
        if (IsTimeIdentifier(comparison.Left))
        {
            return IsTemporalBound(comparison.Right);
        }

        return IsTimeIdentifier(comparison.Right) &&
               IsTemporalBound(comparison.Left);
    }

    private bool IsTemporalBound(Expression expression)
    {
        if (expression is Expression.LiteralValue
            {
                Value: Value.Placeholder,
            })
        {
            return true;
        }

        if (expression is Expression.TypedString typed &&
            typed.DataType.GetType().Name is "Timestamp" or "Date" or "Time")
        {
            return IsTimestampWithinAllowedWindow(typed.Value);
        }

        if (expression is Expression.Function timeFunction &&
            IsCurrentTimeFunction(timeFunction))
        {
            return true;
        }

        if (expression is Expression.BinaryOp
            {
                Left: Expression.Function function,
                Right: Expression.Interval interval,
            } binary &&
            IsCurrentTimeFunction(function) &&
            binary.Op is BinaryOperator.Plus or BinaryOperator.Minus)
        {
            if (!TryReadInterval(interval, out var duration))
            {
                return false;
            }

            return binary.Op == BinaryOperator.Minus
                ? duration <= MaximumLookback
                : duration <= MaximumFutureSkew;
        }

        return false;
    }

    private bool IsTimestampWithinAllowedWindow(string value)
    {
        if (!DateTimeOffset.TryParse(
                value,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                out var timestamp))
        {
            return false;
        }

        var now = _clock.GetUtcNow();
        return timestamp >= now - MaximumLookback &&
               timestamp <= now + MaximumFutureSkew;
    }

    private static bool IsCurrentTimeFunction(Expression.Function function)
    {
        var name = function.Name.ToString();
        return name.Equals("now", StringComparison.OrdinalIgnoreCase) ||
               name.Equals("current_timestamp", StringComparison.OrdinalIgnoreCase) ||
               name.Equals("current_date", StringComparison.OrdinalIgnoreCase);
    }

    private static bool TryReadInterval(Expression.Interval interval, out TimeSpan duration)
    {
        duration = TimeSpan.Zero;
        var value = interval.Value is Expression.LiteralValue
        {
            Value: Value.SingleQuotedString quoted,
        }
            ? quoted.Value
            : interval.Value.ToString();
        var matches = IntervalPartPattern().Matches(value);
        if (matches.Count == 0)
        {
            return false;
        }

        foreach (Match match in matches)
        {
            if (!double.TryParse(
                    match.Groups["value"].Value,
                    NumberStyles.Float,
                    CultureInfo.InvariantCulture,
                    out var amount))
            {
                return false;
            }

            var unit = match.Groups["unit"].Value.ToLowerInvariant();
            var seconds = unit switch
            {
                "second" or "seconds" => amount,
                "minute" or "minutes" => amount * 60,
                "hour" or "hours" => amount * 3_600,
                "day" or "days" => amount * 86_400,
                "week" or "weeks" => amount * 604_800,
                _ => double.MaxValue,
            };
            if (!double.IsFinite(seconds) ||
                seconds < 0 ||
                duration.TotalSeconds + seconds > MaximumLookback.TotalSeconds)
            {
                return false;
            }
            duration += TimeSpan.FromSeconds(seconds);
        }

        return true;
    }

    private static bool IsTimeIdentifier(Expression expression) =>
        expression switch
        {
            Expression.Identifier identifier =>
                TimeColumnNames.Contains(identifier.Ident.Value),
            Expression.CompoundIdentifier identifier =>
                identifier.Idents.Count > 0 &&
                TimeColumnNames.Contains(identifier.Idents.Last().Value),
            _ => false,
        };

    [GeneratedRegex(
        @"(?<value>\d+(?:\.\d+)?)\s*(?<unit>seconds?|minutes?|hours?|days?|weeks?)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex IntervalPartPattern();

    private static bool IsReadOnlyStatement(Statement statement) =>
        statement is Statement.Select
            or Statement.ShowTables
            or Statement.ShowColumns
            or Statement.ShowCreate
            or Statement.ShowFunctions
            or Statement.ShowSchemas
            or Statement.ShowStatus
            or Statement.ShowVariable
            or Statement.ShowVariables
            or Statement.ExplainTable;

    private sealed class QueryGuardVisitor(
        IReadOnlySet<string> allowedTables,
        IReadOnlySet<string>? allowedTablePrefixes) : Visitor
    {
        private static readonly HashSet<string> ForbiddenNamespaces =
            new(StringComparer.OrdinalIgnoreCase)
            {
                "information_schema",
                "pg_catalog",
                "pg_toast",
                "mysql",
                "system",
            };

        public string? Reason { get; private set; }

        public override ControlFlow PreVisitQuery(SqlParser.Ast.Query query)
        {
            if (query.Locks?.Count > 0 ||
                query.Body is SetExpression.SelectExpression body &&
                body.Select.Into is not null)
            {
                Reason = "查询不允许使用 SELECT INTO 或行锁子句。";
                return ControlFlow.Break;
            }

            return ControlFlow.Continue;
        }

        public override ControlFlow PreVisitRelation(ObjectName relation)
        {
            if (relation.Values.Count != 1)
            {
                Reason = "禁止使用带库或 schema 前缀的表名。";
                return ControlFlow.Break;
            }

            var table = relation.Values[0].Value;
            if (ForbiddenNamespaces.Contains(table) ||
                table.StartsWith("greptime_", StringComparison.OrdinalIgnoreCase) ||
                !IsAllowedTable(table))
            {
                Reason = $"表 {table} 未在租户白名单中。";
                return ControlFlow.Break;
            }

            return ControlFlow.Continue;
        }

        private bool IsAllowedTable(string table) =>
            allowedTables.Contains(table) ||
            (allowedTablePrefixes?.Any(prefix =>
                table.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) ?? false);

        public override ControlFlow PreVisitExpression(Expression expression)
        {
            if (expression is Expression.Like like && StartsWithWildcard(like.Pattern))
            {
                Reason = "日志全文查询禁止使用前置通配符 LIKE。";
                return ControlFlow.Break;
            }

            if (expression is Expression.ILike ilike && StartsWithWildcard(ilike.Pattern))
            {
                Reason = "日志全文查询禁止使用前置通配符 ILIKE。";
                return ControlFlow.Break;
            }

            return ControlFlow.Continue;
        }

        private static bool StartsWithWildcard(Expression expression) =>
            expression is Expression.LiteralValue
            {
                Value: Value.SingleQuotedString { Value: var value },
            } &&
            value.StartsWith('%');
    }
}
