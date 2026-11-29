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
});
