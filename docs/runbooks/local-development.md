# 本地开发 Runbook

完整的启动与端到端验证步骤见 [启动与验证检查清单](startup-verification.md)。

## 启动

```powershell
cd D:\AI\Otel
.\scripts\start-local.ps1
```

服务端口：

| 服务 | 地址 |
|---|---|
| 控制面与 SPA | `http://localhost:5080` |
| PostgreSQL | `127.0.0.1:15432` |
| GreptimeDB HTTP | `127.0.0.1:14300` |
| GreptimeDB PostgreSQL 协议 | `127.0.0.1:14303` |
| OTLP gRPC | `127.0.0.1:4317` |
| OTLP HTTP | `127.0.0.1:4318` |
| Collector Health | `http://localhost:23133` |
| Collector Prometheus 输出（仅排障） | `http://localhost:18888/metrics` |

## 平台自监控

本地栈不需要外部 Prometheus。控制面通过 `Observability__OtlpEndpoint`
把三类信号发给 Collector；Collector 通过内置 `prometheus/self`
接收器抓取自身的 `127.0.0.1:8888/metrics`，两者都写入 `t_platform`。

验证控制面数据已经落库：

```powershell
$body = @{ sql = "SELECT service_name, COUNT(*) AS points FROM http_server_request_duration_seconds_count WHERE greptime_timestamp >= now() - INTERVAL '15 minute' GROUP BY service_name" }
Invoke-RestMethod -Method Post `
  -Uri 'http://localhost:14300/v1/sql?db=t_platform' `
  -ContentType 'application/x-www-form-urlencoded' `
  -Body $body
```

结果应包含 `observatory-control-plane`。Collector 自身指标查询
`otelcol_exporter_queue_size` 时应包含 `observatory-collector`。

控制面导出配置位于 `Observability` 配置节：

| 配置 | 默认值 | 说明 |
|---|---|---|
| `Enabled` | `true` | 是否启用平台自身 OTLP 导出 |
| `OtlpEndpoint` | `http://localhost:4317` | Compose 内为 `http://otel-collector:4317` |
| `OtlpProtocol` | `Grpc` | `Grpc` 或 `HttpProtobuf` |
| `OtlpCompression` | `none` | `none` 或 `gzip` |
| `OtlpTimeoutMilliseconds` | `10000` | 单次导出超时 |
| `ServiceNamespace` | `observatory` | 资源属性 `service.namespace` |
| `ServiceVersion` | 空 | 为空时取程序集版本 |
| `CommitSha` | 空 | 资源属性 `observatory.commit_sha` |
| `TenantId` | `10000000-0000-0000-0000-000000000002` | 平台租户 |
| `MetricExportIntervalMilliseconds` | `15000` | 指标导出间隔 |
| `ExportLogs` | `true` | 是否同时导出结构化日志 |
| `RecordDbStatement` | `false` | 是否在 DB span 中记录 SQL 文本 |
| `BatchMaxQueueSize` | `2048` | 批量导出队列上限 |
| `BatchMaxExportBatchSize` | `512` | 单批最大条数 |
| `BatchScheduledDelayMilliseconds` | `5000` | 批量导出调度间隔 |
| `BatchExportTimeoutMilliseconds` | `30000` | 单批导出超时 |

数据库层由 `Npgsql.OpenTelemetry` 产出 `db.client.operation.duration`、
连接池数量与字节吞吐等标准指标；`RecordDbStatement=false` 时会移除
`db.statement` 等 SQL 文本属性，同时 EF Core 命令日志被限制在 Warning。

## 停止

```powershell
docker compose -f deploy/local/docker-compose.yml down
```

保留卷会保留元数据和遥测数据。需要完全重置本地数据时，明确执行：

```powershell
docker compose -f deploy/local/docker-compose.yml down -v
```

该命令会删除本地 PostgreSQL 与 GreptimeDB 卷，不应在共享环境执行。

## 常见问题

### 端口 14300/14303 被占用

Windows 可能保留 `5424–5523`、`13953–14052` 等动态端口段。使用以下命令检查：

```powershell
netsh interface ipv4 show excludedportrange protocol=tcp
```

Compose 已把 GreptimeDB 映射到 `14300/14303`、PostgreSQL 映射到 `15432`。如果这些端口仍被占用，修改 `deploy/local/docker-compose.yml` 和 `TELEMETRY_ENDPOINT`。

### 控制面提示 Auth:SigningKey

使用启动脚本，或显式设置：

```powershell
$env:Auth__SigningKey = "replace-with-at-least-32-characters"
$env:Seed__Enabled = "true"
$env:Seed__AdminPassword = "replace-with-at-least-12-characters"
```

### 页面能登录但没有数据

1. 检查 Collector：

```powershell
Invoke-RestMethod http://localhost:23133/
```

2. 发送演示数据：

```powershell
.\scripts\seed-telemetry.ps1
```

3. 检查 GreptimeDB 表：

```powershell
docker compose -f deploy/local/docker-compose.yml exec -T postgres `
  psql -h greptimedb -p 4003 -U greptime -d t_demo_commerce -c "\dt"
```

### 查询返回 QUERY_422

查看控制面终端中的 `GreptimeDB HTTP query failed` 日志。常见原因：

- GreptimeDB 版本字段与查询层不一致
- Collector 未写入 `tenant_id`
- 时间范围没有数据
- 查询超出 `X-Greptime-Timeout`

### Npgsql 驱动失败

GreptimeDB 1.3.1 与 Npgsql 的元数据查询不兼容（当前 Npgsql 已升级到 11.x，仍未重新验证），默认驱动已切为 `GreptimeHttp`。除非重新执行 G1 兼容性验证，否则不要把 `Telemetry__Driver` 改为 `Npgsql` 用于生产配置。

## 开发循环

后端：

```powershell
dotnet test Observatory.slnx
dotnet run --project src/Observatory.Api --urls http://localhost:5080
```

前端热更新：

```powershell
cd src/Observatory.Web
npm run dev
```

浏览器链路需要显式开启，Collector 已映射 `4318` 并启用 CORS：

```powershell
$env:VITE_OTEL_ENABLED = "true"
$env:VITE_OTEL_ENDPOINT = "http://localhost:4318/v1/traces"
npm run dev
```

Vite 把 `/api` 代理到 `http://localhost:5080`。

前端质量检查（与 CI 一致）：

```powershell
cd src/Observatory.Web
npm run lint          # oxlint
npm run format:check  # prettier
npm test -- --run     # vitest
npm run build         # tsc -b (TypeScript 7) + vite build (Vite 8)
```

## 配置发布规则

- 不手工编辑 `otel-collector.generated.yaml`。
- 修改 `CollectorConfigRenderer` 后重新运行 `scripts/render-collector.ps1`。
- 提交前运行 Collector `validate`。
- 生产环境后续必须通过配置版本表和分片灰度下发。

