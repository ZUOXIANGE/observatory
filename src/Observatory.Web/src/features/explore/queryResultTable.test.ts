import { describe, expect, it } from "vitest";
import {
  compareCellValues,
  filterResultRows,
  sortResultRows,
  toggleResultSort,
} from "./queryResultTable";

const rows = [
  { service_name: "checkout", duration: 120, tags: { env: "prod" } },
  { service_name: "catalog", duration: 40, tags: null },
  { service_name: "支付", duration: 80, tags: { env: "dev" } },
];

describe("filterResultRows", () => {
  it("returns all rows for an empty filter", () => {
    expect(filterResultRows(rows, "  ")).toBe(rows);
  });

  it("matches across scalar and JSON values ignoring case", () => {
    expect(filterResultRows(rows, "prod")).toHaveLength(1);
    expect(filterResultRows(rows, "CHECKOUT")).toEqual([rows[0]]);
    expect(filterResultRows(rows, "40")).toEqual([rows[1]]);
  });
});

describe("sortResultRows", () => {
  it("keeps the original order without a sort", () => {
    expect(sortResultRows(rows, null)).toBe(rows);
  });

  it("sorts numbers numerically in both directions", () => {
    expect(sortResultRows(rows, { column: "duration", direction: "asc" }).map((row) => row.duration)).toEqual([
      40, 80, 120,
    ]);
    expect(sortResultRows(rows, { column: "duration", direction: "desc" }).map((row) => row.duration)).toEqual([
      120, 80, 40,
    ]);
  });

  it("sorts strings and places empty values last", () => {
    const sorted = sortResultRows(rows, { column: "tags", direction: "asc" });
    expect(sorted.at(-1)?.tags).toBeNull();
  });

  it("is stable for equal values", () => {
    const same = [
      { name: "a", value: 1 },
      { name: "b", value: 1 },
    ];
    expect(
      sortResultRows(same, { column: "value", direction: "asc" }).map((row) => row.name),
    ).toEqual(["a", "b"]);
  });
});

describe("toggleResultSort", () => {
  it("cycles asc, desc, then unsorted", () => {
    const first = toggleResultSort(null, "duration");
    expect(first).toEqual({ column: "duration", direction: "asc" });
    const second = toggleResultSort(first, "duration");
    expect(second).toEqual({ column: "duration", direction: "desc" });
    expect(toggleResultSort(second, "duration")).toBeNull();
  });

  it("restarts from asc when switching columns", () => {
    expect(toggleResultSort({ column: "duration", direction: "desc" }, "name")).toEqual({
      column: "name",
      direction: "asc",
    });
  });
});

describe("compareCellValues", () => {
  it("compares numbers and numeric strings", () => {
    expect(compareCellValues(2, 10)).toBeLessThan(0);
    expect(compareCellValues("2", "10")).toBeLessThan(0);
  });

  it("orders empty values after present ones", () => {
    expect(compareCellValues(null, "a")).toBeGreaterThan(0);
    expect(compareCellValues("a", undefined)).toBeLessThan(0);
  });
});
