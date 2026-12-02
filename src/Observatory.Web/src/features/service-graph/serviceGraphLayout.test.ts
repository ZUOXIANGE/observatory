import { describe, expect, it } from "vitest";
import { layoutServiceGraph } from "./serviceGraphLayout";
import type { ServiceGraphEdge, ServiceGraphNode } from "./serviceGraphModel";

function node(name: string): ServiceGraphNode {
  return {
    name,
    spanCount: 10,
    errors: 0,
    errorRate: 0,
    averageDurationMs: 20,
    p95DurationMs: 40,
    inboundCalls: 0,
    outboundCalls: 0,
  };
}

function edge(source: string, target: string): ServiceGraphEdge {
  return {
    source,
    target,
    calls: 10,
    errors: 0,
    errorRate: 0,
    averageDurationMs: 20,
    p95DurationMs: 40,
    throughput: 0.1,
  };
}

describe("layoutServiceGraph", () => {
  it("returns an empty layout when there are no nodes", () => {
    const layout = layoutServiceGraph([], []);
    expect(layout.positions.size).toBe(0);
    expect(layout.layerCount).toBe(0);
  });

  it("places a linear chain in successive layers", () => {
    const layout = layoutServiceGraph(
      [node("gateway"), node("api"), node("db")],
      [edge("gateway", "api"), edge("api", "db")],
    );

    expect(layout.positions.get("gateway")?.layer).toBe(0);
    expect(layout.positions.get("api")?.layer).toBe(1);
    expect(layout.positions.get("db")?.layer).toBe(2);
    expect(layout.positions.get("gateway")!.x).toBeLessThan(layout.positions.get("api")!.x);
    expect(layout.positions.get("api")!.x).toBeLessThan(layout.positions.get("db")!.x);
  });

  it("keeps services inside a cycle on the same layer", () => {
    const layout = layoutServiceGraph(
      [node("a"), node("b"), node("c")],
      [edge("a", "b"), edge("b", "a"), edge("b", "c")],
    );

    expect(layout.positions.get("a")?.layer).toBe(0);
    expect(layout.positions.get("b")?.layer).toBe(0);
    expect(layout.positions.get("c")?.layer).toBe(1);
  });

  it("puts isolated services on the first layer", () => {
    const layout = layoutServiceGraph([node("lonely"), node("a"), node("b")], [edge("a", "b")]);

    expect(layout.positions.get("lonely")?.layer).toBe(0);
    expect(layout.positions.get("a")?.layer).toBe(0);
    expect(layout.positions.get("b")?.layer).toBe(1);
  });

  it("ignores edges that reference unknown services", () => {
    const layout = layoutServiceGraph([node("a")], [edge("a", "missing")]);

    expect(layout.positions.get("a")?.layer).toBe(0);
    expect(layout.layerCount).toBe(1);
  });
});
