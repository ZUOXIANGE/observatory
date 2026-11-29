import type {
  LogAttributeFacet,
  LogAttributeFilter,
  LogAttributeOperator
} from "./types";

export type AttributeTreeNode = {
  segment: string;
  path: string;
  order: number;
  field?: LogAttributeFacet;
  children: AttributeTreeNode[];
};

const operatorAliases: Record<string, LogAttributeOperator> = {
  "=": "eq",
  "==": "eq",
  eq: "eq",
  "!=": "ne",
  ne: "ne",
  contains: "contains",
  like: "contains",
  ">": "gt",
  gt: "gt",
  ">=": "gte",
  gte: "gte",
  "<": "lt",
  lt: "lt",
  "<=": "lte",
  lte: "lte"
};

export function isLogAttributeOperator(
  value: unknown
): value is LogAttributeOperator {
  return typeof value === "string" && value in operatorAliases;
}

export function normalizeLogAttributeOperator(
  value: unknown
): LogAttributeOperator | null {
  return typeof value === "string"
    ? operatorAliases[value.trim().toLowerCase()] ?? null
    : null;
}

export function normalizeSavedAttributeFilters(
  definition: Record<string, unknown>
): LogAttributeFilter[] {
  const rawFilters = definition.attributeFilters;
  if (Array.isArray(rawFilters)) {
    const byKey = new Map<string, LogAttributeFilter>();
    for (const item of rawFilters) {
      if (!item || typeof item !== "object") {
        continue;
      }
      const candidate = item as {
        key?: unknown;
        operator?: unknown;
        values?: unknown;
      };
      const key =
        typeof candidate.key === "string" ? candidate.key.trim() : "";
      const operator = normalizeLogAttributeOperator(candidate.operator);
      const values = Array.isArray(candidate.values)
        ? [
            ...new Set(
              candidate.values
                .filter((value): value is string => typeof value === "string")
                .map((value) => value.trim())
                .filter(Boolean)
            )
          ]
        : [];
      if (!key || !operator || values.length === 0 || values.length > 12) {
        continue;
      }
      byKey.set(key.toLowerCase(), { key, operator, values });
    }
    return [...byKey.values()].slice(0, 6);
  }

  const legacyKey =
    typeof definition.attributeKey === "string"
      ? definition.attributeKey.trim()
      : "";
  const legacyValue =
    typeof definition.attributeValue === "string"
      ? definition.attributeValue.trim()
      : "";
  return legacyKey && legacyValue
    ? [{ key: legacyKey, operator: "eq", values: [legacyValue] }]
    : [];
}

export function serializeLogAttributeFilters(
  filters: LogAttributeFilter[]
): string | undefined {
  return filters.length ? JSON.stringify(filters) : undefined;
}

export function logAttributeOperatorLabel(
  operator: LogAttributeOperator
): string {
  return {
    eq: "=",
    ne: "!=",
    contains: "包含",
    gt: ">",
    gte: ">=",
    lt: "<",
    lte: "<="
  }[operator];
}

export function logAttributeFilterLabel(filter: LogAttributeFilter): string {
  const values = filter.values.join(" / ");
  return `${filter.key} ${logAttributeOperatorLabel(filter.operator)} ${values}`;
}

export function buildAttributeTree(
  facets: LogAttributeFacet[]
): AttributeTreeNode[] {
  const roots: AttributeTreeNode[] = [];
  for (const facet of facets) {
    const segments = facet.key.split(".").filter(Boolean);
    const pathSegments = segments.length ? segments : [facet.key];
    let level = roots;
    let path: string[] = [];
    for (const segment of pathSegments) {
      path = [...path, segment];
      const nodePath = path.join(".");
      let node = level.find((item) => item.segment === segment);
      if (!node) {
        node = {
          segment,
          path: nodePath,
          order: facet.count,
          children: []
        };
        level.push(node);
      }
      node.order = Math.max(node.order, facet.count);
      if (nodePath === facet.key) {
        node.field = facet;
      }
      level = node.children;
    }
  }

  const sortNodes = (nodes: AttributeTreeNode[]): AttributeTreeNode[] =>
    nodes
      .sort(
        (left, right) =>
          right.order - left.order ||
          left.segment.localeCompare(right.segment)
      )
      .map((node) => ({
        ...node,
        children: sortNodes(node.children)
      }));
  return sortNodes(roots);
}
