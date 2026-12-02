import type { TelemetryRow } from "../../shared/types";
import { parseTelemetryTime } from "../../shared/telemetryTime";

export type LogHistogramBucket = {
  start: number;
  end: number;
  label: string;
  count: number;
  errors: number;
  warnings: number;
  percent: number;
};

export function histogramBucketCount(hours: number) {
  return Math.min(48, Math.max(12, Math.round(Math.max(0.25, hours) * 4)));
}

export function histogramIntervalMinutes(hours: number) {
  const bucketCount = histogramBucketCount(hours);
  return Math.max(1, Math.ceil(Math.max(1, Math.round(hours * 60)) / bucketCount));
}

export function buildHistogram(rows: TelemetryRow[], hours: number, to = Date.now()) {
  const bucketCount = histogramBucketCount(hours);
  const end = Number.isFinite(to) && to > 0 ? to : Date.now();
  const range = Math.max(1, hours) * 60 * 60 * 1000;
  const start = end - range;
  const span = range / bucketCount;
  const counts = Array.from({ length: bucketCount }, () => ({
    count: 0,
    errors: 0,
    warnings: 0,
  }));
  for (const row of rows) {
    const timestamp = parseTelemetryTime(row.ts);
    if (!Number.isFinite(timestamp)) {
      continue;
    }
    const index = Math.trunc((timestamp - start) / span);
    if (index < 0 || index >= bucketCount) {
      continue;
    }
    counts[index].count++;
    const severity = String(row.severity ?? "").toLowerCase();
    if (severity === "error") {
      counts[index].errors++;
    } else if (severity === "warn" || severity === "warning") {
      counts[index].warnings++;
    }
  }
  const maximumCount = Math.max(...counts.map((item) => item.count), 1);
  return {
    bucketLabel: `${bucketCount} 个时间桶 · 按查询时间范围`,
    buckets: counts.map((item, index) => ({
      ...item,
      start: start + index * span,
      end: start + (index + 1) * span,
      percent: (item.count / maximumCount) * 100,
      label: new Date(start + index * span).toLocaleTimeString(),
    })),
  };
}

export function buildAggregatedHistogram(
  rows: TelemetryRow[],
  hours: number,
  from: number,
  to: number,
) {
  const bucketCount = histogramBucketCount(hours);
  const start = Number.isFinite(from) ? from : Date.now() - hours * 60 * 60 * 1000;
  const end = Number.isFinite(to) && to > start ? to : start + Math.max(1, hours) * 60 * 60 * 1000;
  const span = Math.max(end - start, 1) / bucketCount;
  const counts = Array.from({ length: bucketCount }, () => ({
    count: 0,
    errors: 0,
    warnings: 0,
  }));
  for (const row of rows) {
    const timestamp = parseTelemetryTime(row.bucket);
    const index = Math.trunc((timestamp - start) / span);
    if (!Number.isFinite(timestamp) || index < 0 || index >= bucketCount) {
      continue;
    }
    counts[index].count += Number(row.total ?? 0);
    counts[index].errors += Number(row.errors ?? 0);
    counts[index].warnings += Number(row.warnings ?? 0);
  }
  const maximumCount = Math.max(...counts.map((item) => item.count), 1);
  return {
    bucketLabel: `${bucketCount} 个时间桶 · 服务端聚合 · 按查询时间范围`,
    buckets: counts.map((item, index) => ({
      ...item,
      start: start + index * span,
      end: start + (index + 1) * span,
      percent: (item.count / maximumCount) * 100,
      label: new Date(start + index * span).toLocaleTimeString(),
    })),
  };
}

export function buildServerHistogram(
  rows: TelemetryRow[],
  from: number,
  to: number,
  now = Date.now(),
) {
  const start = Number.isFinite(from) ? from : now - 60 * 60 * 1000;
  const end = Number.isFinite(to) && to > start ? to : now;
  const hours = Math.max(0.25, (end - start) / (60 * 60 * 1000));
  const result = buildAggregatedHistogram(rows, hours, start, end);
  const maximumCount = result.buckets.reduce((max, bucket) => Math.max(max, bucket.count), 0);
  const total = result.buckets.reduce((sum, bucket) => sum + bucket.count, 0);
  return {
    buckets: result.buckets as LogHistogramBucket[],
    bucketLabel: result.bucketLabel,
    maximumCount,
    total,
    intervalMinutes: histogramIntervalMinutes(hours),
    spanMs: Math.max(end - start, 1),
  };
}
