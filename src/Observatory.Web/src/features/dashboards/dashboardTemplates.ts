export type DashboardTemplateId =
  | "blank"
  | "tenant-overview"
  | "service-red"
  | "logs-analysis"
  | "trace-performance"
  | "runtime-dependencies"
  | "qps-analysis"
  | "endpoint-performance"
  | "database-messaging"
  | "collector-health";

export type DashboardTemplatePanelType = "stat" | "timeseries" | "bar" | "gauge" | "table";

export type DashboardTemplateQuery = {
  id: string;
  label: "A" | "B" | "C" | "D";
  sql: string;
};

export type DashboardTemplatePanel = {
  id: string;
  title: string;
  type: DashboardTemplatePanelType;
  sql: string;
  queries: DashboardTemplateQuery[];
  formula: string;
  unit?: string;
  layout: { x: number; y: number; w: number; h: number };
};

export type DashboardTemplate = {
  id: DashboardTemplateId;
  name: string;
  description: string;
  folder: string;
  category: string;
  tags: string[];
  accent: "green" | "blue" | "amber" | "rose" | "slate" | "neutral";
  panels: DashboardTemplatePanel[];
};

export type DashboardPanelPreset = {
  id: string;
  label: string;
  description: string;
  name: string;
  type: DashboardTemplatePanelType;
  queries: DashboardTemplateQuery[];
  formula: string;
  unit?: string;
  width: number;
  height: number;
};

const hoursVariable = "${__hours}";
const serviceVariable = "${service}";
const routeVariable = "${route}";
const bucketExpression = "date_bin(INTERVAL '5 minute', timestamp, TIMESTAMP '1970-01-01')";
const metricBucketExpression =
  "date_bin(INTERVAL '5 minute', greptime_timestamp, TIMESTAMP '1970-01-01')";
const logWindow = `timestamp >= now() - INTERVAL '${hoursVariable} hour'`;
const traceWindow = `timestamp >= now() - INTERVAL '${hoursVariable} hour'`;
const metricWindow = `greptime_timestamp >= now() - INTERVAL '${hoursVariable} hour'`;
const logServiceFilter = `('${serviceVariable}' = '' OR service_name = '${serviceVariable}')`;
const traceServiceFilter = `('${serviceVariable}' = '' OR service_name = '${serviceVariable}')`;
const platformServiceFilter = "service_name = 'observatory-control-plane'";
const collectorServiceFilter = "service_name = 'observatory-collector'";
const rootSpanFilter = "(parent_span_id IS NULL OR parent_span_id = '')";
const serverSpanFilter = "span_kind = 'SPAN_KIND_SERVER'";
const errorSpanFilter = "span_status_code IN ('ERROR', 'STATUS_CODE_ERROR')";
const errorLogFilter = "lower(severity_text) IN ('error', 'fatal')";
const warningLogFilter = "lower(severity_text) IN ('warn', 'warning')";
const interfaceExpression =
  "COALESCE(json_get_string(span_attributes, '$[\"http.route\"]'), " +
  "json_get_string(span_attributes, '$[\"url.path\"]'), " +
  "json_get_string(span_attributes, '$[\"http.target\"]'), span_name)";
const routeFilter = `('${routeVariable}' = '' OR ${interfaceExpression} = '${routeVariable}')`;
const qpsDenominator = `(${hoursVariable} * 3600.0)`;

const logCountSql = `
SELECT COUNT(*) AS value
FROM opentelemetry_logs
WHERE ${logWindow}
  AND ${logServiceFilter}`.trim();

const errorLogCountSql = `
SELECT COUNT(*) AS value
FROM opentelemetry_logs
WHERE ${logWindow}
  AND ${logServiceFilter}
  AND ${errorLogFilter}`.trim();

const warningLogCountSql = `
SELECT COUNT(*) AS value
FROM opentelemetry_logs
WHERE ${logWindow}
  AND ${logServiceFilter}
  AND ${warningLogFilter}`.trim();

const logTrendSql = `
SELECT ${bucketExpression} AS timestamp, COUNT(*) AS value
FROM opentelemetry_logs
WHERE ${logWindow}
  AND ${logServiceFilter}
GROUP BY ${bucketExpression}
ORDER BY timestamp`.trim();

const errorLogTrendSql = `
SELECT ${bucketExpression} AS timestamp, COUNT(*) AS value
FROM opentelemetry_logs
WHERE ${logWindow}
  AND ${logServiceFilter}
  AND ${errorLogFilter}
GROUP BY ${bucketExpression}
ORDER BY timestamp`.trim();

const topLogServicesSql = `
SELECT service_name AS series, COUNT(*) AS value
FROM opentelemetry_logs
WHERE ${logWindow}
  AND service_name IS NOT NULL
  AND service_name <> ''
GROUP BY service_name
ORDER BY value DESC
LIMIT 10`.trim();

const recentErrorsSql = `
SELECT timestamp AS time, service_name AS service, body AS message
FROM opentelemetry_logs
WHERE ${logWindow}
  AND ${logServiceFilter}
  AND ${errorLogFilter}
ORDER BY timestamp DESC
LIMIT 50`.trim();

const rootTraceCountSql = `
SELECT COUNT(*) AS value
FROM opentelemetry_traces
WHERE ${traceWindow}
  AND ${rootSpanFilter}
  AND ${traceServiceFilter}`.trim();

const errorTraceCountSql = `
SELECT COUNT(*) AS value
FROM opentelemetry_traces
WHERE ${traceWindow}
  AND ${rootSpanFilter}
  AND ${traceServiceFilter}
  AND ${errorSpanFilter}`.trim();

const serverSpanCountSql = `
SELECT COUNT(*) AS value
FROM opentelemetry_traces
WHERE ${traceWindow}
  AND ${serverSpanFilter}
  AND ${traceServiceFilter}
  AND ${routeFilter}`.trim();

const serverErrorSpanCountSql = `
SELECT COUNT(*) AS value
FROM opentelemetry_traces
WHERE ${traceWindow}
  AND ${serverSpanFilter}
  AND ${traceServiceFilter}
  AND ${routeFilter}
  AND ${errorSpanFilter}`.trim();

const serverAverageLatencySql = `
SELECT AVG(duration_nano) / 1000000.0 AS value
FROM opentelemetry_traces
WHERE ${traceWindow}
  AND ${serverSpanFilter}
  AND ${traceServiceFilter}
  AND ${routeFilter}`.trim();

const qpsSql = `
SELECT COUNT(*) / ${qpsDenominator} AS value
FROM opentelemetry_traces
WHERE ${traceWindow}
  AND ${serverSpanFilter}
  AND ${traceServiceFilter}
  AND ${routeFilter}`.trim();

const qpsTrendSql = `
SELECT ${bucketExpression} AS timestamp, COUNT(*) / 300.0 AS value
FROM opentelemetry_traces
WHERE ${traceWindow}
  AND ${serverSpanFilter}
  AND ${traceServiceFilter}
  AND ${routeFilter}
GROUP BY ${bucketExpression}
ORDER BY timestamp`.trim();

const serverSpanTrendSql = `
SELECT ${bucketExpression} AS timestamp, COUNT(*) AS value
FROM opentelemetry_traces
WHERE ${traceWindow}
  AND ${serverSpanFilter}
  AND ${traceServiceFilter}
  AND ${routeFilter}
GROUP BY ${bucketExpression}
ORDER BY timestamp`.trim();

const serverErrorSpanTrendSql = `
SELECT ${bucketExpression} AS timestamp, COUNT(*) AS value
FROM opentelemetry_traces
WHERE ${traceWindow}
  AND ${serverSpanFilter}
  AND ${traceServiceFilter}
  AND ${routeFilter}
  AND ${errorSpanFilter}
GROUP BY ${bucketExpression}
ORDER BY timestamp`.trim();

const topServiceQpsSql = `
SELECT service_name AS series, COUNT(*) / ${qpsDenominator} AS value
FROM opentelemetry_traces
WHERE ${traceWindow}
  AND ${serverSpanFilter}
  AND ${traceServiceFilter}
  AND ${routeFilter}
  AND service_name IS NOT NULL
  AND service_name <> ''
GROUP BY service_name
ORDER BY value DESC
LIMIT 10`.trim();

const topInterfaceQpsSql = `
SELECT service_name || ' · ' || ${interfaceExpression} AS series,
       COUNT(*) / ${qpsDenominator} AS value
FROM opentelemetry_traces
WHERE ${traceWindow}
  AND ${serverSpanFilter}
  AND ${traceServiceFilter}
  AND ${routeFilter}
  AND ${interfaceExpression} IS NOT NULL
  AND ${interfaceExpression} <> ''
GROUP BY service_name, ${interfaceExpression}
ORDER BY value DESC
LIMIT 10`.trim();

const topInterfaceErrorRateSql = `
SELECT service_name || ' · ' || ${interfaceExpression} AS series,
       100.0 * SUM(CASE WHEN ${errorSpanFilter} THEN 1 ELSE 0 END) / COUNT(*) AS value
FROM opentelemetry_traces
WHERE ${traceWindow}
  AND ${serverSpanFilter}
  AND ${traceServiceFilter}
  AND ${routeFilter}
  AND ${interfaceExpression} IS NOT NULL
  AND ${interfaceExpression} <> ''
GROUP BY service_name, ${interfaceExpression}
ORDER BY value DESC
LIMIT 10`.trim();

const topInterfaceLatencySql = `
SELECT service_name || ' · ' || ${interfaceExpression} AS series,
       AVG(duration_nano) / 1000000.0 AS value
FROM opentelemetry_traces
WHERE ${traceWindow}
  AND ${serverSpanFilter}
  AND ${traceServiceFilter}
  AND ${routeFilter}
  AND ${interfaceExpression} IS NOT NULL
  AND ${interfaceExpression} <> ''
GROUP BY service_name, ${interfaceExpression}
ORDER BY value DESC
LIMIT 10`.trim();

const averageTraceLatencySql = `
SELECT AVG(duration_nano) / 1000000.0 AS value
FROM opentelemetry_traces
WHERE ${traceWindow}
  AND ${rootSpanFilter}
  AND ${traceServiceFilter}`.trim();

const traceTrendSql = `
SELECT ${bucketExpression} AS timestamp, COUNT(*) AS value
FROM opentelemetry_traces
WHERE ${traceWindow}
  AND ${rootSpanFilter}
  AND ${traceServiceFilter}
GROUP BY ${bucketExpression}
ORDER BY timestamp`.trim();

const traceLatencyTrendSql = `
SELECT ${bucketExpression} AS timestamp, AVG(duration_nano) / 1000000.0 AS value
FROM opentelemetry_traces
WHERE ${traceWindow}
  AND ${rootSpanFilter}
  AND ${traceServiceFilter}
GROUP BY ${bucketExpression}
ORDER BY timestamp`.trim();

const slowestServicesSql = `
SELECT service_name AS series, AVG(duration_nano) / 1000000.0 AS value
FROM opentelemetry_traces
WHERE ${traceWindow}
  AND ${serverSpanFilter}
  AND ${traceServiceFilter}
  AND ${routeFilter}
  AND service_name IS NOT NULL
  AND service_name <> ''
GROUP BY service_name
ORDER BY value DESC
LIMIT 10`.trim();

const slowestSpansSql = `
SELECT timestamp AS time, service_name AS service,
       ${interfaceExpression} AS interface_name, span_name AS span,
       duration_nano / 1000000.0 AS duration_ms
FROM opentelemetry_traces
WHERE ${traceWindow}
  AND ${serverSpanFilter}
  AND ${traceServiceFilter}
  AND ${routeFilter}
ORDER BY duration_nano DESC
LIMIT 50`.trim();

const containerCpuTrendSql = `
SELECT ${metricBucketExpression} AS timestamp, AVG(greptime_value) AS value
FROM container_cpu_utilization_ratio
WHERE ${metricWindow}
GROUP BY timestamp
ORDER BY timestamp`.trim();

const containerMemoryTrendSql = `
SELECT ${metricBucketExpression} AS timestamp, AVG(greptime_value) AS value
FROM container_memory_percent_ratio
WHERE ${metricWindow}
GROUP BY timestamp
ORDER BY timestamp`.trim();

const containerCpuSql = `
SELECT AVG(greptime_value) AS value
FROM container_cpu_utilization_ratio
WHERE ${metricWindow}`.trim();

const containerMemorySql = `
SELECT AVG(greptime_value) AS value
FROM container_memory_percent_ratio
WHERE ${metricWindow}`.trim();

const topContainersSql = `
SELECT container_name AS series, AVG(greptime_value) AS value
FROM container_cpu_utilization_ratio
WHERE ${metricWindow}
GROUP BY container_name
ORDER BY value DESC
LIMIT 10`.trim();

const dbConnectionsSql = `
SELECT SUM(state_value) AS value
FROM (
  SELECT state, MAX(greptime_value) AS state_value
  FROM db_client_connection_count
  WHERE ${metricWindow}
  GROUP BY state
) AS per_state`.trim();

const kafkaLagSql = `
SELECT MAX(greptime_value) AS value
FROM kafka_consumer_records_lag
WHERE ${metricWindow}`.trim();

const collectorQueueSql = `
SELECT MAX(greptime_value) AS value
FROM otelcol_exporter_queue_size
WHERE ${metricWindow}
  AND ${collectorServiceFilter}`.trim();

const collectorQueueCapacitySql = `
SELECT MAX(greptime_value) AS value
FROM otelcol_exporter_queue_capacity
WHERE ${metricWindow}
  AND ${collectorServiceFilter}`.trim();

const collectorQueueTrendSql = `
SELECT ${metricBucketExpression} AS timestamp, MAX(greptime_value) AS value
FROM otelcol_exporter_queue_size
WHERE ${metricWindow}
  AND ${collectorServiceFilter}
GROUP BY timestamp
ORDER BY timestamp`.trim();

const collectorMemorySql = `
SELECT MAX(greptime_value) / 1048576.0 AS value
FROM otelcol_process_memory_rss
WHERE ${metricWindow}
  AND ${collectorServiceFilter}`.trim();

const collectorUptimeSql = `
SELECT MAX(greptime_value) / 3600.0 AS value
FROM otelcol_process_uptime_total
WHERE ${metricWindow}
  AND ${collectorServiceFilter}`.trim();

const collectorMemoryTrendSql = `
SELECT ${metricBucketExpression} AS timestamp, MAX(greptime_value) / 1048576.0 AS value
FROM otelcol_process_memory_rss
WHERE ${metricWindow}
  AND ${collectorServiceFilter}
GROUP BY timestamp
ORDER BY timestamp`.trim();

const controlPlaneRequestRateSql = `
SELECT SUM(max_value - min_value) / (${hoursVariable} * 60.0) AS value
FROM (
  SELECT http_response_status_code,
         MAX(greptime_value) AS max_value,
         MIN(greptime_value) AS min_value,
         MAX(greptime_timestamp) AS greptime_timestamp
  FROM http_server_request_duration_seconds_count
  WHERE ${metricWindow}
    AND ${platformServiceFilter}
  GROUP BY http_response_status_code
) AS per_status
WHERE greptime_timestamp >= now() - INTERVAL '${hoursVariable} hour'`.trim();

const controlPlaneErrorRateSql = `
SELECT 100.0 *
       SUM(CASE WHEN TRY_CAST(http_response_status_code AS INT) >= 500
                THEN max_value - min_value ELSE 0 END)
       / NULLIF(SUM(max_value - min_value), 0) AS value
FROM (
  SELECT http_response_status_code,
         MAX(greptime_value) AS max_value,
         MIN(greptime_value) AS min_value,
         MAX(greptime_timestamp) AS greptime_timestamp
  FROM http_server_request_duration_seconds_count
  WHERE ${metricWindow}
    AND ${platformServiceFilter}
  GROUP BY http_response_status_code
) AS per_status
WHERE greptime_timestamp >= now() - INTERVAL '${hoursVariable} hour'`.trim();

const controlPlaneActiveRequestsSql = `
SELECT MAX(greptime_value) AS value
FROM http_server_active_requests
WHERE ${metricWindow}
  AND ${platformServiceFilter}`.trim();

const controlPlaneHeapSql = `
SELECT MAX(greptime_value) / 1048576.0 AS value
FROM dotnet_gc_last_collection_heap_size_bytes
WHERE ${metricWindow}
  AND ${platformServiceFilter}`.trim();

const controlPlaneErrorLogTrendSql = `
SELECT ${bucketExpression} AS timestamp, COUNT(*) AS value
FROM opentelemetry_logs
WHERE ${logWindow}
  AND ${platformServiceFilter}
  AND ${errorLogFilter}
GROUP BY timestamp
ORDER BY timestamp`.trim();

const controlPlaneRecentLogsSql = `
SELECT timestamp AS time, severity_text AS severity, body AS message
FROM opentelemetry_logs
WHERE ${logWindow}
  AND ${platformServiceFilter}
ORDER BY timestamp DESC
LIMIT 20`.trim();

const dbConnectionTrendSql = `
SELECT timestamp, SUM(state_value) AS value
FROM (
  SELECT ${metricBucketExpression} AS timestamp,
         state,
         MAX(greptime_value) AS state_value
  FROM db_client_connection_count
  WHERE ${metricWindow}
  GROUP BY timestamp, state
) AS per_state
GROUP BY timestamp
ORDER BY timestamp`.trim();

const kafkaLagTrendSql = `
SELECT ${metricBucketExpression} AS timestamp, MAX(greptime_value) AS value
FROM kafka_consumer_records_lag
WHERE ${metricWindow}
GROUP BY timestamp
ORDER BY timestamp`.trim();

const kafkaBrokersSql = `
SELECT MAX(greptime_value) AS value
FROM kafka_brokers
WHERE ${metricWindow}`.trim();

const topKafkaTopicsSql = `
SELECT topic AS series, MAX(greptime_value) AS value
FROM kafka_consumer_records_lag
WHERE ${metricWindow}
GROUP BY topic
ORDER BY value DESC
LIMIT 10`.trim();

const topDbPoolsSql = `
SELECT db_client_connection_pool_name AS series,
       SUM(state_value) AS value
FROM (
  SELECT db_client_connection_pool_name,
         state,
         MAX(greptime_value) AS state_value
  FROM db_client_connection_count
  WHERE ${metricWindow}
  GROUP BY db_client_connection_pool_name, state
) AS per_pool
GROUP BY db_client_connection_pool_name
ORDER BY value DESC
LIMIT 10`.trim();

function query(panelId: string, label: "A" | "B", sql: string): DashboardTemplateQuery {
  return { id: `${panelId}-${label.toLowerCase()}`, label, sql };
}

function singleQueryPanel(
  id: string,
  title: string,
  type: DashboardTemplatePanelType,
  sql: string,
  layout: DashboardTemplatePanel["layout"],
  unit?: string,
): DashboardTemplatePanel {
  return {
    id,
    title,
    type,
    sql,
    queries: [query(id, "A", sql)],
    formula: "",
    ...(unit ? { unit } : {}),
    layout,
  };
}

const tenantOverview: DashboardTemplate = {
  id: "tenant-overview",
  name: "租户总览",
  description: "日志与链路总量、错误趋势和主要服务分布。",
  folder: "内置模板",
  category: "常用",
  tags: ["日志", "链路", "概览"],
  accent: "green",
  panels: [
    singleQueryPanel("tenant-log-total", "日志总量", "stat", logCountSql, {
      x: 0,
      y: 0,
      w: 3,
      h: 3,
    }),
    singleQueryPanel("tenant-log-errors", "错误日志", "stat", errorLogCountSql, {
      x: 3,
      y: 0,
      w: 3,
      h: 3,
    }),
    singleQueryPanel(
      "tenant-trace-total",
      "服务 QPS",
      "stat",
      qpsSql,
      { x: 6, y: 0, w: 3, h: 3 },
      " QPS",
    ),
    singleQueryPanel("tenant-trace-errors", "错误链路", "stat", errorTraceCountSql, {
      x: 9,
      y: 0,
      w: 3,
      h: 3,
    }),
    singleQueryPanel("tenant-log-trend", "日志趋势", "timeseries", logTrendSql, {
      x: 0,
      y: 3,
      w: 6,
      h: 5,
    }),
    singleQueryPanel("tenant-trace-trend", "请求趋势", "timeseries", traceTrendSql, {
      x: 6,
      y: 3,
      w: 6,
      h: 5,
    }),
    singleQueryPanel("tenant-top-services", "服务日志量", "bar", topLogServicesSql, {
      x: 0,
      y: 8,
      w: 12,
      h: 5,
    }),
  ],
};

const serviceRed: DashboardTemplate = {
  id: "service-red",
  name: "服务 RED",
  description: "QPS、错误率和平均延迟，可按服务或接口巡检。",
  folder: "内置模板",
  category: "服务",
  tags: ["RED", "错误率", "延迟"],
  accent: "blue",
  panels: [
    singleQueryPanel(
      "red-requests",
      "服务 QPS",
      "stat",
      qpsSql,
      { x: 0, y: 0, w: 3, h: 3 },
      " QPS",
    ),
    singleQueryPanel("red-errors", "错误请求", "stat", serverErrorSpanCountSql, {
      x: 3,
      y: 0,
      w: 3,
      h: 3,
    }),
    {
      id: "red-error-rate",
      title: "错误率",
      type: "stat",
      sql: serverErrorSpanCountSql,
      queries: [
        query("red-error-rate", "A", serverErrorSpanCountSql),
        query("red-error-rate", "B", serverSpanCountSql),
      ],
      formula: "A / B * 100",
      unit: "%",
      layout: { x: 6, y: 0, w: 3, h: 3 },
    },
    singleQueryPanel(
      "red-latency",
      "平均延迟",
      "stat",
      serverAverageLatencySql,
      { x: 9, y: 0, w: 3, h: 3 },
      "ms",
    ),
    singleQueryPanel(
      "red-request-trend",
      "QPS 趋势",
      "timeseries",
      qpsTrendSql,
      { x: 0, y: 3, w: 6, h: 5 },
      " QPS",
    ),
    {
      id: "red-error-rate-trend",
      title: "错误率趋势",
      type: "timeseries",
      sql: serverErrorSpanTrendSql,
      queries: [
        query("red-error-rate-trend", "A", serverErrorSpanTrendSql),
        query("red-error-rate-trend", "B", serverSpanTrendSql),
      ],
      formula: "A / B * 100",
      unit: "%",
      layout: { x: 6, y: 3, w: 6, h: 5 },
    },
    singleQueryPanel(
      "red-slow-services",
      "平均延迟最高服务",
      "bar",
      slowestServicesSql,
      { x: 0, y: 8, w: 12, h: 5 },
      "ms",
    ),
  ],
};

const logsAnalysis: DashboardTemplate = {
  id: "logs-analysis",
  name: "日志分析",
  description: "日志量、异常级别、服务分布与最近错误明细。",
  folder: "内置模板",
  category: "日志",
  tags: ["日志", "异常", "服务"],
  accent: "amber",
  panels: [
    singleQueryPanel("logs-total", "日志总量", "stat", logCountSql, {
      x: 0,
      y: 0,
      w: 4,
      h: 3,
    }),
    singleQueryPanel("logs-errors", "错误日志", "stat", errorLogCountSql, {
      x: 4,
      y: 0,
      w: 4,
      h: 3,
    }),
    singleQueryPanel("logs-warnings", "警告日志", "stat", warningLogCountSql, {
      x: 8,
      y: 0,
      w: 4,
      h: 3,
    }),
    singleQueryPanel("logs-trend", "日志趋势", "timeseries", logTrendSql, {
      x: 0,
      y: 3,
      w: 6,
      h: 5,
    }),
    singleQueryPanel("logs-top-services", "服务日志量", "bar", topLogServicesSql, {
      x: 6,
      y: 3,
      w: 6,
      h: 5,
    }),
    singleQueryPanel("logs-error-trend", "错误趋势", "timeseries", errorLogTrendSql, {
      x: 0,
      y: 8,
      w: 6,
      h: 5,
    }),
    singleQueryPanel("logs-recent-errors", "最近错误", "table", recentErrorsSql, {
      x: 6,
      y: 8,
      w: 6,
      h: 5,
    }),
  ],
};

const tracePerformance: DashboardTemplate = {
  id: "trace-performance",
  name: "链路性能",
  description: "请求规模、错误链路、延迟趋势与慢请求定位。",
  folder: "内置模板",
  category: "链路",
  tags: ["Trace", "延迟", "慢请求"],
  accent: "rose",
  panels: [
    singleQueryPanel("trace-total", "请求链路", "stat", rootTraceCountSql, {
      x: 0,
      y: 0,
      w: 4,
      h: 3,
    }),
    singleQueryPanel("trace-errors", "错误链路", "stat", errorTraceCountSql, {
      x: 4,
      y: 0,
      w: 4,
      h: 3,
    }),
    singleQueryPanel(
      "trace-latency",
      "平均延迟",
      "stat",
      averageTraceLatencySql,
      { x: 8, y: 0, w: 4, h: 3 },
      "ms",
    ),
    singleQueryPanel("trace-trend", "请求趋势", "timeseries", traceTrendSql, {
      x: 0,
      y: 3,
      w: 6,
      h: 5,
    }),
    singleQueryPanel(
      "trace-latency-trend",
      "延迟趋势",
      "timeseries",
      traceLatencyTrendSql,
      { x: 6, y: 3, w: 6, h: 5 },
      "ms",
    ),
    singleQueryPanel(
      "trace-slow-services",
      "平均延迟最高服务",
      "bar",
      slowestServicesSql,
      { x: 0, y: 8, w: 5, h: 5 },
      "ms",
    ),
    singleQueryPanel("trace-slow-spans", "最慢 Span", "table", slowestSpansSql, {
      x: 5,
      y: 8,
      w: 7,
      h: 5,
    }),
  ],
};

const runtimeDependencies: DashboardTemplate = {
  id: "runtime-dependencies",
  name: "运行时与依赖",
  description: "容器资源、数据库连接、Kafka 堆积和 Collector 运行状态。",
  folder: "内置模板",
  category: "基础设施",
  tags: ["资源", "Kafka", "数据库", "Collector"],
  accent: "slate",
  panels: [
    singleQueryPanel(
      "runtime-cpu",
      "容器 CPU",
      "gauge",
      containerCpuSql,
      { x: 0, y: 0, w: 3, h: 4 },
      "%",
    ),
    singleQueryPanel(
      "runtime-memory",
      "容器内存",
      "gauge",
      containerMemorySql,
      { x: 3, y: 0, w: 3, h: 4 },
      "%",
    ),
    singleQueryPanel("runtime-db-connections", "数据库连接峰值", "stat", dbConnectionsSql, {
      x: 6,
      y: 0,
      w: 3,
      h: 4,
    }),
    singleQueryPanel("runtime-kafka-lag", "Kafka 堆积峰值", "stat", kafkaLagSql, {
      x: 9,
      y: 0,
      w: 3,
      h: 4,
    }),
    singleQueryPanel(
      "runtime-cpu-trend",
      "CPU 趋势",
      "timeseries",
      containerCpuTrendSql,
      { x: 0, y: 4, w: 6, h: 5 },
      "%",
    ),
    singleQueryPanel(
      "runtime-memory-trend",
      "内存趋势",
      "timeseries",
      containerMemoryTrendSql,
      { x: 6, y: 4, w: 6, h: 5 },
      "%",
    ),
    singleQueryPanel("runtime-collector-queue", "Collector 队列", "stat", collectorQueueSql, {
      x: 0,
      y: 9,
      w: 3,
      h: 4,
    }),
    singleQueryPanel(
      "runtime-collector-memory",
      "Collector 内存",
      "stat",
      collectorMemorySql,
      { x: 3, y: 9, w: 3, h: 4 },
      "MiB",
    ),
    singleQueryPanel(
      "runtime-top-containers",
      "CPU 最高容器",
      "bar",
      topContainersSql,
      { x: 6, y: 9, w: 6, h: 4 },
      "%",
    ),
  ],
};

const qpsAnalysis: DashboardTemplate = {
  id: "qps-analysis",
  name: "QPS 分析",
  description: "按服务或接口查看当前 QPS、趋势、排行与延迟。",
  folder: "内置模板",
  category: "流量",
  tags: ["QPS", "接口", "服务"],
  accent: "green",
  panels: [
    singleQueryPanel("qps-service", "服务 QPS", "stat", qpsSql, { x: 0, y: 0, w: 3, h: 3 }, " QPS"),
    singleQueryPanel(
      "qps-interface",
      "接口 QPS",
      "stat",
      qpsSql,
      { x: 3, y: 0, w: 3, h: 3 },
      " QPS",
    ),
    singleQueryPanel("qps-request-count", "请求 Span", "stat", serverSpanCountSql, {
      x: 6,
      y: 0,
      w: 3,
      h: 3,
    }),
    singleQueryPanel(
      "qps-latency",
      "平均延迟",
      "stat",
      serverAverageLatencySql,
      { x: 9, y: 0, w: 3, h: 3 },
      "ms",
    ),
    singleQueryPanel(
      "qps-trend",
      "QPS 趋势",
      "timeseries",
      qpsTrendSql,
      { x: 0, y: 3, w: 7, h: 5 },
      " QPS",
    ),
    singleQueryPanel(
      "qps-top-services",
      "服务 QPS 排行",
      "bar",
      topServiceQpsSql,
      { x: 7, y: 3, w: 5, h: 5 },
      " QPS",
    ),
    singleQueryPanel(
      "qps-top-interfaces",
      "接口 QPS 排行",
      "bar",
      topInterfaceQpsSql,
      { x: 0, y: 8, w: 6, h: 5 },
      " QPS",
    ),
    singleQueryPanel(
      "qps-slow-interfaces",
      "接口延迟排行",
      "bar",
      topInterfaceLatencySql,
      { x: 6, y: 8, w: 6, h: 5 },
      "ms",
    ),
  ],
};

const endpointPerformance: DashboardTemplate = {
  id: "endpoint-performance",
  name: "接口性能",
  description: "聚焦指定接口的 QPS、成功率、延迟和错误分布。",
  folder: "内置模板",
  category: "接口",
  tags: ["接口", "QPS", "成功率"],
  accent: "blue",
  panels: [
    singleQueryPanel(
      "endpoint-qps",
      "接口 QPS",
      "stat",
      qpsSql,
      { x: 0, y: 0, w: 3, h: 3 },
      " QPS",
    ),
    {
      id: "endpoint-success-rate",
      title: "成功率",
      type: "stat",
      sql: serverErrorSpanCountSql,
      queries: [
        query("endpoint-success-rate", "A", serverErrorSpanCountSql),
        query("endpoint-success-rate", "B", serverSpanCountSql),
      ],
      formula: "(1 - A / B) * 100",
      unit: "%",
      layout: { x: 3, y: 0, w: 3, h: 3 },
    },
    singleQueryPanel(
      "endpoint-latency",
      "平均延迟",
      "stat",
      serverAverageLatencySql,
      { x: 6, y: 0, w: 3, h: 3 },
      "ms",
    ),
    singleQueryPanel("endpoint-request-count", "请求 Span", "stat", serverSpanCountSql, {
      x: 9,
      y: 0,
      w: 3,
      h: 3,
    }),
    singleQueryPanel(
      "endpoint-qps-trend",
      "QPS 趋势",
      "timeseries",
      qpsTrendSql,
      { x: 0, y: 3, w: 6, h: 5 },
      " QPS",
    ),
    singleQueryPanel(
      "endpoint-top-qps",
      "接口 QPS 排行",
      "bar",
      topInterfaceQpsSql,
      { x: 6, y: 3, w: 6, h: 5 },
      " QPS",
    ),
    singleQueryPanel(
      "endpoint-top-errors",
      "接口错误率",
      "bar",
      topInterfaceErrorRateSql,
      { x: 0, y: 8, w: 6, h: 5 },
      "%",
    ),
    singleQueryPanel(
      "endpoint-top-latency",
      "接口延迟排行",
      "bar",
      topInterfaceLatencySql,
      { x: 6, y: 8, w: 6, h: 5 },
      "ms",
    ),
    singleQueryPanel("endpoint-slow-spans", "最慢接口请求", "table", slowestSpansSql, {
      x: 0,
      y: 13,
      w: 12,
      h: 5,
    }),
  ],
};

const databaseMessaging: DashboardTemplate = {
  id: "database-messaging",
  name: "数据库与消息",
  description: "数据库连接池、Kafka 堆积与主要 Topic 健康状态。",
  folder: "内置模板",
  category: "依赖",
  tags: ["数据库", "Kafka", "连接池"],
  accent: "amber",
  panels: [
    singleQueryPanel("deps-db-connections", "数据库连接峰值", "stat", dbConnectionsSql, {
      x: 0,
      y: 0,
      w: 4,
      h: 3,
    }),
    singleQueryPanel("deps-kafka-lag", "Kafka 堆积峰值", "stat", kafkaLagSql, {
      x: 4,
      y: 0,
      w: 4,
      h: 3,
    }),
    singleQueryPanel("deps-kafka-brokers", "Kafka Broker", "stat", kafkaBrokersSql, {
      x: 8,
      y: 0,
      w: 4,
      h: 3,
    }),
    singleQueryPanel("deps-db-trend", "数据库连接趋势", "timeseries", dbConnectionTrendSql, {
      x: 0,
      y: 3,
      w: 6,
      h: 5,
    }),
    singleQueryPanel("deps-kafka-trend", "Kafka 堆积趋势", "timeseries", kafkaLagTrendSql, {
      x: 6,
      y: 3,
      w: 6,
      h: 5,
    }),
    singleQueryPanel("deps-kafka-topics", "Topic 堆积排行", "bar", topKafkaTopicsSql, {
      x: 0,
      y: 8,
      w: 6,
      h: 5,
    }),
    singleQueryPanel("deps-db-pools", "数据库连接池排行", "bar", topDbPoolsSql, {
      x: 6,
      y: 8,
      w: 6,
      h: 5,
    }),
  ],
};

const collectorHealth: DashboardTemplate = {
  id: "collector-health",
  name: "平台自监控",
  description: "控制面请求、内存与日志，以及 Collector 队列、内存和运行时长。",
  folder: "内置模板",
  category: "基础设施",
  tags: ["控制面", "Collector", "队列", "内存"],
  accent: "slate",
  panels: [
    singleQueryPanel(
      "control-plane-request-rate",
      "控制面请求速率",
      "stat",
      controlPlaneRequestRateSql,
      { x: 0, y: 0, w: 3, h: 3 },
      "req/min",
    ),
    singleQueryPanel(
      "control-plane-error-rate",
      "控制面 5xx 比例",
      "stat",
      controlPlaneErrorRateSql,
      { x: 3, y: 0, w: 3, h: 3 },
      "%",
    ),
    singleQueryPanel(
      "control-plane-active-requests",
      "控制面活跃请求",
      "stat",
      controlPlaneActiveRequestsSql,
      { x: 6, y: 0, w: 3, h: 3 },
    ),
    singleQueryPanel(
      "control-plane-heap",
      "控制面 GC 堆",
      "stat",
      controlPlaneHeapSql,
      { x: 9, y: 0, w: 3, h: 3 },
      "MiB",
    ),
    singleQueryPanel(
      "control-plane-error-logs",
      "控制面错误日志",
      "timeseries",
      controlPlaneErrorLogTrendSql,
      { x: 0, y: 3, w: 6, h: 5 },
    ),
    singleQueryPanel(
      "control-plane-recent-logs",
      "最近控制面日志",
      "table",
      controlPlaneRecentLogsSql,
      { x: 6, y: 3, w: 6, h: 5 },
    ),
    singleQueryPanel("collector-queue", "队列大小", "stat", collectorQueueSql, {
      x: 0,
      y: 8,
      w: 3,
      h: 3,
    }),
    singleQueryPanel("collector-capacity", "队列容量", "stat", collectorQueueCapacitySql, {
      x: 3,
      y: 8,
      w: 3,
      h: 3,
    }),
    singleQueryPanel(
      "collector-memory",
      "Collector 内存",
      "stat",
      collectorMemorySql,
      { x: 6, y: 8, w: 3, h: 3 },
      "MiB",
    ),
    singleQueryPanel(
      "collector-uptime",
      "运行时长",
      "stat",
      collectorUptimeSql,
      { x: 9, y: 8, w: 3, h: 3 },
      "h",
    ),
    singleQueryPanel("collector-queue-trend", "队列趋势", "timeseries", collectorQueueTrendSql, {
      x: 0,
      y: 11,
      w: 6,
      h: 5,
    }),
    singleQueryPanel(
      "collector-memory-trend",
      "内存趋势",
      "timeseries",
      collectorMemoryTrendSql,
      { x: 6, y: 11, w: 6, h: 5 },
      "MiB",
    ),
  ],
};

export const dashboardTemplates: DashboardTemplate[] = [
  {
    id: "blank",
    name: "空白仪表盘",
    description: "从空画布开始，自行添加查询和面板。",
    folder: "",
    category: "自定义",
    tags: ["空白", "自定义"],
    accent: "neutral",
    panels: [],
  },
  tenantOverview,
  serviceRed,
  logsAnalysis,
  tracePerformance,
  runtimeDependencies,
  qpsAnalysis,
  endpointPerformance,
  databaseMessaging,
  collectorHealth,
];

export const dashboardPanelPresets: DashboardPanelPreset[] = [
  {
    id: "service-qps",
    label: "服务 QPS",
    description: "按当前服务与接口变量计算所选时间范围内的平均 QPS。",
    name: "服务 QPS",
    type: "stat",
    queries: [query("preset-service-qps", "A", qpsSql)],
    formula: "",
    unit: " QPS",
    width: 3,
    height: 3,
  },
  {
    id: "qps-trend",
    label: "QPS 趋势",
    description: "按 5 分钟展示服务或接口 QPS。",
    name: "QPS 趋势",
    type: "timeseries",
    queries: [query("preset-qps-trend", "A", qpsTrendSql)],
    formula: "",
    unit: " QPS",
    width: 6,
    height: 5,
  },
  {
    id: "top-interface-qps",
    label: "接口 QPS 排行",
    description: "展示当前范围内 QPS 最高的 10 个服务接口。",
    name: "接口 QPS 排行",
    type: "bar",
    queries: [query("preset-top-interface-qps", "A", topInterfaceQpsSql)],
    formula: "",
    unit: " QPS",
    width: 6,
    height: 5,
  },
  {
    id: "log-trend",
    label: "日志趋势",
    description: "按 5 分钟统计当前服务与时间范围内的日志量。",
    name: "日志趋势",
    type: "timeseries",
    queries: [query("preset-log-trend", "A", logTrendSql)],
    formula: "",
    width: 6,
    height: 5,
  },
  {
    id: "log-total",
    label: "日志总量",
    description: "显示当前服务与时间范围内的日志总量。",
    name: "日志总量",
    type: "stat",
    queries: [query("preset-log-total", "A", logCountSql)],
    formula: "",
    width: 3,
    height: 3,
  },
  {
    id: "error-rate",
    label: "链路错误率",
    description: "使用错误链路数除以请求链路数计算百分比。",
    name: "链路错误率",
    type: "stat",
    queries: [
      query("preset-error-rate", "A", errorTraceCountSql),
      query("preset-error-rate", "B", rootTraceCountSql),
    ],
    formula: "A / B * 100",
    unit: "%",
    width: 3,
    height: 3,
  },
  {
    id: "top-services",
    label: "服务日志排行",
    description: "按日志量展示当前范围内最高的 10 个服务。",
    name: "服务日志排行",
    type: "bar",
    queries: [query("preset-top-services", "A", topLogServicesSql)],
    formula: "",
    width: 6,
    height: 5,
  },
  {
    id: "recent-errors",
    label: "最近错误",
    description: "列出最近的错误日志及对应服务。",
    name: "最近错误",
    type: "table",
    queries: [query("preset-recent-errors", "A", recentErrorsSql)],
    formula: "",
    width: 6,
    height: 5,
  },
  {
    id: "latency-trend",
    label: "链路延迟趋势",
    description: "按 5 分钟展示平均链路耗时，单位为毫秒。",
    name: "链路延迟趋势",
    type: "timeseries",
    queries: [query("preset-latency-trend", "A", traceLatencyTrendSql)],
    formula: "",
    unit: "ms",
    width: 6,
    height: 5,
  },
];

export function getDashboardTemplate(id: DashboardTemplateId) {
  return dashboardTemplates.find((template) => template.id === id) ?? dashboardTemplates[0];
}

export function buildDashboardTemplateDefinition(
  id: DashboardTemplateId,
  name: string,
  folder: string,
) {
  const template = getDashboardTemplate(id);
  const resourceName =
    name
      .trim()
      .toLowerCase()
      .replace(/[^a-z0-9]+/g, "-")
      .replace(/^-+|-+$/g, "") ||
    (template.id === "blank" ? "observatory-dashboard" : `observatory-${template.id}`);
  return {
    apiVersion: "perses.dev/v1alpha1",
    kind: "Dashboard",
    metadata: {
      name: resourceName,
      labels: {
        "observatory.dashboard.editor": "true",
        "observatory.template": template.id,
        ...(folder.trim() ? { "observatory.folder": folder.trim() } : {}),
      },
    },
    spec: {
      duration: "1h",
      variables: [
        { name: "service", value: "" },
        { name: "route", value: "" },
      ],
      panels: template.panels.map((panel) => ({
        ...panel,
        queries: panel.queries.map((item) => ({ ...item })),
        layout: { ...panel.layout },
      })),
    },
  };
}
