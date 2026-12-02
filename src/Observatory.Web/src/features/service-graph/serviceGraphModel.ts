export type ServiceGraphEdge = {
  source: string;
  target: string;
  calls: number;
  errors: number;
  errorRate: number;
  averageDurationMs: number;
  p95DurationMs: number;
  throughput: number;
};

export type ServiceGraphNode = {
  name: string;
  spanCount: number;
  errors: number;
  errorRate: number;
  averageDurationMs: number;
  p95DurationMs: number;
  inboundCalls: number;
  outboundCalls: number;
};

export type ServiceGraphResponse = {
  nodes: ServiceGraphNode[];
  edges: ServiceGraphEdge[];
};

export type GraphSelection = {
  kind: "node" | "edge";
  id: string;
};

export type Health = "ok" | "warn" | "error";

export const HEALTH_COLORS: Record<Health, string> = {
  ok: "#367b5d",
  warn: "#b47b24",
  error: "#ba4b3c",
};

export const HEALTH_LABELS: Record<Health, string> = {
  ok: "正常",
  warn: "警告",
  error: "错误",
};

export function edgeId(edge: Pick<ServiceGraphEdge, "source" | "target">) {
  return `${edge.source}→${edge.target}`;
}

export function resolveHealth(
  errorRate: number,
  p95DurationMs: number,
  referenceP95Ms: number,
): Health {
  if (errorRate >= 0.05) {
    return "error";
  }
  if (errorRate >= 0.01) {
    return "warn";
  }
  if (referenceP95Ms > 0 && p95DurationMs > Math.max(referenceP95Ms * 2, 300)) {
    return "warn";
  }
  return "ok";
}

export function referenceP95(nodes: ServiceGraphNode[]) {
  const spans = nodes.reduce((sum, node) => sum + node.spanCount, 0);
  if (spans === 0) {
    return 0;
  }
  return nodes.reduce((sum, node) => sum + node.p95DurationMs * node.spanCount, 0) / spans;
}

export function summarizeEdges(edges: ServiceGraphEdge[]) {
  const calls = edges.reduce((sum, edge) => sum + edge.calls, 0);
  const errors = edges.reduce((sum, edge) => sum + edge.errors, 0);
  const averageDurationMs =
    calls === 0
      ? 0
      : edges.reduce((sum, edge) => sum + edge.averageDurationMs * edge.calls, 0) / calls;
  const p95DurationMs =
    calls === 0 ? 0 : edges.reduce((sum, edge) => sum + edge.p95DurationMs * edge.calls, 0) / calls;
  return {
    calls,
    errors,
    errorRate: calls === 0 ? 0 : errors / calls,
    averageDurationMs,
    p95DurationMs,
  };
}

export function formatCompact(value: number) {
  if (value >= 1_000_000) {
    return `${(value / 1_000_000).toFixed(1)}M`;
  }
  if (value >= 1_000) {
    return `${(value / 1_000).toFixed(1)}k`;
  }
  return String(Math.round(value));
}

export function formatPercent(rate: number) {
  if (!Number.isFinite(rate)) {
    return "0%";
  }
  return `${(rate * 100).toFixed(rate >= 0.1 ? 0 : 1)}%`;
}
