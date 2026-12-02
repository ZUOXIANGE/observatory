import type { LogAttributeFilter, TelemetryRow } from "../../shared/types";
import { parseTelemetryTime } from "../../shared/telemetryTime";

export type LogTimeRange =
  { kind: "preset"; hours: number } | { kind: "custom"; from: string; to: string };

export type LogSeverityCounts = {
  error: number;
  warn: number;
  info: number;
  debug: number;
  trace: number;
  fatal: number;
  other: number;
};

export type HighlightSegment = {
  text: string;
  match: boolean;
};

export const logTimePresets: Array<{ hours: number; label: string }> = [
  { hours: 0.25, label: "最近 15 分钟" },
  { hours: 0.5, label: "最近 30 分钟" },
  { hours: 1, label: "最近 1 小时" },
  { hours: 6, label: "最近 6 小时" },
  { hours: 12, label: "最近 12 小时" },
  { hours: 24, label: "最近 24 小时" },
  { hours: 72, label: "最近 3 天" },
  { hours: 168, label: "最近 7 天" },
];

export const logSeverityOptions: Array<{ value: string; label: string }> = [
  { value: "error", label: "Error" },
  { value: "warn", label: "Warning" },
  { value: "info", label: "Info" },
  { value: "debug", label: "Debug" },
  { value: "trace", label: "Trace" },
  { value: "fatal", label: "Fatal" },
];

export const defaultLogTimeRange: LogTimeRange = { kind: "preset", hours: 1 };

export function resolveLogTimeRange(range: LogTimeRange, now = Date.now()) {
  if (range.kind === "custom") {
    const from = Date.parse(range.from);
    const to = Date.parse(range.to);
    if (Number.isFinite(from) && Number.isFinite(to) && to > from) {
      return { from: new Date(from).toISOString(), to: new Date(to).toISOString() };
    }
  }
  const hours = range.kind === "preset" ? clampHours(range.hours) : 1;
  const to = new Date(now);
  const from = new Date(now - hours * 60 * 60 * 1000);
  return { from: from.toISOString(), to: to.toISOString() };
}

export function clampHours(hours: number) {
  if (!Number.isFinite(hours) || hours <= 0) {
    return 1;
  }
  return Math.min(168, hours);
}

export function logTimeRangeLabel(range: LogTimeRange) {
  if (range.kind === "custom") {
    return `${formatLogDateTime(range.from)} – ${formatLogDateTime(range.to)}`;
  }
  const preset = logTimePresets.find((item) => item.hours === range.hours);
  if (preset) {
    return preset.label;
  }
  return range.hours < 1
    ? `最近 ${formatHours(range.hours)}`
    : `最近 ${formatHours(range.hours)} 小时`;
}

export function formatHours(hours: number) {
  if (hours < 1) {
    return `${Math.round(hours * 60)} 分钟`;
  }
  return Number.isInteger(hours) ? String(hours) : hours.toFixed(1);
}

export function normalizeSeverity(value: unknown) {
  const text = String(value ?? "")
    .trim()
    .toLowerCase();
  return text === "warning" ? "warn" : text;
}

export function severityTone(value: unknown): "error" | "warning" | "info" | "success" | "default" {
  switch (normalizeSeverity(value)) {
    case "error":
    case "fatal":
      return "error";
    case "warn":
      return "warning";
    case "info":
      return "success";
    default:
      return "default";
  }
}

export function severityColor(value: unknown) {
  switch (severityTone(value)) {
    case "error":
      return "#b75242";
    case "warning":
      return "#b47b24";
    case "success":
      return "#2f7565";
    default:
      return "#8a8f94";
  }
}

export function severityLabel(value: string) {
  if (!value) {
    return "全部级别";
  }
  const normalized = normalizeSeverity(value);
  const option = logSeverityOptions.find((item) => item.value === normalized);
  return option?.label ?? value;
}

function readSeverityCount(value: unknown) {
  const numeric = Number(value ?? 0);
  return Number.isFinite(numeric) && numeric > 0 ? numeric : 0;
}

export function severityCountsFromRow(row: TelemetryRow | undefined | null): LogSeverityCounts {
  return {
    error: readSeverityCount(row?.errors),
    warn: readSeverityCount(row?.warnings),
    info: readSeverityCount(row?.infos),
    debug: readSeverityCount(row?.debugs),
    trace: readSeverityCount(row?.traces),
    fatal: readSeverityCount(row?.fatals),
    other: readSeverityCount(row?.others),
  };
}

export function severityCountValue(counts: LogSeverityCounts, severity: string) {
  switch (normalizeSeverity(severity)) {
    case "error":
      return counts.error;
    case "warn":
      return counts.warn;
    case "info":
      return counts.info;
    case "debug":
      return counts.debug;
    case "trace":
      return counts.trace;
    case "fatal":
      return counts.fatal;
    default:
      return 0;
  }
}

export function countValue(value: unknown) {
  const numeric = Number(value ?? 0);
  return Number.isFinite(numeric) && numeric > 0 ? numeric : 0;
}

const pad = (value: number, length = 2) => String(value).padStart(length, "0");

export function formatLogClock(value: unknown, includeDate = false) {
  const timestamp = parseTelemetryTime(value);
  if (!Number.isFinite(timestamp)) {
    return "—";
  }
  const date = new Date(timestamp);
  const clock = `${pad(date.getHours())}:${pad(date.getMinutes())}:${pad(date.getSeconds())}.${pad(
    date.getMilliseconds(),
    3,
  )}`;
  return includeDate ? `${pad(date.getMonth() + 1)}-${pad(date.getDate())} ${clock}` : clock;
}

export function formatLogDateTime(value: unknown) {
  const timestamp = typeof value === "number" ? value : parseTelemetryTime(value);
  if (!Number.isFinite(timestamp)) {
    return "—";
  }
  const date = new Date(timestamp);
  return `${date.getFullYear()}-${pad(date.getMonth() + 1)}-${pad(date.getDate())} ${pad(
    date.getHours(),
  )}:${pad(date.getMinutes())}:${pad(date.getSeconds())}.${pad(date.getMilliseconds(), 3)}`;
}

export function formatAxisTime(timestamp: number, spanMs: number) {
  const date = new Date(timestamp);
  const clock = `${pad(date.getHours())}:${pad(date.getMinutes())}`;
  if (spanMs > 24 * 60 * 60 * 1000) {
    return `${pad(date.getMonth() + 1)}-${pad(date.getDate())} ${clock}`;
  }
  if (spanMs <= 60 * 60 * 1000) {
    return `${clock}:${pad(date.getSeconds())}`;
  }
  return clock;
}

export function formatGap(milliseconds: number) {
  if (milliseconds < 60_000) {
    return `${Math.max(1, Math.round(milliseconds / 1000))} 秒`;
  }
  if (milliseconds < 3_600_000) {
    return `${Math.round(milliseconds / 60_000)} 分钟`;
  }
  if (milliseconds < 86_400_000) {
    const hours = Math.floor(milliseconds / 3_600_000);
    const minutes = Math.round((milliseconds % 3_600_000) / 60_000);
    return minutes ? `${hours} 小时 ${minutes} 分钟` : `${hours} 小时`;
  }
  const days = Math.floor(milliseconds / 86_400_000);
  const hours = Math.round((milliseconds % 86_400_000) / 3_600_000);
  return hours ? `${days} 天 ${hours} 小时` : `${days} 天`;
}

export function highlightSegments(text: string, query: string): HighlightSegment[] {
  const needle = query.trim().toLowerCase();
  if (!needle) {
    return [{ text, match: false }];
  }
  const segments: HighlightSegment[] = [];
  const haystack = text.toLowerCase();
  let cursor = 0;
  while (cursor < text.length) {
    const index = haystack.indexOf(needle, cursor);
    if (index < 0) {
      segments.push({ text: text.slice(cursor), match: false });
      break;
    }
    if (index > cursor) {
      segments.push({ text: text.slice(cursor, index), match: false });
    }
    segments.push({ text: text.slice(index, index + needle.length), match: true });
    cursor = index + needle.length;
  }
  return segments.length ? segments : [{ text, match: false }];
}

export function parseAttributeEntries(value: unknown) {
  if (value === null || value === undefined || value === "") {
    return [];
  }
  let parsed: unknown = value;
  if (typeof parsed === "string") {
    const trimmed = parsed.trim();
    if (!trimmed.startsWith("{") || !trimmed.endsWith("}")) {
      return [];
    }
    try {
      parsed = JSON.parse(trimmed);
    } catch {
      return [];
    }
  }
  if (!parsed || typeof parsed !== "object" || Array.isArray(parsed)) {
    return [];
  }
  return Object.entries(parsed as Record<string, unknown>).map(([key, raw]) => ({
    key,
    value: formatAttributeValue(raw),
  }));
}

function formatAttributeValue(value: unknown) {
  if (value === null || value === undefined) {
    return "";
  }
  if (typeof value === "string") {
    return value;
  }
  if (typeof value === "object") {
    try {
      return JSON.stringify(value);
    } catch {
      return String(value);
    }
  }
  return String(value);
}

export function attributeFilterFor(
  key: string,
  value: string,
  operator: LogAttributeFilter["operator"] = "eq",
): LogAttributeFilter {
  return { key, operator, values: [value] };
}

export function formatCompactCount(value: number) {
  return new Intl.NumberFormat("zh-CN", { notation: "compact" }).format(value);
}

export function formatLogDetailValue(value: unknown) {
  if (value === null || value === undefined || value === "") {
    return "—";
  }
  if (typeof value === "string") {
    const trimmed = value.trim();
    if (
      (trimmed.startsWith("{") && trimmed.endsWith("}")) ||
      (trimmed.startsWith("[") && trimmed.endsWith("]"))
    ) {
      try {
        return JSON.stringify(JSON.parse(trimmed), null, 2);
      } catch {
        return value;
      }
    }
    return value;
  }
  try {
    return JSON.stringify(value, null, 2);
  } catch {
    return String(value);
  }
}
