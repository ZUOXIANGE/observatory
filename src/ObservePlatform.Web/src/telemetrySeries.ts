import type { MultiChartSeries } from "./components/MultiSeriesChart";
import type { FormulaSeries } from "./metricExpression";
import { parseTelemetryTime } from "./telemetryTime";
import type { TelemetryQueryResult } from "./types";

export function buildResultSeries(
  result: TelemetryQueryResult | null | undefined,
  label: string
): MultiChartSeries[] {
  if (!result?.rows.length) {
    return [];
  }

  if (result.rows.some((row) => "series" in row)) {
    const groups = new Map<string, MultiChartSeries>();
    for (const row of result.rows) {
      const timestamp = parseTelemetryTime(
        row.timestamp ?? row.time ?? row.ts
      );
      const value = Number(row.value);
      if (!Number.isFinite(timestamp) || !Number.isFinite(value)) {
        continue;
      }
      const series = String(row.series || label);
      const name = `${label} · ${series}`;
      const group = groups.get(name) ?? { name, points: [] };
      group.points.push({
        timestamp,
        label: String(row.timestamp ?? ""),
        value
      });
      groups.set(name, group);
    }
    return [...groups.values()];
  }

  const columns = result.columns.length
    ? result.columns
    : Object.keys(result.rows[0] ?? {});
  const timeKey =
    columns.find((key) => /^(timestamp|time|ts)$/i.test(key)) ??
    columns.find((key) => /time|timestamp/i.test(key));
  const valueKey =
    columns.find((key) =>
      [
        "value",
        "value_double",
        "greptime_value",
        "count",
        "sum",
        "gauge"
      ].includes(key.toLowerCase())
    ) ??
    columns.find(
      (key) =>
        key !== timeKey &&
        result.rows.some(
          (row) =>
            row[key] !== null &&
            row[key] !== "" &&
            Number.isFinite(Number(row[key]))
        )
    );
  if (!timeKey || !valueKey) {
    return [];
  }

  const points = result.rows
    .map((row) => {
      const timestamp = parseTelemetryTime(row[timeKey]);
      return {
        timestamp,
        label: String(row[timeKey] ?? ""),
        value: Number(row[valueKey])
      };
    })
    .filter(
      (point) =>
        Number.isFinite(point.timestamp) && Number.isFinite(point.value)
    )
    .sort((left, right) => left.timestamp - right.timestamp);
  return points.length
    ? [{ name: `${label} · ${valueKey}`, points }]
    : [];
}

export function aggregateResultSeries(
  result: TelemetryQueryResult | null | undefined,
  label: string
): FormulaSeries {
  const series = buildResultSeries(result, label);
  if (series.length <= 1) {
    return {
      name: label,
      points: (series[0]?.points ?? []).map((point) => ({ ...point }))
    };
  }

  const values = new Map<number, { label: string; value: number }>();
  for (const item of series) {
    for (const point of item.points) {
      const current = values.get(point.timestamp);
      values.set(point.timestamp, {
        label: current?.label ?? point.label,
        value: (current?.value ?? 0) + point.value
      });
    }
  }
  return {
    name: label,
    points: [...values.entries()]
      .sort(([left], [right]) => left - right)
      .map(([timestamp, point]) => ({
        timestamp,
        label: point.label,
        value: point.value
      }))
  };
}
