import { describe, expect, it } from "vitest";
import {
  buildAttributeTree,
  logAttributeFilterLabel,
  normalizeSavedAttributeFilters,
  serializeLogAttributeFilters
} from "./logAttributes";
import type { LogAttributeFacet } from "./types";

describe("normalizeSavedAttributeFilters", () => {
  it("restores multi-value filters and legacy single-value filters", () => {
    expect(
      normalizeSavedAttributeFilters({
        attributeFilters: [
          {
            key: "http.request.method",
            operator: "eq",
            values: ["GET", "POST"]
          }
        ]
      })
    ).toEqual([
      {
        key: "http.request.method",
        operator: "eq",
        values: ["GET", "POST"]
      }
    ]);
    expect(
      normalizeSavedAttributeFilters({
        attributeKey: "http.method",
        attributeValue: "POST"
      })
    ).toEqual([
      { key: "http.method", operator: "eq", values: ["POST"] }
    ]);
  });
});

describe("buildAttributeTree", () => {
  it("groups dotted keys without changing the selectable full key", () => {
    const facets: LogAttributeFacet[] = [
      {
        key: "browser.resource_timing.duration",
        count: 20,
        distinctValueCount: 10,
        type: "number",
        values: []
      },
      {
        key: "browser.navigation.type",
        count: 15,
        distinctValueCount: 2,
        type: "string",
        values: []
      },
      {
        key: "http.request.method",
        count: 30,
        distinctValueCount: 3,
        type: "string",
        values: []
      }
    ];

    const tree = buildAttributeTree(facets);
    const browser = tree.find((node) => node.path === "browser");
    const duration = browser?.children
      .find((node) => node.path === "browser.resource_timing")
      ?.children.find(
        (node) => node.path === "browser.resource_timing.duration"
      );

    expect(duration?.field?.key).toBe("browser.resource_timing.duration");
    expect(tree[0].path).toBe("http");
  });
});

describe("saved filter serialization", () => {
  it("renders readable labels and omits empty query parameters", () => {
    const filters = [
      {
        key: "http.request.method",
        operator: "eq" as const,
        values: ["GET", "POST"]
      }
    ];
    expect(logAttributeFilterLabel(filters[0])).toBe(
      "http.request.method = GET / POST"
    );
    expect(serializeLogAttributeFilters(filters)).toBe(
      JSON.stringify(filters)
    );
    expect(serializeLogAttributeFilters([])).toBeUndefined();
  });
});
