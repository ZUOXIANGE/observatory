using SqlParser;
using SqlParser.Ast;
using SqlParser.Dialects;

namespace ObservePlatform.Api.Modules.Query;

public sealed record SqlValidationResult(bool IsAllowed, string Reason)
{
    public static SqlValidationResult Allow() => new(true, string.Empty);
    public static SqlValidationResult Reject(string reason) => new(false, reason);
}

public sealed class SqlGuard
{
    private const int MaxSqlLength = 20_000;

    public SqlValidationResult Validate(string sql, IReadOnlySet<string> allowedTables)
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

        var visitor = new QueryGuardVisitor(allowedTables);
        ((IElement)statement).Visit(visitor);
        return visitor.Reason is null
            ? SqlValidationResult.Allow()
            : SqlValidationResult.Reject(visitor.Reason);
    }

    private static bool IsReadOnlyStatement(Statement statement) =>
        statement is Statement.Select
            or Statement.ShowTables
            or Statement.ShowColumns
            or Statement.ShowCreate
            or Statement.ShowDatabases
            or Statement.ShowFunctions
            or Statement.ShowSchemas
            or Statement.ShowStatus
            or Statement.ShowVariable
            or Statement.ShowVariables
            or Statement.ExplainTable;

    private sealed class QueryGuardVisitor(IReadOnlySet<string> allowedTables) : Visitor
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
                !allowedTables.Contains(table))
            {
                Reason = $"表 {table} 未在租户白名单中。";
                return ControlFlow.Break;
            }

            return ControlFlow.Continue;
        }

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
