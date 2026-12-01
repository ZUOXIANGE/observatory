# 观星台 · Observatory

![观星台 Observatory](assets/branding/observatory-logo.svg)

观星台（Observatory）是面向多租户 OpenTelemetry 遥测的一体化可观测平台，覆盖日志、指标、链路、仪表盘、告警、事件与访问控制。平台以官方 [OpenTelemetry Demo](https://github.com/open-telemetry/opentelemetry-demo) 作为标准演示与端到端验证数据集。

## 核心能力

```mermaid
%%{init: {"theme": "base", "themeVariables": {"fontFamily": "ui-sans-serif, system-ui, sans-serif", "textColor": "#1F2937", "edgeLabelBackground": "#FFFFFF", "lineColor": "#8B95A5"}}}%%
flowchart TB
    O["观星台 Observatory"]

    subgraph A["接入与多租户"]
        A1["OTLP gRPC/HTTP 接入与 Collector 持久队列"]
        A2["错误 / 慢链路 / 概率尾采样"]
        A3["租户自动开通与可重试接入自检"]
        A4["Collector 配置版本、热重载与回滚"]
        A5["写入配额、隔离路由与查询闸门"]
    end

    subgraph B["查询与分析"]
        B1["GreptimeDB 只读 SQL 与 AST 白名单"]
        B2["日志全文检索与属性字段浏览器"]
        B3["指标浏览器、PromQL 与 SQL 公式"]
        B4["Trace 瀑布图、火焰图与服务图"]
        B5["SQL 工作台执行历史与 API Token"]
    end

    subgraph C["仪表盘、告警与事件"]
        C1["SQL 仪表盘、多查询面板与版本回滚"]
        C2["9 类内置模板与 5 类面板"]
        C3["Quartz 告警、静默与多渠道通知"]
        C4["事件协作、合并与时间线"]
    end

    subgraph D["控制面与运维"]
        D1["Argon2id、JWT 与 Refresh Token 轮换"]
        D2["用户组、角色继承、审计与只读 Token"]
        D3["平台自监控与持久化审计 spool"]
        D4["Helm Chart、NetworkPolicy 与备份"]
    end

    O --> A
    O --> B
    O --> C
    O --> D

    classDef root fill:#2563EB,stroke:#1D4ED8,color:#FFFFFF
    classDef cap fill:#FFFFFF,stroke:#94A3B8,color:#1F2937
    class O root
    class A1,A2,A3,A4,A5,B1,B2,B3,B4,B5,C1,C2,C3,C4,D1,D2,D3,D4 cap
    style A fill:#EEF4FF,stroke:#C7D2FE,color:#1E3A8A
    style B fill:#ECFDF5,stroke:#A7F3D0,color:#065F46
    style C fill:#FFF7ED,stroke:#FED7AA,color:#7C2D12
    style D fill:#F5F3FF,stroke:#DDD6FE,color:#4C1D95
```


## 架构

```mermaid
%%{init: {"theme": "base", "themeVariables": {"fontFamily": "ui-sans-serif, system-ui, sans-serif", "textColor": "#1F2937", "edgeLabelBackground": "#FFFFFF", "lineColor": "#8B95A5"}}}%%
flowchart LR
    subgraph L["采集层"]
        APP["应用 / OpenTelemetry Demo"]
        SRC["非 OTLP 源<br/>文件 · journald · 主机指标 · StatsD"]
        VEC["Vector<br/>VRL 脱敏 · 字段规范化"]
        SRC -->|原始数据| VEC
    end

    COL["OpenTelemetry Collector"]
    DB["GreptimeDB<br/>日志 / 指标 / 链路"]
    CP["Observatory 控制面<br/>ASP.NET Core 10"]
    PG["PostgreSQL<br/>元数据 / 会话 / 告警 / 审计"]
    WEB["浏览器<br/>React 18 + MUI"]

    APP -->|OTLP| COL
    VEC -->|OTLP| COL
    COL -->|写入| DB
    CP -->|发布配置 · 拉取并热重载| COL
    CP -->|只读 SQL| DB
    CP --> PG
    WEB -->|REST / JWT| CP

    classDef appStyle fill:#E7F5FF,stroke:#74C0FC,color:#0B3D66
    classDef srcStyle fill:#FFF4E6,stroke:#FFC078,color:#5C2E00
    classDef vecStyle fill:#E6FCF5,stroke:#63E6BE,color:#044F3B
    classDef colStyle fill:#FFF9DB,stroke:#FFD43B,color:#5C3D00
    classDef dbStyle fill:#F3F0FF,stroke:#B197FC,color:#2B1B69
    classDef cpStyle fill:#E7F5FF,stroke:#74C0FC,color:#0B3D66
    classDef pgStyle fill:#FFF0F6,stroke:#F06595,color:#5C0F2E
    classDef webStyle fill:#F1F3F5,stroke:#ADB5BD,color:#1F2937
    class APP appStyle
    class SRC srcStyle
    class VEC vecStyle
    class COL colStyle
    class DB dbStyle
    class CP cpStyle
    class PG pgStyle
    class WEB webStyle
    style L fill:#F8F9FA,stroke:#ADB5BD,color:#1F2937
```

基础数据面由 PostgreSQL、GreptimeDB、OpenTelemetry Collector 与 Vector 组成；Vector 负责文件、journald、主机指标、StatsD 等非 OTLP 源的边缘采集、VRL 脱敏与字段规范化，统一转换为 OTLP 后写入 Collector。控制面负责多租户、查询代理、Collector 配置编排、告警调度与审计。

## 快速开始

### 环境要求

- .NET SDK 10.0.404+（由 [global.json](global.json) 固定）
- Node.js 20+（CI 使用 22）
- Docker Desktop
- Windows 用户需确认端口 `3970–4069` 未被系统保留；本项目将 GreptimeDB 映射到 `14000/14003`

### 启动本地环境

```powershell
cd D:\AI\Otel
.\scripts\start-local.ps1
```

脚本会在宿主编译 SPA 与控制面、组装本地发布目录，再构建镜像并启动 Compose。PostgreSQL、GreptimeDB、Collector、控制面与 SPA 全部运行在容器中；控制面启动时自动应用 EF Core 迁移、创建演示租户与平台管理员。

启动完成后访问 `http://localhost:5080`。默认开发账号：

```text
用户名：admin
密码：ChangeMe!12345
```

凭据仅用于本地开发，可通过环境变量 `AUTH_SIGNING_KEY` 与 `SEED_ADMIN_PASSWORD` 覆盖，其他可配置项参考 [.env.example](.env.example)。

### 写入演示遥测

控制面启动后，在另一个 PowerShell 窗口执行：

```powershell
.\scripts\seed-telemetry.ps1
```

脚本会向 Collector 发送日志、Trace 和指标，并注入演示租户 `10000000-0000-0000-0000-000000000001`。

如果只需要无 Collector 的 UI 演示，可执行：

```powershell
.\scripts\start-local.ps1 -DemoTelemetry
```

### 本地端口

| 端口 | 用途 |
| --- | --- |
| `5080` | 控制面与 SPA |
| `4317` / `4318` | Collector OTLP gRPC / HTTP |
| `13133` | Collector 健康检查 |
| `18888` | Collector 自身指标 |
| `14000` / `14003` | GreptimeDB HTTP / PostgreSQL 协议 |
| `5432` | PostgreSQL |

## OpenTelemetry Demo 演示验证

平台使用官方 [OpenTelemetry Demo](https://github.com/open-telemetry/opentelemetry-demo) 作为标准演示与端到端回归数据集。保持本地平台运行，然后执行：

```powershell
.\deploy\testing\opentelemetry-demo\run-demo.ps1
.\deploy\testing\opentelemetry-demo\verify-demo.ps1 -WaitMinutes 15
```

Demo 应用将遥测发送至 Demo Collector，Collector 注入 Observatory 租户属性后导出到 Observatory Collector，最终写入 GreptimeDB：

```text
OpenTelemetry Demo -> Demo Collector -> Observatory Collector -> GreptimeDB / t_demo_commerce
```

完整 Demo 启动 23 个服务；Demo Collector 不占用宿主机端口，因此不会与 Observatory 的 `4317/4318` 冲突。验证环境、数据证据与场景截图见 [OpenTelemetry Demo 验证报告](docs/validation/opentelemetry-demo/README.md)。

## 平台自监控

平台自身作为 `Platform` 租户接入同一条 Collector 链路：

```text
控制面 OTLP/gRPC -> Collector -> t_platform
Collector /metrics -> 内置 prometheusreceiver -> t_platform
```

控制面资源固定带有 `tenant_id = 10000000-0000-0000-0000-000000000002`、`service.name = observatory-control-plane`；Collector 自身指标固定带有 `service.name = observatory-collector` 与容器 HOSTNAME 作为 `service.instance.id`。

登录后切换到 `Platform` 租户，在仪表盘模板中使用“平台自监控”查看控制面请求、5xx、GC 堆、错误日志，以及 Collector 队列、内存和运行时长。控制面 `/metrics` 仅保留用于兼容和排障，不是自监控的前置条件。

## 测试与校验

后端与前端：

```powershell
dotnet test Observatory.slnx
cd src/Observatory.Web
npm test -- --run
npm run build
```

Collector 配置渲染与官方校验：

```powershell
.\scripts\render-collector.ps1
docker run --rm `
  -v "$((Resolve-Path 'deploy/local/otel-collector.generated.yaml').Path):/etc/otelcol/config.yaml:ro" `
  otel/opentelemetry-collector-contrib:0.166.0 `
  validate --config=/etc/otelcol/config.yaml
```

## 项目结构

```text
src/Observatory.Api                 控制面、查询代理、迁移与 Collector 渲染
src/Observatory.Web                 React 18 + MUI SPA
tests/                              xUnit v3 单元与集成测试
tools/Observatory.ConfigTool        生成 Collector 配置
tools/Observatory.TelemetrySeeder   发送 OTLP 演示信号
deploy/local                        Docker Compose 与 GreptimeDB 初始化
deploy/testing/opentelemetry-demo   OpenTelemetry Demo 端到端演示与验证编排
deploy/kubernetes                   Helm Chart 与租户 Agent
docs/                               产品、架构、运维与验证文档
```

## 文档

- [文档索引](docs/README.md)
- [系统设计](docs/architecture/system-design.md)：容量、数据面、控制面、安全与演进设计
- [产品范围](docs/product/scope.md)：能力边界与对标范围
- [本地开发 Runbook](docs/runbooks/local-development.md)：启动、调试与验证
- [生产运维 Runbook](docs/runbooks/production-operations.md)：灾备、故障演练与容量验证
- [Kubernetes 部署](deploy/kubernetes/README.md)
- [项目目录结构](docs/project-structure.md)
