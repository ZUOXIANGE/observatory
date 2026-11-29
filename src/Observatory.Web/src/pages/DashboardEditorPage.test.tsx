import { describe, expect, it } from "vitest";
import {
  buildDefinition,
  parseDefinition,
  type DashboardPanel
} from "./DashboardEditorPage";

describe("dashboard definition compatibility", () => {
  it("upgrades legacy single-SQL panels to query A", () => {
    const parsed = parseDefinition(
      JSON.stringify({
        apiVersion: "perses.dev/v1alpha1",
        kind: "Dashboard",
        spec: {
          panels: [
            {
              id: "legacy",
              title: "Legacy",
              type: "timeseries",
              sql: "SELECT timestamp, value FROM metrics",
              layout: { x: 0, y: 0, w: 6, h: 4 }
            }
          ]
        }
      })
    );

    expect(parsed.panels[0].queries).toHaveLength(1);
    expect(parsed.panels[0].queries[0].label).toBe("A");
    expect(parsed.panels[0].queries[0].sql).toContain("FROM metrics");
  });

  it("round-trips multi-query formulas without losing the legacy SQL alias", () => {
    const panel: DashboardPanel = {
      id: "multi",
      title: "Multi",
      type: "timeseries",
      sql: "SELECT timestamp, value AS value FROM a",
      formula: "A / B",
      queries: [
        {
          id: "a",
          label: "A",
          sql: "SELECT timestamp, value AS value FROM a"
        },
        {
          id: "b",
          label: "B",
          sql: "SELECT timestamp, value AS value FROM b"
        }
      ],
      layout: { x: 0, y: 0, w: 6, h: 4 }
    };

    const definition = buildDefinition([panel], "", 1, "SRE");
    const parsed = parseDefinition(JSON.stringify(definition));

    expect(parsed.folder).toBe("SRE");
    expect(parsed.panels[0].formula).toBe("A / B");
    expect(parsed.panels[0].queries.map((query) => query.label)).toEqual([
      "A",
      "B"
    ]);
    expect((definition.spec.panels[0] as DashboardPanel).sql).toContain(
      "FROM a"
    );
  });

  it("uses the dashboard name as the Perses metadata resource name", () => {
    const definition = buildDefinition([], "", 1, "SRE", "Checkout Overview");

    expect(definition.metadata.name).toBe("checkout-overview");
    expect(definition.apiVersion).toBe("perses.dev/v1alpha1");
    expect(definition.kind).toBe("Dashboard");
  });

  it("round-trips gauge and bar panels with units", () => {
    const panels: DashboardPanel[] = [
      {
        id: "cpu",
        title: "CPU",
        type: "gauge",
        sql: "SELECT AVG(value) AS value FROM metrics",
        formula: "",
        unit: "%",
        queries: [
          {
            id: "cpu-a",
            label: "A",
            sql: "SELECT AVG(value) AS value FROM metrics"
          }
        ],
        layout: { x: 0, y: 0, w: 3, h: 4 }
      },
      {
        id: "services",
        title: "Services",
        type: "bar",
        sql: "SELECT service_name AS series, COUNT(*) AS value FROM metrics GROUP BY service_name",
        formula: "",
        queries: [
          {
            id: "services-a",
            label: "A",
            sql: "SELECT service_name AS series, COUNT(*) AS value FROM metrics GROUP BY service_name"
          }
        ],
        layout: { x: 3, y: 0, w: 6, h: 4 }
      }
    ];

    const parsed = parseDefinition(
      JSON.stringify(buildDefinition(panels, "", 1, "Runtime"))
    );

    expect(parsed.panels.map((panel) => panel.type)).toEqual(["gauge", "bar"]);
    expect(parsed.panels[0].unit).toBe("%");
  });

  it("falls back to a table for unknown persisted panel types", () => {
    const parsed = parseDefinition(
      JSON.stringify({
        spec: {
          panels: [
            {
              id: "unknown",
              title: "Unknown",
              type: "heatmap",
              sql: "SELECT timestamp, value FROM metrics",
              layout: { x: 0, y: 0, w: 6, h: 4 }
            }
          ]
        }
      })
    );

    expect(parsed.panels[0].type).toBe("table");
  });

  it("round-trips service, interface route, and time range variables", () => {
    const definition = buildDefinition(
      [],
      "checkout",
      6,
      "Service",
      "Checkout QPS",
      "/api/checkout"
    );
    const parsed = parseDefinition(JSON.stringify(definition));

    expect(parsed.service).toBe("checkout");
    expect(parsed.route).toBe("/api/checkout");
    expect(parsed.hours).toBe(6);
    expect(definition.spec.variables).toEqual([
      { name: "service", value: "checkout" },
      { name: "route", value: "/api/checkout" }
    ]);
  });
});
