import { render, screen } from "@testing-library/react";
import { describe, expect, it } from "vitest";
import { TraceWaterfall } from "./TraceWaterfall";
import type { TraceResponse, TraceSpan } from "../../shared/types";

const root: TraceSpan = {
  traceId: "trace-1",
  spanId: "root",
  parentSpanId: null,
  spanName: "POST /orders",
  serviceName: "gateway",
  spanKind: "server",
  timestamp: "2026-11-28T00:00:00Z",
  durationNano: 200_000_000,
  timestampEnd: "2026-11-28T00:00:00.2Z",
  statusCode: "OK",
  statusMessage: null,
  spanAttributes: "{}",
  spanEvents: "[]",
  spanLinks: "[]",
  resourceAttributes: "{}",
  isOrphan: false,
};

const orphan: TraceSpan = {
  ...root,
  spanId: "orphan",
  parentSpanId: "missing",
  spanName: "async.audit.persist",
  timestamp: "2026-11-28T00:00:00.05Z",
  timestampEnd: "2026-11-28T00:00:00.08Z",
  isOrphan: true,
};

const trace: TraceResponse = {
  traceId: "trace-1",
  spans: [root, orphan],
  summary: {
    spanCount: 2,
    serviceCount: 1,
    errorCount: 0,
    startTime: root.timestamp,
    durationMs: 200,
  },
  truncated: false,
  warnings: [],
};

describe("TraceWaterfall", () => {
  it("renders orphan spans with a visible marker", () => {
    render(<TraceWaterfall trace={trace} />);
    expect(screen.getByText("孤儿 Span")).toBeInTheDocument();
    expect(screen.getByText("async.audit.persist")).toBeInTheDocument();
  });
});
