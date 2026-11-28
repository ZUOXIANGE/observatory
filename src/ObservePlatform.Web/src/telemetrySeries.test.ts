import { describe, expect, it } from "vitest";
import {
  aggregateResultSeries,
  buildResultSeries
} from "./telemetrySeries";
import type { TelemetryQueryResult } from "./types";

const result: TelemetryQueryResult = {
  templateId: "sql",
  columns: ["greptime_timestamp", "greptime_value"],
  rows: [
    {
      greptime_timestamp: "1795869344696",
      greptime_value: 2
    },
    {
      greptime_timestamp: "1795869349696",
      greptime_value: 4
    }
  ],
  truncated: false
};

describe("telemetrySeries", () => {
  it("builds chart series from numeric Greptime timestamps", () => {
    const series = buildResultSeries(result, "A");

    expect(series).toHaveLength(1);
    expect(series[0].points.map((point) => point.timestamp)).toEqual([
      1795869344696,
      1795869349696
    ]);
  });

  it("aggregates multiple labels for a formula input", () => {
    const aggregate = aggregateResultSeries(
      {
        ...result,
        columns: ["timestamp", "value", "series"],
        rows: [
          { timestamp: "2026-11-28T14:00:00Z", value: 2, series: "a" },
          { timestamp: "2026-11-28T14:00:00Z", value: 3, series: "b" }
        ]
      },
      "B"
    );

    expect(aggregate.points).toHaveLength(1);
    expect(aggregate.points[0].value).toBe(5);
  });
});
