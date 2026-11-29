using SqlParser;
using SqlParser.Ast;
using SqlParser.Dialects;

namespace Observatory.Api.Modules.Query;

public sealed record SqlValidationResult(bool IsAllowed, string Reason, bool IsSelect = false)
{
    public static SqlValidationResult Allow(bool isSelect = false) =>
        new(true, string.Empty, isSelect);

    public static SqlValidationResult Reject(string reason) => new(false, reason);
}

public sealed class SqlGuard
{
    private const int MaxSqlLength = 20_000;
    private static readonly HashSet<string> TimeColumnNames =
        new(StringComparer.OrdinalIgnoreCase)
        {
            "timestamp",
            "ts",
            "time",
            "greptime_timestamp",
        };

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

    private static bool HasTimeConstraint(Statement statement) =>
        statement is Statement.Select select &&
        HasTimeConstraint(select.Query.Body);

    private static bool HasTimeConstraint(SetExpression expression) =>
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

    private static bool HasTimeConstraint(Expression? expression) =>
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
                    or BinaryOperator.LtEq
                    or BinaryOperator.Eq
                    or BinaryOperator.NotEq,
            } binary =>
                IsTimeIdentifier(binary.Left) || IsTimeIdentifier(binary.Right),
            _ => false,
        };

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
