# 启动与验证检查清单

本文按顺序串起「启动本地平台 → 注入演示遥测 → 启动 OpenTelemetry Demo → 端到端验证」的完整流程，每一步都给出命令和预期结果，用于本地开发自检、发布前回归和问题定位。

相关文档：

- [本地开发手册](local-development.md)：端口、日常开发循环与排障
- [OpenTelemetry Demo 验证报告](../validation/opentelemetry-demo/README.md)：一次完整验证的环境、证据与截图
- [系统设计](../architecture/system-design.md)：数据面与控制面架构

## 1. 前置条件

- .NET SDK 10.0.404+（由 [global.json](../../global.json) 固定）
- Node.js 20.19+ 或 22.12+（Vite 8 要求；CI 使用 22）
- Docker Desktop 已启动
- 仓库根目录执行本文命令（`d:\AI\Otel`）

确认端口未被占用（无输出即空闲）：

```powershell
5080,15432,14300,14303,4317,4318,23133,18888,8080 | ForEach-Object {
    Get-NetTCPConnection -LocalPort $_ -State Listen -ErrorAction SilentlyContinue
}
```

> Windows 可能保留 `5424–5523`、`13953–14052` 等动态端口段，因此本地映射使用 PostgreSQL `15432`、GreptimeDB `14300/14303`、Collector 健康检查 `23133`。确认保留段可用 `netsh interface ipv4 show excludedportrange protocol=tcp`。

## 2. 启动本地平台

```powershell
.\scripts\start-local.ps1
```

脚本会依次：渲染 Collector 配置、安装前端依赖并构建 SPA、`dotnet publish` 控制面、构建镜像并启动 Compose，最后轮询 `/health/live` 直到就绪。

预期输出：

```text
Observatory is ready: http://localhost:5080
```

首次执行需要拉取镜像和安装 npm 包；后续复用本地卷和缓存，速度明显更快。

### 检查点 2.1 容器状态

```powershell
docker ps --format '{{.Names}}\t{{.Status}}' | Select-String 'observatory-local'
```

预期：

| 容器 | 预期状态 |
| --- | --- |
| `observatory-local-postgres-1` | `Up (healthy)` |
| `observatory-local-greptimedb-1` | `Up` |
| `observatory-local-otel-collector-1` | `Up` |
| `observatory-local-control-plane-1` | `Up` |
| `observatory-local-greptime-init-1` | `Exited (0)`（初始化完成后正常退出） |

### 检查点 2.2 平台健康

```powershell
Invoke-RestMethod http://localhost:5080/health/live
```

预期返回：

```text
status
------
ok
```

### 检查点 2.3 登录与控制面可用

```powershell
$login = Invoke-RestMethod -Method Post `
    -Uri 'http://localhost:5080/api/v1/auth/login' `
    -ContentType 'application/json' `
    -Body (@{ userName = 'admin'; password = 'ChangeMe!12345' } | ConvertTo-Json)
$login.code
$login.data.accessToken.Substring(0, 16)
```

预期 `code` 为 `OK`，并返回可用的 `accessToken`。凭据可通过 `AUTH_SIGNING_KEY`、`SEED_ADMIN_PASSWORD` 覆盖，见 [.env.example](../../.env.example)。

## 3. 注入演示遥测

```powershell
.\scripts\seed-telemetry.ps1
```

预期输出：

```text
Seeded tenant 10000000-0000-0000-0000-000000000001, trace <trace-id> through http://localhost:4318.
```

该脚本向 Collector 的 OTLP/HTTP 端口发送日志、Trace 和指标，写入演示租户对应的 `t_demo_commerce` 库（租户与库的映射由控制面 Seed 数据定义）。

### 检查点 3.1 数据落库

```powershell
$body = @{
    sql = "SELECT COUNT(*) AS logs FROM opentelemetry_logs WHERE timestamp >= now() - INTERVAL '30 minute'"
}
Invoke-RestMethod -Method Post `
    -Uri 'http://localhost:14300/v1/sql?db=t_demo_commerce' `
    -ContentType 'application/x-www-form-urlencoded' `
    -Body $body
```

预期 `total_rows = 1` 且计数大于 0。Trace 同理替换表名为 `opentelemetry_traces`。

> Collector 的 batch 导出和 GreptimeDB 写入有小幅延迟，刚注入完查询可能短暂为 0，等待数十秒后重试。

## 4. 启动 OpenTelemetry Demo

首次执行会自动浅克隆官方 Demo 到 `.artifacts/opentelemetry-demo`：

```powershell
.\deploy\testing\opentelemetry-demo\run-demo.ps1
```

已有克隆时可跳过克隆：

```powershell
.\deploy\testing\opentelemetry-demo\run-demo.ps1 -SkipClone
```

预期输出：

```text
Demo UI: http://localhost:8080
Observatory: http://localhost:5080
```

链路：

```text
OpenTelemetry Demo
  -> Demo Collector（注入 tenant_id）
  -> Observatory Collector（宿主机 4318）
  -> GreptimeDB / t_demo_commerce
```

### 检查点 4.1 Demo 容器

```powershell
docker ps --format '{{.Names}}\t{{.Status}}' | Select-String 'accounting|frontend|checkout|load-generator|otel-collector|kafka'
```

预期 23 个 Demo 容器均为 `Up`，依赖数据库/缓存的服务应带 `(healthy)`。`load-generator` 负责持续产生流量，必须处于运行状态。

### 检查点 4.2 Demo 前台可访问

```powershell
(Invoke-WebRequest -Uri 'http://localhost:8080' -TimeoutSec 15 -UseBasicParsing).StatusCode
```

预期 `200`。若刚启动时返回 "response ended prematurely"，等待 frontend-proxy 健康后重试。

## 5. 端到端验证

```powershell
.\deploy\testing\opentelemetry-demo\verify-demo.ps1 -WaitMinutes 15
```

脚本在 `t_demo_commerce` 中统计最近 30 分钟的日志、Trace 和 Trace 派生指标，达到阈值（默认各 25/25/10）后输出 JSON 并退出 0：

```json
{
  "verifiedAt": "2026-12-01T05:50:11.1452663Z",
  "database": "t_demo_commerce",
  "logsLast30Minutes": 1955,
  "tracesLast30Minutes": 232,
  "traceMetricRowsLast30Minutes": 68
}
```

可在 Demo 运行期间重复执行，观察计数持续增长。

## 6. 页面验证清单

浏览器打开 `http://localhost:5080`，使用 `admin` / `ChangeMe!12345` 登录，逐项确认：

| 页面 | 预期 |
| --- | --- |
| 运行总览 | 加载出 Demo Commerce 租户的日志/链路线图，无错误横幅 |
| 日志 | 能按服务、严重级别筛选，直方图有数据 |
| 链路 | 列表与瀑布图能看到 Demo 服务（如 `checkout`、`frontend`） |
| 告警 | 规则与历史记录正常显示；新建渠道下拉包含 Webhook、Slack、Microsoft Teams、钉钉、飞书、企业微信机器人、SMTP Email |
| 切换租户 | 切到 `Platform` 后能看到控制面与 Collector 自监控数据 |

可选：通过 API 冒烟验证企业微信渠道可创建（执行后自动删除，不污染数据）：

```powershell
$login = Invoke-RestMethod -Method Post -Uri 'http://localhost:5080/api/v1/auth/login' `
    -ContentType 'application/json' `
    -Body (@{ userName = 'admin'; password = 'ChangeMe!12345' } | ConvertTo-Json)
$headers = @{ Authorization = "Bearer $($login.data.accessToken)" }
$tenantId = '10000000-0000-0000-0000-000000000001'
$created = Invoke-RestMethod -Method Post -Uri 'http://localhost:5080/api/v1/alerts/channels' `
    -Headers $headers -ContentType 'application/json' `
    -Body (@{
        tenantId = $tenantId
        name = 'WeCom smoke test'
        type = 'wecom'
        configJson = (@{
            url = 'https://qyapi.weixin.qq.com/cgi-bin/webhook/send?key=00000000-0000-0000-0000-000000000000'
        } | ConvertTo-Json -Compress)
    } | ConvertTo-Json)
$created.code
Invoke-RestMethod -Method Delete `
    -Uri "http://localhost:5080/api/v1/alerts/channels/$($created.data.id)?tenantId=$tenantId" `
    -Headers $headers
```

预期两次调用 `code` 均为 `OK`，`type` 为 `wecom`。

## 7. 停止与重置

```powershell
# 停止平台栈（保留数据卷）
docker compose -f deploy/local/docker-compose.yml down

# 停止 OpenTelemetry Demo
docker compose --project-name observatory-otel-demo `
    --env-file .artifacts/opentelemetry-demo/.env `
    -f .artifacts/opentelemetry-demo/compose.yaml `
    -f .artifacts/opentelemetry-demo/compose.full.yaml `
    -f deploy/testing/opentelemetry-demo/compose.observatory.yaml down
```

需要完全干净的本地数据时，对平台栈追加 `-v` 删除 PostgreSQL / GreptimeDB 卷（不要用于共享环境）：

```powershell
docker compose -f deploy/local/docker-compose.yml down -v
```

## 8. 验证失败时

| 现象 | 排查方向 |
| --- | --- |
| `start-local.ps1` 超时未就绪 | `docker compose -f deploy/local/docker-compose.yml logs control-plane` |
| 页面能登录但没有数据 | 检查 `http://localhost:23133/`，重新执行 `seed-telemetry.ps1` |
| Demo 数据为 0 | `docker logs otel-collector` 查看导出失败；确认 4318 可达、`tenant_id` 已注入 |
| 查询返回 `QUERY_422` | 查看控制面 `GreptimeDB HTTP query failed` 日志，核对时间范围与租户库 |
| 端口冲突 | 按第 1 节检查端口与 Windows 保留段 |

更多排障细节见 [本地开发手册](local-development.md)。
