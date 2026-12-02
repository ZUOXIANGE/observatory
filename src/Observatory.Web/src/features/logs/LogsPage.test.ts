import { describe, expect, it } from "vitest";
import {
  highlightSegments,
  formatLogDetailValue,
  parseAttributeEntries,
  resolveLogTimeRange,
  severityCountsFromRow,
} from "./logFormatting";
import {
  buildAggregatedHistogram,
  buildHistogram,
  buildServerHistogram,
  histogramIntervalMinutes,
} from "./logHistogram";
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

describe("resolveLogTimeRange", () => {
  it("keeps valid custom ranges and falls back for invalid ones", () => {
    const custom = resolveLogTimeRange({
      kind: "custom",
      from: "2026-12-01T00:00:00.000Z",
      to: "2026-12-01T01:00:00.000Z",
    });
    expect(custom.from).toBe("2026-12-01T00:00:00.000Z");
    expect(custom.to).toBe("2026-12-01T01:00:00.000Z");

    const fallback = resolveLogTimeRange(
      { kind: "custom", from: "2026-12-01T02:00:00.000Z", to: "2026-12-01T01:00:00.000Z" },
      Date.UTC(2026, 11, 1, 2, 0, 0),
    );
    expect(Date.parse(fallback.to) - Date.parse(fallback.from)).toBe(60 * 60 * 1000);
  });
});

describe("buildServerHistogram", () => {
  it("maps aggregated buckets onto the applied time window", () => {
    const from = Date.UTC(2026, 11, 1, 0, 0, 0);
    const to = from + 60 * 60 * 1000;
    const histogram = buildServerHistogram(
      [{ bucket: String(from * 1_000_000), total: "12", errors: "2", warnings: "3" }],
      from,
      to,
    );

    expect(histogram.total).toBe(12);
    expect(histogram.buckets[0].start).toBe(from);
    expect(histogram.buckets[0].errors).toBe(2);
    expect(histogram.buckets[0].warnings).toBe(3);
  });
});

describe("highlightSegments", () => {
  it("marks case-insensitive matches and keeps the full text", () => {
    const segments = highlightSegments("Timeout at Payment", "timeout");
    expect(segments.map((segment) => segment.text).join("")).toBe("Timeout at Payment");
    expect(segments.filter((segment) => segment.match)).toHaveLength(1);
    expect(segments.find((segment) => segment.match)?.text).toBe("Timeout");
  });
});

describe("severityCountsFromRow", () => {
  it("reads backend severity counters and tolerates missing columns", () => {
    expect(
      severityCountsFromRow({
        errors: "4",
        warnings: 2,
        infos: "10",
      }),
    ).toEqual({ error: 4, warn: 2, info: 10, debug: 0, trace: 0, fatal: 0, other: 0 });
  });
});

describe("parseAttributeEntries", () => {
  it("turns serialized attribute objects into key/value rows", () => {
    expect(parseAttributeEntries('{"http.status_code":200,"retry":false}')).toEqual([
      { key: "http.status_code", value: "200" },
      { key: "retry", value: "false" },
    ]);
    expect(parseAttributeEntries("plain text")).toEqual([]);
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
