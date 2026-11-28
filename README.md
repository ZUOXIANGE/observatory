# 观星台 · 自建可观测平台

这是《自建可观测平台技术方案》的首期可运行垂直切片。它打通了登录、租户隔离、遥测查询、日志检索、Trace 瀑布图、仪表盘与告警规则基础接口，并提供 PostgreSQL、GreptimeDB 和 OTel Collector 的本地数据面。

## 已实现

- ASP.NET Core 10 模块化单体，统一 `{code,msg,data}` 响应信封
- Argon2id 密码哈希、JWT Access Token、Refresh Token 轮换与会话吊销
- 普通用户租户绑定、平台管理员显式租户切换、越权拒绝
- EF Core 10 + PostgreSQL 元数据与迁移
- GreptimeDB HTTP SQL 查询驱动及类型化参数渲染
- SqlParserCS AST 白名单：拒绝 DDL、DML、多语句、系统表、跨库表名和前置通配符 `LIKE`
- 模板化日志、Trace 列表、Trace 详情和总览查询，租户侧不接受 SQL 文本
- Trace 按 `span_id` 去重、孤儿 Span 标记、2000 Span 截断
- 仪表盘 CRUD 基础接口、告警规则基础接口与异步审计缓冲
- Collector 配置代码化渲染、快照约束和 `otelcol validate` 兼容
- React 18 + MUI SPA：登录、租户切换、总览、日志、Trace 瀑布图、告警和仪表盘
- Docker Compose 本地数据面与三类 OTLP 信号造数工具

## 快速启动

环境要求：

- .NET SDK 10.0.404+
- Node.js 20+
- Docker Desktop
- Windows 用户需确认端口 `3970–4069` 没有被系统保留；本项目将 GreptimeDB 映射到 `14000/14003`

在 PowerShell 中执行：

```powershell
cd D:\AI\Otel
.\scripts\start-local.ps1
```

首次启动会：

1. 编译 SPA。
2. 启动 PostgreSQL、GreptimeDB、Collector。
3. 应用 EF Core 迁移。
4. 创建演示租户和平台管理员。
5. 在 `http://localhost:5080` 启动控制面并托管 SPA。

默认开发账号：

```text
用户名：admin
密码：ChangeMe!12345
```

这些凭据只用于本地开发。通过环境变量 `AUTH_SIGNING_KEY` 和 `SEED_ADMIN_PASSWORD` 覆盖默认值。

## 写入演示遥测

控制面启动后，在另一个 PowerShell 窗口执行：

```powershell
.\scripts\seed-telemetry.ps1
```

脚本会向 Collector 发送日志、Trace 和指标，并注入演示租户：

```text
tenant_id = 10000000-0000-0000-0000-000000000001
```

如果只需要无 Collector 的 UI 演示，可执行：

```powershell
.\scripts\start-local.ps1 -DemoTelemetry
```

## 验证

```powershell
dotnet test ObservePlatform.slnx
cd src/ObservePlatform.Web
npm test -- --run
npm run build
```

Collector 配置验证：

```powershell
.\scripts\render-collector.ps1
docker run --rm `
  -v "$((Resolve-Path 'deploy/local/otel-collector.generated.yaml').Path):/etc/otelcol/config.yaml:ro" `
  otel/opentelemetry-collector-contrib:0.166.0 `
  validate --config=/etc/otelcol/config.yaml
```

## 工程结构

```text
src/ObservePlatform.Api         控制面、查询代理、迁移与 Collector 渲染
src/ObservePlatform.Web         React SPA
tests/                          xUnit v3 单元与集成测试
tools/ObservePlatform.ConfigTool       生成 Collector 配置
tools/ObservePlatform.TelemetrySeeder  发送 OTLP 演示信号
deploy/local                    Docker Compose 与 GreptimeDB 初始化
docs/                           架构边界与本地 Runbook
```

## 当前边界

本首期交付不是 24 周全量里程碑。尚未包含：

- K8s Operator、Helm/Kustomize、NetworkPolicy
- Vector Agent、otel-agent 两级路由与 tail sampling
- Perses 组件嵌入与插件适配
- Quartz 告警调度、通知适配器和状态机
- 容量压测、HA、备份恢复和正式 Jaeger 降级入口
- 写入侧租户身份鉴别

详细说明见 [MVP 架构与边界](docs/architecture/mvp.md) 和 [本地开发 Runbook](docs/runbooks/local-development.md)。

