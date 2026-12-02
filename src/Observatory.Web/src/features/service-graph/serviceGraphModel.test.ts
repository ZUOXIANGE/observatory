import { describe, expect, it } from "vitest";
import {
  edgeId,
  formatPercent,
  referenceP95,
  resolveHealth,
  summarizeEdges,
  type ServiceGraphEdge,
  type ServiceGraphNode,
} from "./serviceGraphModel";

function edge(overrides: Partial<ServiceGraphEdge>): ServiceGraphEdge {
  return {
    source: "a",
    target: "b",
    calls: 10,
    errors: 0,
    errorRate: 0,
    averageDurationMs: 20,
    p95DurationMs: 40,
    throughput: 0.1,
    ...overrides,
  };
}

function node(overrides: Partial<ServiceGraphNode>): ServiceGraphNode {
  return {
    name: "a",
    spanCount: 10,
    errors: 0,
    errorRate: 0,
    averageDurationMs: 20,
    p95DurationMs: 40,
    inboundCalls: 0,
    outboundCalls: 0,
    ...overrides,
  };
}

describe("serviceGraphModel", () => {
  it("weights edge averages by call volume", () => {
    const summary = summarizeEdges([
      edge({ calls: 90, averageDurationMs: 10, p95DurationMs: 20 }),
      edge({ calls: 10, averageDurationMs: 110, p95DurationMs: 220, errors: 5 }),
    ]);

    expect(summary.calls).toBe(100);
    expect(summary.errors).toBe(5);
    expect(summary.errorRate).toBeCloseTo(0.05);
    expect(summary.averageDurationMs).toBeCloseTo(20);
    expect(summary.p95DurationMs).toBeCloseTo(40);
  });

  it("returns zeroed totals for an empty graph", () => {
    expect(summarizeEdges([])).toEqual({
      calls: 0,
      errors: 0,
      errorRate: 0,
      averageDurationMs: 0,
      p95DurationMs: 0,
    });
  });

  it("flags health from error rate and latency", () => {
    expect(resolveHealth(0, 100, 200)).toBe("ok");
    expect(resolveHealth(0.02, 100, 200)).toBe("warn");
    expect(resolveHealth(0.08, 100, 200)).toBe("error");
    expect(resolveHealth(0, 700, 200)).toBe("warn");
  });

  it("computes a span-weighted reference p95", () => {
    expect(
      referenceP95([
        node({ spanCount: 90, p95DurationMs: 100 }),
        node({ spanCount: 10, p95DurationMs: 600 }),
      ]),
    ).toBeCloseTo(150);
  });

  it("formats ids and percentages", () => {
    expect(edgeId(edge({ source: "gateway", target: "api" }))).toBe("gateway→api");
    expect(formatPercent(0.0234)).toBe("2.3%");
    expect(formatPercent(0.2)).toBe("20%");
  });
});
