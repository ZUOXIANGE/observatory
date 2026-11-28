export function parseTelemetryTime(value: unknown) {
  if (typeof value === "number" && Number.isFinite(value)) {
    return normalizeEpoch(value);
  }
  const text = String(value ?? "").trim();
  if (/^\d+(?:\.\d+)?$/.test(text)) {
    return normalizeEpoch(Number(text));
  }
  return Date.parse(text);
}

function normalizeEpoch(value: number) {
  const absolute = Math.abs(value);
  if (absolute >= 1e17) {
    return value / 1_000_000;
  }
  if (absolute >= 1e14) {
    return value / 1_000;
  }
  if (absolute >= 1e11) {
    return value;
  }
  return value * 1_000;
}
