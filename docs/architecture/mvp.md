# MVP 架构与边界

## 运行时拓扑

```text
React SPA
   |
   v
ASP.NET Core 10 控制面
   |-- PostgreSQL：租户、账号、会话、仪表盘、规则、审计
   |-- GreptimeDB HTTP /v1/sql：按服务端解析出的租户库查询
   |-- Audit Spool：先落盘，再批量幂等写入 audit_logs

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
- 租户侧可使用只读 SQL，但必须经过 SqlParserCS AST 校验、当前租户实际表目录白名单、时间范围约束和并发闸门。
- 平台管理员自由 SQL 仍绑定单个租户数据库并执行同一套安全与资源约束。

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

- 本地 Compose 未提供 Agent 分片和一致性哈希，只验证 Collector routing 与真实 GreptimeDB 写入；Kubernetes Chart 为每个租户提供强制覆写 `tenant_id` 的 Agent。
- 本地直连 Collector 时 `tenant_id` 仍由 OTLP resource 属性自报；生产路径由 Agent 覆盖客户端值，并用 NetworkPolicy 限制网关入口。
- 本地 GreptimeDB 未配置静态账号分级；生产 Helm 启动时强制要求独立 `ro` 查询账号与管理员账号不同。GreptimeDB 账号仍是全局能力，租户边界由控制面固定数据库和 SQL 代理承担。
- Collector 配置由 PostgreSQL 中的不可变版本生成，支持发布、回滚和定期拉取热重载；租户生命周期与配额状态会触发新版本。

## 安全与测试

- Argon2id：64 MiB、3 次迭代、并行度 2。
- Refresh Token 只存 SHA-256 哈希，轮换时吊销旧会话。
- xUnit v3 覆盖认证、租户越权、SQL 白名单、模板形态、Trace 组装、Collector 渲染和 API 集成。
- SPA 通过 Authorization Header 访问 API，不持有 GreptimeDB 凭证。

