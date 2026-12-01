import { describe, expect, it } from "vitest";
import { parseDefinition } from "./pages/DashboardEditorPage";
import {
  buildDashboardTemplateDefinition,
  dashboardPanelPresets,
  dashboardTemplates
} from "./dashboardTemplates";

describe("built-in dashboard templates", () => {
  it("ships five useful templates plus a blank starting point", () => {
    const builtIns = dashboardTemplates.filter(
      (template) => template.id !== "blank"
    );

    expect(dashboardTemplates).toHaveLength(10);
    expect(builtIns.map((template) => template.name)).toEqual([
      "租户总览",
      "服务 RED",
      "日志分析",
      "链路性能",
      "运行时与依赖",
      "QPS 分析",
      "接口性能",
      "数据库与消息",
      "平台自监控"
    ]);
    expect(builtIns.every((template) => template.panels.length >= 6)).toBe(
      true
    );
    expect(
      builtIns.flatMap((template) => template.panels).some(
        (panel) => panel.type === "bar"
      )
    ).toBe(true);
    expect(
      builtIns.flatMap((template) => template.panels).some(
        (panel) => panel.type === "gauge"
      )
    ).toBe(true);
    for (const template of builtIns) {
      expect(new Set(template.panels.map((panel) => panel.id)).size).toBe(
        template.panels.length
      );
      expect(
        template.panels.every((panel) =>
          panel.queries.every((query) =>
            query.sql.includes("${__hours}")
          )
        )
      ).toBe(true);
    }
  });

  it("round-trips template panels and preserves visualization metadata", () => {
    const definition = buildDashboardTemplateDefinition(
      "service-red",
      "Checkout RED",
      "服务健康"
    );
    const parsed = parseDefinition(JSON.stringify(definition));

    expect(definition.metadata.name).toBe("checkout-red");
    expect(definition.metadata.labels["observatory.template"]).toBe(
      "service-red"
    );
    expect(parsed.folder).toBe("服务健康");
    expect(parsed.panels).toHaveLength(7);
    expect(parsed.panels.find((panel) => panel.id === "red-error-rate")?.unit).toBe(
      "%"
    );
    expect(
      parsed.panels.find((panel) => panel.id === "red-error-rate")?.queries
    ).toHaveLength(2);
    expect(definition.spec.variables).toEqual([
      { name: "service", value: "" },
      { name: "route", value: "" }
    ]);
  });

  it("creates a blank dashboard without panels", () => {
    const definition = buildDashboardTemplateDefinition(
      "blank",
      "Scratchpad",
      ""
    );

    expect(definition.spec.panels).toEqual([]);
    expect(definition.metadata.labels["observatory.template"]).toBe("blank");
  });

  it("uses a stable template-specific resource name for Chinese titles", () => {
    const definition = buildDashboardTemplateDefinition(
      "tenant-overview",
      "租户总览",
      ""
    );

    expect(definition.metadata.name).toBe("observatory-tenant-overview");
  });

  it("includes service and interface QPS templates", () => {
    const qps = dashboardTemplates.find(
      (template) => template.id === "qps-analysis"
    );
    const endpoint = dashboardTemplates.find(
      (template) => template.id === "endpoint-performance"
    );

    expect(qps?.panels.some((panel) => panel.title === "服务 QPS")).toBe(true);
    expect(qps?.panels.some((panel) => panel.title === "接口 QPS")).toBe(true);
    expect(
      endpoint?.panels.some((panel) =>
        panel.queries.some((item) => item.sql.includes("${route}"))
      )
    ).toBe(true);
  });

  it("uses the platform self-monitoring signal names emitted to GreptimeDB", () => {
    const template = dashboardTemplates.find(
      (item) => item.id === "collector-health"
    );

    expect(template?.panels).toHaveLength(12);
    expect(
      template?.panels.some((panel) => panel.id === "control-plane-heap")
    ).toBe(true);
    expect(
      template?.panels.find((panel) => panel.id === "collector-memory")?.sql
    ).toContain("otelcol_process_memory_rss");
    expect(
      template?.panels.find((panel) => panel.id === "collector-uptime")?.sql
    ).toContain("otelcol_process_uptime_total");
    expect(
      template?.panels
        .filter((panel) => panel.id.startsWith("collector-"))
        .every((panel) =>
          panel.queries.every((query) =>
            query.sql.includes("service_name = 'observatory-collector'")
          )
        )
    ).toBe(true);
  });
});

describe("dashboard panel presets", () => {
  it("provides reusable trend, stat, ranking, detail, and latency presets", () => {
    expect(dashboardPanelPresets.map((preset) => preset.type)).toEqual([
      "stat",
      "timeseries",
      "bar",
      "timeseries",
      "stat",
      "stat",
      "bar",
      "table",
      "timeseries"
    ]);
    expect(
      dashboardPanelPresets.every(
        (preset) => preset.queries.length > 0 && preset.queries[0].sql.length > 20
      )
    ).toBe(true);
    expect(
      dashboardPanelPresets.find((preset) => preset.id === "error-rate")
        ?.formula
    ).toBe("A / B * 100");
  });
});
