export function formatNumber(value: number, maximumFractionDigits = 0) {
  return new Intl.NumberFormat("zh-CN", { maximumFractionDigits }).format(value);
}

export function formatDuration(durationMs: number) {
  if (!Number.isFinite(durationMs)) {
    return "—";
  }
  if (durationMs < 1) {
    return `${Math.round(durationMs * 1000)} μs`;
  }
  if (durationMs < 1000) {
    return `${durationMs.toFixed(durationMs < 10 ? 1 : 0)} ms`;
  }
  return `${(durationMs / 1000).toFixed(2)} s`;
}

export function formatTimestamp(value: unknown) {
  if (
    typeof value !== "string" &&
    typeof value !== "number" &&
    !(value instanceof Date)
  ) {
    return "—";
  }
  const numericDate =
    typeof value === "number"
      ? new Date(
          value > 1_000_000_000_000_000
            ? value / 1_000_000
            : value > 1_000_000_000_000
              ? value
              : value * 1000
        )
      : null;
  const raw = numericDate ?? value;
  const normalized =
    typeof raw === "string"
      ? raw.includes(" ")
        ? `${raw.replace(" ", "T")}${/[zZ]|[+-]\d\d:\d\d$/.test(raw) ? "" : "Z"}`
        : raw
      : raw;
  const date = normalized instanceof Date ? normalized : new Date(normalized);
  if (Number.isNaN(date.getTime())) {
    return String(value);
  }
  return new Intl.DateTimeFormat("zh-CN", {
    month: "2-digit",
    day: "2-digit",
    hour: "2-digit",
    minute: "2-digit",
    second: "2-digit",
    hour12: false
  }).format(date);
}

export function timeRange(hours = 1) {
  const to = new Date();
  const from = new Date(to.getTime() - hours * 60 * 60 * 1000);
  return { from: from.toISOString(), to: to.toISOString() };
}

export function parseJson(value: string | null) {
  if (!value) {
    return null;
  }
  try {
    return JSON.parse(value) as unknown;
  } catch {
    return value;
  }
}

