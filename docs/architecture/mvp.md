# MVP 架构与边界

## 运行时拓扑

```text
React SPA
   |
   v
ASP.NET Core 10 控制面
   |-- PostgreSQL：租户、账号、会话、仪表盘、规则、审计
   |-- GreptimeDB HTTP /v1/sql：按服务端解析出的租户库查询
   |-- Audit Channel：异步批量写 audit_logs

OTLP HTTP/gRPC
   |
   v
OTel Collector
   |-- routing/metrics
   |-- routing/logs
   |-- routing/traces
   |-- default -> file/quarantine
   |
   v
GreptimeDB v1.3.1
   |-- opentelemetry_logs
   |-- opentelemetry_traces
   |-- metrics tables
```

## 租户边界

- JWT 只包含 `sub` 和 `sid`，不包含租户或角色。
- 每个受保护请求都从 PostgreSQL 重新解析用户、会话与租户绑定。
- 普通用户不传租户时，只有一个绑定租户才自动解析；多个绑定必须显式选择。
- 平台管理员必须显式选择租户。
- 租户库名来自 `tenants.storage_db`，请求体无法覆盖。
- 租户侧查询只接受注册模板与变量，不接受 SQL 文本。
- 管理员自由 SQL 仍经过 SqlParserCS AST 白名单。

## 查询驱动决策

系统设计中原定优先验证 Npgsql PostgreSQL 协议。实测 GreptimeDB 1.3.1 时，Npgsql 10 在建立连接阶段执行的元数据查询被 GreptimeDB 规划器拒绝：

```text
P0000: Error during planning:
Correlated scalar subquery must be aggregated to return at most one row
```

因此按系统设计预设的 Plan B，默认查询驱动改为 GreptimeDB HTTP `/v1/sql`。模板 SQL 仍使用 `@Name` 占位符，执行前由 `GreptimeHttpSqlRenderer` 按强类型转换为 SQL 字面量；字符串会进行单引号转义。Npgsql 驱动代码保留，便于后续 GreptimeDB 兼容性改善后重新验证。

## 当前字段对齐

GreptimeDB 1.3.1 的 OTLP 自动建表字段与系统设计抽象表模型存在差异，MVP 对齐如下：

| 信号 | 表 | 主要字段 |
|---|---|---|
| 日志 | `opentelemetry_logs` | `timestamp`、`body`、`severity_text`、`service_name`、`trace_id` |
| 链路 | `opentelemetry_traces` | `span_status_code`、`span_status_message`、`duration_nano`、`parent_span_id` |

查询层通过别名向 SPA 暴露稳定契约，例如 `severity_text AS severity`、`span_status_code AS status_code`。

## 数据面已知取舍

- 本地 Compose 未提供 Agent 分片和一致性哈希，只验证 Collector routing 与真实 GreptimeDB 写入。
- `tenant_id` 仍由 OTLP resource 属性自报，写入侧信任边界与系统设计 v3.2 的已知缺陷一致。
- 本地 GreptimeDB 未配置静态账号分级；生产部署必须使用独立 `ro` 查询账号和网络策略。
- Collector 配置按演示租户固定生成；租户生命周期变更后的灰度下发属于后续里程碑。

## 安全与测试

- Argon2id：64 MiB、3 次迭代、并行度 2。
- Refresh Token 只存 SHA-256 哈希，轮换时吊销旧会话。
- xUnit v3 覆盖认证、租户越权、SQL 白名单、模板形态、Trace 组装、Collector 渲染和 API 集成。
- SPA 通过 Authorization Header 访问 API，不持有 GreptimeDB 凭证。

