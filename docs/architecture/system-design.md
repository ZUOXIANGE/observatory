# 观星台系统设计

> **版本**：v3.2 · 2026-11-26（v3.1 评审修订，变更清单见 12.2）  
> **状态**：设计基线，可作为详细设计、交付计划与实施的输入
> **规模基线**：20–100 个租户，日增 100 GB–1 TB  
> **技术基线**：ASP.NET Core 10 · PostgreSQL · GreptimeDB · OpenTelemetry Collector · Vector · React + Perses · Quartz.NET 4.x（Redis 为可选缓存 backplane）  
> **交付形态**：Kubernetes 上的私有化部署（amd64）

---

## 目录

- [0. 一页速览](#0-一页速览)
- [1. 背景、目标与边界](#1-背景目标与边界)
- [2. 总体架构](#2-总体架构)
- [3. 数据接入层](#3-数据接入层)
- [4. 存储层](#4-存储层)
- [5. 控制面](#5-控制面)
- [6. 可视化层](#6-可视化层)
- [7. 安全](#7-安全)
- [8. 平台自监控](#8-平台自监控)
- [9. 部署与演进](#9-部署与演进)
- [10. 里程碑与验收](#10-里程碑与验收)
- [11. 风险登记](#11-风险登记)
- [12. 决策记录](#12-决策记录)
- [13. 未决问题](#13-未决问题)

---

## 0. 一页速览

### 0.1 设计要点

1. **单一写入网关**：OTel Collector 是唯一写入 GreptimeDB 的组件。应用 SDK 只认一个端点；Vector 退回边缘采集与 VRL 预处理（traces 除外，见 3.7）；GreptimeDB 的地址、库名、写入凭证只存在于 Collector 配置中。租户区分靠 `routing` 读 resource 里的 `tenant_id`，**单一入站端口，租户不占端口**——这条路径的信任边界与代价见 3.3.1。
2. **一套引擎承载三类信号**：GreptimeDB 用存算分离架构同时承担指标、日志、链路的写入、压缩、TTL 与查询；Flow 由引擎执行预聚合，控制面只维护"意图"。
3. **单集群、每租户独立库**：只部署一个 GreptimeDB 集群（Operator 管理，datanode 横向扩容），每个租户一个 database（`t_<short_id>`）。日志与链路查询必须指定租户，不支持跨租户；指标不做全局副本，管理员最多同时对比 3 个租户，由控制面并发查询后合并。
4. **控制面轻量化**：ASP.NET Core 10 只做元数据、配置生成、查询代理、定时调度与告警评估，不处理遥测写入，也不执行重型查询。
5. **可视化以 Perses 为组件库**：React SPA 嵌入 Perses 面板，复用其官方 GreptimeDB 插件（SQL 时序、日志、链路 + Trace Table / Gantt）；单条 trace 瀑布图由控制面自研，Jaeger UI 降级为内部只读备份。
6. **调度统一收敛到 Quartz.NET 4.x**：所有"按周期执行"的工作由 Quartz 承载，`BackgroundService` 不再承担定时逻辑；高频规则逐步下推到 Flow 聚合表或 GreptimeDB Trigger。
7. **读写分别建模**：写侧按队列与写入延迟扩容，读侧按 QPS 与结果缓存建模；frontend 读写分池，查询并发有闸门（见 4.7）。

### 0.2 关键数字

| 维度 | 取值 | 说明 |
|---|---|---|
| 租户规模 | 20–100 | 单集群，每租户一个 database |
| 日增数据 | 100 GB–1 TB | 平均 1.2–11.6 MB/s，峰值按 3–5 倍系数 |
| 写入可见延迟 | ≤ 30 s | 含批量与队列排空 |
| 查询 P95 | ≤ 3 s | 常用面板，时间范围 ≤ 24 h |
| 告警触发时限 | ≤ 60 s | 条件满足到通知发出 |
| 写入语义 | 至少一次 | 查询侧需容忍重复，或按 `trace_id + span_id` 去重；日志计数为近似值 |
| 查询 QPS | 100–200 | 按 300–500 并发用户 × 10 面板 / 30 s 估算，峰值按 2 倍（见 4.7） |

### 0.3 架构全景

```mermaid
flowchart TB
    subgraph SRC["数据源层"]
        direction LR
        APP["应用与 Agent<br/>OTLP gRPC :4317<br/>OTLP HTTP :4318"]
        HOST["主机与容器<br/>文件 · journald · 主机指标"]
        MID["中间件与数据库<br/>StatsD · InfluxDB 等非 OTLP 源"]
    end

    subgraph EDGE["边缘采集层"]
        VEC["Vector Agent<br/>VRL 脱敏 · 字段规范化<br/>encoding.codec = otlp"]
    end

    subgraph DATA["接入层 · 数据面"]
        AGT["otel-agent<br/>① 按 tenant_id 选分片<br/>② 按 trace_id 片内粘性"]
        GW["Collector 网关分片 ×N 副本<br/>memory_limiter → routing 按 tenant_id"]
    end

    subgraph STORE["存储层"]
        GT[("GreptimeDB 单集群<br/>Operator 管理 · 每租户一库<br/>TTL · Flow")]
        OBJ[("对象存储<br/>S3 / MinIO / OSS")]
    end

    subgraph CTRL["控制面"]
        API["ASP.NET Core 10 控制面<br/>租户 · RBAC · 配置 · 查询代理 · 告警 · 调度"]
        PG[("PostgreSQL<br/>平台元数据 + Quartz 调度库")]
        SPA["React SPA<br/>Perses 面板 + 自研页面"]
        JG["Jaeger UI<br/>内部只读降级入口"]
    end

    APP -->|"OTLP/gRPC"| AGT
    HOST --> VEC
    MID --> VEC
    VEC -->|"OTLP/HTTP · 仅 logs/metrics"| GW
    VEC -.->|"traces 必须经 agent"| AGT
    AGT -->|"OTLP/gRPC"| GW
    GW -->|"OTLP/HTTP + x-greptime-*"| GT
    GT --- OBJ
    SPA -->|"/api/*"| API
    API -->|"SQL / PromQL / Jaeger API"| GT
    API --> PG
    JG -->|"经反向代理"| API
```

---

## 1. 背景、目标与边界

### 1.1 背景与规模基线

平台面向内部多个业务团队（20–100 个租户），需要在一套基础设施上同时提供指标、日志、链路的采集、存储、查询、告警与可视化能力。当前的核心诉求是**用最少的组件把三类信号跑通并可持续运营**，而不是一次性搭建对标公有云的全功能可观测产品。

规模基线决定了架构下限：日增 1 TB 的平均写入压力单节点即可承担，因此**集群化的理由不是"数据量大"，而是高可用与故障隔离**（详见 4.4）。

### 1.2 建设目标

| 目标 | 落地方式 |
|---|---|
| 统一接入 | OTLP（gRPC/HTTP）为主；Vector 兜住文件、journald、主机指标与 StatsD/InfluxDB 等非 OTLP 源 |
| 三类信号同库 | 指标、日志、链路共享一套存储与查询入口，避免三套后端各自维护 |
| 多租户 | 单集群、每租户独立 database；日志/链路强制单租户查询，指标可由管理员跨租户俯瞰 |
| 自助可视化 | 租户在统一门户内看仪表盘、检索日志、下钻链路，不直接接触数据库 |
| 可运营 | 告警、保留策略、采集配置均由控制面管理，变更可审计、可回滚 |
| 可演进 | 从单机验证平滑扩展到存算分离集群，不预先搭建全 HA |

### 1.3 非目标

- 不做代码级 APM（方法级剖析、异常堆栈聚合）、RUM 与合成监控；后续可通过 Pyroscope 等组件外挂。
- 本期不实现跨租户的完整链路追踪。按资源属性切租户意味着跨租户调用的 trace 会被拆开，这是**明确的取舍**。
- 不自研图表渲染引擎与查询语言，复用 Perses 面板与 GreptimeDB 的 SQL/PromQL 能力。
- 不把 PostgreSQL 当作遥测数据存储，也不让前端直连 GreptimeDB。

### 1.4 设计原则

| 原则 | 落地方式 |
|---|---|
| 单一写入网关 | 只有 Collector 持有 GreptimeDB 写入凭证与 `x-greptime-*` 路由参数 |
| 元数据与遥测分离 | PostgreSQL 存平台元数据，GreptimeDB 存遥测数据 |
| 租户边界多层强制 | 写入侧靠 `routing` 表在配置渲染期固化库名（信任边界见 3.3.1），读取侧靠查询代理固定 `db` 并拒绝跨租户语句；两侧再叠加 `ro`/`wo` 账号能力分级 |
| 配置即代码 | Collector 配置、仪表盘定义、告警规则均可版本化、可回滚 |
| 先测量后扩展 | 以队列、写入延迟、查询 P95 为扩容判据，不按租户数拍脑袋加节点 |
| 能力可降级 | 任何自研能力都有明确的降级路径，避免单点阻塞排障 |

### 1.5 服务目标与降级口径

按"标准档"验收，P1 单机与 P2 集群均适用：

| 指标 | 目标 | 口径 |
|---|---|---|
| 写入可见延迟 | ≤ 30 s | 数据被 Collector 接收后到可被查询 |
| 仪表盘查询 P95 | ≤ 3 s | 常用面板，时间范围 ≤ 24 h |
| 告警触发时限 | ≤ 60 s | 条件满足到通知发出，含评估周期 |
| 平台可用性 | 99.9% | 查询与告警入口按月统计 |

超出目标的场景（跨 30 天全量扫描、超大 trace 渲染）**显式返回截断标记**，不按 SLA 承诺。

---

## 2. 总体架构

### 2.1 平面划分

```mermaid
flowchart TB
    subgraph P1["控制面（无状态，可多副本）"]
        direction LR
        C1["租户与 RBAC"]
        C2["元数据与配置"]
        C3["查询代理"]
        C4["告警评估"]
        C5["调度中心（Quartz）"]
    end

    subgraph P2["数据面（无状态，可横向扩展）"]
        direction LR
        D1["Vector 边缘采集"]
        D2["otel-agent 负载均衡"]
        D3["Collector 网关副本"]
    end

    subgraph P3["存储面（有状态）"]
        direction LR
        S1[("GreptimeDB")]
        S2[("PostgreSQL")]
        S3[("对象存储")]
    end

    subgraph P4["消费面"]
        direction LR
        F1["React SPA"]
        F2["Perses 面板"]
        F3["Jaeger UI（内部）"]
    end

    P4 -->|"查询 / 管理 API"| P1
    P2 -->|"OTLP 写入"| P3
    P1 -->|"SQL / PromQL 查询"| S1
    P1 -->|"元数据读写"| S2
```

| 平面 | 组件 | 职责 | 状态 |
|---|---|---|---|
| 控制面 | ASP.NET Core 10 | 租户与 RBAC、数据源注册、Collector 配置生成、查询代理、定时调度（Quartz）、告警评估、仪表盘元数据 | 无状态，可多副本 |
| 控制面 | PostgreSQL | 平台元数据、仪表盘定义、Quartz 调度库 | 有状态，需备份 |
| 控制面 | React SPA | 统一门户，内嵌 Perses 面板与仪表盘 | 静态资源 |
| 数据面 | OTel Collector | 接收、限流、采样、按租户路由到目标库、写入 GreptimeDB | 无状态，可横向扩展 |
| 数据面 | Vector | 边缘采集、脱敏、字段规范化 | 无状态 |
| 存储面 | GreptimeDB（Operator 管理） | 三类信号的存储、压缩、TTL、查询、Flow 预聚合；单集群，datanode 横向扩容 | 有状态 |
| 存储面 | 对象存储 | 所有数据的最终落盘介质；TTL 到期即删除，不承担归档 | 有状态（托管服务） |
| 辅助 | Jaeger UI | 降级备份：自研瀑布图不可用时排障 | 无状态，只读内网 |

### 2.2 端到端数据流向

```mermaid
flowchart LR
    A["采集端<br/>SDK · Vector（traces 需经 agent）"] --> B["otel-agent<br/>tenant 选分片 + trace_id 片内粘性"]
    B --> C["Collector 网关分片<br/>单端口 · routing 按 tenant_id"]
    C --> C0["每租户 pipeline<br/>tail_sampling 独立"]
    C0 --> C1["otlphttp/metrics ×N<br/>db=t_xxxx + ttl hints"]
    C0 --> C2["otlphttp/logs ×N<br/>db=t_xxxx · table=logs"]
    C0 --> C3["otlphttp/traces ×N<br/>db=t_xxxx + pipeline"]
    C1 --> D[("GreptimeDB 集群<br/>每租户一个库")]
    C2 --> D
    C3 --> D
    D --> E["查询代理<br/>唯一数据出口"]
    D --> G["告警评估 / Flow"]
    E --> F["React SPA + Perses 面板"]
```

### 2.3 组件与版本基线

| 组件 | 版本基线 | 说明 |
|---|---|---|
| ASP.NET Core | 10（LTS） | 控制面宿主。**不选 11**：11 为 STS（支持 18 个月，约 2028-05 EOL），10 为 LTS（至 2028-11）；且 Quartz 4.x 仅提供 `net10.0`，锁 LTS 后版本链完全对齐（见 12 章 #18） |
| Quartz.NET | 4.x | DI 与 Hosting 已并入主包；仅提供 `net10.0`，与上一行一致 |
| GreptimeDB | 当前稳定版 | OTLP 原生摄入 + Flow + TTL |
| GreptimeDB Operator | 当前稳定版 | 用 `GreptimeDBCluster` CRD 管理集群与横向扩容 |
| OTel Collector | 当前稳定版（含 `routing` connector） | 三类信号均按租户分发到各自的库 |
| Vector | ≥ 0.60.0 | `opentelemetry` source/sink 支持 OTLP 编解码 |
| Perses | 0.55.x（应用与 npm 包同版本） | CNCF Sandbox，需锁版本 |
| React | 18 + MUI | 与 Perses 0.55.x 要求对齐 |
| Redis（可选） | 7.x 及以上（或云托管） | 仅在需要跨副本即时失效时启用；未配置时 FusionCache 只跑进程内 L1，功能不受影响 |
| Npgsql | 当前稳定版 | 访问 PostgreSQL 与 GreptimeDB 的 PostgreSQL 协议 |

**版本锁定**："当前稳定版"只是选型留白，**排期前必须固定到具体 patch 版本**（GreptimeDB、Operator、Collector、Npgsql），分别写入 `GreptimeDBCluster` 的镜像 tag 与 `Directory.Packages.props`。不接受 `latest` 或浮动 tag，否则排期无法复现，版本升级的回归范围也无从界定。

---

## 3. 数据接入层

### 3.1 接入路径矩阵

| 数据源 | 协议 | 目标 | 说明 |
|---|---|---|---|
| 应用 SDK / javaagent | OTLP/gRPC `4317` 或 OTLP/HTTP `4318` | `otel-agent` | 应用只认一个端点 |
| Vector（logs / metrics） | OTLP/HTTP，`encoding.codec = otlp` | Collector 网关 | 非 OTLP 源在 Vector 侧完成协议转换 |
| Vector（traces） | OTLP/HTTP | **必须先经 `otel-agent`** | Vector 无法按 trace_id 分片，直连会拆散 trace（见 3.7） |
| `otel-agent` | OTLP/gRPC，两级路由 | Collector 网关 | 先按 `tenant_id` 选分片，再按 traceID 做片内粘性（见 3.5） |
| Collector 网关 | OTLP/HTTP + `x-greptime-*` | GreptimeDB `/v1/otlp` | 唯一持有写入凭证的一跳 |

纯 OTLP 场景可以省掉 Vector，由应用直接发往 `otel-agent`；但只要部署多个网关副本并启用 `tail_sampling`，就必须保留 `otel-agent`（或等价的按 traceID 一致性哈希负载均衡），否则同一条 trace 的 span 会散落到不同实例，采样与组装都会失效。

**Vector 是这条规则的例外**：Vector 的 `opentelemetry` sink 不支持按字段选择后端，它采到的 traces 只会随机落到某个网关副本上，同一条 trace 的 span 就此拆散。因此 **Vector 只允许直连网关送 logs/metrics，traces 一律先送 `otel-agent`**；若某类非 OTLP 的 trace 源无法改道，就在 Vector 侧用 `load_balance` transform 按 trace_id 分发到 N 个 agent 端点，而不是直发网关。

### 3.2 写入链路时序

```mermaid
sequenceDiagram
    autonumber
    participant App as 应用 SDK / Agent
    participant Vec as Vector Agent
    participant AG as otel-agent
    participant GW as Collector 网关
    participant GT as GreptimeDB

    App->>AG: OTLP/gRPC（resource 带 tenant_id）
    Vec->>GW: OTLP/HTTP，codec=otlp（仅 logs/metrics）
    AG->>AG: 按 tenant_id 选分片
    AG->>AG: 按 trace_id 片内一致性哈希
    AG->>GW: OTLP/gRPC 转发（单一入站端口 4317）
    GW->>GW: memory_limiter 限流
    GW->>GW: 校验 tenant_id 存在且在租户清单（否则 quarantine）
    GW->>GW: routing 按 tenant_id 分发到该租户 pipeline
    GW->>GW: tail_sampling 决策（每租户一个实例）
    GW->>GT: OTLP/HTTP + x-greptime-db-name
    GT-->>GW: 2xx / 4xx
    GW-->>GW: 失败写入持久队列并指数退避重试
    Note over GW,GT: 写入语义为至少一次，可能产生重复
```

### 3.3 为什么 Collector 不可省略

GreptimeDB 把 OTLP/HTTP 作为三类信号的原生摄入协议，并在协议之上增加一组 `x-greptime-*` 请求头来控制写入行为：

| Header | 适用信号 | 是否必填 | 作用 |
|---|---|---|---|
| `x-greptime-db-name` | 三种信号 | 指定目标库时必填 | 目标为租户库 `t_<short_id>`，没有第二份副本 |
| `x-greptime-pipeline-name` | **traces 必填**；logs 可选 | traces 必填 | 指定预处理 pipeline，官方示例为 `greptime_trace_v1` |
| `x-greptime-log-table-name` | logs 可选 | 否 | 覆盖默认日志表名；本设计在每个租户库内统一为 `logs`，让仪表盘 SQL 可跨租户复用 |
| `x-greptime-hints` | 三种信号可选 | 否 | 建表时附加表选项，例如 `ttl=168h` |

如果让 Vector 或应用 SDK 各自携带这些头直推 GreptimeDB，header 值会散落在每一类采集器配置中，租户切换、pipeline 变更和表名策略调整都要多处同步。**由 Collector 统一持有这些头，控制面只需下发一份 Collector 配置，写入凭证与路由规则就收敛到一个组件。**

另一个硬约束是：**traces、logs、metrics 必须使用三个独立的 exporter**。三种信号的 header 组合不同，尤其是 logs 一旦带上 `x-greptime-pipeline-name` 会被直接拒收，复用同一个 exporter 会导致语义冲突或数据写不进去。

#### 3.3.1 租户识别：依据、代价与已知问题

租户路由的唯一依据是 OTLP resource 里的 `tenant_id`，全套链路都围绕它展开：

| 环节 | 做法 |
|---|---|
| 注入 | 应用 SDK 或 agent 在 resource 中声明 `tenant_id`，控制面在接入文档里给出标准配置片段 |
| 校验 | 网关只检查"存在、且已在租户清单中登记"，不鉴别来源；缺失或未知进 quarantine（`routing` 的 `default_pipelines`） |
| 分发 | `routing` connector 按 `tenant_id` 把数据送进该租户的 pipeline，再由三组 exporter 写入 `t_<id>` |
| 变更 | 租户上下线 = 重渲染所属分片的 routing 表与 exporter 组，滚动重启 |

**为什么不做按租户鉴权**：OTel Collector 的 `auth` 挂在 receiver 上，认证结果（`client.Info`）不会写入遥测数据模型，当前发行版里也没有开箱即用的 processor 能把它变成 resource attribute。因此"凭证决定库名"的唯一原生实现是**每租户一个 receiver + 独立端口**：100 个租户 = 200 个端口，单 Pod 20–40 个 listener，端口分配表、防火墙规则、Service port 列表与接入文档全部随租户线性增长。这条形态本期**明确不采用**，代价是写入侧回到"属性自报、网络信任"的模型。

**已知问题（按严重度排序，均为明确接受）**：

| # | 问题 | 具体影响 | 现状 |
|---|---|---|---|
| 1 | 租户身份无法鉴别 | 任何能连到网关 `4317/4318` 的工作负载，改一个 resource attribute 就能向任意租户库写入：污染数据、烧掉他人存储配额、伪造业务指标 | **接受**，靠网络策略与审计约束，见下方加固路径 |
| 2 | 写入配额可绕过 | exporter 队列虽按租户隔离，但换一个 `tenant_id` 就换了一条队列；恶意或误配的采集端可以无限量写入 | 接受，靠 4.5 的"单租户写入占比"判据事后发现，4.6 的 series 预算拦基数 |
| 3 | 审计只能记录"声称的租户" | `audit_logs` 里记的租户来自请求属性，事后追责需要回到网络层日志（谁连的 4317），而不是凭证 | 接受，必须保留网关访问日志并纳入保留策略 |
| 4 | 没有凭证，就没有吊销 | 租户停用只能移除 routing 表项；旧采集端仍可继续声称该租户，直到配置下发完成 | 接受，停用流程必须包含"配置生效确认" |
| 5 | 合规口径受限 | 只能对外声明"内网可信租户隔离"，不能承诺租户间强隔离 | 写入 7.2，不对外承诺更强口径 |

**加固路径（代价递增，本期只做第 1 条）**：

1. **网络策略收口**：网关只接受 `otel-agent` 网段**与 Vector 专属命名空间**（Vector 的 logs/metrics 直连网关，见 3.1；若把 Vector 也改为经 agent 转发，网关可进一步只放行 agent 网段），agent 只接受采集网段，禁止业务 Pod 直连网关 Service。它把伪造面从"任何 Pod"缩到"能进 agent 或 Vector 的采集端"，零成本，必须做。**Vector 必须部署在独立命名空间**，否则"业务 Pod"与"采集端"无法用 NetworkPolicy 区分。
2. **按租户命名空间部署 agent**：agent 用 `transform` processor **强制 `set` 覆盖** `tenant_id`（不读取客户端值），应用只能连自己 namespace 的 agent。属性从此不可伪造，代价是 agent 数量随租户增长——但它是轻量 Deployment，没有端口矩阵，也不改变客户端接入方式。
3. **单端口 + OTLP 感知鉴权代理**：代理解码报文、按 token 覆写 resource attribute、再编码转发。端口保持 1 个，代价是数据面多一跳与 1–2 核的解码开销；且它必须是网关 Pod 的 sidecar，否则会破坏 trace 粘性。

第 2、3 条作为 P2/P3 的演进选项登记在 11 章，不进入本期范围。

**一个需要提前对齐的认知**：这不是"隔离做得不够好"，而是"隔离的信任边界画在网络层"。读侧有 AST 白名单和固定 `db` 兜底，写侧没有等价物——两侧强度不对等，必须让使用方知道。

### 3.4 最小配置骨架

```yaml
receivers:
  # 单一入站端口，全平台共用；租户区分靠 routing 读 tenant_id
  otlp:
    protocols:
      grpc: { endpoint: 0.0.0.0:4317 }
      http: { endpoint: 0.0.0.0:4318 }

processors:
  memory_limiter:                     # 进程级，只挂在入口 pipeline
    check_interval: 1s
    limit_percentage: 75
    spike_limit_percentage: 20

connectors:
  # 三类信号各一个 routing 实例：default_pipelines 必须与信号同类
  routing/traces:
    default_pipelines: [traces/quarantine]     # tenant_id 缺失或未登记
    table:
      - context: resource
        condition: attributes["tenant_id"] == "t_a"
        pipelines: [traces/tenant_a]
      - context: resource
        condition: attributes["tenant_id"] == "t_b"
        pipelines: [traces/tenant_b]
  routing/logs:
    default_pipelines: [logs/quarantine]
    table:
      - context: resource
        condition: attributes["tenant_id"] == "t_a"
        pipelines: [logs/tenant_a]
      - context: resource
        condition: attributes["tenant_id"] == "t_b"
        pipelines: [logs/tenant_b]
  routing/metrics:
    default_pipelines: [metrics/quarantine]
    table:
      - context: resource
        condition: attributes["tenant_id"] == "t_a"
        pipelines: [metrics/tenant_a]
      - context: resource
        condition: attributes["tenant_id"] == "t_b"
        pipelines: [metrics/tenant_b]

extensions:
  basicauth/greptimedb:                 # 出站：Collector → GreptimeDB
    client_auth:
      username: ${env:GREPTIME_USER}
      password: ${env:GREPTIME_PASSWORD}
  file_storage:
    directory: /var/lib/otelcol/queue

exporters:
  # 以下三组由控制面按租户渲染：组件 ID 带租户后缀，库名写成字面量。
  # 不要用 ${env:TENANT_DB}——环境变量是进程级的，所有 exporter 会取到同一个值。
  otlphttp/traces_t_a:
    endpoint: ${env:GREPTIME_ENDPOINT}        # http://greptimedb:4000/v1/otlp
    auth: { authenticator: basicauth/greptimedb }
    headers:
      x-greptime-db-name: t_a
      x-greptime-pipeline-name: greptime_trace_v1
      x-greptime-hints: ttl=168h
    sending_queue:
      enabled: true
      storage: file_storage
      queue_size: 2000
  otlphttp/logs_t_a:
    endpoint: ${env:GREPTIME_ENDPOINT}
    auth: { authenticator: basicauth/greptimedb }
    headers:
      x-greptime-db-name: t_a
      x-greptime-log-table-name: logs
      x-greptime-hints: ttl=720h
    sending_queue:
      enabled: true
      storage: file_storage
      queue_size: 2000
  otlphttp/metrics_t_a:
    endpoint: ${env:GREPTIME_ENDPOINT}
    auth: { authenticator: basicauth/greptimedb }
    headers:
      x-greptime-db-name: t_a
      x-greptime-hints: ttl=2160h
    sending_queue:
      enabled: true
      storage: file_storage
      queue_size: 2000

  # quarantine：三类信号各一个 exporter，落独立隔离存储（见 9.6）
  otlphttp/quarantine_traces:
    endpoint: ${env:QUARANTINE_ENDPOINT}
  otlphttp/quarantine_logs:
    endpoint: ${env:QUARANTINE_ENDPOINT}
  otlphttp/quarantine_metrics:
    endpoint: ${env:QUARANTINE_ENDPOINT}

service:
  pipelines:
    # 单一入站端口；routing 按 tenant_id 分发，每租户一条 pipeline
    traces/in:
      receivers: [otlp]
      processors: [memory_limiter]
      exporters: [routing/traces]
    traces/tenant_a:
      receivers: [routing/traces]
      processors: [tail_sampling/tenant_a]
      exporters: [otlphttp/traces_t_a]
    traces/quarantine:                   # routing 的 default_pipelines 落点
      receivers: [routing/traces]
      exporters: [otlphttp/quarantine_traces]
    # logs / metrics 同形：*/in → routing/<signal> → */tenant_x → otlphttp/*_t_x
```

`endpoint` 只写到 `/v1/otlp`，exporter 会按信号自动补 `/v1/traces`、`/v1/logs`、`/v1/metrics`。**库名是渲染期写入的字面量，不能用环境变量替代**：`${env:...}` 是进程级作用域，一个进程里所有 exporter 会取到同一个值，"每租户一组 exporter"落不了地。控制面渲染时按 `t_<short_id>` 生成组件 ID（`otlphttp/traces_t_a`）与 `x-greptime-db-name`，**每个租户三组 exporter，没有全局副本**。

接收侧只有一个 `otlp` receiver（`4317`/`4318`），全平台共用；租户区分完全靠 `routing` connector 读 resource 里的 `tenant_id`。**三类信号各需一个 `routing` 实例**（`routing/traces`、`routing/logs`、`routing/metrics`），因为 `default_pipelines` 必须与信号同类，一个实例不能同时兜三种信号。这条路径的信任边界与代价见 3.3.1。`routing` 的匹配写法随版本演进（`condition` → `statement`），落地时按锁定版本改写，不要照抄这里的片段。

`memory_limiter` 只放在入口 pipeline（`*/in`），不要每租户重复——它读的是进程内存，重复放既不会按租户隔离，也会让拒绝行为难以推理（见 3.5、3.8）。

出口数量 = 租户数 × 3，100 个租户约 300 个 exporter、外加 3 个 quarantine exporter。这是每租户独立库的必然代价，靠 Collector 分片（每片 10–20 个租户）把单实例配置控制在可测范围内。**渲染产物必须当代码管理**：模板渲染 → `otelcol validate` → 配置快照测试，不做手写与手工改动。

跨租户指标对比不在采集侧做：控制面收到 1–3 个租户的查询请求后并发查库、在服务端合并序列，不落第二份数据。

### 3.5 租户路由与分片

每租户独立库后，Collector 成为真正"按租户路由"的组件：一个租户的三类信号各自写入自己的库，不做任何复制。**路由依据是 resource 里的 `tenant_id`，单一入站端口，`routing` connector 分发**——它的信任边界与代价见 3.3.1。

```mermaid
flowchart LR
    IN["应用 SDK<br/>resource: tenant_id"] --> AG["otel-agent<br/>① 按 tenant_id 选分片<br/>② 按 trace_id 片内粘性"]
    AG --> SA["分片 A<br/>单端口 4317"]
    AG --> SB["分片 B<br/>单端口 4317"]
    SA --> RA["otlp 入站<br/>memory_limiter → 校验 tenant_id"]
    RA --> RT["routing connector<br/>按 tenant_id 分发"]
    RT --> PA["pipeline traces/t_a<br/>tail_sampling/t_a"]
    RT --> PB["pipeline traces/t_b"]
    RT -.->|"缺失 / 未登记"| GQ["default_pipelines<br/>quarantine"]
    PA --> EA["otlphttp/traces_a → db=t_a"]
    EA --> GT[("GreptimeDB 集群")]
    PB --> GT
```

- **单一入站端口**：`4317`/`4318` 全平台共用，客户端只认一个端点；租户不占用端口，端口分配表、防火墙与接入文档都不随租户增长。
- **每租户一条 pipeline**：`traces/<tenant>`、`logs/<tenant>`、`metrics/<tenant>`，每条自带 `tail_sampling` 与独立的 exporter 队列。**按租户隔离的是队列与采样窗口，不是限流**：`memory_limiter` 作用于进程内存，Collector 也没有内置的每 pipeline 令牌桶，限流与内存保护仍是进程级共享的。需要按租户限流时，在网关前另加一层按 `tenant_id` 的令牌桶（自研 OTLP 代理或 `filter` 丢弃），见 3.8。
- **库名由 routing 表渲染**：`x-greptime-db-name` 在配置生成时写入该租户的 exporter，请求内容决定"走哪条表项"，但改不了表项里的库名。
- **校验只做到"存在且已登记"**：`tenant_id` 缺失或不在清单内进 `default_pipelines`（quarantine），网关不做身份鉴别——这是本期明确接受的边界（见 3.3.1）。
- **日志表名固定为 `logs`**：每个租户库内同名，仪表盘 SQL 可以在任意租户下复用同一份文本，切租户只切库。
- **不做全局副本**：跨租户指标对比由控制面并发查询 1–3 个租户库后合并，存储不翻倍，也不新增 exporter。
- **分片**：100 个租户 × 3 组 exporter 不适合塞进一个实例。控制面把租户分成 3–5 个 Collector 分片，每片 10–20 个租户，每片一份配置、独立灰度。
- **两级路由落在 agent 上**：agent 先用 `routing` 按 `tenant_id` 选中分片，再用该租户的 `loadbalancing` exporter（k8s resolver）按 trace_id 哈希到具体 Pod。**这是 trace 粘性的唯一保证点**——分片入口若走普通 Service 随机转发，粘性立刻失效，`tail_sampling` 随之失真。
- **agent 的配置量**：每租户一个 `loadbalancing` exporter（100 个），但 agent 侧不挂持久队列（持久化是网关的职责），单个 exporter 只是一次哈希加一次转发，内存开销远小于网关的 exporter 组。
- **`tenant_id` 是路由的唯一依据**：它既是选片的输入，也是选库的输入；缺失即 quarantine，伪造即越权写入（已知问题，见 3.3.1）。
- **租户上下线是一次 Collector 变更**：新增或删除租户需要重渲染所属分片的 routing 表与 exporter 组、滚动重启，这是按租户分库的运维成本。

### 3.6 采样策略

```mermaid
flowchart TD
    S["trace 完整到达或 decision_wait 30s 到期"] --> E{"含 ERROR span?"}
    E -->|"是"| K1["100% 保留<br/>失败链路留证"]
    E -->|"否"| L{"trace 时长 > 800ms?"}
    L -->|"是"| K2["保留<br/>慢请求不被采样率吃掉"]
    L -->|"否"| R{"命中基线 15%?"}
    R -->|"是"| K3["保留<br/>基线采样"]
    R -->|"否"| D["丢弃"]
```

| 策略 | 条件 | 意图 |
|---|---|---|
| 保留错误 | `status_code = ERROR` | 失败链路 100% 留证 |
| 保留慢请求 | `latency > 800ms` | 性能问题不被采样率吃掉 |
| 基线 | 其余 15% | 控制数据量，压测期可临时调到 100% |

- `decision_wait` 取 30s。异步消息消费端的 span 可能在 10s 后才到，窗口过短会把它们当孤儿 span 丢掉。
- `num_traces` 是**每实例每采样器**的上限。每租户一条 pipeline、各带一个采样器实例后，按"该租户单副本 trace 峰值速率"估算内存，再把同实例 10–20 个租户求和；不要用全局峰值乘以租户数。
- **不做全局共享采样器**：共享一个 `tail_sampling` 会让大流量租户吃满 `num_traces`，小租户的 trace 被当作"超容量"随机丢弃，而且丢弃量不进任何指标，现象只是"这个小租户几乎查不到链路"。每租户独立后，采样丢弃率可以按租户计量并暴露给租户（见 8.2）。
- **采样率支持按租户覆盖**：`tenants.trace_sample_ratio` 默认 15%，重点租户或压测期可单独调到 100%，不影响其他租户。
- 判定口径必须分开写：span 数守恒只能在基线 100% 下断言；15% 下只能断言"落在 15% ± 统计误差"；错误链路按 100% 断言。
- **入口先做 head-based 采样**：SDK 侧按比例采样并把 `sampled` 标志向下游传播，网关的 `tail_sampling` 只负责"错误与慢请求翻案"。这样入口量与网关内存都能降一个量级；注意 head 采样比例要高于 15%，否则被头部丢弃的 trace 无法再被尾部捞回。

### 3.7 Vector 的定位与边界

Vector 从 0.60.0 起，`opentelemetry` source/sink 均支持 OTLP 编解码。关键约束：

- **必须使用 `encoding.codec = otlp`**。JSON 编码产生的是换行分隔 JSON，不是合法 OTLP 请求体；批处理也只在 `otlp` 编码下生效。
- Vector 职责限定为：采集非 OTLP 源、VRL 脱敏与字段规范化、过滤与丢弃、向 Collector 发送 OTLP。
- **traces 必须先经 `otel-agent`**：`opentelemetry` sink 不支持按字段选择后端，直连网关会把同一条 trace 的 span 随机散到不同副本，`tail_sampling` 与 trace 组装同时失效。logs 与 metrics 无粘性要求，允许直连。
- **Vector 配置中不出现 GreptimeDB 地址、库名或写入凭证**。写入边界完全由 Collector 持有。

### 3.8 可靠性设计

| 机制 | 配置要点 | 目的 |
|---|---|---|
| 内存保护 | `memory_limiter` 放在**入口**流水线首位（进程级，不按租户），`limit_percentage: 75`、`spike_limit_percentage: 20` | 过载时拒绝而不是 OOM |
| 持久队列 | `sending_queue.storage: file_storage`，每个 exporter 一个队列 | Collector 重启不丢已接收数据 |
| 队列容量 | 每个 exporter `queue_size: 2000`；单分片 300 个队列的磁盘占用按"批大小 × 2000 × 队列数"估算并预留 PV（量级几十 GB），磁盘满时按"拒收并计数"处理，不静默丢最旧 | 避免节点磁盘先被打满 |
| 重试 | `retry_on_failure` 指数退避，上限 30s | 吸收 GreptimeDB 短时不可用 |
| 背压 | agent 侧 `loadbalancing` + 网关拒收指标 | 把压力反馈到上游，而不是静默丢包 |
| 过载分级 | 按 metrics → logs → traces（ERROR / 慢请求最后丢）的优先级丢弃，而不是统一拒收 | 过载时保住排障最需要的信号 |
| 隔离 | 每租户独立 pipeline（**队列与采样两处隔离**）+ 分片；限流为进程级共享 | 单租户突发不影响其他租户的采样与队列 |

写入语义是**至少一次**，重复数据可能落库；日志与链路的查询需要接受重复行，或在展示层按 `trace_id + span_id` 去重。

**重复行对统计的影响必须写明**：日志表是 append 模式，不去重，`count(*)` 与按日志派生的指标会虚高。查询层按 `(timestamp, trace_id, span_id, message 哈希)` 去重成本不低，因此本期口径定为"**日志计数为近似值**"，在面板与 API 响应里标注；需要精确计数的场景改用指标信号。

### 3.9 何时引入消息队列

```mermaid
flowchart TD
    A["评估是否需要缓冲层"] --> B{"日均写入持续 > 200 MB/s?"}
    A --> C{"需要重放历史流量<br/>或多消费者订阅?"}
    B -->|"是"| K["引入 Kafka / Redpanda"]
    C -->|"是"| K
    B -->|"否"| N["保持 Collector file_storage 持久队列"]
    C -->|"否"| N
    K --> P["P3 阶段实施"]
```

低于上述量级，Collector 的持久队列足够，不提前引入消息队列的运维成本。

---

## 4. 存储层

### 4.1 表模型

GreptimeDB 的统一表模型是 Tag 列、Timestamp 列和 Field 列。三类信号按各自特征建表：

| 信号 | 表模式 | 关键设计 |
|---|---|---|
| 指标 | 带主键的普通表 | Tag 承载标签，Field 承载测量值；默认合并模式保留最新值 |
| 日志 | `append_mode = true` | 每个租户库内固定表名 `logs`，弱主键、不可变追加；**`message` 建 `FULLTEXT INDEX`，`service_name`/`severity` 建 `INVERTED INDEX`**（见下） |
| 链路 | 带主键的表或 append 表 | Tag 含 `service_name`、`span_kind`；Field 含 duration、status、attributes；由 `greptime_trace_v1` pipeline 展平属性，**四类高频属性提成独立列并建倒排索引**（见下） |

平台**不在代码中硬编码库名**。租户库名在租户创建时由控制面分配（`t_<short_id>`）并写入元数据；表名按信号固定：日志 `logs`、链路由 pipeline 决定、指标按 metric name 自动生成。

租户隔离靠库，不靠列：租户库内的 `tenant_id` 只是冗余标签，用于写入计量与排障标注，不承担隔离职责。

**日志表必须有全文索引**。30 天 TTL 的 append 表上，一条 `WHERE message LIKE '%timeout%'` 就是全表扫描，单个租户就能把 frontend 打满，"查询 P95 ≤ 3 s"当场作废。

```sql
CREATE TABLE logs (
  ts           TIMESTAMP TIME INDEX,
  service_name STRING INVERTED INDEX,
  severity     STRING INVERTED INDEX,
  message      STRING FULLTEXT INDEX WITH (analyzer = 'chinese', case_sensitive = 'false')
) ENGINE = mito WITH ('append_mode' = 'true');
```

两个落地约束：① pipeline 自动建表不会带索引，所以**日志表与链路表都由控制面在租户库初始化时预建**（日志带全文 + 倒排索引，链路带倒排索引），Collector 的写入直接命中已存在的表，字段名必须与 pipeline 对齐并用集成测试锁定；② 面板、模板与告警一律用 `MATCH ... AGAINST`，不用 `LIKE`，查询代理对日志表强制"必须带时间范围 + 至少一个 tag 过滤"（见 5.6）。

**trace 属性不能全塞 JSON，提成独立列还不够，必须建索引**。`span_attributes` 存 JSON 便于原样透传，但 Perses Trace Table 按 `http.status_code`、`db.system` 之类的属性筛选时，JSON 列走不了索引，等于每次全表扫。pipeline 里把四类高频属性提成独立列——`http_status_code`、`db_system`、`rpc_method`、`error_type`——并给它们建 `INVERTED INDEX`；其余保留 JSON，详情页展开走 JSON。

关键约束：**GreptimeDB 的 field 列默认不建索引，仅"提成列"不会让筛选变快**。而 pipeline 自动建表带不出索引，因此 **traces 表与 logs 表一样，由控制面在租户库初始化时按 pipeline 的字段名预建**（带 `INVERTED INDEX`），Collector 写入直接命中已存在的表，字段名用集成测试锁定。日志的 `service_name`、`severity` 同样需要 `INVERTED INDEX`，不能只依赖 `message` 的全文索引。

一个容易忽略的细节：GreptimeDB 会按指标单位给表名加后缀（例如 `poc_order_duration` 落成 `poc_order_duration_seconds_bucket`）。同一指标在各语言 SDK 中必须使用统一单位，否则会生成两张表，面板永远聚不到一起。租户库内这个问题只影响该租户；但做跨租户对比（最多 3 个租户）时，只有命名与单位一致的同名指标才能合并，因此**指标命名与单位仍必须在准入时统一校验**。

### 4.2 保留策略：按租户库设置

每个租户一个库后，TTL 恢复成可配的：库级默认 + 表级覆盖，租户之间互不影响。

| 位置 | 默认 TTL | 调整方式 | 影响范围 |
|---|---|---|---|
| `t_<id>` 的 logs | 30d | `ALTER TABLE logs SET 'ttl'` | 该租户 |
| `t_<id>` 的 traces | 7d | `ALTER TABLE` / 库级默认 | 该租户 |
| `t_<id>` 的 metrics | 90d | 库级默认 | 该租户 |

```mermaid
flowchart LR
    IP["PostgreSQL：租户保留意图"] -->|"hints + ALTER（同一次变更）"| T1["t_a：logs 30d · traces 7d<br/>metrics 90d"]
    IP -->|"另一租户的意图"| T2["t_b：logs 90d · traces 14d<br/>metrics 180d"]
    T1 -.->|"到期即删除"| DEL["过期数据不可恢复"]
    T2 -.->|"到期即删除"| DEL
```

- **租户级差异化恢复**：自动建表的指标用 `x-greptime-hints` 写默认 TTL；预建的 `logs` 与 traces 表把 TTL 写进建表 DDL。变更统一走 `ALTER TABLE` 或 `ALTER DATABASE`，只影响该租户。
- **没有全局副本**：指标只存一份，跨租户对比不额外占用存储，因此 TTL 只需按租户维度管理。
- **建表即定 TTL**：hints 只对新建表生效，历史表调整必须 `ALTER TABLE`；控制面登记意图，不跟踪 GreptimeDB 的压缩与删除进度，也不会立即重写历史数据。
- **TTL 有三个真相源，必须在一次变更里同时改完**：① PostgreSQL 的 `retention_policies`（意图）；② 建表时的默认值——自动建表的指标取该租户所在分片 Collector 配置里的 `x-greptime-hints`，预建的 `logs`/traces 表取控制面的建表 DDL 模板；③ 已存在表的 `ALTER TABLE`（实际生效值）。只改 ①③ 会让下一次新建表静默回退到旧 TTL，而且不报错。落地规则：
  - 任何 TTL 变更都在同一事务里产生"重渲染该分片配置"的任务，与 `ALTER TABLE` 一起提交；
  - `ReconcileJob` 每日比对三者，不一致即写 `alert_instances` 并计入 8.2 的"TTL 三方不一致数"；
  - 三处默认值统一由 `retention_policies` 渲染，不在 Collector 配置里手写数字。
- **Flow 聚合表单独设 TTL**：跟随所在租户库的保留策略单独指定，与明细解耦。
- **TTL 是删除，不是归档**：GreptimeDB 的 TTL 到期即从对象存储移除，没有"冷归档"层；对象存储只是它的落盘介质，不是可回查的备份。若业务要求"过期后仍可留证"，必须单独设计导出链路（定时把目标表 dump 成 Parquet 到归档桶），否则就在 SLA 与对外口径里明确"过期即删、不可恢复"。

### 4.3 Flow 预聚合

```mermaid
flowchart LR
    DEF["Flow 定义 SQL<br/>存 PostgreSQL"] -->|"控制面部署/变更时同步"| FLOW["Flow 任务<br/>持续聚合"]
    SRC[("原始明细表")] --> FLOW
    FLOW --> SINK[("聚合结果表<br/>分钟级 / 小时级")]
    SINK --> DASH["仪表盘高频面板"]
    SINK --> ALT["告警规则评估"]
    SRC --> QR["低频 / 明细查询"]
```

Flow 引擎把持续聚合结果物化到 sink 表，查询直接读聚合结果。两个明确用途：

- **仪表盘与告警预聚合**：高频面板与规则面向分钟级/小时级聚合表，不反复扫描原始明细。
- **降采样与成本控制**：原始明细短 TTL，聚合表长 TTL。

Flow 负载与读写负载相互干扰时，启用独立 Flownode；在此之前不预置。

### 4.4 容量模型

以日增 1 TB 为上限估算：

| 指标 | 估算 | 说明 |
|---|---|---|
| 平均写入 | ≈ 11.6 MB/s | 1 TB / 86400 s |
| 峰值写入 | 35–60 MB/s | 按 3–5 倍峰值系数 |
| 压缩比 | 原始量的 1/4–1/8 | 日志与链路压缩率较高，指标取决于基数 |
| logs 稳态（30d） | 30 TB 原始 → 4–8 TB 落盘 | 1 TB/日 × 30 天 |
| traces 稳态（7d） | 7 TB 原始 → 1–2 TB 落盘 | 采样后实际量按 3.6 折算 |
| metrics 稳态（90d） | 按 series 数 × 采样点估算，需在 P1 实测 | 基数驱动，不能用写入带宽折算 |
| Collector 分片 | 3–5 个分片，每片 10–20 个租户 | 单实例按 20–30 MB/s 设计 |
| GreptimeDB | 2 Frontend + 3 Datanode + 3 Metasrv + 对象存储 | 单集群承载 20–100 个租户库；扩容以增加 Datanode 副本为主 |
| 元数据规模 | 100 库 × N 表 × M region，需在 M1 前实测 | 这是 metasrv 的真实边界，先于磁盘到顶（见 4.6） |

1 TB/天的平均写入压力单节点即可承担，因此**不要用"日增量大"作为扩容理由**。扩容判据是：节点故障不中断写入、查询并发导致 CPU 争抢、或单节点磁盘/内存成为瓶颈；动作是修改 `GreptimeDBCluster` 的副本数，而不是新建第二个集群。注意"30 天"不是"全部信号都留 30 天"：三类信号 TTL 不同，稳态占用要按上表逐项相加，不能用一个 30 TB 概数替代。

### 4.5 扩容判据

```mermaid
flowchart TD
    MON["监控采样：连续 15 分钟窗口"] --> C1{"Collector 队列使用率 > 50%<br/>或 send_failed 持续增长?"}
    C1 -->|"是"| A1["增加 Collector 副本<br/>入口按租户限流"]
    C1 -->|"否"| C2{"写入 P99 > 200ms<br/>或 Datanode CPU > 60%?"}
    C2 -->|"是"| A2["Operator 扩容 Datanode<br/>排查热点租户"]
    C2 -->|"否"| C3{"查询 P95 > 3s<br/>或慢查询占比 > 5%?"}
    C3 -->|"是"| A3["下推 Flow 聚合<br/>增加 Frontend / 优化 SQL"]
    C3 -->|"否"| C4{"单租户写入占比 > 30%?"}
    C4 -->|"是"| A4["该租户入口限流<br/>独立计量"]
    C4 -->|"否"| OK["维持现状，继续观察"]
```

四条判据满足任一即触发扩容评估，**任一条件都要求连续 15 分钟成立**，避免瞬时抖动导致误扩容。

### 4.6 指标基数治理

1 TB/天的日志不是风险，**基数**才是。GreptimeDB 的 series 落在 metasrv 的元数据里，一个误加 `user_id` 标签的 histogram 就能把 metasrv 打穿——9.1 里"无限扩容"的真实边界正是 metasrv 而不是磁盘。治理必须准入与采集侧双闸门：

| 闸门 | 做法 | 失败处理 |
|---|---|---|
| 准入 | 数据源注册时登记"允许的 label 集合 + series 预算"（`data_sources.series_budget`，默认 20 万/租户），指标名与单位一并校验（见 4.1 的后缀问题） | 超预算不注册，返回业务码要求收敛标签 |
| 平台总量 | 全局 series 上限 = min(Σ租户预算, metasrv 实测承载)，单租户占比 > 30% 触发告警 | 预算只保证单租户合规，挡不住"100 个租户合起来打穿 metasrv"；总量与 region/表数一并纳入 4.4 |
| 采集侧 | 分片配置按租户生成 `transform`，**用 OTTL `keep_keys` 保留白名单 label，而不是枚举 `delete_key`** | `delete_key` 只能删已知键，未知的高基数标签永远删不完；`keep_keys` 是白名单式，默认拒绝 |
| 事后 | 平台自监控出"单指标 series top10""series 日增长率"面板 | 日增 > 10% 且连续 3 天，触发元告警 |

两个容易忽略的自伤点：

- **Collector 自监控本身就是最大的基数源**。`otelcol_exporter_queue_size` 带 `exporter` label，100 个租户 × 3 信号就是 300 条 series 起，叠加 receiver、processor 的 label 会到上万。抓取时必须 relabel 到"分片 + 信号"粒度，或只保留 `max/avg` 聚合值。
- **Flow 聚合表会放大基数**：按 `service × 分钟` 聚合意味着 series 数 = 服务数 × 时间线，Flow 的 GROUP BY 维度必须与预算一起评审，不能随手加维度。

基数没有事后补救，只能事前拦。这一条要进 M1 的数据源注册用例，不能留到 P2 上线后再调。

### 4.7 读侧容量模型

4.5 的判据只回答"写得进来吗"，不回答"查得过来吗"。查询 P95 ≤ 3 s 是延迟目标，容量要单独建模：

| 输入 | 取值/口径 | 说明 |
|---|---|---|
| 并发用户 | 每租户 5–10 人，平台 300–500 人 | 按租户规模分层，不按租户数线性外推 |
| 面板数 × 刷新 | 每仪表盘 8–12 个面板，默认 30 s | 自动刷新是主要 QPS 来源 |
| 查询 QPS | 并发用户 × 人均面板 / 刷新间隔，峰值再乘 2 | 300 人 × 10 面板 / 30 s ≈ 100 QPS，峰值 200 |
| 单查询成本 | 命中 Flow 聚合表 ≤ 100 ms；扫明细 0.5–3 s | 两者分开压测，不能混算平均值 |

由此得出三个必须落地的动作：

- **查询结果短 TTL 缓存**：同租户、同模板、同参数的结果缓存 15–30 s，直接把自动刷新的 QPS 砍掉一半以上；缓存放控制面（FusionCache），键里必须带租户与模板版本。
- **读写 frontend 分池**：分析型大查询与写入路径分开，避免一条全表扫拖垮写入可见性；控制面按读写两条连接串分别指向不同的 frontend Service。
- **每租户查询并发上限 + 全局并发闸门**：超过上限直接返回"繁忙"业务码，而不是让请求堆在连接池里；上限值与 4.5 的判据一起调整。

---

## 5. 控制面

ASP.NET Core 10 不处理遥测写入，也不执行重型查询。它的职责是元数据、配置、查询代理和告警评估。

### 5.1 技术选型与工程基线

控制面是**模块化单体**：一个可执行进程，按业务模块垂直切片，模块内自带端点、服务、领域模型与 EF 配置，模块之间只经接口调用。选型原则是"框架标准件优先"，自研只留给平台特有逻辑。

```mermaid
flowchart TB
    subgraph HOST["ControlPlane.Host · Minimal API"]
        PIPE["认证 → 租户解析 → 限流 → 审计 → 统一异常收口"]
    end

    subgraph MOD["业务模块（垂直切片）"]
        direction LR
        M1["IdentityTenancy"]
        M2["Metadata"]
        M3["IngestionConfig"]
        M4["QueryGateway"]
        M5["Alerting"]
        M6["Dashboard"]
        M7["TraceView"]
        M8["Audit"]
    end

    subgraph INF["基础设施"]
        direction LR
        EF["EF Core + Npgsql<br/>PostgreSQL 元数据"]
        DP["Dapper<br/>只读报表 · 审计查询"]
        GT["Npgsql<br/>GreptimeDB :4003 · 按租户库"]
        HT["HttpClient + Polly<br/>PromQL · Jaeger · 通知"]
        CA["FusionCache（Redis 可选）<br/>权限 · 元数据缓存"]
        QZ["Quartz 4.x<br/>AdoJobStore 集群"]
    end

    PIPE --> MOD
    M1 --> EF
    M2 --> EF
    M3 --> EF
    M4 --> GT
    M4 --> HT
    M4 --> CA
    M5 --> QZ
    M5 --> GT
    M5 --> HT
    M6 --> EF
    M7 --> GT
    M8 --> DP
```

#### 5.1.1 应用与数据

| 领域 | 选型 | 落地要点 |
|---|---|---|
| 宿主与端点 | ASP.NET Core 10 · Minimal API | 每个模块一个 `MapGroup`；统一信封、鉴权、审计、限流做成 EndpointFilter，端点方法只写业务 |
| 代码组织 | 模块化单体 + 垂直切片 | 八个模块：IdentityTenancy / Metadata / IngestionConfig / QueryGateway / Alerting / Dashboard / TraceView / Audit；模块间只依赖接口，禁止跨模块引用 `DbContext` |
| 元数据持久化 | EF Core 10 + Npgsql | 平台表（租户、RBAC、告警规则、仪表盘）走 EF Core；Dashboard JSON、规则表达式等映射为 `jsonb` |
| 只读查询 | Dapper | 审计列表、告警实例统计、跨表报表等复杂只读；不参与写事务 |
| Schema 迁移 | EF Core Migrations | `dotnet ef migrations script` 在 CI 产出可评审 SQL；Quartz 的 `QRTZ_*` 表用独立迁移引入，与业务迁移分开 |
| 遥测查询 | Npgsql + Dapper（PostgreSQL 协议 `4003`） | 每个租户库一个 `NpgsqlDataSource`（按活跃租户做 **引用计数 + LRU** 限额，见下），连接串 `Database=t_<id>` 由服务端注入；连接使用 **`ro` 账号**；会话级 `SET statement_timeout` 兜底 |
| 非 SQL 接口 | HttpClient + Polly（`IHttpClientFactory`） | PromQL（`/v1/prometheus`）、Jaeger API、健康检查等 HTTP 接口；指数退避 + 超时 + 熔断 |
| 结果映射 | 手写列式映射 | 不依赖 EF Core 模型推断 GreptimeDB 结果集；列名、时间戳精度按面板契约显式映射 |

**为什么 SQL 走 PostgreSQL 协议而不是 HTTP `/v1/sql`**：连接可复用、参数化查询、`statement_timeout` 会话级生效，且能与 Dapper 的列式映射直接对齐。代价是每个租户库各有一个连接池，必须给 `NpgsqlDataSource` 设上限并做 LRU 淘汰，不能随租户数线性增长。

三条落地约束：

1. **账号分三级，不要用一个 rw 走天下**。GreptimeDB 静态用户只有全局 `rw/ro/wo`，但可以为三条路径各建一个账号：查询代理用 `ro`（只 SELECT/SHOW/DESCRIBE）、DDL 与 `ALTER TABLE` 用 `rw`、Collector 写入用 `wo`。这样即使 AST 校验被绕过，写操作在数据库侧也会被拒——零成本的纵深防御。
2. **LRU 淘汰必须带引用计数**。直接 `Dispose` 一个正在执行查询的 `NpgsqlDataSource` 会中断在途连接；要有 `Acquire/Release` 计数，只在引用归零后延迟释放（如 30 s），淘汰动作写审计。
3. **连接总量要对齐 frontend 上限**。量级是"租户数 × 池大小 × 副本数"：100 租户 × 4 连接 × 2 副本 = 800，已经贴着常见默认值。P2 上线前必须核对 frontend 的 `max_connections`，并把"池等待时间"做成一等指标（见 8.2）。

PromQL、Jaeger API 这类 GreptimeDB 专有 HTTP 接口没有 PostgreSQL 协议等价物，仍走 HTTP `4000`。

**驱动要可替换**：把执行 SQL 抽象成一个 `ITelemetryQueryDriver`，Npgsql 与 HTTP `/v1/sql` 两个实现，切换只改 DI 注册。这样 5.1.5 的 G1 验证失败时不需要返工上层。

#### 5.1.2 契约、认证与安全

| 领域 | 选型 | 落地要点 |
|---|---|---|
| 响应契约 | HTTP 200 + `{code,msg,data}` | 业务码按域分段（通用 / 认证 / 租户 / 查询 / 告警），只增不改；`BusinessException` + 唯一 `IExceptionHandler` 收口；框架层的 401/403/404/405/429 与模型绑定失败一并归一化。探针、OpenAPI、静态资源与流式响应列入白名单 |
| 认证 | ASP.NET Core Identity 按需复用 | `UserManager` / `SignInManager` 驱动登录，`PasswordHasher` 替换为 Argon2id 实现；用户、角色、租户绑定用自建表，不启用 Identity 默认全量 schema |
| 令牌 | Bearer JWT | Access Token 15 分钟；Refresh Token 7 天且每次轮换，只存哈希与设备指纹，登出即吊销；令牌只带 `user_id` / `session_id`，租户权限每次由服务端解析 |
| 入参校验 | FluentValidation | 校验失败抛统一异常并映射为参数业务码，字段错误进 `errors`，不冒 400 |
| 对象映射 | Riok.Mapperly | 编译期源生成；禁用 AutoMapper 式的运行时反射映射 |
| 限流 | ASP.NET Core 内置 RateLimiter | 按租户 + 用户双维度分区；查询代理与通知发送分别设策略 |
| SQL 校验 | SqlParserCS | AST 遍历判多语句、`db.table`、系统表与表白名单；解析失败一律拒绝并提示改写，不放过原始文本 |
| 密钥 | K8s Secret + 环境变量 | 数据库与 GreptimeDB 凭证、JWT 签名密钥不落 `appsettings.json`，不进 Git |

**Bearer 的取舍**：相比 HttpOnly Cookie，Bearer 让前端承担刷新与并发重试逻辑，且令牌在 XSS 下可被读取。补偿手段是严格 CSP、Access 短有效期、Refresh 轮换 + 吊销名单，以及权限变更后的会话版本校验。

#### 5.1.3 横切与工程基线

| 领域 | 选型 | 落地要点 |
|---|---|---|
| 缓存 | FusionCache + Redis backplane（可选） | 缓存两类数据：① PostgreSQL 的派生结果（用户可访问租户与权限快照、租户→库名映射、仪表盘元数据与版本）；② **查询结果短缓存**（同租户 + 模板 + 参数 + 时间桶，15–30 s，见 4.7），键里必须带租户与模板版本。连接串为空则只跑进程内 L1；所有键带 TTL，清空后可重建，不作为任何数据的权威来源 |
| 日志 | Serilog.AspNetCore | 结构化日志 + `UseSerilogRequestLogging()`；`trace_id` 与 OTel 自动关联 |
| 可观测性 | OpenTelemetry（traces / metrics / logs） | OTLP 发往 Collector，由 Collector 写入 `t_platform`；Quartz 无官方扩展，用 `IJobListener` + `ActivitySource` / `Meter` 自行埋点 |
| API 文档与版本 | OpenAPI + Scalar.AspNetCore；Asp.Versioning | `/scalar` 仅内网与管理员可达；`/api/v1` 路径版本化 |
| DI 注册 | ServiceScan.SourceGenerator | 编译期注册，避免运行时程序集扫描 |
| 通知适配 | HttpClient + Polly | 飞书 / 钉钉 / 企业微信 / 邮件 / Webhook 五个适配器；失败重试与死信仍由 Quartz Job 承载 |
| 静态与反代 | `MapStaticAssets()` + YARP | SPA 与控制面同域托管；Jaeger 由 YARP 反代并绑定平台管理员策略 |
| 测试 | xunit.v3 + Testcontainers | PostgreSQL 与 GreptimeDB 均起真实容器；SQL 校验、结果映射、迁移、租户解析走集成测试 |
| 架构约束 | TngTech.ArchUnitNET.xUnitV3 | 断言"模块之间不互相引用 `DbContext`"、"只有 QueryGateway 持有 GreptimeDB 连接"等规则，Debug 产物运行 |
| 工程基线 | `.slnx` + `Directory.Build.props` + `Directory.Packages.props` + Husky | 包版本集中锁定；`pre-commit` 只跑格式化与编译，秒级完成 |

**明确不引入**：

- **MediatR / Wolverine**：进程内直接调用服务，跨进程一致性由 PostgreSQL 事务 + Quartz 承担，本期不引消息总线。
- **AutoMapper**：用 Mapperly 替代。
- **Perses Server**：可视化按第 6 章走组件嵌入，不额外部署服务端。
- **GreptimeDB.Ingester**：官方 .NET SDK 只提供写入能力（gRPC unary/streaming、Arrow Flight bulk、Delete）与健康检查，**没有 SQL 查询接口**，且自述 "under heavy development, APIs may change"；控制面不写遥测，因此只在选型表登记，不引入依赖。

#### 5.1.4 取舍与代价

| 决策 | 代价 | 补偿 |
|---|---|---|
| 全 200 信封 | HTTP 缓存、网关重试与熔断、APM 错误率、前端 `response.ok` 失效 | `Activity.SetStatus`、`business.code` 指标、前端拦截器统一判 `code`、网关按响应体或专用响应头判定 |
| Bearer JWT | 令牌可被 XSS 读取；登出与改权限需吊销机制 | 严格 CSP、Access 短有效期、Refresh 轮换 + 哈希落库 + 会话版本校验 |
| Redis backplane（启用时） | 平台多一个关键路径依赖 | 主从/哨兵或云托管；故障时 FusionCache 退化本地缓存，权限变更延迟收敛到 TTL。未启用时无此依赖，代价是多副本失效延迟最长一个 TTL |
| Npgsql 访问 GreptimeDB | 每租户一个连接池；PG 协议的扩展查询（预处理语句）与 GreptimeDB 扩展语法需验证 | `NpgsqlDataSource` 上限 + 引用计数式 LRU（在途归零才释放）；前置 spike 覆盖 `RANGE` / `ALIGN` / `FILL`、`SHOW` / `DESCRIBE` 与参数化查询 |
| SqlParserCS | 对 GreptimeDB 扩展语法可能解析失败 | 解析失败即拒绝；维护可放行语法清单，随 GreptimeDB 版本回归 |
| Identity 按需复用 | 需自行维护用户/角色/绑定表与 Identity 抽象的衔接 | 只取 `UserManager` / `SignInManager` / `PasswordHasher`，不启用默认 schema；认证用例全部集成测试 |

#### 5.1.5 排期前的前置验证

1. **Npgsql 兼容性**：用 PostgreSQL 协议执行面板模板里的时序 SQL（含 `RANGE` / `ALIGN` / `FILL`）与 `SHOW` / `DESCRIBE`，并覆盖 Npgsql 默认的扩展查询（预处理语句 + 参数化）路径，确认结果集列名、时间戳精度与错误语义；同时验证 `SET statement_timeout` 是否被 GreptimeDB 识别（PG 协议的会话变量未必生效），不生效则改用服务端超时或查询取消。**必须同时确定备用路径**：若扩展查询不受支持，退回 HTTP `/v1/sql`，由服务端模板渲染 + AST 校验保证安全（放弃预处理语句），路径切换只改 `QueryGateway` 的驱动实现，不改上层契约。
2. **SqlParserCS 覆盖率**：对全部内置模板 SQL 跑一遍 AST 解析，确定不可解析语法与 fallback 规则。
3. **Identity + Argon2id**：登录、失败锁定、会话失效、管理员重置、Refresh 轮换全链路跑通。
4. **Collector 租户路由形态**：在锁定版本上验证"单端口 + `routing` connector 按 `tenant_id` 分发 + `default_pipelines` 兜底"可用，测出单实例 20 个租户 × 3 信号的 pipeline 数与内存基线，并确认 `tenant_id` 缺失时确实落到 quarantine 而不是静默丢弃。
5. **日志全文索引**：确认目标版本支持 `FULLTEXT INDEX` 与所选中文分词器，并测出 `MATCH ... AGAINST` 在 30 天数据量下的 P95——这是 4.1 那条约束能否成立的前提。

**排期门禁**：以下 spike 是排期前置条件，任何一项未通过即触发对应 Plan B，不得带着未知项进入详细设计。

| Gate | 通过标准 | 未通过 |
|---|---|---|
| G1 Npgsql | 模板 SQL 全部可执行，`statement_timeout` 生效 | 切 HTTP `/v1/sql` 驱动 |
| G2 SqlParserCS | 内置模板 100% 可解析 | 缩小模板语法集，或换解析器 |
| G3 Identity + Argon2id | 登录 / 锁定 / 轮换全链路通过 | 退回标准 PBKDF2 并评估风险 |
| G4 Collector 路由 | 单端口 routing + quarantine 可用 | 退回分片级多端口（端口矩阵成本上升） |
| G5 日志全文索引 | `MATCH ... AGAINST` 在 30 天数据下 P95 ≤ 1 s | 引入 Loki/Quickwit 只做日志检索 |
| G6 Perses 嵌入 | 自定义 Client 能接管插件查询 | Plan B：部署 Perses Server 只做代理（见 6.2） |

### 5.2 模块划分

```mermaid
flowchart TB
    subgraph CP["控制面进程（无状态，可多副本）"]
        direction TB
        M1["Identity & Tenancy<br/>账号 · 租户 · 角色"]
        M2["Metadata<br/>数据源 · 保留策略 · Flow 定义"]
        M3["Ingestion Config<br/>配置渲染 · 版本 · 灰度"]
        M4["Query Gateway<br/>SQL 校验 · 限流 · 审计"]
        M5["Scheduling<br/>Quartz 调度中心"]
        M6["Alerting<br/>规则 · 状态机 · 通知"]
        M7["Dashboard API<br/>CRUD · 版本 · Perses 校验"]
        M8["Trace View<br/>span 平铺 · 去重 · 截断"]
        M9["Audit<br/>操作与查询留痕"]
    end

    PG[("PostgreSQL")]
    GT[("GreptimeDB")]
    GW["Collector 网关"]

    M1 --> PG
    M2 --> PG
    M3 --> PG
    M3 -->|"渲染配置下发"| GW
    M4 --> GT
    M4 --> M9
    M5 --> PG
    M6 --> M4
    M6 --> M5
    M7 --> PG
    M8 --> M4
```

| 模块 | 职责 |
|---|---|
| Identity & Tenancy | 自建账号密码登录、租户/项目、用户/角色/权限 |
| Metadata | 数据源、保留策略、Flow 定义、表名映射 |
| Ingestion Config | 渲染 Collector 配置（routing 表 · pipeline · hints）、版本管理、灰度下发与回滚 |
| Query Gateway | 统一查询入口、SQL 校验与改写、限流、审计 |
| Scheduling | Quartz.NET 4.x 调度中心：Job/Trigger 注册、集群协调、misfire 策略、Dashboard |
| Alerting | 告警规则、评估 Job、状态机、通知 |
| Dashboard API | 仪表盘 CRUD、版本、模板、Perses JSON 校验 |
| Trace View | trace 详情接口、span 平铺数据契约、去重与截断策略 |
| Audit | 管理操作与查询行为留痕 |

**`BackgroundService` 与 Quartz 的边界**：凡是"按周期执行"的工作（告警评估、TTL/Flow 同步、Collector 配置校验、超时任务清理、调度与规则对账）一律注册为 Quartz Job，以获得持久化、集群互斥、misfire 处理与执行历史；`BackgroundService` 只保留不以时间驱动、需要全程在线的常驻工作（如配置变更监听、长连接维护）。新增定时逻辑时不再写 `Task.Delay` 循环。

### 5.3 租户与 RBAC

- 每个租户对应一个 database（`t_<short_id>`），库名在租户创建时分配、写入 `tenants.storage_db`，此后不再变更；租户改名不影响库名，也不产生数据搬迁。
- PostgreSQL 存组织、项目、用户、角色、权限；关键表可启用行级安全（RLS）作为纵深防御。
- **认证使用平台自建的账号密码体系，不接外部 IdP、不做单点登录**：复用 ASP.NET Core Identity 的 `UserManager` / `SignInManager` 与 `PasswordHasher`（Argon2id 实现），用户、角色与租户绑定表自建；登录签发 Bearer JWT（Access 15 分钟）+ 轮换式 Refresh Token（只存哈希、可吊销），并实现密码强度、失败锁定、会话失效与管理员重置。具体选型见 5.1。
- 用户与租户的归属关系存 PostgreSQL（`role_bindings`），令牌只携带 `user_id` 与 `session_id`；查询代理每次从数据库（带缓存与失效）解析可访问租户，**不从请求参数或前端状态取租户**，以便改权限后立即生效。
- 平台管理员可跨租户查看，但必须显式切换租户并留审计记录。
- 后续若需要接入统一身份，在认证层增加 OIDC 提供方与账号密码并存，RBAC 与租户模型不变。

**已知限制**：GreptimeDB 的静态用户 provider 只提供全局 `rw/ro/wo`，没有库级、行级或表级授权。因此租户隔离的执行点是 **Collector 按 `tenant_id` 选库 + 查询代理固定 `db`**，存储层不提供任何访问控制。三级账号（`ro`/`rw`/`wo`）只能限制"能做什么"，不能限制"能访问哪个库"。

**读写两侧强度不对等，这是本期最需要被知晓的约束**：读侧有"令牌解析租户 + AST 白名单 + 固定 `db`"三重约束，写侧的租户身份完全由请求属性自报，没有等价的身份鉴别手段（原因与备选加固路径见 3.3.1）。对外沟通时不要把写入侧描述成"强隔离"。

**租户开通与库内 schema 变更走对账循环，不走一次性脚本**。每个租户库的初始化（建库、建 `logs` 与 traces 表及索引、建三级账号、写 routing 表项、登记表名白名单）是一组"期望状态"，由控制面写入 PostgreSQL，`ReconcileJob` 逐库比对实际 schema 与期望状态并修复；新增列、加索引、改 TTL 都通过版本化的 DDL 清单分批执行（每批 N 个库、可暂停、可回滚），并记录进度与失败库清单。**没有这层机制，第一次加索引就要手工遍历 100 个库，而且无法保证执行一致。**

**租户停用与删除要分开**。停用 = 从 routing 表移除该租户 + 查询代理拒绝该租户 + 确认配置已下发到所有分片（旧采集端仍会声称该租户，直到配置生效）；删除 = 先归档对象存储快照，再 `DROP DATABASE`，并在 `audit_logs` 记录删除工单号与执行人。`DROP DATABASE` 不可回滚，必须二次审批，**且只能由独立的 DDL 账号执行**（不与查询代理共用）。

### 5.4 隔离边界

```mermaid
flowchart LR
    W["写入<br/>应用 / Vector"] --> L1["Collector：routing 按 tenant_id 选库<br/>缺失或未登记进 quarantine"]
    L1 --> DB[("GreptimeDB 集群<br/>t_a / t_b / … 物理隔离")]

    R["读取<br/>SPA / Perses"] --> L2["令牌 → 租户 → 库"]
    L2 --> L3["AST 校验<br/>固定 db · 表白名单 · 拒多语句"]
    L3 -->|"日志/链路/指标：单租户库"| DB

    ADM["平台管理员"] --> M1["指标：并发查 ≤3 个租户库"]
    ADM --> M2["日志/链路：必须指定租户"]
    M1 --> DB
    M2 --> DB
```

| 对象 | 隔离层级 | 强制点 | 残余风险 |
|---|---|---|---|
| 日志 / 链路 | 物理（库级） | routing 表渲染的 `x-greptime-db-name` + 代理固定 `db` | 绕过代理直连、管理员误选租户、**伪造 `tenant_id`**（见 3.3.1） |
| 租户指标 | 物理（库级） | 同上 | 同上 |
| 指标对比 | 逻辑（BFF 合并） | 最多 3 个租户库并发查询，结果在服务端合并 | 合并口径不一致、比较范围有限 |
| 管理接口 | — | 日志/链路必须显式指定租户 + 审计 | 未带租户的请求被放行 |

日志与链路的跨租户查询**在设计上不支持**：SQL 只能命中单个租户库，代理不提供"全部库"参数，也不做多库 fan-out。管理员要看某租户的日志或链路，必须先显式切换租户。

指标是唯一允许跨租户的对象，但上限是 3 个租户：控制面并发查询后合并序列，不扫描 100 个业务库，也不复制数据；超过 3 个租户的请求直接拒绝。

**存储层不提供库级访问控制**：三个账号只是能力分级（`ro`/`rw`/`wo`），不构成租户边界；隔离由"routing 表渲染库名 + 代理固定 `db`"保证，网络策略必须禁止其他工作负载直连 `4000`/`4003`。

写入侧的隔离强度弱于读取侧：代理可以拒绝跨库 SQL，但 Collector 无法拒绝一个声明了别人租户的请求。这条缺口只能靠网络策略（3.3.1 的加固路径 1）收窄范围，不能消除。

### 5.5 Collector 配置生成与灰度下发

```mermaid
flowchart TD
    S1["读取租户清单与分片<br/>库名 · pipeline · ttl · 配额"] --> S2["按分片渲染配置<br/>routing 表 + 租户 × 3 组 exporter"]
    S2 --> S3["静态校验 otelcol validate"]
    S3 -->|"失败"| S9["拒绝入库 + 告警"]
    S3 -->|"通过"| S4["写入 collector_configs 版本表"]
    S4 --> S5["灰度 1 个分片"]
    S5 --> S6{"观察 receiver_refused<br/>queue_size · 写入延迟"}
    S6 -->|"异常"| S7["按版本回滚，禁止手工改线上配置"]
    S6 -->|"正常"| S8["推进其余分片"]
    S8 --> S10["记录审计与版本状态"]
```

新增或删除租户会改变所属分片的配置：需要重新渲染该分片的 routing 表与 exporter 组并滚动重启。配置不跨分片扩散，单实例规模由每片租户数控制。**渲染必须是一个原子动作**——routing 表项、hints、pipeline 版本、label 白名单取自同一份快照，避免出现"表项已加但 hints 还是旧值"这类漂移（见 4.2）。

下发方式分两阶段：

- **P1**：渲染配置文件，挂载或写入配置中心，滚动重启副本；
- **P1.5 起**：评估 OpAMP 或 Collector 的 HTTP config provider 热加载。**提前的理由不只是"减少重启"**：滚动重启会丢 `tail_sampling` 的 `decision_wait` 缓冲与 exporter 在途队列，租户频繁上下线时这会造成可观测的数据缺口。100 个租户的规模下，热加载应在第一个租户批量变更之前就绪。

### 5.6 查询代理

前端与 Perses 面板**不直连 GreptimeDB**，统一走 `/api/query`。

```mermaid
sequenceDiagram
    autonumber
    participant UI as React SPA / Perses 面板
    participant BFF as 控制面查询代理
    participant PG as PostgreSQL
    participant GT as GreptimeDB

    UI->>BFF: POST /api/query（templateId · 变量 · 时间范围）
    BFF->>BFF: 校验令牌，取 user_id / session_id
    BFF->>PG: 解析可访问租户（带缓存与失效）
    PG-->>BFF: tenant_id 与可访问范围
    BFF->>BFF: SQL 类型白名单 + 表引用校验
    alt 校验通过
        BFF->>GT: Npgsql 执行 SQL（ro 账号；Database=租户库；对比时并发 ≤3 库）
        GT-->>BFF: 结果集
        BFF-->>UI: 列式结果 + 截断标记
    else 校验失败
        BFF-->>UI: 200 + 业务码（拒绝原因，写审计）
    end
```

必须实现的约束：

- **只允许 `SELECT` / `SHOW` / `DESCRIBE`**，拒绝 DDL、DML 与多语句；连接使用 `ro` 账号，作为 SQL 校验失效时的最后一道闸门。
- **租户侧只接受"模板 ID + 变量"，不接受 SQL 文本**：`POST /api/query` 的请求体是 `{templateId, tenant, variables, timeRange}`，SQL 由服务端按模板渲染并把变量绑定为 `$1/$2`；**对 Perses 面板，模板 ID 即 `dashboardVersion + panelId`，面板里的 SQL 取自服务端存储的仪表盘定义，不由客户端上传**。自由 SQL 走独立的 `/api/admin/query/sql`，仅平台管理员可用且仍需过 AST 白名单。**接口签名必须与这条一致**——如果租户能提交 `sql` 字段，前面的参数化设计会被整体绕过。这样 SqlParserCS 只需覆盖模板里的固定语法子集，`RANGE`/`ALIGN`/`FILL` 的解析风险被压到最小。
- **指标表白名单要能随自动建表更新**：指标表由写入自动创建，静态白名单会把新指标挡在门外。做法是"按租户维护已登记表名的快照 + 定期刷新任务"，或允许 `metrics_*` 前缀的模式匹配（前缀固定、后缀只允许 `[a-z0-9_]`），绝不允许租户自定义表名。
- **日志查询强制形态**：必须带时间范围，且至少一个 tag 过滤（`service_name` / `severity` / `trace_id`），否则直接返回业务码拒绝；全文检索走 `MATCH ... AGAINST`，`LIKE '%...%'` 在 AST 层直接拒。
- **用 SQL 解析器检查表引用**：只允许访问当前租户库内登记过的表；拒绝带库前缀的跨库引用、系统表和 `information_schema`。
- **库由服务端固定**：SQL 走 Npgsql 的 PostgreSQL 协议，由代理为当前租户库选取对应 `NpgsqlDataSource`（连接串 `Database=t_<id>`）；SQL 里不得出现 `db.table` 写法，出现即拒绝，避免"看似查本租户、实际查别人"。执行前统一 `SET statement_timeout`。
- **管理员必须显式指定租户**：指标对比走 `/api/admin/query`，接受 1–3 个租户，控制面并发查询后合并，超过 3 个直接拒绝；**日志与链路必须指定单个租户**，未指定返回业务码拒绝（HTTP 200），不做多库 fan-out。全程强制审计。
- **强制行数与执行时间上限**，超限返回截断标记而不是拖垮数据库。
- **PromQL 走 `/v1/prometheus`（HTTP）**：PostgreSQL 协议没有 PromQL 等价入口；租户查询固定在自库，管理员指标对比按租户并发执行，仅用于告警与兼容场景。
- **Jaeger API 代理**必须带租户，注入该租户库；它无租户概念、带上库就等于只看该租户，未带租户直接拒绝，且仅限平台管理员与内网。
- **trace 详情接口** `/api/traces/{trace_id}` 必须能解析出唯一租户，固定到该租户库；不接受库名参数，返回平铺 span 与截断标记。
- 按租户与用户限流，记录慢查询与拒绝原因。

```mermaid
flowchart TD
    Q["POST /api/query"] --> T["校验令牌 → 解析身份"]
    T --> TEN["解析可访问租户（服务端）"]
    TEN --> P{"语句类型?"}
    P -->|"SELECT / SHOW / DESCRIBE"| AST["SQL 解析器检查引用表"]
    P -->|"DDL / DML / 多语句"| REJ["业务码拒绝 + 审计"]
    AST --> REF{"引用未登记表<br/>或系统表?"}
    REF -->|"是"| REJ
    REF -->|"否"| LIM["绑定租户库 DataSource<br/>行数上限 · statement_timeout"]
    LIM --> RUN["执行查询"]
    RUN -->|"正常"| OUT["列式结果 + 截断标记"]
    RUN -->|"超时 / 超限"| TRUNC["返回截断标记与提示"]
```

查询代理同时是**唯一的数据出口**：数据库凭证不进浏览器，租户边界不依赖前端自觉。

### 5.7 告警引擎

告警规则存 PostgreSQL，包含类型（metric/sql）、表达式、评估周期、`for` 持续时间、严重级别、标签、通知渠道与启用状态。每条规则归属一个租户（或 `t_platform`），评估时固定查询该租户库。**评估按 `(租户, 周期)` 分批执行**：同组规则合并成一条多表达式查询，规则数与查询数解耦（见 5.8）。平台级规则只能基于平台自监控指标，不做跨租户全局规则。

```mermaid
stateDiagram-v2
    state "未触发 Inactive" as Inactive
    state "待定 Pending" as Pending
    state "触发 Firing" as Firing
    state "已恢复 Resolved" as Resolved

    [*] --> Inactive
    Inactive --> Pending : 条件首次成立
    Pending --> Inactive : 条件消失，未满 for
    Pending --> Firing : 持续满足 for 时长
    Firing --> Resolved : 条件恢复
    Firing --> Firing : 标签集变化，生成新指纹
    Resolved --> Inactive : 静默期结束

    note right of Pending
        for 窗口内的抖动不产生通知
    end note
```

| 设计点 | 做法 |
|---|---|
| 调度器 | Quartz.NET 4.x：`AddQuartz()` + `AddQuartzHostedService()`；**按 `(tenant, period)` 合并成一个 Job + 一个 CronTrigger**，Job 内批量评估该组全部规则，不自研最小堆 |
| 批量评估 | 同租户同周期的规则拼成一条多 CTE / `UNION ALL` 的 SQL，一次取回全部规则的评估值；规则数与查询数解耦，避免 2000 条规则 = 2000 次独立查询打 frontend |
| 规则配额 | 每租户默认 200 条，超配额需审批；配额与"单周期评估耗时"一并纳入 4.5 的扩容判据 |
| 触发时间 | 批次周期渲染为 cron，`StartAt` 叠加 0–60s 随机偏移作为抖动，避免同一秒集中打库 |
| 隔离 | `[DisallowConcurrentExecution]` 保证同批次不并发；Job 内用 `CancellationToken` + 单规则超时；单规则异常只影响自己，不拖垮同批其他规则 |
| 批次失败 | 批量 SQL 整体失败（语法、frontend 抖动、超时）时，本批全部规则**保持上一状态、不计入 `for` 连续满足、本轮不写状态机**，只记"批量降级数"并告警；下一轮恢复后重新判定，避免整批失败被误判为"条件消失"而错误恢复 |
| 状态机 | `inactive → pending → firing → resolved`；`for` 期间持续满足才触发 |
| 无数据 | 明确策略：`NoData` 可配置为保持、触发或忽略，不能默认当作正常 |
| 去重 | 以规则 + 标签集为指纹，状态变化才发送通知 |
| 多副本 | Quartz 集群模式（AdoJobStore + `ClusteringOptions`：同一 `InstanceName`、不同 `InstanceId`），由调度器保证同一触发只有一个节点执行，替代 advisory lock |
| 并发上限 | Quartz 4.x 的执行组（execution group）给"告警评估组"设上限，防止大范围抖动占满调度线程池 |
| 通知 | 适配器模式：飞书、钉钉、企业微信、邮件、Webhook（复用现有通知网关）；不做短信，保留扩展点；失败重试与死信（重试本身也走 Quartz Job）；分组、抑制与渠道限流见 5.7.1 |
| 下推 | 高频规则改查 Flow 聚合表；再高频则迁移到 GreptimeDB Trigger |

#### 5.7.1 通知治理

只有"指纹去重"不够：一次数据库抖动会让 50 条规则同时 firing，飞书群收到 50 条消息，webhook 还会因为 QPS 限流丢掉一部分——**丢掉的往往正是最先恢复的那条**。

| 机制 | 做法 |
|---|---|
| 分组聚合 | 按 `tenant + service + 告警名前缀` 归并，一个评估周期内的多条 firing 合并成一条摘要（含条数与前 5 条明细） |
| 抑制 | 维护窗口与静默规则：按标签匹配、带起止时间与创建人，静默期内状态照常流转、只是不发通知 |
| 渠道限流 | 每个渠道一个令牌桶（飞书/钉钉/企微按官方 QPS 的 50% 配置），超限进重试队列而不是丢弃 |
| 分级路由 | `critical` 直发值班群，`warning` 聚合后每 5 分钟发一次摘要，`info` 只进控制台 |
| 死信 | 重试 3 次仍失败写 `notification_dead_letter`，由 `ReconcileJob` 每日汇总一次，不静默丢 |

通知发送本身也走 Quartz Job（重试、死信扫描），与评估 Job 共用执行组限流，避免集中重试把渠道打到限流。

### 5.8 Quartz 落地与 Dashboard

```mermaid
flowchart TB
    subgraph CP["控制面副本 A / B / C（同一 InstanceName）"]
        Q["Quartz Scheduler<br/>集群模式"]
    end

    Q --> JS[("PostgreSQL · quartz schema<br/>JobStore · Trigger · 执行记录")]
    Q --> J1["AlertEvalJob<br/>每租户 × 每周期一个 Job<br/>批量评估该组规则"]
    Q --> J2["RetentionSyncJob<br/>TTL 同步"]
    Q --> J3["ReconcileJob<br/>规则与调度对账 · TTL 三方比对"]

    J1 --> EV["评估：SQL / PromQL 查 GreptimeDB"]
    EV --> ST["状态机写入 alert_instances"]
    ST --> NS["通知适配器<br/>飞书 · 钉钉 · 企微 · 邮件 · Webhook"]

    DASH["Quartz Dashboard /quartz<br/>仅管理员，建议只读"] --> Q
```

**落地要点**

- **存储**：Quartz 表建在平台 PostgreSQL 的独立 schema（`quartz`），用官方 PostgreSQL DDL 纳入迁移脚本；与业务元数据同库不同 schema，备份与恢复一起做。
- **序列化**：4.x 已移除 `BinaryFormatter`，`JobDataMap` 走 System.Text.Json。只放 `rule_id`、`tenant_id` 等标量，Job 执行时回查 PostgreSQL 取完整规则，不要把规则对象或委托塞进调度库。
- **集群**：所有副本共用同一 `InstanceName`，`InstanceId` 自动生成；开 `ClusteringOptions` 后 Dashboard 的集群页、执行视图与触发计数覆盖整个集群。节点时钟必须 NTP 同步，否则 misfire 判定会漂移。
- **Misfire**：告警评估用 `WithMisfireHandlingInstructionDoNothing`，宁可跳过也不补跑堆积的评估；对账、清理类任务可用 `...InstructionFireAndProceed` 合并为一次。重启后不补跑历史时间窗，避免雪崩。
- **批量 SQL 的构造**：Job 读取该 `(tenant, period)` 下启用的规则，把每条规则包成 `SELECT <rule_id> AS id, <value> FROM ...` 再 `UNION ALL`，一次执行、按 `id` 回填到状态机。单次查询设 `statement_timeout`（如 3 s），超时的规则单独降级为独立执行，并计入"评估降级数"。批量结果要与单条执行结果做一致性对拍（灰度期每日抽样 1%），确认 `UNION ALL` 改写没有改变语义。
- **规则变更**：规则启用/停用/改周期通过 `RescheduleJob` / `DeleteJob` 增量下发，调度库只存调度状态，规则定义仍以 PostgreSQL 为准，二者由对账 Job 定期校验。
- **版本**：4.x 只提供 `net10.0` 目标，ASP.NET Core 10 宿主可直接引用；`Quartz.Dashboard` 与 Quartz 主包保持同一 4.x 版本，升级前跑一遍 Dashboard 回归。

**Quartz Dashboard** 是随 `Quartz.AspNetCore` 引入的 Blazor 组件，运行在控制面进程内，默认路径 `/quartz`，提供任务、触发器、执行历史、当前执行、集群节点、Timeline 与实时日志等页面，并支持暂停、立即触发、就地改 cron、补跑。对"某条规则为什么没触发 / 是否 misfire / 卡在哪个节点"这类排障很直接。

| 约束 | 做法 |
|---|---|
| 鉴权 | Dashboard 无自带认证，且支持按类型名新增 Job（`Type.GetType` 解析），匿名暴露等于远程代码执行。必须 `MapQuartzDashboard().RequireAuthorization()` 绑定平台管理员策略，反向代理层再加内网来源限制 |
| 写操作 | 生产环境建议 `ReadOnly = true`，配合 `IsJobTypeAllowed` 白名单只放行平台预注册的 Job 类型；确需在线调整时走审批 + 审计 |
| 静态资源 | 必须启用 `MapStaticAssets()`，否则 `_content/Quartz.Dashboard/` 下的样式与脚本 404，页面不可用 |
| 可见范围 | 只对运维与平台管理员暴露，不进入租户路由与前端导航；租户侧告警状态仍由控制面自己的 `/alerts` API 呈现 |
| 执行历史 | 默认内存存储、按进程保存，多副本下各节点只看到自己的历史；需要跨节点历史时给 Dashboard 配持久化 store，否则以集群页 + 平台自监控指标为准 |

若后续把调度拆成独立进程，4.8 起 Dashboard 也可用 `quartz-dashboard` 工具或 `ghcr.io/quartznet/quartz-dashboard` 镜像独立部署；当前阶段不必拆分。

Perses 不提供原生告警（官方仅把内置 Alert View 列为待评估），因此不能把告警评估寄托在可视化层。

### 5.9 元数据模型

```mermaid
erDiagram
    TENANTS ||--o{ PROJECTS : contains
    TENANTS ||--o{ DATA_SOURCES : owns
    TENANTS ||--o{ RETENTION_POLICIES : applies
    TENANTS ||--o{ ALERT_RULES : defines
    USERS ||--o{ ROLE_BINDINGS : holds
    ROLES ||--o{ ROLE_BINDINGS : grants
    PROJECTS ||--o{ DASHBOARDS : groups
    DASHBOARDS ||--o{ DASHBOARD_VERSIONS : versions
    DATA_SOURCES ||--o{ FLOW_DEFINITIONS : feeds
    ALERT_RULES ||--o{ ALERT_INSTANCES : produces
    NOTIFICATION_CHANNELS ||--o{ ALERT_RULES : routes
    TENANTS ||--o{ COLLECTOR_CONFIGS : shards
```

| 实体 | 关键字段 |
|---|---|
| `tenants` / `projects` | 租户、项目、状态、`storage_db`（`t_<short_id>`）、`trace_sample_ratio` |
| `users` / `roles` / `role_bindings` | RBAC |
| `data_sources` | 逻辑数据源 → 租户库 / 表名 / pipeline / 指标单位声明 / **label 白名单与 `series_budget`** |
| `collector_configs` | 版本、配置内容、校验和、状态、适用副本范围 |
| `dashboards` / `dashboard_versions` | Perses Dashboard JSON（JSONB）、版本、发布状态 |
| `alert_rules` / `alert_instances` | 规则定义与告警实例 |
| `notification_channels` | 通知渠道与凭据引用 |
| `retention_policies` | 按租户库的 TTL 声明 |
| `flow_definitions` | Flow SQL 与依赖关系 |
| `audit_logs` | 管理操作与查询审计；按月 range 分区，保留 12 个月 |
| `notification_silences` | 静默规则（标签匹配 + 起止时间 + 创建人） |

**`audit_logs` 会成为增长最快的表**：每次查询都落一行，100 租户 × 高频面板很容易到千万级/月。必须按月分区 + 归档，且归档表不参与联表查询，否则审计查询本身会拖慢控制面。

**写入路径必须异步批量**：逐条同步 `INSERT` 会在高峰先打满 PostgreSQL（面板刷新是持续写入）。用进程内 `Channel` 缓冲 + 批量 `COPY`/`UNNEST` 落库，按固定间隔或条数刷盘；进程崩溃时允许丢失极小窗口（如 1 s）的审计行，用请求日志补齐。审计写入失败不得阻塞查询主路径，只计数并告警。

**元数据与存储引擎之间只有三个同步点**：数据源注册时登记表名、pipeline、指标单位与 series 预算；Collector 配置变更时下发新版本（含 routing 表、hints）；TTL 变更时"`ALTER TABLE` + 重渲染 hints"一次完成（见 4.2）。除此之外，控制面不感知 GreptimeDB 的节点、副本与压缩状态——扩缩容完全由 Operator 与 CR 负责。

调度状态是第四类数据，但**不进入业务模型**：`QRTZ_*` 表归 Quartz 所有，控制面不直接读写；`alert_rules` 只额外保存 `scheduler_trigger_key`，用于把规则映射到 Trigger，规则内容仍以 PostgreSQL 业务表为唯一事实来源。

### 5.10 API 边界

- REST/JSON，路径版本化（`/api/v1`），提供 OpenAPI 文档与 Scalar 调试页（仅内网与管理员）。
- 统一响应信封：`HTTP 200 + {code,msg,data}`，业务码按域分段、只增不改；客户端只判 `code`，`msg` 仅供展示。认证失败、越权、参数错误、限流、404/405 同样以 200 + 业务码返回，探针与文档端点除外。
- 资源组：`/tenants`、`/datasources`、`/collector-configs`、`/dashboards`、`/alerts`、`/traces`、`/query`、`/admin/query/sql`、`/auth`。
- 日志与链路查询必须解析出唯一租户：管理员显式传参并审计，普通用户由令牌固定；缺失或越权返回 200 + 业务码。指标在管理员角色下最多对比 3 个租户。
- 仪表盘更新使用 ETag/版本号做乐观并发；创建接口支持幂等键。
- 长任务（配置灰度、Flow 部署）返回任务 ID，由前端轮询状态。

---

## 6. 可视化层

### 6.1 选型对比

| 维度 | Perses | 自研 |
|---|---|---|
| 许可 | Apache-2.0 | 自主 |
| 仪表盘形态 | Dashboard-as-Code，规范开源 | 完全自定义 |
| GreptimeDB 支持 | **官方 GreptimeDB 插件**：SQL 时序、日志、链路 + Trace Table/Gantt | 需自行实现 |
| 嵌入能力 | 提供 React 组件包，可只嵌面板或整块仪表盘 | 原生 |
| 告警 | **无原生告警** | 需自研 |
| 多租户 | Project + RBAC + OIDC | 自研 |

选择 Perses 的理由是它与 GreptimeDB 的契合度：一个插件同时覆盖三类信号的 SQL 查询与链路可视化，仪表盘又是可版本化的 JSON/YAML，便于控制面做模板与 GitOps。代价是 Perses 仍处于 CNCF Sandbox，版本演进快，且没有告警。

### 6.2 集成架构

```mermaid
flowchart LR
    SPA["React SPA"] --> ROUTER["自研路由 / 租户上下文"]
    ROUTER --> PD["@perses-dev/dashboards"]
    ROUTER --> SELF["自研页面<br/>Trace 瀑布图 · 告警 · 租户管理"]
    PD --> PANEL["Panel + GreptimeDB 插件"]
    PANEL --> CLIENT["自定义 Datasource Client"]
    CLIENT --> BFF["/api/query"]
    SELF --> BFF
    BFF --> GT[("GreptimeDB")]
    CLIENT -.->|"禁止直连"| GT
```

前端是独立的 React SPA（TypeScript），按需引入 Perses 的 npm 包：

- `@perses-dev/dashboards`：整块仪表盘视图；
- `@perses-dev/components`：面板布局与渲染所需的基础组件；
- `@perses-dev/plugin-system`：插件注册与运行时；
- `@perses-dev/core`：Dashboard、Datasource 等数据模型与类型；
- 官方 GreptimeDB 插件（来自 `perses/plugins` 仓库）：数据源、时序查询、日志查询、链路查询。

工程约束：

- **锁定版本**：Perses 应用与 npm 包按 0.55.x 系列锁定，React 版本跟随该系列要求；升级前跑面板回归。当前 npm 主线为 `0.55.1`。
- **技术栈**：全新 SPA，React 18 + MUI，TypeScript；不继承既有前端工程，路由、主题与 i18n 都在壳层自建，并与 Perses 0.55.x 的 React 要求对齐。
- **插件注册**：GreptimeDB 插件的查询与面板需要在前端插件注册表中显式加载，不能依赖 Perses Server 的运行时插件发现。
- **数据源适配层**：Perses 面板默认通过数据源代理取数；嵌入模式下要实现一个符合其数据源接口的 Client，把请求转到控制面 `/api/query`，并且**不把 `directUrl` 指向 GreptimeDB**。
- **按需加载**：仪表盘路由单独分包，避免把整个 Perses 运行时塞进首屏。
- **主题与文案**：Perses 组件可跟随自研主题；中文文案需在壳层补齐，不能假设组件库已完整本地化。

**必须做前置验证（spike）**：在真实版本上确认 GreptimeDB 插件的查询链路能被自定义 Client 接管。三条路线按优先级排：

1. **自定义 Client**（首选）：实现插件的数据源接口，把请求转到 `/api/query`，不配置 `directUrl`。
2. **fork GreptimeDB 插件**：在插件的数据源层注入租户与代理地址。代价是维护一个 fork，收益是上游接口变更不会直接打断我们，升级时可选择性合并。**如果 spike 发现插件把代理地址硬编码在插件内部，这条路比 Plan B 更可控。**
3. **Plan B：部署 Perses Server** 只承担数据源代理与仪表盘 API，前端仍嵌组件而不使用其 UI 壳层；注意其元数据库不支持 PostgreSQL（见 6.7）。

无论选哪条，都要写"插件升级回归契约"：升级前必须回归的面板清单与判定标准。这一验证要在排期前完成，不能留到联调阶段。

### 6.3 面板与查询契约

| 信号 | Perses 面板 | 查询插件 | 说明 |
|---|---|---|---|
| 指标 | Time Series Panel | `GreptimeDBTimeSeriesQuery` | SQL + `RANGE`/`ALIGN`/`FILL`；时间宏 `${__from}`、`${__to}` |
| 日志 | Table 面板（按需引入社区日志面板） | `GreptimeDBLogQuery` | SQL 表格，表名固定 `logs`；库由代理解析为当前租户，查询上下文必须已确定租户，可按 `trace_id` 过滤并跳转链路 |
| 链路 | Trace Table、Tracing Gantt Chart | `GreptimeDBTraceQuery` | 列表与甘特图作为面板；点击进入自研瀑布图详情页，Jaeger 仅作降级备份 |

一个关键结论：**GreptimeDB 的 Perses 插件只接受 SQL，不提供 PromQL 查询接口**。因此仪表盘层的统一契约是 SQL，PromQL 只保留在告警与兼容接口上。控制面的仪表盘模板、变量与示例都必须按 SQL 编写。

仪表盘变量建议：

- `tenant`：平台管理员切换租户时使用，普通租户固定为自己的租户；
- `service`、`span_kind`、`severity`：从 SQL 查询或静态列表填充；
- `interval`：控制聚合粒度，避免面板写死步长。

**变量必须参数化，不能拼接**。Perses 的变量替换默认是文本替换，若直接把变量值拼进 SQL，`service = '${service}'` 就是一个注入点——只要它能改写语句，就能绕过 5.6 的全部校验。前端 Client 送到 `/api/query` 的是 `templateId + 变量值列表`，**不是渲染后的 SQL**，由后端绑定为 `$1/$2`；`interval` 这类结构性变量只接受白名单枚举（`1m/5m/1h`），不接受任意字符串。

### 6.4 多租户数据访问

```mermaid
flowchart LR
    U["租户用户登录"] --> TK["短期令牌 + 刷新令牌"]
    TK --> BFF["查询代理<br/>解析租户 → 库"]
    ADM["平台管理员<br/>显式切换租户"] --> BFF
    ADM -.->|"写审计"| AUD["audit_logs"]
    BFF -->|"日志/链路/指标：固定 db=租户库"| GT[("GreptimeDB 集群")]
    BFF -.->|"指标对比：并发查 ≤3 个租户库后合并"| GT
    BFF --> OUT["列式结果 + 截断标记"]
```

- 仪表盘里的数据源统一指向"平台 GreptimeDB（经查询代理）"，不出现具体 schema。
- 查询代理根据登录令牌确定租户与库：日志/链路/指标固定到 `t_<id>`；管理员指标对比并发查 1–3 个租户库后在服务端合并。仪表盘 SQL 只写表名，不得出现库前缀。
- 日志与链路查询必须能确定唯一租户：普通用户由令牌固定，管理员必须在请求里显式选择；缺失即返回业务码拒绝（HTTP 200），不回落为任意库。
- 平台管理员在界面切换租户时，前端只传"目标租户"，由后端校验管理员权限并写审计；不能通过改 URL 参数越权。
- 浏览器不持有数据库凭证；Perses 数据源的 `directUrl` 留空，只配置代理。

### 6.5 Dashboard as Code 与生命周期

```mermaid
stateDiagram-v2
    state "草稿 Draft" as Draft
    state "已发布 Published" as Published
    state "已回滚 RolledBack" as RolledBack
    state "已归档 Archived" as Archived

    [*] --> Draft : 新建 / 导入 / 克隆
    Draft --> Published : 校验通过并发布
    Published --> Draft : 克隆为新草稿
    Published --> RolledBack : 回滚到历史版本
    RolledBack --> Published : 再次发布
    Published --> Archived : 归档
    Archived --> [*]
```

- 仪表盘以 Perses Dashboard JSON/YAML 为唯一格式，`apiVersion: perses.dev/v1alpha1`，`kind: Dashboard`；`metadata.project` 映射到平台项目/租户。
- PostgreSQL 存**规范版本**（JSONB），Git 仓库存**可评审版本**；两者通过 CI 校验与发布流程对齐。
- 校验使用 Perses 的 schema/CUE 或 Go SDK，在 CI 中完成，不把非法 JSON 写进数据库。
- 因为不部署 Perses Server，`percli apply` 不能直接使用；由控制面提供等价的导入/导出 API 与 CLI 包装。若采用 Plan B（部署 Perses Server），则可以直接复用 `percli` 与 provisioning 目录。
- 模板通过 Go/CUE SDK 生成，产出仍是标准 Dashboard JSON。

| 阶段 | 行为 |
|---|---|
| 草稿 | 租户管理员在 SPA 内编辑，或通过 API/CLI 导入，保存为草稿版本 |
| 发布 | 校验通过后生成不可变版本，记录发布人与时间 |
| 克隆 | 从模板或已有仪表盘复制，变量与数据源自动重写 |
| 归档 | 保留历史版本，默认列表不可见 |
| 回滚 | 按版本回滚，前端无感 |

内置模板至少覆盖：租户总览、服务 RED 指标、JVM/.NET 运行时、消息队列、数据库与缓存、Collector 自监控、告警状态看板。

### 6.6 Trace 视图

单条 trace 的排障主视图由自研瀑布图承担；Perses 只负责列表与趋势；Jaeger 不再是常规入口，只在自研视图不可用或需要全库按标签检索时降级使用。

| 入口 | 定位 | 能力边界 |
|---|---|---|
| Perses Trace Table | 列表与趋势入口 | 按服务/耗时筛选，点击行进入自研详情页 |
| 自研 Trace 瀑布图 | **默认主视图** | 树形 span、时间轴缩放、属性/事件、错误高亮、深链 |
| Jaeger UI | 降级备份 | 自研视图故障或全库标签检索时使用；只读、无租户概念，仅内网、平台管理员 |

#### 6.6.1 接口与数据契约

- `GET /api/traces/{trace_id}` 由查询代理承接：从令牌解析租户 → 固定 `db` → 查询 traces 表，返回**平铺 span 列表 + trace 摘要**，不在服务端构树。
- 返回 `span_id`、`parent_span_id`、`span_name`、`service_name`、`span_kind`、`timestamp`、`duration`、`status_code`/`status_message`、`span_attributes`、`span_events`、`span_links` 与 resource 属性；JSON 列原样透传，前端按需展开。
- 服务端职责：按 `span_id` 去重（写入语义是至少一次）、标记孤儿 span、条数上限（默认 2000）与响应字节上限、执行超时与截断标记、访问审计。
- 不接受 `db` / `tenant` 请求参数；管理员跨租户必须显式切换并留审计。
- 深链：`/traces/{trace_id}?span={span_id}`，日志面板的 trace 链接直接落到该路由并高亮目标 span。

#### 6.6.2 渲染流程

```mermaid
flowchart TD
    A["GET /api/traces/{trace_id}"] --> B["解析租户 → 固定 db"]
    B --> C["查询 span 并按 span_id 去重"]
    C --> D["施加条数 / 字节 / 超时上限"]
    D --> E["返回平铺 span + 摘要 + 截断标记"]
    E --> F["前端按 parent_span_id 建树"]
    F --> G{"父 span 在结果集内?"}
    G -->|"是"| H["正常层级"]
    G -->|"否"| I["挂到孤儿分组并标灰"]
    H --> J["虚拟滚动渲染"]
    I --> J
    J --> K{"超过渲染上限?"}
    K -->|"否"| M["完整瀑布图"]
    K -->|"是"| L["只渲染根路径 + 最长 N 条<br/>提示截断 + Jaeger 降级入口"]
    M --> N["选中 span 时才解析属性 JSON"]
    L --> N
```

#### 6.6.3 前端实现要点

- 组件拆为 `TraceWaterfall`（时间轴 + 树表）与 `SpanDetail`（属性/事件/链接面板），用 MUI + 自研，**不复用 Perses 的 Gantt 面板**——它是面板级渲染，承载不了详情页的缩放与选中交互。
- 构树在客户端完成：按 `parent_span_id` 建树，父 span 不在结果集的挂到"孤儿"分组并标灰，避免整页失败。
- 时间轴以最小 `timestamp` 为 0、按 trace 总时长归一；滚轮缩放、拖拽平移，刻度随缩放切换单位。
- 行渲染用固定行高 + 虚拟滚动，只渲染可视区；展开/折叠与过滤不重建整棵树。
- 属性 JSON 懒解析：列表只渲染名称、时长与状态，`span_attributes` / `span_events` 在选中 span 时才 `JSON.parse`，避免 2000 条 span 全量解析卡住主线程。
- `timestamp_end` 缺失时按 `timestamp + duration` 计算；时钟不同步导致的负偏移裁剪到 0，并标记"时钟偏移"。
- 错误 span 红色高亮，`span_kind` 用图标区分，同一服务配色稳定；点击 span 打开详情面板，可复制 trace/span id、按 `trace_id` 跳到日志列表。
- 超大 trace 只渲染根路径与前 N 个最长 span，顶部提示已截断，并提供"在内部 Jaeger 查看完整数据"的降级入口。

#### 6.6.4 验收与降级

| 项 | 标准 |
|---|---|
| 层级 | 父子关系正确，孤儿 span 可见且可区分 |
| 性能 | 2000 span 首屏 ≤1 s，缩放拖动无明显掉帧 |
| 跳转 | 日志 → trace → 日志双向可达，深链可分享 |
| 截断 | 超大 trace 有明确提示，不白屏不挂死 |
| 降级 | 接口失败时展示错误原因与"在内部 Jaeger 打开"入口（仅管理员可见） |

Jaeger 保持内部只读：挂在控制面反向代理下，仅平台管理员角色、仅内网域名，默认缩容到 0 或按需开启，不进入租户门户导航。它不承担日常排障主路径，也不作为可视化里程碑的验收依赖。

**Jaeger UI 与自研瀑布图共用同一个 GreptimeDB**：它读的是 GreptimeDB 的 Jaeger 兼容 API，GreptimeDB 不可用时它一起不可用。因此它只能兜"自研视图的缺陷"，不能兜"平台整体故障"——后者由 8.1 的外部链路负责。

与平台的互跳只靠 `trace_id`：自研页面的降级入口按当前 trace 打开 Jaeger，管理员在 Jaeger 中定位到 trace 后，把 `trace_id` 粘回 `/traces/{trace_id}` 即可回到平台视图。

### 6.7 边界与风险

1. **无原生告警**：Perses 官方仅把 Alert View 列为待评估，告警必须由控制面承担。
2. **版本演进快**：CNCF Sandbox 项目，插件架构在 0.51 之后有较大调整；必须锁版本并保留升级回归用例。
3. **嵌入链路耦合**：数据源代理与插件运行时的对接是最大不确定项，需前置 spike，并保留 Plan B。
4. **链路检索能力有限**：自研瀑布图覆盖单条 trace 的排障，但不提供全库按标签检索与跨 trace 对比；这部分靠 Jaeger 降级备份补齐，因此它长期保留但仅内部只读。
5. **Perses Server 的元数据库**：若采用 Plan B，其 SQL 数据库后端支持 MySQL/MariaDB，**不支持 PostgreSQL**，不能直接复用平台的 PostgreSQL 实例，需要文件型存储或独立 MySQL。
6. **前端耦合**：Perses 组件与 React 版本绑定；本项目固定 React 18 + MUI，升级 React 时必须同步验证面板回归。

---

## 7. 安全

### 7.1 控制矩阵

| 面 | 措施 |
|---|---|
| 身份 | 自建账号密码登录（Identity 按需复用 + Argon2id、密码强度、失败锁定、会话失效）；Bearer JWT + Refresh 轮换与吊销；服务间调用使用 mTLS 或短期令牌 |
| 授权 | RBAC + 租户归属从数据库解析；平台管理员跨租户操作需显式切换并审计 |
| 写入 | 库名由 routing 表在配置渲染期固化；Collector 凭证存密钥管理服务；GreptimeDB 启用 TLS；网络策略把网关收口到 agent 网段。**写入侧不鉴别租户身份**，边界见 3.3.1 |
| 读取 | 只经查询代理；SQL 白名单；行数/时间上限；慢查询审计 |
| 数据保护 | 传输 TLS；对象存储服务端加密；Vector 侧脱敏手机号、身份证、令牌等字段 |
| 密钥 | 不落配置文件与 Git；使用环境变量或密钥管理服务 |
| 供应链 | 镜像与 npm 包锁定版本，保留 SBOM；GreptimeDB 与 Perses 均为 Apache-2.0 |
| 审计 | 管理操作、查询行为、配置下发与回滚全部留痕 |

### 7.2 隔离强度与合规边界

```mermaid
flowchart LR
    subgraph OK["已具备"]
        A1["传输 TLS"]
        A2["写入 routing 表固化库名"]
        A3["查询代理 SQL 白名单"]
        A4["操作与查询审计"]
    end
    subgraph GAP["能力缺口"]
        B1["数据库账号无库级授权"]
        B2["无行级数据脱敏"]
        B3["写入侧不鉴别租户身份"]
    end
    A1 --> R["可接受的内网多租户隔离"]
    A2 --> R
    A3 --> R
    A4 --> R
    B3 -.->|"网络策略收窄，无法消除"| R
    B1 -.->|"合规要求强隔离时"| C["每租户独立实例<br/>成本显著上升"]
    B2 -.->|"按需"| D["Vector 侧脱敏 + 查询层字段裁剪"]
```

**需要如实写进报告的边界**：日志、链路与指标都是库级物理隔离；**写入侧由 routing 表固化库名，但不鉴别租户身份**（见 3.3.1），读取侧由查询代理固定 `db` 并做 AST 白名单——两侧强度不对等。GreptimeDB 账号是全局权限，只能做能力分级（`ro`/`rw`/`wo`），不构成租户边界。管理员指标对比只是在服务端合并 1–3 个租户的查询结果，不构成新的存储或隔离边界。账号只能由控制面与 Collector 持有，网络策略禁止其他工作负载直连；若合规要求实例级隔离，只能单独部署实例。

---

## 8. 平台自监控

平台自身作为一个特殊租户（库名 `t_platform`）接入同一套链路：

```mermaid
flowchart LR
    subgraph PLAT["平台组件"]
        C1["Collector"]
        C2["GreptimeDB"]
        C3["控制面"]
        C4["Quartz 调度器"]
    end
    C1 -->|"自身遥测"| GT[("GreptimeDB<br/>db = t_platform")]
    C2 --> GT
    C3 --> GT
    C4 --> GT
    GT --> D["平台自监控仪表盘"]
    D --> AL["元告警<br/>队列 > 80% · 租户 5 分钟无写入"]
    AL --> OP["运维处置"]
    OP -.-> PLAT
```

### 8.1 自监控实现与自举边界

当前交付默认不引入外部 Prometheus：控制面把 traces / metrics / logs
通过 OTLP 发给 Collector，Collector 再用内置 `prometheus/self` 接收器抓取
自己的指标，两者统一写入 `t_platform`。控制面 `/metrics`、Collector
`/metrics` 与 GreptimeDB 指标端点只作为兼容和排障出口，不参与默认自监控。

上述内部链路仍有一个明确边界：GreptimeDB 或 metasrv 挂掉时，数据写不进、
面板查不出、内部告警也无法评估，故障表现为静默。这是可观测平台最经典的
自举陷阱。如果部署方要求对“存储整体不可用”也主动告警，可以额外部署一条
独立存活链路；它是可选加固，不是平台内置自监控的前置条件。

如果选择这条可选加固，外部链路只回答一个问题："平台还活着吗"。

```mermaid
flowchart LR
    subgraph INNER["内部链路（信息丰富，但会随平台一起挂）"]
        C1["组件自监控"] --> GT[("t_platform")]
        GT --> D["仪表盘 · 内部元告警"]
    end
    subgraph OUTER["外部链路（信息贫瘠，但相互独立）"]
        P1["Collector /metrics"] --> PROM["独立 Prometheus<br/>独立命名空间与存储"]
        P2["GreptimeDB /metrics"] --> PROM
        P3["控制面 /health"] --> PROM
        PROM --> ALA["平台存活告警<br/>直发运维通道"]
        PROBE["黑盒探针<br/>每租户每 5 分钟一条心跳 span"] --> P4["判定：到达 / 未到达"]
        P4 --> ALA
    end
```

| 可选外部链路要素 | 最小实现 | 用途 |
|---|---|---|
| 指标抓取 | Collector、GreptimeDB、控制面暴露 `/metrics`，由独立 Prometheus 或现有监控体系直接拉取 | 在 GreptimeDB 全挂时仍保留一条存活信号 |
| 存活断言 | 抓取连续性 + `up == 0`，配 3–5 条告警：Collector 无存活副本、frontend 全部不可用、metasrv 无 leader、控制面 readiness 连续失败 | 补充内部元告警全部失效时的故障发现 |
| 黑盒心跳 | 外部探针按租户每 5 分钟发一条带 `tenant_id` 与 `synthetic=true` 的 span，检查能否查到 | 区分"采集链路断了"和"业务真的没流量"。合成数据必须打标，并在配额、面板、告警里排除 |
| 通道独立 | 外部告警直发运维群/短信网关，不经过平台自己的通知适配器 | 避免控制面通知适配器同时失效 |

可选外部链路只承诺"能不能用"，不承诺"哪里慢"——后者仍由内置 OTLP
自监控链路回答，两者不重复建设。

### 8.2 指标清单与元告警

| 组件 | 关键指标 |
|---|---|
| Collector | `otelcol_exporter_queue_size`、`queue_capacity`、`receiver_failed_*`、`receiver_refused_*`、`process_memory_rss`、`process_uptime`、`processor_tail_sampling_*` |
| GreptimeDB | 写入延迟、region 数、压缩任务、查询耗时、磁盘与对象存储用量 |
| Operator / 集群 | CR 状态、datanode 副本数、region 均衡进度、扩缩容与升级事件 |
| 控制面 | 查询代理 RED 指标、SQL 拒绝计数、Npgsql 连接池使用率与等待、业务码分布、告警评估耗时与失败数、trace 详情接口 P95 与截断率、配置下发状态 |
| 调度器 | Quartz 任务触发数/失败数、misfire 计数、调度线程池队列长度、集群存活节点数、告警评估 Job 耗时 P95 |
| Redis（可选） | 缓存命中率、内存使用、连接数与 backplane 延迟；未启用时不采集 |
| 数据完整性 | quarantine 计数、缺失或未登记的 `tenant_id` 记录数、TTL 三方不一致数 |
| 指标基数 | 每租户 series 总数、日增长率、单指标 series top10、被 `transform` 丢弃的标签计数 |
| 采样 | 每租户 `tail_sampling` 决策数、保留数、丢弃率（对租户可见） |

调度指标与 Quartz Dashboard 的集群页互为印证。**内部元告警至少四条**：Collector 队列持续 > 80%；**预期有流量的租户**连续 5 分钟无任何写入；单指标 series 日增 > 10% 且连续 3 天；TTL 三方比对不一致。没有这组指标，"采集器挂了"和"业务没流量"无法区分。

"无写入"告警必须按租户区分：9.5 已经指出 20 个租户里可能 15 个几乎没数据，若对所有租户一视同仁，这条告警会长期误报并被忽略。租户表增加 `expects_traffic` 标记，或改成"有流量突然归零"的下降沿检测。

内部元告警由控制面的告警引擎评估（因此也依赖 GreptimeDB），**必须与 8.1 的外部链路成对存在**：外部链路负责"平台整体挂了"，内部元告警负责"某个租户或某个分片异常了"。

---

## 9. 部署与演进

### 9.1 GreptimeDB 由 Operator 管理

GreptimeDB 以 `GreptimeDBCluster` CRD 声明式部署，Operator 负责创建 frontend / datanode / metasrv / flownode、接入对象存储、滚动升级与扩缩容。**不手写 StatefulSet，也不手工 `kubectl scale`。**

```mermaid
flowchart TB
    OP["GreptimeDB Operator<br/>监听 GreptimeDBCluster CR"] --> CR["GreptimeDBCluster CR<br/>image · replicas · storage"]
    CR --> FE["Frontend ×2<br/>SQL / PromQL / OTLP 入口"]
    CR --> DN["Datanode ×3<br/>region 存储与计算"]
    CR --> MS["Metasrv ×3<br/>元数据与调度"]
    CR --> FN["Flownode ×0–N<br/>按需启用"]
    FE --> DN
    DN --> MS
    DN --> OBJ[("对象存储<br/>S3 / MinIO / OSS")]
    DN --> PV[("本地缓存 PV")]
```

- **扩容动作**：改 datanode 副本数，Operator 拉起新节点并触发 region 迁移；查询侧扩容改 frontend 副本数。写入与查询可以分别扩，互不影响。
- **"无限扩容"的真实边界**：datanode 可以持续增加，但吞吐最终受对象存储带宽、metasrv 调度能力与单表 region 数约束；租户数、表数量与指标基数会先撞到 metasrv 与元数据，而不是磁盘。因此仍以 4.5 的四条判据触发扩容。
- **单集群是一个故障域**：Operator 提供进程级高可用（多副本 + 反亲和），不解决机房级故障；跨 AZ 需节点亲和与对象存储多副本，跨地域容灾留到 P3。
- **升级即改 CR**：镜像版本、配置、副本数都在 CR 中，升级是滚动重启，可回退到上一个 CR 版本。

### 9.2 三阶段路线

```mermaid
flowchart LR
    subgraph P1["P1 试点 · 单集群闭环"]
        direction TB
        A1["GreptimeDBCluster 最小形态<br/>1 Frontend + 1 Datanode + 1 Metasrv"]
        A2["对象存储 S3 / MinIO / OSS"]
        A3["1 个 Collector 副本"]
        A4["控制面 1 副本<br/>PostgreSQL 单实例（不配 Redis）"]
        A5["Jaeger UI 按需，可缩容到 0"]
    end

    subgraph P2["P2 目标态 · 20–100 租户"]
        direction TB
        B1["同一集群改 CR 扩容<br/>2 Frontend + 3 Datanode + 3 Metasrv"]
        B2["Collector 3–5 分片"]
        B3["控制面 2 副本（Quartz 集群）"]
        B4["PostgreSQL 主备<br/>Redis 可选（多副本一致性）"]
    end

    subgraph P3["P3 扩展 · 超 1 TB/日"]
        direction TB
        C1["Kafka / Redpanda 缓冲层"]
        C2["独立 Flownode"]
        C3["多集群 / 多地域"]
        C4["分层存储"]
    end

    P1 -->|"打通采集→存储→查询→告警→可视化"| P2
    P2 -->|"削峰 · 重放 · 容灾"| P3
```

| 阶段 | 触发条件 | 目标 |
|---|---|---|
| P1 试点 | 平台首次上线 | 打通采集 → 存储 → 查询 → 告警 → 可视化的完整回路 |
| P2 目标 | 20–100 租户，100 GB–1 TB/日 | 单集群高可用，按判据横向扩容 datanode |
| P3 扩展 | 持续 > 1 TB/日、需要重放或跨地域 | 削峰、重放、跨地域容灾 |

### 9.3 部署约束

- 部署基线是 Kubernetes：控制面、Collector、Vector、Jaeger UI 均为无状态工作负载；GreptimeDB 由 Operator 通过 `GreptimeDBCluster` CRD 部署，扩缩容只改 CR。
- 对象存储（S3/MinIO/OSS）P1 即使用，作为数据的唯一真相来源；本地 PV 只做写入缓存，节点重建只影响未 flush 的分钟级数据（RPO 口径见 9.4）。
- GreptimeDB 的集群凭证、对象存储 AK/SK 通过 Secret 注入，不写进 CR 明文。
- 当前不具备 Kafka/Redpanda，P1、P2 不依赖消息队列，保持 Collector 持久队列即可；到 P3 再引入。
- 不做 arm64/信创适配，镜像按 amd64 交付。
- PostgreSQL 与 GreptimeDB 不共享故障域，备份与恢复演练分开做。
- Redis 是可选组件，不是硬依赖：连接串为空时 FusionCache 只跑进程内 L1，功能完整；P1 单副本不部署，P2 多副本需要跨副本即时失效时再启用（主从/哨兵或托管 Redis）。Readiness 探针不检查 Redis，避免未配置时 Pod 永不 Ready。
- P2 若启用 Redis：只承载 PostgreSQL 派生数据的缓存副本与失效广播，不作为任何数据的权威存储；多副本且未启用 Redis 时，把租户映射与仪表盘 TTL 调到 1–2 分钟，用可接受的回源换一致性。
- 控制面通过 Npgsql 的 PostgreSQL 协议（`4003`）访问 GreptimeDB，只允许控制面 Pod 网段可达该端口；HTTP `4000` 仅供查询代理的 PromQL / Jaeger 转发使用。
- Collector 网关部署在数据面网络区，控制面通过内网下发配置，不跨公网。
- **时钟同步是前置条件**：所有节点启用 chrony（或等价 NTP），偏差目标 < 50 ms。它同时影响三件事：Quartz 集群的 misfire 判定、trace 父子 span 的时序（`timestamp_end` 算成负数就是时钟漂移）、日志与 trace 的关联排序。部署检查清单必须有 `chronyc tracking` 验收项。
- **端口规划**：网关只暴露 `4317`/`4318` 两个入站端口，不随租户增长；NetworkPolicy 按"来源网段"而不是"端口段"收口——网关只接受 agent 网段与 Vector 命名空间（Vector 的 logs/metrics 直连网关），agent 只接受采集网段，业务 Pod 不得直连网关 Service（见 3.3.1 的加固路径 1）。
- 前端静态资源可与控制面同域部署，省掉 CORS 与额外的鉴权通道。
- 任何阶段都不预先搭建"全 HA 多类节点"，扩容以 4.5 节的判据为准。

### 9.4 备份、恢复与灾备

"对象存储是唯一真相来源"只解决了一半问题：对象存储丢了没人能救，metasrv 的元数据丢了则对象存储里的文件只是一堆无法识别的目录。备份必须成对覆盖。

| 对象 | 方式 | 频率 | RPO / RTO |
|---|---|---|---|
| PostgreSQL（元数据 + Quartz） | `pg_basebackup` + WAL 归档到独立对象桶 | 全量每日、WAL 连续 | RPO ≤ 5 min / RTO ≤ 1 h |
| GreptimeDB metasrv | 先确认后端形态：内置存储走官方导出，外部 etcd 走 `etcdctl snapshot save`；快照存独立桶（与数据桶分开账户与桶策略） | 每日 | RPO ≤ 24 h / RTO ≤ 2 h |
| 对象存储数据 | 开启版本控制 + 跨桶复制（同区域异桶即可，跨区域留 P3） | 实时 | 依赖存储服务 |
| Collector 配置 / 仪表盘 / 规则 | 已在 PostgreSQL 与 Git 中，随 PG 备份 | 同上 | 同 PG |
| K8s 清单（CR、Deployment、Secret 引用） | GitOps 仓库 | 变更即提交 | 分钟级 |

- **metasrv 的备份方式取决于后端**：GreptimeDB metasrv 可能使用内置存储或外部 etcd，两者的备份/恢复步骤完全不同（快照 vs 导出）。上表写的"官方导出 / `etcdctl snapshot save`"只是两种候选，排期前必须确认锁定版本的实际机制，否则 RTO 无法兑现。
- **备份本身要有告警**：备份失败、备份文件大小骤降、恢复演练超期，全部接入 8.1 的外部链路——因为此时内部链路可能已经不可用。
- **恢复演练进 M6 验收**：至少演练一次"PG 全量恢复 + metasrv 快照恢复 + 单租户数据可查"，并记录实际 RTO。没演练过的备份等于没有备份。
- **PV 丢失的 RPO 要写清楚**：9.3 说"节点重建不影响数据完整性"，这句话只对**已落对象存储**的部分成立。Collector 的持久队列与 datanode 的 WAL 都在本地盘，节点重建后未 flush 的那一段无法恢复，RPO 是分钟级（取决于 flush 周期）。若业务不可接受，只能缩短 flush 间隔换取更高的写放大，或者接受"多副本 + 单节点丢失不丢数据"这个较弱但仍成立的承诺。
- **单集群仍是单一故障域**：Operator 的多副本只解决进程级故障；机房级故障需要跨 AZ 节点亲和 + 对象存储多副本。跨地域容灾明确留到 P3，本期不承诺。

### 9.5 成本模型

选型和容量都定了，但全文没有一处折算成钱。定价、预算以及"要不要上 Flownode"这类决策，都需要一个可算的模型。以 P2 目标态（2 Frontend + 3 Datanode + 3 Metasrv，日增 1 TB，按 4.4 的稳态口径）为基准：

| 成本项 | 驱动量 | 折算口径 |
|---|---|---|
| 对象存储 | 压缩后 4–8 TB 稳态 + 版本副本 | 按 GB·月计价，乘 1.3（版本控制开销） |
| Datanode 计算 | 3 节点 × 规格 | 按 vCPU·月 + 内存 |
| 本地缓存 PV | 每 datanode 的写入缓存 | 按 SSD GB·月；容量按"≥ 2 小时峰值写入量"估算，不按总量估算 |
| Frontend / Metasrv / 控制面 | 副本数 × 规格 | 按 vCPU·月 |
| 网络 | 写入（内网）+ 查询出口 | 查询出口最常被忽略：面板刷新次数 × 并发用户数是真实带宽成本 |
| 人力 | 分片配置变更、租户上下线、升级回归 | 按人天折算，按租户数与变更频率分摊 |

三个必须算进去的隐性成本：**查询出口带宽**（面板并发刷新）、**副本放大**（3 副本 datanode 意味着写入放大 3 倍）、**租户空转**（20 个租户里可能 15 个几乎没数据，但库、连接池、pipeline 与配置项都占着）。最后一条决定"按租户收费"是否要设最低消费。

单位成本（元/GB·月）应在 M6 用真实账单校准一次，之后作为报价基线。

**租户用量计量要作为一等能力**：写入字节、series 数、查询次数、存储占用四类指标按租户聚合，统一口径输出。它同时服务三件事：showback/计费、"谁在空转"的运营判断、以及 4.5 的扩容判据。现在这些数据散落在 Collector 指标、GreptimeDB 元数据与审计表里，没有汇总视图，等于没有。

### 9.6 接入自检与 Runbook

"我的数据为什么没上来"是这类平台最高频的工单，通常占运维量一半以上。它必须有一条自助排查路径，而不是靠人登机器翻配置。

`GET /api/v1/tenants/{id}/ingest-check` 按顺序返回每一步结论：

| 步骤 | 检查 | 失败提示 |
|---|---|---|
| 1 | 请求是否到达网关（源 IP 是否在允许网段） | "数据源不在允许网段，被 NetworkPolicy 拒绝" |
| 2 | `tenant_id` 是否已声明、且已在租户清单中登记 | "缺少 `tenant_id` 或租户未登记，数据进了 quarantine" |
| 3 | 所属分片是否就绪、网关 Service 是否可达 | "分片未就绪或 Service 不可达" |
| 4 | 最近 5 分钟是否收到该租户数据（按信号分列） | "网关未收到数据：检查 SDK 端点与协议" |
| 5 | 是否进了 quarantine（含原因分类） | "数据被隔离：`tenant_id` 缺失 / 时间戳越界 / schema 不符" |
| 6 | 目标表是否已建、TTL 与字段是否符合预期 | "表未创建：pipeline 版本不匹配" |
| 7 | 能否在该租户库查到最近一条记录 | "写入成功但查询为空：检查时间范围与过滤条件" |

配套 Runbook（M6 交付，**按故障类型组织，不按组件组织**）：Collector 队列持续增长、datanode 磁盘写满、metasrv 选主失败、frontend 查询超时、quarantine 突增、TTL 未生效、通知渠道被限流。每条包含：判定信号（指向 8.2 的哪个指标）、影响面、止血动作、根因排查顺序、回滚方式。

**quarantine 要闭环**，现在只有"计数 + 告警"。补三件事：① 隔离数据按原因分类存储并保留 7 天；② 计数突增时通知该租户，而不是只通知运维；③ 提供"修复后重放"CLI——从隔离存储读原始 OTLP 请求体，重新投递到正确端口，重放本身作为 Quartz 一次性任务执行并审计。

---

## 10. 里程碑与验收

```mermaid
flowchart LR
    M1["M1 数据面闭环"] --> M2["M2 查询与嵌入验证"]
    M2 --> M3["M3 可视化"]
    M3 --> M4["M4 告警与调度"]
    M4 --> M5["M5 多租户运营"]
    M5 --> M6["M6 容量与上线"]

    M1 -.- D1["三类信号可查<br/>伪造租户写入被拒"]
    M2 -.- D2["非法 SQL 被拒<br/>嵌入路径结论明确"]
    M3 -.- D3["瀑布图 + 模板<br/>2000 span 首屏 ≤1s"]
    M4 -.- D4["60s 内触发<br/>批量评估不重复"]
    M5 -.- D5["租户只能看本租户<br/>配置回滚可控"]
    M6 -.- D6["达容量目标<br/>恢复演练达标"]
```

| 里程碑 | 交付 | 验收标准 |
|---|---|---|
| M1 数据面闭环 | Operator 部署的单集群、每租户一库、Collector、2 个租户 | 三类信号可查；错误 trace 100% 保留；日志/链路表由控制面预建且倒排索引生效（`EXPLAIN` 验证走索引）；日志/链路跨租户查询被拒；`tenant_id` 缺失或未登记进 quarantine；**从业务 Pod 直连网关被 NetworkPolicy 拒绝**；单指标超 series 预算被 `transform` 丢弃并计数；管理员可对比 2 个租户的指标，超过 3 个被拒。**已知缺陷：伪造 `tenant_id` 的越权写入无法在网关层阻止，需在验收记录中显式签字确认（见 3.3.1）** |
| M2 查询与嵌入验证 | 查询代理、SQL 校验、Perses 嵌入 spike | 非法 SQL 被拒；面板可渲染 GreptimeDB SQL 结果；嵌入路径结论明确 |
| M3 可视化 | 仪表盘模板、Dashboard API、自研 trace 瀑布图、内部 Jaeger 降级入口 | 5 个内置模板可用；瀑布图层级正确、错误高亮、深链可达；2000 span 首屏 ≤1 s；Jaeger 仅平台管理员可达 |
| M4 告警与调度 | Quartz Job/Trigger 注册（按租户×周期合并）、状态机、通知渠道、Dashboard（管理员只读） | 错误率规则 60s 内触发；**2000 条规则下评估周期不超时，同组规则只发一次查询**；恢复通知正确；`NoData` 行为符合配置；**通知分组、静默与渠道限流生效**；双副本下同一规则不重复评估；重启不丢调度、不补跑历史窗口 |
| M5 多租户运营 | RBAC、Collector 配置灰度、审计 | 租户管理员只能看本租户；配置回滚不影响其他副本 |
| M6 容量与上线 | 压测、故障演练、备份恢复演练、接入自检、Runbook | 达到 4.4 节容量目标；单 Collector 副本故障不中断写入；Datanode 故障后 region 自动迁移；**GreptimeDB 整体不可用时外部链路仍能告警**；**PG + metasrv 恢复演练达标（RTO ≤ 2 h）**；接入自检 7 步全部可判定 |

---

## 11. 风险登记

```mermaid
quadrantChart
    title 风险优先级分布
    x-axis 影响低 --> 影响高
    y-axis 概率低 --> 概率高
    quadrant-1 优先化解
    quadrant-2 持续监控
    quadrant-3 接受
    quadrant-4 预案兜底
    Perses嵌入失败: [0.85, 0.55]
    跨库引用绕过: [0.90, 0.45]
    伪造租户写入: [0.92, 0.40]
    指标基数爆炸: [0.88, 0.55]
    自监控失效: [0.95, 0.30]
    单集群故障域: [0.75, 0.45]
    调度堆积: [0.60, 0.50]
    隔离强度不足: [0.80, 0.35]
    日志检索体验: [0.55, 0.60]
    告警误报漏报: [0.50, 0.30]
    版本升级回归: [0.40, 0.70]
    Flow争抢资源: [0.45, 0.30]
    租户库数量: [0.50, 0.60]
```

| 风险 | 影响 | 应对 |
|---|---|---|
| Perses 嵌入插件无法对接自研查询代理 | 可视化路线受阻 | 前置 spike；Plan B 用 Perses Server 只做数据源代理 |
| Perses 版本/插件升级破坏面板 | 回归成本 | 锁定 0.55.x；封装适配层；升级前跑模板回归 |
| GreptimeDB 无库级/行级授权 | 隔离强度不足 | 库级隔离靠代理固定 `db`；账号仅控制面持有，网络策略禁止直连 |
| 跨库引用绕过代理 | 跨租户数据泄漏 | 拒绝 `db.table` 写法；`db` 由服务端注入；交叉租户渗透测试作为 M1 验收项 |
| 伪造 `tenant_id` 跨租户写入 | 数据污染、越权写入、烧掉他人存储配额 | **本期接受**（单端口 + 属性路由的固有代价，见 3.3.1）；网络策略收口到 agent 网段；保留网关访问日志用于事后追责；演进路径为"按租户 namespace 部署 agent 强制覆写属性"或"OTLP 感知鉴权代理" |
| 指标基数爆炸 | metasrv 元数据打满、写入被拒 | 4.6 的准入预算 + 采集侧 `transform` 删键 + 基数增长率元告警 |
| 自监控随平台一起失效 | 故障静默，长时间无人知晓 | 按需启用 8.1 的可选外部 Prometheus + 黑盒探针，使用独立命名空间与告警通道 |
| 告警批量评估误判 | 一条子查询出错影响同组全部规则 | 单规则降级为独立执行；批量结果与单条结果做一致性对拍 |
| 备份不可用 | 单集群故障即永久数据丢失 | 9.4 的成对备份（PG + metasrv + 对象桶）+ M6 恢复演练 + 备份失败告警 |
| 单集群成为唯一故障域 | 全局不可用 | Operator 多副本 + 反亲和；对象存储独立故障域；纳入故障演练 |
| 跨租户指标对比口径不一致 | 合并后曲线失真 | 最多 3 个租户；指标命名与单位准入校验；合并逻辑单测覆盖 |
| 租户库数量增长 | DDL / 备份 / 巡检需遍历 100 个库 | 库模板化；控制面批量任务；分批变更并留审计 |
| 日志 SQL 体验弱于 Loki | 排障效率 | 评估引入 Loki/Quickwit，或接受 SQL 表格 + 结构化字段 |
| 告警自研质量 | 误报/漏报 | 状态机与去重测试；先小范围规则灰度 |
| 调度堆积与失调 | 告警延迟或漏评估 | 执行组并发上限；misfire 策略；用 Dashboard 与调度指标监控停滞触发 |
| Flow 与读写争抢资源 | 查询抖动 | 独立 Flownode；限制 Flow 任务并发 |
| 租户库 schema 漂移 | 加列/加索引遗漏部分库，查询报错或走全表扫 | 5.3 的对账循环 + 版本化 DDL 分批执行 |
| 读侧容量不足 | 面板刷新打满 frontend，写入可见性下降 | 4.7 读侧模型 + 结果缓存 + 读写分池 + 并发闸门 |
| 配置渲染错误 | 300 个 exporter 中一个库名写错，数据进错库 | 模板渲染 + `otelcol validate` + 配置快照测试 + 灰度下发 |

---

## 12. 决策记录

以下事项已确认（2026-11-25 至 11-26，含 v3.2 修订），作为后续详细设计与实施的输入：

| # | 事项 | 决策 | 对设计的影响 |
|---|---|---|---|
| 1 | 身份认证 | 不接统一 IdP、不做 SSO，自建账号密码体系 | 不实现 OIDC 对接；需自建密码哈希、强度策略、失败锁定、会话失效与管理员重置 |
| 2 | 租户隔离 | 单集群、每租户一个 database；日志/链路强制单租户查询；指标不复制，管理员最多对比 3 个租户 | 不做单库共享表；租户上下线触发 Collector 配置变更与滚动重启；不支持跨租户日志/链路检索；全局指标视图受 3 租户上限约束 |
| 3 | 日志检索 | SQL 表格满足排障 | 本期不引入 Loki/Quickwit；面板与模板一律按 SQL 设计，保留后续评估口子 |
| 4 | 通知渠道 | 飞书、钉钉、企业微信、邮件、Webhook | 不做短信；通知适配器按这五类实现 |
| 5 | SLA | 写入可见 ≤30 s、查询 P95 ≤3 s、告警触发 ≤60 s | 作为 M4/M6 验收口径，与 4.5 节扩容判据一致 |
| 6 | 部署环境 | 已有 Kubernetes 与对象存储（S3/MinIO/OSS）；无 Kafka；不需要 arm64/信创 | P1 即上 K8s 与对象存储；Kafka 留到 P3；镜像只交付 amd64 |
| 7 | 存储选型 | GreptimeDB 承载三类信号，不引入 OpenObserve 等替代路线 | 全文以 GreptimeDB 为唯一遥测存储基线 |
| 8 | 前端约束 | 全新 SPA，React 18 + MUI | 不继承既有工程；与 Perses 0.55.x 的 React 要求对齐 |
| 9 | Jaeger 与 trace 视图 | 自研 trace 瀑布图为主视图，Jaeger 降级备份 | trace 详情接口与瀑布图组件成为 M3 交付项；Jaeger 仅内网、平台管理员可访问，默认缩容到 0 |
| 10 | 存储部署形态 | GreptimeDB Operator 在 K8s 上管理单个集群，datanode 横向扩容 | 不手写 StatefulSet；扩缩容只改 CR；跨地域与多集群留到 P3 |
| 11 | 控制面工程形态 | 模块化单体 + 垂直切片；Minimal API；EF Core 为主 + Dapper 只读；EF Core Migrations | 模块边界用 ArchUnitNET 做编译期校验；读写路径分离；迁移脚本进 CI |
| 12 | 响应契约 | HTTP 200 + `{code,msg,data}` 统一信封，业务码按域分段 | 文档中 400/403/429 表述改为业务码；需补偿网关、APM 与前端拦截器 |
| 13 | 认证与令牌 | Identity 按需复用 + Argon2id `PasswordHasher`；Bearer JWT（Access 15 分钟 + Refresh 轮换） | 不引 OIDC；需实现 Refresh 吊销、会话版本校验与前端刷新逻辑 |
| 14 | 缓存与限流 | FusionCache；Redis backplane 为可选增强（不配则仅本地 L1）；ASP.NET Core 内置 RateLimiter | 不新增硬依赖；多副本未启用 Redis 时，权限变更延迟收敛到 TTL（30 s），租户映射与仪表盘 TTL 调到 1–2 分钟 |
| 15 | 遥测查询驱动 | SQL 走 Npgsql（PostgreSQL 协议 4003）+ Dapper；PromQL / Jaeger 走 HTTP；GreptimeDB.Ingester 只登记不引入 | 按租户库建 DataSource 并限额；需验证扩展语法兼容；不新增写入 SDK |
| 16 | SQL 校验 | SqlParserCS 做 AST 白名单校验 | 解析失败即拒绝；维护可放行语法清单并随 GreptimeDB 版本回归 |
| 17 | 静态托管与测试 | SPA 由控制面 `MapStaticAssets()` 托管，Jaeger 由 YARP 反代；xunit.v3 + Testcontainers 起真实容器 | Jaeger 复用管理员策略；CI 需 PostgreSQL 与 GreptimeDB 容器资源 |
| 18 | 目标框架 | 由 ASP.NET Core 11 改为 **ASP.NET Core 10（LTS，`net10.0`）** | 11 为 STS（支持 18 个月，约 2028-05 EOL），10 为 LTS（至 2028-11）；Quartz 4.x 仅 `net10.0`，版本链对齐；EF Core 与 Npgsql 同步降到 10 |
| 19 | 查询接口语义 | 租户侧只接受"模板 ID + 变量"，不接受 SQL 文本；自由 SQL 仅平台管理员走 `/api/admin/query/sql` | `/api/query` 契约调整；SqlParserCS 覆盖范围收窄到模板语法；指标表白名单改为前缀 + 刷新任务 |
| 20 | TTL 语义 | 过期即删除，不归档 | 4.2 措辞与对外 SLA 口径；如需留证另建 Parquet 导出链路 |
| 21 | 日志计数口径 | 近似值（append 表不去重） | 面板与 API 标注；精确计数改用指标信号 |
| 22 | 限流边界 | 队列与采样按租户隔离，限流为进程级；按租户限流另加一层 | 3.5/3.8 措辞修正；网关前令牌桶列入 P2 |

### 12.1 修订说明（v3.0 → v3.1）

本次修订只针对评审发现的缺口，不改变既有技术选型与四条主干（单网关、一库一租户、控制面轻量、Perses 嵌入）。

| # | 修订 | 位置 | 触发原因 |
|---|---|---|---|
| 1 | 写入侧维持**单端口 + `routing` 按 `tenant_id` 路由**；新增 3.3.1 显式登记其信任边界、5 条已知问题与 3 级加固路径 | 3.3.1 / 3.5 / 5.3 / 5.4 / 7.1 / 7.2 / 11 | 评估过"每租户 receiver + 独立端口"设计，因端口与运维面随租户线性增长被否决；风险改为写明而非消除 |
| 2 | Vector 的 traces 必须先经 `otel-agent` | 3.1 / 3.7 | Vector 直连网关会打散 trace，`tail_sampling` 失效 |
| 3 | `tail_sampling` 从全局共享改为每租户独立，采样率可按租户覆盖 | 3.5 / 3.6 | 共享采样器无租户公平性，大租户挤占 `num_traces` |
| 4 | 新增外部自监控链路与黑盒探针 | 8.1 | 自监控循环依赖，GreptimeDB 故障时全程静默 |
| 5 | agent 两级路由：tenant 选分片 + trace_id 片内粘性 | 3.5 | 原文只描述 trace_id 哈希，与分片模型冲突 |
| 6 | 新增指标基数治理（预算、采集侧删键、增长率告警） | 4.6 / 5.9 / 8.2 | 基数会先于磁盘撞到 metasrv，原文无任何控制 |
| 7 | 日志表建全文索引，强制查询形态 | 4.1 / 5.6 | `LIKE '%x%'` 在 30 天表上必然超时 |
| 8 | 告警按 `(tenant, period)` 批量评估 + 规则配额 | 5.7 / 5.8 | 2000 条规则 = 2000 次独立查询 |
| 9 | 新增通知分组、静默抑制、渠道限流、死信 | 5.7.1 | 原设计只有指纹去重 |
| 10 | TTL 三真相源一次变更 + 三方比对 | 4.2 / 5.9 | 只 `ALTER TABLE` 会让新表静默回退旧 TTL |
| 11 | 查询用 `ro` 账号、LRU 加引用计数、连接总量对齐 | 5.1.1 / 5.3 | 纵深防御缺失、连接池可能打满 frontend |
| 12 | 面板 SQL 模板化 + 参数化，变量不拼接 | 5.6 / 6.3 | 降低 SqlParserCS 覆盖风险与注入面 |
| 13 | trace 高频属性提成独立列 | 4.1 | JSON 列无法走索引，Trace Table 筛选全表扫 |
| 14 | 新增备份灾备、成本模型、接入自检与 Runbook | 9.4 / 9.5 / 9.6 | 三章缺失，上线运营无依据 |
| 15 | 版本锁定、端口规划、chrony 前置、quarantine 重放、租户删除 | 2.3 / 9.3 / 9.6 / 5.3 | 工程可执行性 |

**未变更但需要背书的取舍**：单集群是单一故障域、GreptimeDB 无库级授权、日志检索用 SQL 而非 Loki、GreptimeDB.Ingester 不引入。这四条仍是明确接受的风险，已登记在 11 章。

### 12.2 修订说明（v3.1 → v3.2）

本次修订来自对 v3.1 的技术评审，重点是"配置与 DDL 的落地细节"和"读侧与运维模型"，四条主干不变。

| # | 修订 | 位置 | 触发原因 |
|---|---|---|---|
| 1 | 修正配置骨架：库名改为渲染期字面量，三类信号各一个 `routing` 实例，补齐 quarantine exporter 与 `memory_limiter` 位置 | 3.3 / 3.4 | `${env:TENANT_DB}` 是进程级变量，每租户 exporter 取不到不同值 |
| 2 | 明确 Vector 直连网关与 NetworkPolicy 的冲突，网关允许网段改为"agent + Vector 命名空间" | 3.3.1 / 9.3 | 原文"网关只接受 agent 网段"与 3.1/3.7 矛盾 |
| 3 | 修正"限流按租户隔离"的表述：`memory_limiter` 是进程级，按租户隔离的只有队列与采样 | 3.5 / 3.8 | 原文把进程级内存保护说成了租户级限流 |
| 4 | traces 表改为控制面预建，高频属性列加 `INVERTED INDEX`；日志 `service_name`/`severity` 同样加倒排索引 | 4.1 / 5.3 | 仅提列不建索引，筛选仍走全表扫 |
| 5 | 明确 TTL 是删除而非归档，容量模型按信号 × TTL 拆分 | 4.2 / 4.4 | 原文把对象存储写成冷归档层，稳态口径混算 |
| 6 | 新增 4.7 读侧容量模型：QPS 估算、结果缓存、读写分池、并发闸门 | 4.7 / 5.1.3 | 原文只有写侧判据，查询容量无模型 |
| 7 | series 预算增加平台总量上限与单租户占比告警；`delete_key` 改为 `keep_keys` | 4.6 | 单租户预算合规挡不住总量打穿 metasrv |
| 8 | 查询接口改为"模板 ID + 变量"，自由 SQL 仅管理员；补指标表动态白名单 | 5.6 / 5.10 / 6.3 | 原文接口签名与模板化设计自相矛盾 |
| 9 | 新增租户库 schema 对账循环与版本化 DDL 分批执行 | 5.3 / 5.9 | 原文只有 TTL 对账，加列/加索引无机制 |
| 10 | 告警补"整批失败"语义与批量/单条一致性对拍 | 5.7 / 5.8 | 原文只处理单规则超时 |
| 11 | `audit_logs` 改为异步批量写入 | 5.9 | 逐条同步 INSERT 会先打满 PostgreSQL |
| 12 | Npgsql 增加兜底驱动与 `statement_timeout` 验证，spike 改为门禁表 | 5.1.1 / 5.1.5 | 原文只有验证没有 Plan B |
| 13 | 控制面目标框架改为 .NET 10 LTS | 2.3 / 5.1 | 11 为 STS，10 为 LTS，且 Quartz 仅 `net10.0` |
| 14 | Perses 增加 fork 插件路线与升级回归契约 | 6.2 | 原设计只有自定义 Client 与 Plan B |
| 15 | 明确 Jaeger UI 与平台共用存储，不是独立降级通道 | 6.6 | 避免被当成 GreptimeDB 故障时的替代入口 |
| 16 | 心跳 span 打 `synthetic` 标；"无写入"告警按 `expects_traffic` 区分空转租户 | 8.1 / 8.2 | 合成数据污染基线、空转租户长期误报 |
| 17 | 配置热加载提前到 P1.5 评估；补队列磁盘容量与过载分级丢弃 | 5.5 / 3.8 | 滚动重启会丢采样缓冲；过载统一拒收浪费信号 |
| 18 | metasrv 备份按后端形态区分；新增租户用量计量 | 9.4 / 9.5 | 原文的"导出快照"未必可用；计费口径缺失 |
| 19 | 新增 13 章未决问题 | 13 | 需要评审拍板的事项集中登记 |

## 13. 未决问题

以下问题需要评审拍板或验证后才能进入详细设计，不随 v3.2 自动关闭：

| # | 问题 | 影响 | 关闭方式 |
|---|---|---|---|
| 1 | Collector 单进程内 300 个 exporter 的实际内存与配置解析开销 | 决定分片数量（10–20 租户/片是否保守） | M1 前压测，给出单实例基线 |
| 2 | `statement_timeout` 与 PG 扩展查询在锁定版本的支持度 | 决定查询驱动（Npgsql vs HTTP） | G1 spike |
| 3 | metasrv 后端形态与备份机制 | 决定 RTO 能否达标 | 部署验证 + 恢复演练 |
| 4 | 全文索引的中文分词器与 `MATCH ... AGAINST` 语法形态 | 决定日志检索能否达标 | G5 spike |
| 5 | Perses 插件能否被自定义 Client 接管 | 决定可视化路线（原生 / fork / Plan B） | G6 spike |
| 6 | `expects_traffic` 的判定依据（人工标记 vs 流量基线自动推断） | 决定元告警误报率 | 运营侧评审 |
| 7 | 是否需要对租户做 showback 计费 | 决定用量计量的精度与存储 | 产品侧决策 |
