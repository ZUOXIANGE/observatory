import { describe, expect, it } from "vitest";
import {
  hoursToNearestPreset,
  parseTimeRange,
  readTimeRangeFromDefinition,
  readTimeRangeFromParams,
  resolveTimeRange,
  timeRangeLabel,
  timeRangeNavigationParams,
  timeRangeToHours,
  writeTimeRangeToParams,
} from "./timeRange";

describe("timeRange", () => {
  it("resolves presets relative to the provided clock", () => {
    const now = Date.parse("2026-12-02T10:00:00Z");
    const range = resolveTimeRange({ kind: "preset", hours: 6 }, now);

    expect(range.from).toBe("2026-12-02T04:00:00.000Z");
    expect(range.to).toBe("2026-12-02T10:00:00.000Z");
  });

  it("keeps valid custom ranges and falls back for invalid ones", () => {
    const custom = resolveTimeRange({
      kind: "custom",
      from: "2026-12-01T10:00:00.000Z",
      to: "2026-12-01T12:00:00.000Z",
    });
    expect(custom.from).toBe("2026-12-01T10:00:00.000Z");
    expect(custom.to).toBe("2026-12-01T12:00:00.000Z");

    const fallback = resolveTimeRange(
      { kind: "custom", from: "bad", to: "worse" },
      Date.parse("2026-12-02T10:00:00Z"),
    );
    expect(fallback.from).toBe("2026-12-02T09:00:00.000Z");
    expect(fallback.to).toBe("2026-12-02T10:00:00.000Z");
  });

  it("computes hours for custom ranges", () => {
    expect(
      timeRangeToHours({
        kind: "custom",
        from: "2026-12-01T10:00:00.000Z",
        to: "2026-12-01T12:30:00.000Z",
      }),
    ).toBeCloseTo(2.5);
    expect(timeRangeToHours({ kind: "preset", hours: 24 })).toBe(24);
  });

  it("round-trips URL parameters", () => {
    const params = new URLSearchParams();
    writeTimeRangeToParams(params, {
      kind: "custom",
      from: "2026-12-01T10:00:00.000Z",
      to: "2026-12-01T12:00:00.000Z",
    });
    expect(params.get("from")).toBe("2026-12-01T10:00:00.000Z");
    expect(readTimeRangeFromParams(params)).toEqual({
      kind: "custom",
      from: "2026-12-01T10:00:00.000Z",
      to: "2026-12-01T12:00:00.000Z",
    });

    const presetParams = new URLSearchParams("hours=24");
    expect(readTimeRangeFromParams(presetParams)).toEqual({ kind: "preset", hours: 24 });
    expect(readTimeRangeFromParams(new URLSearchParams())).toEqual({
      kind: "preset",
      hours: 1,
    });
  });

  it("parses legacy and structured definitions", () => {
    expect(parseTimeRange("7d")).toEqual({ kind: "preset", hours: 168 });
    expect(parseTimeRange({ kind: "preset", hours: 6 })).toEqual({ kind: "preset", hours: 6 });
    expect(
      readTimeRangeFromDefinition({
        from: "2026-12-01T10:00:00.000Z",
        to: "2026-12-01T11:00:00.000Z",
      }),
    ).toEqual({
      kind: "custom",
      from: "2026-12-01T10:00:00.000Z",
      to: "2026-12-01T11:00:00.000Z",
    });
    expect(readTimeRangeFromDefinition({ hours: 24 })).toEqual({ kind: "preset", hours: 24 });
  });

  it("provides labels and navigation parameters", () => {
    expect(timeRangeLabel({ kind: "preset", hours: 1 })).toBe("最近 1 小时");
    expect(
      timeRangeNavigationParams({
        kind: "custom",
        from: "2026-12-01T10:00:00.000Z",
        to: "2026-12-01T11:00:00.000Z",
      }),
    ).toEqual({ from: "2026-12-01T10:00:00.000Z", to: "2026-12-01T11:00:00.000Z" });
    expect(hoursToNearestPreset(5)).toBe(6);
    expect(hoursToNearestPreset(30)).toBe(24);
  });
});
