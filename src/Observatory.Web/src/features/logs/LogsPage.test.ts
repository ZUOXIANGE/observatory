import { describe, expect, it } from "vitest";
import {
  buildAggregatedHistogram,
  buildHistogram,
  formatLogDetailValue,
  histogramIntervalMinutes,
} from "./LogsPage";
import type { TelemetryRow } from "../../shared/types";

describe("buildHistogram", () => {
  it("places GreptimeDB nanosecond timestamp strings into populated buckets", () => {
    const now = Date.UTC(2026, 10, 29, 1, 30);
    const rows = [
      {
        ts: String(BigInt(now - 10 * 60_000) * 1_000_000n),
        severity: "info",
      },
      {
        ts: String(BigInt(now - 2 * 60_000) * 1_000_000n),
        severity: "error",
      },
    ] as TelemetryRow[];

    const histogram = buildHistogram(rows, 1, now);

    expect(histogram.buckets.reduce((sum, bucket) => sum + bucket.count, 0)).toBe(2);
    expect(histogram.buckets.some((bucket) => bucket.errors === 1)).toBe(true);
    expect(histogram.buckets.every((bucket) => bucket.label)).toBe(true);
  });

  it("renders server-side aggregate counts instead of the capped log rows", () => {
    const from = Date.UTC(2026, 10, 29, 1, 0, 0);
    const to = Date.UTC(2026, 10, 29, 2, 0, 0);
    const histogram = buildAggregatedHistogram(
      [
        {
          bucket: String((from + 5 * 60_000) * 1_000_000),
          total: "1200",
          errors: "3",
          warnings: "8",
        },
        {
          bucket: String((from + 35 * 60_000) * 1_000_000),
          total: "800",
          errors: "0",
          warnings: "2",
        },
      ],
      1,
      from,
      to,
    );

    expect(histogram.buckets.reduce((sum, bucket) => sum + bucket.count, 0)).toBe(2000);
    expect(histogram.buckets.some((bucket) => bucket.errors === 3)).toBe(true);
    expect(histogramIntervalMinutes(1)).toBe(5);
  });
});

describe("formatLogDetailValue", () => {
  it("pretty-prints serialized log attributes", () => {
    expect(formatLogDetailValue('{"http.status_code":200}')).toBe(
      '{\n  "http.status_code": 200\n}',
    );
  });

  it("keeps plain text and reports empty values", () => {
    expect(formatLogDetailValue("plain log attribute")).toBe("plain log attribute");
    expect(formatLogDetailValue(null)).toBe("—");
  });
});
