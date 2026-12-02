import { describe, expect, it } from "vitest";
import type { TraceSpan } from "../../shared/types";
import { computeTraceTiming } from "./traceTiming";

const base = new Date("2026-11-28T00:00:00Z").getTime();

function span(
  spanId: string,
  parentSpanId: string | null,
  startMs: number,
  durationMs: number,
): TraceSpan {
  return {
    traceId: "trace-1",
    spanId,
    parentSpanId,
    spanName: spanId,
    serviceName: "svc",
    spanKind: "internal",
    timestamp: new Date(base + startMs).toISOString(),
    durationNano: durationMs * 1_000_000,
    timestampEnd: new Date(base + startMs + durationMs).toISOString(),
    statusCode: "OK",
    statusMessage: null,
    spanAttributes: null,
    spanEvents: null,
    spanLinks: null,
    resourceAttributes: null,
    isOrphan: false,
  };
}

describe("computeTraceTiming", () => {
  it("returns zeros for an empty trace", () => {
    const timing = computeTraceTiming([]);
    expect(timing.spanCount).toBe(0);
    expect(timing.elapsedMs).toBe(0);
    expect(timing.coveragePercent).toBe(0);
    expect(timing.hotspots).toEqual([]);
  });

  it("subtracts child coverage from parent self time", () => {
    const timing = computeTraceTiming([span("root", null, 0, 100), span("child", "root", 10, 40)]);

    expect(timing.elapsedMs).toBe(100);
    expect(timing.summedSelfMs).toBe(100);
    expect(timing.overlapExcessMs).toBe(0);
    expect(timing.uncoveredMs).toBe(0);
    expect(timing.peakConcurrency).toBe(1);
    expect(timing.hotspots.map((item) => item.span.spanId)).toEqual(["root", "child"]);
    expect(timing.hotspots[0].selfMs).toBe(60);
  });

  it("counts parallel siblings as overlap excess", () => {
    const timing = computeTraceTiming([span("a", null, 0, 100), span("b", null, 50, 100)]);

    expect(timing.elapsedMs).toBe(150);
    expect(timing.summedSelfMs).toBe(200);
    expect(timing.overlapExcessMs).toBe(50);
    expect(timing.uncoveredMs).toBe(0);
    expect(timing.peakConcurrency).toBe(2);
  });

  it("reports gaps with no span coverage", () => {
    const timing = computeTraceTiming([span("a", null, 0, 10), span("b", null, 50, 10)]);

    expect(timing.elapsedMs).toBe(60);
    expect(timing.summedSelfMs).toBe(20);
    expect(timing.uncoveredMs).toBe(40);
    expect(timing.coveragePercent).toBeCloseTo((20 / 60) * 100, 5);
  });

  it("clips children that extend past the parent", () => {
    const timing = computeTraceTiming([span("root", null, 0, 100), span("child", "root", 50, 150)]);

    expect(timing.elapsedMs).toBe(200);
    expect(timing.summedSelfMs).toBe(200);
    expect(timing.overlapExcessMs).toBe(0);
    expect(timing.uncoveredMs).toBe(0);
  });
});
