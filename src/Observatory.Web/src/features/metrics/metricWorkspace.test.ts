import { describe, expect, it } from "vitest";
import {
  buildMetricSql,
  createMetricQuery,
  deserializeMetricView,
  promqlStepSeconds,
  rewriteSqlTimeRange,
  serializeMetricView,
} from "./metricWorkspace";

const customRange = {
  kind: "custom" as const,
  from: "2026-12-01T10:00:00.000Z",
  to: "2026-12-01T12:00:00.000Z",
};

describe("metricWorkspace time ranges", () => {
  it("builds preset SQL with an interval predicate", () => {
    const sql = buildMetricSql("http_requests", "timestamp", { kind: "preset", hours: 6 });

    expect(sql).toContain("WHERE timestamp >= now() - INTERVAL '6 hour'");
    expect(sql).toContain("ORDER BY timestamp DESC");
  });

  it("builds custom SQL with explicit timestamps", () => {
    const sql = buildMetricSql("http_requests", "timestamp", customRange);

    expect(sql).toContain(
      "WHERE timestamp >= TIMESTAMP '2026-12-01 10:00:00' AND timestamp < TIMESTAMP '2026-12-01 12:00:00'",
    );
  });

  it("rewrites interval and explicit predicates when the range changes", () => {
    const presetSql = "SELECT * FROM http_requests WHERE timestamp >= now() - INTERVAL '1 hour'";
    const customSql = rewriteSqlTimeRange(presetSql, "timestamp", customRange);
    expect(customSql).toContain("TIMESTAMP '2026-12-01 10:00:00'");

    const back = rewriteSqlTimeRange(customSql, "timestamp", { kind: "preset", hours: 24 });
    expect(back).toContain("INTERVAL '24 hour'");
    expect(back).not.toContain("TIMESTAMP");
  });

  it("leaves SQL without a recognizable time predicate unchanged", () => {
    const sql = "SELECT * FROM http_requests WHERE service_name = 'checkout'";
    expect(rewriteSqlTimeRange(sql, "timestamp", customRange)).toBe(sql);
  });

  it("parses legacy saved view ranges", () => {
    const view = deserializeMetricView({
      version: 2,
      queries: [{ label: "A", mode: "sql", sql: "SELECT 1", promql: "", table: "" }],
      formula: "",
      range: "24h",
      activeLabel: "A",
    });

    expect(view?.range).toEqual({ kind: "preset", hours: 24 });
  });

  it("serializes the shared time range object", () => {
    const view = serializeMetricView([createMetricQuery("A")], "", customRange, "A");
    expect(view.range).toEqual(customRange);
  });

  it("derives a PromQL step from the range", () => {
    expect(promqlStepSeconds({ kind: "preset", hours: 0.25 })).toBe(15);
    expect(promqlStepSeconds({ kind: "preset", hours: 1 })).toBe(30);
    expect(promqlStepSeconds({ kind: "preset", hours: 168 })).toBe(1800);
  });
});
