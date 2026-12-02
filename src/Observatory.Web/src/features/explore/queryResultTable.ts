import type { TelemetryRow } from "../../shared/types";

export type ResultSort = {
  column: string;
  direction: "asc" | "desc";
};

export const COLUMN_WIDTH_STORAGE_KEY = "observatory.explore.columnWidths";
export const DEFAULT_COLUMN_WIDTH = 180;
export const MIN_COLUMN_WIDTH = 90;
export const MAX_COLUMN_WIDTH = 640;

export function filterResultRows(rows: TelemetryRow[], filter: string): TelemetryRow[] {
  const needle = filter.trim().toLowerCase();
  if (!needle) {
    return rows;
  }
  return rows.filter((row) =>
    Object.values(row).some((value) => cellText(value).toLowerCase().includes(needle)),
  );
}

export function sortResultRows(rows: TelemetryRow[], sort: ResultSort | null): TelemetryRow[] {
  if (!sort) {
    return rows;
  }
  return (
    rows
      .map((row, index) => ({ row, index }))
      // oxlint-disable-next-line unicorn/no-array-sort
      .sort((left, right) => {
        const compared = compareCellValues(left.row[sort.column], right.row[sort.column]);
        const direction = sort.direction === "asc" ? 1 : -1;
        return compared === 0 ? left.index - right.index : compared * direction;
      })
      .map((item) => item.row)
  );
}

export function toggleResultSort(current: ResultSort | null, column: string): ResultSort | null {
  if (current?.column !== column) {
    return { column, direction: "asc" };
  }
  if (current.direction === "asc") {
    return { column, direction: "desc" };
  }
  return null;
}

export function compareCellValues(left: unknown, right: unknown): number {
  const leftEmpty = isEmpty(left);
  const rightEmpty = isEmpty(right);
  if (leftEmpty || rightEmpty) {
    return leftEmpty === rightEmpty ? 0 : leftEmpty ? 1 : -1;
  }
  if (typeof left === "number" && typeof right === "number") {
    return left - right;
  }
  return cellText(left).localeCompare(cellText(right), "zh-CN", {
    numeric: true,
    sensitivity: "base",
  });
}

export function cellText(value: unknown): string {
  if (value === null || value === undefined || value === "") {
    return "";
  }
  return typeof value === "object" ? JSON.stringify(value) : String(value);
}

export function readColumnWidths(): Record<string, number> {
  try {
    const raw = localStorage.getItem(COLUMN_WIDTH_STORAGE_KEY);
    if (!raw) {
      return {};
    }
    const parsed = JSON.parse(raw) as Record<string, unknown>;
    return Object.fromEntries(
      Object.entries(parsed).filter(
        ([, width]) => typeof width === "number" && Number.isFinite(width),
      ),
    ) as Record<string, number>;
  } catch {
    return {};
  }
}

export function writeColumnWidths(widths: Record<string, number>) {
  try {
    localStorage.setItem(COLUMN_WIDTH_STORAGE_KEY, JSON.stringify(widths));
  } catch {
    // Column width persistence is a convenience; ignore storage failures.
  }
}

export function clampColumnWidth(width: number): number {
  return Math.min(MAX_COLUMN_WIDTH, Math.max(MIN_COLUMN_WIDTH, Math.round(width)));
}

function isEmpty(value: unknown): boolean {
  return value === null || value === undefined || value === "";
}
