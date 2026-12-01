# 观星台 · Observatory

![观星台 Observatory](assets/branding/observatory-logo.svg)

观星台（Observatory）是面向多租户 OpenTelemetry 遥测的一体化可观测平台，提供总览、数据流、日志、指标、链路、仪表盘、告警、事件和访问控制。基础数据面由 PostgreSQL、GreptimeDB 与 OpenTelemetry Collector 组成。

## 已实现

- ASP.NET Core 10 模块化单体，统一 `{code,msg,data}` 响应信封
- Argon2id 密码哈希、JWT Access Token、Refresh Token 轮换与会话吊销
- 普通用户租户绑定、平台管理员显式租户切换、越权拒绝
- EF Core 10 + PostgreSQL 元数据与迁移
- GreptimeDB HTTP SQL 查询驱动及类型化参数渲染
- SqlParserCS AST 白名单：拒绝 DDL、DML、多语句、系统表、跨库表名和前置通配符 `LIKE`
- 预置日志、Trace 列表、Trace 详情和总览查询模板，并支持租户只读自由 SQL
- 租户只读 SQL 查询、AST 白名单、行数限制与租户级查询 API Token
- SQL 执行工作台记录个人查询历史、耗时、行数和成功/失败摘要，支持历史回填与清空
- Trace 按 `span_id` 去重、孤儿 Span 标记、2000 Span 截断
- 数据流目录、字段 Schema、行数/容量、显示名称/描述、信号类型和 GreptimeDB TTL 保留策略管理
- 租户创建时自动开通 GreptimeDB 数据库、日志/Trace 表、全文与倒排索引，并提供可重试的真实接入自检
- Collector 配置版本、发布、激活与历史回滚，运行中的 Collector 自动拉取并热重载
- Collector 持久发送队列、失败重试、手动内存保护，以及按租户配置的错误/慢链路/概率 tail sampling
- 租户 SQL 动态表白名单、强制时间范围、只读查询并发/QPS 闸门、写入流量/存储/series 配额与超限隔离路由
- 控制面通过 OTLP 将 traces、logs、metrics 写入 `t_platform`，Collector 自抓取自身指标后回写 GreptimeDB，无需外部 Prometheus
- Kubernetes Helm Chart、租户 OTLP Agent、NetworkPolicy、PDB、PostgreSQL 备份 CronJob 与生产运维 Runbook
- 持久化审计 spool，数据库暂时不可用时保留事件并在恢复后幂等写入
- 指标浏览器、PromQL、SQL 指标公式与多序列图表
- 日志全文检索、直方图、CSV 导出和服务端共享保存查询
- 服务图、Trace 瀑布图、Flame Graph、Gantt 与 Span 详情
- 可拖动/缩放的 SQL 仪表盘，支持 A-D 多查询面板、公式、变量、导入导出、分享和版本保存
- Quartz 持久化告警评估、重复/恢复通知、Webhook/Slack/Teams/钉钉/飞书/SMTP 与静默
- 告警通知失败重试、超时控制、钉钉/飞书签名和通用 Webhook HMAC
- 事件创建、确认、评论、解决和时间线
- 用户、用户组、角色继承、审计日志和只读 API Token
- 持久化审计 spool，进程重启或 PostgreSQL 短时不可用时不丢事件
- Collector 配置代码化渲染、快照约束和 `otelcol validate` 兼容
- React 18 + MUI SPA：登录、租户切换、总览、日志、指标、Trace、数据流、SQL 查询、告警、事件、仪表盘和 Access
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

首次启动会在宿主编译 SPA 和控制面、组装本地发布目录，再构建轻量控制面镜像。PostgreSQL、GreptimeDB、Collector、控制面与 SPA 全部运行在 Compose 中。控制面启动时自动应用 EF Core 迁移、创建演示租户和平台管理员。

默认开发账号：

```text
用户名：admin
密码：ChangeMe!12345
```

这些凭据只用于本地开发。通过环境变量 `AUTH_SIGNING_KEY` 和 `SEED_ADMIN_PASSWORD` 覆盖默认值。

## 平台自监控

平台自身作为 `Platform` 租户接入同一条 Collector 链路，不依赖外部 Prometheus：

```text
控制面 OTLP/gRPC -> Collector -> t_platform
Collector /metrics -> 内置 prometheusreceiver -> t_platform
```

控制面资源固定带有：

```text
tenant_id = 10000000-0000-0000-0000-000000000002
service.name = observatory-control-plane
```

Collector 自身指标固定带有：

```text
tenant_id = 10000000-0000-0000-0000-000000000002
service.name = observatory-collector
service.instance.id = 容器 HOSTNAME
```

登录后切换到 `Platform` 租户，在仪表盘模板中使用“平台自监控”查看控制面请求、5xx、GC 堆、错误日志，以及 Collector 队列、内存和运行时长。控制面 `/metrics` 仍保留用于兼容和排障，但不是平台自监控的前置条件。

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
dotnet test Observatory.slnx
cd src/Observatory.Web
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

完整的官方 OpenTelemetry Demo 端到端回归：

```powershell
.\deploy\testing\opentelemetry-demo\run-demo.ps1
.\deploy\testing\opentelemetry-demo\verify-demo.ps1 -WaitMinutes 15
```

验证范围、数据证据和场景截图见
[OpenTelemetry Demo 验证报告](docs/validation/opentelemetry-demo/README.md)。
配额治理、故障队列与恢复演练证据见
[生产加固 1-10 验证记录](docs/validation/production-hardening.md)。
日志上下文、Trace 聚合、指标目录、告警试运行、事件协作和仪表盘版本证据见
[产品完整度 12-19 验证记录](docs/validation/product-completeness.md)。

## 工程结构

```text
src/Observatory.Api         控制面、查询代理、迁移与 Collector 渲染
src/Observatory.Web         React SPA
tests/                          xUnit v3 单元与集成测试
tools/Observatory.ConfigTool       生成 Collector 配置
tools/Observatory.TelemetrySeeder  发送 OTLP 演示信号
deploy/local                    Docker Compose 与 GreptimeDB 初始化
docs/                           产品、架构、交付、运维与验证文档
```

## 当前边界

产品范围与对标边界见 [产品范围](docs/product/scope.md)。当前尚未包含：

- A9 可视化 Pipeline 与 VRL 编辑器
- RUM、Session Replay、LLM 可观测性和 AI Assistant
- SLO、合成监控、数据库监控、Kubernetes 监控、安全/SIEM、On-call 和状态页
- 目标生产集群上的完整容量压测，以及云端对象存储跨故障域恢复与 RTO/RPO 演练；本地 PostgreSQL、Collector 队列和 RustFS 对象存储恢复演练已完成
- 面向完全不可信客户端的写入身份方案；生产网络应使用租户 Agent 和 NetworkPolicy

Kubernetes 部署入口见 [Kubernetes 部署说明](deploy/kubernetes/README.md)，
生产运维与恢复流程见 [生产运维 Runbook](docs/runbooks/production-operations.md)。

详细说明见 [MVP 架构与边界](docs/architecture/mvp.md) 和 [本地开发 Runbook](docs/runbooks/local-development.md)。

## 文档与目录

- [文档索引](docs/README.md)：按产品、架构、交付、运维和验证组织
- [系统设计](docs/architecture/system-design.md)：容量、数据面、控制面、安全与演进设计
- [产品范围](docs/product/scope.md)：能力边界与对标范围
- [本地开发](docs/runbooks/local-development.md)：启动、调试与验证
- [项目目录结构](docs/project-structure.md)

