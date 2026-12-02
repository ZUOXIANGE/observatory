export type TimeRange =
  { kind: "preset"; hours: number } | { kind: "custom"; from: string; to: string };

export const timeRangePresets: Array<{ hours: number; label: string }> = [
  { hours: 0.25, label: "最近 15 分钟" },
  { hours: 0.5, label: "最近 30 分钟" },
  { hours: 1, label: "最近 1 小时" },
  { hours: 6, label: "最近 6 小时" },
  { hours: 12, label: "最近 12 小时" },
  { hours: 24, label: "最近 24 小时" },
  { hours: 72, label: "最近 3 天" },
  { hours: 168, label: "最近 7 天" },
];

export const defaultTimeRange: TimeRange = { kind: "preset", hours: 1 };

const MAX_HOURS = 168;

export function clampHours(hours: number) {
  if (!Number.isFinite(hours) || hours <= 0) {
    return 1;
  }
  return Math.min(MAX_HOURS, hours);
}

export function resolveTimeRange(range: TimeRange, now = Date.now()) {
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

export function timeRangeToHours(range: TimeRange) {
  if (range.kind === "preset") {
    return clampHours(range.hours);
  }
  const from = Date.parse(range.from);
  const to = Date.parse(range.to);
  if (!Number.isFinite(from) || !Number.isFinite(to) || to <= from) {
    return 1;
  }
  return Math.min(MAX_HOURS, Math.max(0.25, (to - from) / (60 * 60 * 1000)));
}

export function timeRangeLabel(range: TimeRange) {
  if (range.kind === "custom") {
    return `${formatTimeRangePoint(range.from)} – ${formatTimeRangePoint(range.to)}`;
  }
  const preset = timeRangePresets.find((item) => item.hours === range.hours);
  if (preset) {
    return preset.label;
  }
  const hours = clampHours(range.hours);
  return hours < 1
    ? `最近 ${Math.round(hours * 60)} 分钟`
    : `最近 ${Number.isInteger(hours) ? hours : hours.toFixed(1)} 小时`;
}

export function formatTimeRangePoint(value: string | number | Date) {
  const date = toDate(value);
  if (!date) {
    return String(value);
  }
  return `${pad(date.getMonth() + 1)}-${pad(date.getDate())} ${pad(date.getHours())}:${pad(
    date.getMinutes(),
  )}`;
}

export function formatTimeRangeDateTime(value: string | number | Date) {
  const date = toDate(value);
  if (!date) {
    return String(value);
  }
  return `${date.getFullYear()}-${pad(date.getMonth() + 1)}-${pad(date.getDate())} ${pad(
    date.getHours(),
  )}:${pad(date.getMinutes())}`;
}

export function timeRangeNavigationParams(range: TimeRange) {
  return range.kind === "custom"
    ? { from: range.from, to: range.to }
    : { hours: clampHours(range.hours) };
}

export function readTimeRangeFromParams(params: URLSearchParams): TimeRange {
  const from = params.get("from");
  const to = params.get("to");
  if (from && to && Date.parse(to) > Date.parse(from)) {
    return { kind: "custom", from, to };
  }
  const hours = Number(params.get("hours"));
  return Number.isFinite(hours) && hours > 0
    ? { kind: "preset", hours: clampHours(hours) }
    : defaultTimeRange;
}

export function writeTimeRangeToParams(params: URLSearchParams, range: TimeRange) {
  params.delete("hours");
  params.delete("from");
  params.delete("to");
  if (range.kind === "custom") {
    params.set("from", range.from);
    params.set("to", range.to);
    return;
  }
  if (range.hours !== 1) {
    params.set("hours", String(range.hours));
  }
}

export function readTimeRangeFromDefinition(definition: Record<string, unknown>): TimeRange {
  const parsed = parseTimeRange(definition.timeRange);
  if (parsed) {
    return parsed;
  }
  const from = typeof definition.from === "string" ? definition.from : "";
  const to = typeof definition.to === "string" ? definition.to : "";
  if (from && to && Date.parse(to) > Date.parse(from)) {
    return { kind: "custom", from, to };
  }
  const hours = Number(definition.hours);
  return Number.isFinite(hours) && hours > 0
    ? { kind: "preset", hours: clampHours(hours) }
    : defaultTimeRange;
}

export function parseTimeRange(value: unknown): TimeRange | null {
  if (!value || typeof value !== "object") {
    if (typeof value === "string") {
      const hours = legacyRangeHours(value);
      return hours === null ? null : { kind: "preset", hours };
    }
    return null;
  }
  const candidate = value as Record<string, unknown>;
  if (candidate.kind === "custom") {
    const from = typeof candidate.from === "string" ? candidate.from : "";
    const to = typeof candidate.to === "string" ? candidate.to : "";
    if (from && to && Date.parse(to) > Date.parse(from)) {
      return { kind: "custom", from, to };
    }
    return null;
  }
  const hours = Number(candidate.hours);
  if (Number.isFinite(hours) && hours > 0) {
    return { kind: "preset", hours: clampHours(hours) };
  }
  return null;
}

export function hoursToNearestPreset(hours: number) {
  const target = clampHours(hours);
  let nearest = timeRangePresets[2].hours;
  let distance = Number.POSITIVE_INFINITY;
  for (const preset of timeRangePresets) {
    const delta = Math.abs(preset.hours - target);
    if (delta < distance) {
      nearest = preset.hours;
      distance = delta;
    }
  }
  return nearest;
}

function legacyRangeHours(value: string) {
  switch (value) {
    case "15m":
      return 0.25;
    case "30m":
      return 0.5;
    case "1h":
      return 1;
    case "6h":
      return 6;
    case "12h":
      return 12;
    case "24h":
      return 24;
    case "72h":
      return 72;
    case "7d":
      return 168;
    default:
      return null;
  }
}

function toDate(value: string | number | Date) {
  const date = value instanceof Date ? value : new Date(value);
  return Number.isNaN(date.getTime()) ? null : date;
}

function pad(value: number) {
  return String(value).padStart(2, "0");
}
