import {
  clampHours,
  hoursToNearestPreset,
  parseTimeRange,
  resolveTimeRange,
  timeRangeToHours,
  type TimeRange,
} from "../../shared/timeRange";
import type { TelemetryQueryResult } from "../../shared/types";

export type QueryMode = "sql" | "promql";

export type MetricQuery = {
  id: string;
  label: "A" | "B" | "C" | "D";
  mode: QueryMode;
  sql: string;
  promql: string;
  table: string;
  columns: string[];
  result: TelemetryQueryResult | null;
  error: string;
  loading: boolean;
  dirty: boolean;
  elapsedMs: number | null;
};

export const queryLabels = ["A", "B", "C", "D"] as const;
export const defaultPromql = "sum(http_server_request_duration_milliseconds_count)";

export function createMetricQuery(label: (typeof queryLabels)[number]): MetricQuery {
  return {
    id: `metric-query-${label.toLowerCase()}`,
    label,
    mode: "sql",
    sql: "",
    promql: defaultPromql,
    table: "",
    columns: [],
    result: null,
    error: "",
    loading: false,
    dirty: false,
    elapsedMs: null,
  };
}

export function buildMetricSql(table: string, timeColumn: string | null, range: TimeRange): string {
  const lines = [`SELECT * FROM ${table}`];
  if (timeColumn) {
    lines.push(`WHERE ${buildTimePredicate(timeColumn, range)}`);
  }
  if (timeColumn) {
    lines.push(`ORDER BY ${timeColumn} DESC`);
  }
  lines.push("LIMIT 500");
  return lines.join("\n");
}

export function rewriteSqlTimeRange(
  sql: string,
  timeColumn: string | null,
  range: TimeRange,
): string {
  if (!timeColumn) {
    return sql;
  }
  const predicate = buildTimePredicate(timeColumn, range);
  const column = escapeRegExp(timeColumn);
  const intervalPattern = new RegExp(
    `(${column}\\s*>=\\s*now\\(\\)\\s*-\\s*INTERVAL\\s+)'[^']*'`,
    "i",
  );
  if (intervalPattern.test(sql)) {
    return sql.replace(intervalPattern, predicate);
  }
  const explicitPattern = new RegExp(
    `(${column}\\s*>=\\s*TIMESTAMP\\s*'[^']*'\\s+AND\\s+${column}\\s*<\\s*TIMESTAMP\\s*'[^']*')`,
    "i",
  );
  if (explicitPattern.test(sql)) {
    return sql.replace(explicitPattern, predicate);
  }
  return sql;
}

export function promqlStepSeconds(range: TimeRange) {
  const hours = clampHours(timeRangeToHours(range));
  if (hours <= 0.25) {
    return 15;
  }
  if (hours <= 1) {
    return 30;
  }
  if (hours <= 24) {
    return 300;
  }
  return 1800;
}

function buildTimePredicate(timeColumn: string, range: TimeRange) {
  if (range.kind === "custom") {
    const resolved = resolveTimeRange(range);
    return `${timeColumn} >= TIMESTAMP '${toSqlTimestamp(resolved.from)}' AND ${timeColumn} < TIMESTAMP '${toSqlTimestamp(resolved.to)}'`;
  }
  return `${timeColumn} >= now() - INTERVAL '${hoursToSqlInterval(clampHours(range.hours))}'`;
}

function hoursToSqlInterval(hours: number) {
  if (hours < 1) {
    return `${Math.round(hours * 60)} minute`;
  }
  if (Number.isInteger(hours)) {
    return `${hours} hour`;
  }
  const minutes = Math.round(hours * 60);
  return minutes % 60 === 0 ? `${minutes / 60} hour` : `${minutes} minute`;
}

function toSqlTimestamp(iso: string) {
  const date = new Date(iso);
  const pad = (value: number) => String(value).padStart(2, "0");
  return `${date.getUTCFullYear()}-${pad(date.getUTCMonth() + 1)}-${pad(date.getUTCDate())} ${pad(
    date.getUTCHours(),
  )}:${pad(date.getUTCMinutes())}:${pad(date.getUTCSeconds())}`;
}

export function addTagCondition(sql: string, tag: string, value: string): string {
  const literal = `'${value.replaceAll("'", "''")}'`;
  const condition = `${tag} = ${literal}`;
  const clause = /\b(order\s+by|group\s+by|limit)\b/i.exec(sql);
  const head = clause ? sql.slice(0, clause.index) : sql;
  const tail = clause ? sql.slice(clause.index) : "";
  const trimmed = head.trimEnd();
  const next = /\bwhere\b/i.test(trimmed)
    ? `${trimmed}\nAND ${condition}`
    : `${trimmed}\nWHERE ${condition}`;
  return tail ? `${next}\n${tail}` : next;
}

export function detectTimeColumn(columns: string[]): string | null {
  return (
    columns.find((column) => /^(timestamp|time|ts)$/i.test(column)) ??
    columns.find((column) => /timestamp|time/i.test(column)) ??
    null
  );
}

export type SavedMetricView = {
  version: 2;
  queries: Array<{
    label: MetricQuery["label"];
    mode: QueryMode;
    sql: string;
    promql: string;
    table: string;
  }>;
  formula: string;
  range: TimeRange;
  activeLabel: MetricQuery["label"];
};

type LegacySavedView = {
  queryId?: string;
  mode?: string;
  sql?: string;
  promql?: string;
  table?: string;
  hours?: number;
};

export function serializeMetricView(
  queries: MetricQuery[],
  formula: string,
  range: TimeRange,
  activeLabel: MetricQuery["label"],
): SavedMetricView {
  return {
    version: 2,
    queries: queries.map((query) => ({
      label: query.label,
      mode: query.mode,
      sql: query.sql,
      promql: query.promql,
      table: query.table,
    })),
    formula,
    range,
    activeLabel,
  };
}

export function deserializeMetricView(definition: Record<string, unknown>): SavedMetricView | null {
  if (definition.version === 2 && Array.isArray(definition.queries)) {
    const queries = definition.queries
      .filter((item): item is Record<string, unknown> => Boolean(item) && typeof item === "object")
      .map((item, index) => ({
        label: queryLabels[index] ?? "A",
        mode: item.mode === "promql" ? ("promql" as const) : ("sql" as const),
        sql: typeof item.sql === "string" ? item.sql : "",
        promql: typeof item.promql === "string" ? item.promql : defaultPromql,
        table: typeof item.table === "string" ? item.table : "",
      }))
      .slice(0, queryLabels.length);
    if (!queries.length) {
      return null;
    }
    const range = parseTimeRange(definition.range) ?? { kind: "preset" as const, hours: 1 };
    const activeLabel = queryLabels.includes(definition.activeLabel as MetricQuery["label"])
      ? (definition.activeLabel as MetricQuery["label"])
      : queries[0].label;
    return {
      version: 2,
      queries,
      formula: typeof definition.formula === "string" ? definition.formula : "",
      range,
      activeLabel,
    };
  }

  const legacy = definition as LegacySavedView;
  if (typeof legacy.sql !== "string" && typeof legacy.promql !== "string") {
    return null;
  }
  return {
    version: 2,
    queries: [
      {
        label: "A",
        mode: legacy.mode === "promql" ? "promql" : "sql",
        sql: legacy.sql ?? "",
        promql: legacy.promql ?? defaultPromql,
        table: legacy.table ?? "",
      },
    ],
    formula: "",
    range: { kind: "preset", hours: hoursToNearestPreset(legacy.hours ?? 1) },
    activeLabel: "A",
  };
}

export function readMetricViewFromUrl(): SavedMetricView | null {
  if (typeof window === "undefined") {
    return null;
  }
  const raw = new URLSearchParams(window.location.search).get("view");
  if (!raw) {
    return null;
  }
  try {
    const parsed = JSON.parse(raw) as Record<string, unknown>;
    return deserializeMetricView(parsed);
  } catch {
    return null;
  }
}

export function writeMetricViewToUrl(view: SavedMetricView | null) {
  if (typeof window === "undefined") {
    return;
  }
  const url = new URL(window.location.href);
  if (view) {
    url.searchParams.set("view", JSON.stringify(view));
  } else {
    url.searchParams.delete("view");
  }
  const next = `${url.pathname}${url.search}${url.hash}`;
  const current = `${window.location.pathname}${window.location.search}${window.location.hash}`;
  if (next !== current) {
    window.history.replaceState(window.history.state, "", next);
  }
}

export function queriesFromView(view: SavedMetricView): MetricQuery[] {
  return view.queries.map((item, index) => ({
    ...createMetricQuery(queryLabels[index] ?? "A"),
    label: item.label,
    mode: item.mode,
    sql: item.sql,
    promql: item.promql,
    table: item.table,
    dirty: false,
  }));
}

const recentKey = "observatory.metrics.recent";

export function readRecentMetrics(): string[] {
  if (typeof window === "undefined") {
    return [];
  }
  try {
    const parsed = JSON.parse(window.localStorage.getItem(recentKey) ?? "[]");
    return Array.isArray(parsed)
      ? parsed.filter((item): item is string => typeof item === "string")
      : [];
  } catch {
    return [];
  }
}

export function rememberMetric(table: string, current: string[]): string[] {
  const next = [table, ...current.filter((item) => item !== table)].slice(0, 8);
  if (typeof window !== "undefined") {
    window.localStorage.setItem(recentKey, JSON.stringify(next));
  }
  return next;
}

function escapeRegExp(value: string) {
  return value.replace(/[.*+?^${}()|[\]\\]/g, "\\$&");
}
