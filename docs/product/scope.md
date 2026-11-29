# 产品范围与 OpenObserve 对标边界

## 目标

在现有 `.NET 10 + PostgreSQL + GreptimeDB + OTel Collector + React` 架构内，提供面向日志、指标和链路的功能与主要交互闭环。实现独立完成，不复制 OpenObserve 源码、图片或界面资产。

## 已确认的核心范围

- A1 总览：信号统计、未解决事件、最近告警和快捷入口。
- A2 数据流与接入：Stream 目录、字段类型与 Schema、行数/容量、显示名称与描述、信号类型、TTL 保留策略、数据预览、OTLP 接入信息。
- A3 日志检索：字段过滤、全文搜索、SQL、直方图、关联 Trace、CSV 导出、服务端共享保存查询。
- A4 指标检索：指标目录、Schema、受控 SQL/PromQL、A-D 多路并行查询、按时间点四则运算公式、多序列时序图和数据表。
- SQL 查询工作台提供个人执行历史、耗时、返回行数、截断状态、失败摘要、历史 SQL 回填和清空。
- A5 链路与服务图：Trace 列表、瀑布图、Span 详情、服务依赖关系。
- A6 仪表盘：A-D 多查询 SQL 面板、公式组合、变量、拖动换位、缩放、导入导出、分享和版本保存；旧单 SQL 面板自动兼容。
- A7 告警：Quartz 评估、阈值状态机、重复与恢复通知、Webhook/Slack/Teams/钉钉/飞书/SMTP、即时评估、静默。
- A8 事件：创建、确认、评论、解决、重新打开和时间线。
- A10 访问控制：用户、用户组、租户角色继承、审计、只读查询 API Token。

当前产品完整度补充：

- 日志支持属性字段树、键值筛选、排序、游标分页、聚合统计、最高 30 分钟间隔的自动刷新、保存查询和单条日志上下文。
- 链路列表按 Root Span 聚合，支持 Trace ID、Span 文本、属性、资源属性和服务筛选。
- 指标页提供目录、元数据、标签键值和建议查询，路由固定为 `/metrics-explorer`。
- 告警支持规则编辑、试运行、NoData 策略、持久 Outbox、指数退避、死信、限流和同组通知合并。
- 事件支持优先级、负责人、关注人、合并、关闭原因和复盘。
- 仪表盘支持不可变版本、差异查看、回滚和 Perses JSON 导入。

## 明确排除

- A9 可视化数据处理管道与 VRL 编辑器。
- RUM 与 Session Replay。
- LLM 可观测性与 AI Assistant。
- SLO、合成监控、数据库监控、Kubernetes 监控、安全/SIEM、On-call、状态页。

Collector 与 Vector 的数据采集链路仍属于基础架构的一部分，不在 A9 排除范围内。

## 查询与权限

- 租户成员可以直接编写只读 SQL。
- 所有 SQL 必须经过服务端 SqlParserCS 校验：单语句、只读、无库/schema 前缀、表名白名单、行数与时间限制。
- 租户由服务端令牌或显式租户绑定确定，SQL 不能跨库查询。
- 自由 SQL、指标、日志和链路共用同一个 GreptimeDB 查询出口。

## 当前实现边界

- Quartz 使用 PostgreSQL AdoJobStore、聚簇锁和自动 schema provisioning；多个控制面副本共享同一调度状态。
- 通知渠道支持 HTTP(S) Webhook、Slack、Microsoft Teams、钉钉、飞书和 SMTP，并记录每次投递结果。
- HTTP(S) 通知支持有界重试、超时控制、钉钉/飞书机器人签名和通用 Webhook HMAC。
- 通知渠道配置中的密码、用户名、机器人密钥和 HMAC 密钥在 API 返回时脱敏；当前静态凭据仍以 JSON 存储在控制面 PostgreSQL，生产环境应结合数据库磁盘加密或外部密钥服务。
- API Token 是只读查询 Token；写入侧身份鉴别仍沿用系统设计中的既有边界。
