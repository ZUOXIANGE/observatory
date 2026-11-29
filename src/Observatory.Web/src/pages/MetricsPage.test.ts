import { describe, expect, it } from "vitest";
import { pickDefaultMetricTable } from "./MetricsPage";

describe("pickDefaultMetricTable", () => {
  it("prefers the populated trace metric over alphabetically earlier runtime tables", () => {
    expect(
      pickDefaultMetricTable([
        "aspnetcore_memory_pool_allocated_bytes_total",
        "demo_business_orders_total",
        "traces_span_metrics_calls_total"
      ])
    ).toBe("traces_span_metrics_calls_total");
  });

  it("does not prefer Demo metrics and then falls back to the first table", () => {
    expect(
      pickDefaultMetricTable([
        "aspnetcore_routing_match_attempts_total",
        "demo_ad_requests_total"
      ])
    ).toBe("aspnetcore_routing_match_attempts_total");
    expect(
      pickDefaultMetricTable([
        "aspnetcore_routing_match_attempts_total"
      ])
    ).toBe("aspnetcore_routing_match_attempts_total");
  });
});
