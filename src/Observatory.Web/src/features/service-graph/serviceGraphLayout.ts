import type { ServiceGraphEdge, ServiceGraphNode } from "./serviceGraphModel";

export type NodePosition = {
  x: number;
  y: number;
  layer: number;
};

export const NODE_WIDTH = 196;
export const NODE_HEIGHT = 64;

const COLUMN_GAP = 96;
const ROW_GAP = 26;

export type ServiceGraphLayout = {
  positions: Map<string, NodePosition>;
  layerCount: number;
  width: number;
  height: number;
};

export function layoutServiceGraph(
  nodes: ServiceGraphNode[],
  edges: ServiceGraphEdge[],
): ServiceGraphLayout {
  if (nodes.length === 0) {
    return { positions: new Map(), layerCount: 0, width: 0, height: 0 };
  }

  const names = nodes.map((node) => node.name);
  const known = new Set(names);
  const links = edges.filter(
    (edge) => known.has(edge.source) && known.has(edge.target) && edge.source !== edge.target,
  );

  const layers = computeLayers(names, links);
  const layerGroups = groupByLayer(names, layers);
  orderLayers(layerGroups, links);

  const maxRows = Math.max(...layerGroups.map((group) => group.length), 1);
  const totalHeight = maxRows * NODE_HEIGHT + (maxRows - 1) * ROW_GAP;
  const positions = new Map<string, NodePosition>();

  layerGroups.forEach((group, layer) => {
    const groupHeight = group.length * NODE_HEIGHT + Math.max(0, group.length - 1) * ROW_GAP;
    const offsetY = (totalHeight - groupHeight) / 2;
    group.forEach((name, row) => {
      positions.set(name, {
        x: layer * (NODE_WIDTH + COLUMN_GAP),
        y: offsetY + row * (NODE_HEIGHT + ROW_GAP),
        layer,
      });
    });
  });

  return {
    positions,
    layerCount: layerGroups.length,
    width: layerGroups.length * NODE_WIDTH + Math.max(0, layerGroups.length - 1) * COLUMN_GAP,
    height: totalHeight,
  };
}

function groupByLayer(names: string[], layers: Map<string, number>) {
  const layerCount = Math.max(...names.map((name) => layers.get(name) ?? 0)) + 1;
  const groups = Array.from({ length: layerCount }, () => [] as string[]);
  for (const name of names) {
    groups[layers.get(name) ?? 0].push(name);
  }
  return groups;
}

function computeLayers(names: string[], edges: ServiceGraphEdge[]) {
  const adjacency = new Map<string, string[]>();
  for (const name of names) {
    adjacency.set(name, []);
  }
  for (const edge of edges) {
    const targets = adjacency.get(edge.source);
    if (targets && !targets.includes(edge.target)) {
      targets.push(edge.target);
    }
  }

  const indices = new Map<string, number>();
  const lowLinks = new Map<string, number>();
  const onStack = new Set<string>();
  const stack: string[] = [];
  const components: string[][] = [];
  let nextIndex = 0;

  const strongConnect = (name: string) => {
    indices.set(name, nextIndex);
    lowLinks.set(name, nextIndex);
    nextIndex += 1;
    stack.push(name);
    onStack.add(name);

    for (const target of adjacency.get(name) ?? []) {
      if (!indices.has(target)) {
        strongConnect(target);
        lowLinks.set(name, Math.min(lowLinks.get(name)!, lowLinks.get(target)!));
      } else if (onStack.has(target)) {
        lowLinks.set(name, Math.min(lowLinks.get(name)!, indices.get(target)!));
      }
    }

    if (lowLinks.get(name) !== indices.get(name)) {
      return;
    }

    const component: string[] = [];
    let member: string | undefined;
    do {
      member = stack.pop();
      if (member === undefined) {
        break;
      }
      onStack.delete(member);
      component.push(member);
    } while (member !== name);
    components.push(component);
  };

  for (const name of names) {
    if (!indices.has(name)) {
      strongConnect(name);
    }
  }

  const componentOf = new Map<string, number>();
  components.forEach((component, index) => {
    component.forEach((name) => componentOf.set(name, index));
  });

  const componentEdges = new Map<number, Set<number>>();
  components.forEach((_, index) => componentEdges.set(index, new Set()));
  for (const edge of edges) {
    const from = componentOf.get(edge.source);
    const to = componentOf.get(edge.target);
    if (from !== undefined && to !== undefined && from !== to) {
      componentEdges.get(from)!.add(to);
    }
  }

  const componentLayers = Array.from({ length: components.length }, () => 0);
  // Tarjan 输出的强连通分量是逆拓扑序，倒序处理即可保证上游先于下游。
  for (let index = components.length - 1; index >= 0; index -= 1) {
    for (const target of componentEdges.get(index) ?? []) {
      componentLayers[target] = Math.max(componentLayers[target], componentLayers[index] + 1);
    }
  }

  return new Map(names.map((name) => [name, componentLayers[componentOf.get(name) ?? 0] ?? 0]));
}

function orderLayers(layerGroups: string[][], edges: ServiceGraphEdge[]) {
  if (layerGroups.length < 2) {
    return;
  }

  const predecessors = collectNeighbours(edges, "target", "source");
  const successors = collectNeighbours(edges, "source", "target");
  const rows = new Map<string, number>();

  const syncRows = () => {
    layerGroups.forEach((group) => {
      group.forEach((name, row) => rows.set(name, row));
    });
  };

  for (let sweep = 0; sweep < 2; sweep += 1) {
    syncRows();
    for (let layer = 1; layer < layerGroups.length; layer += 1) {
      layerGroups[layer].sort(
        (left, right) =>
          compareBarycenter(left, right, predecessors, rows) || left.localeCompare(right),
      );
    }

    syncRows();
    for (let layer = layerGroups.length - 2; layer >= 0; layer -= 1) {
      layerGroups[layer].sort(
        (left, right) =>
          compareBarycenter(left, right, successors, rows) || left.localeCompare(right),
      );
    }
  }
}

function collectNeighbours(
  edges: ServiceGraphEdge[],
  key: "source" | "target",
  value: "source" | "target",
) {
  const neighbours = new Map<string, string[]>();
  for (const edge of edges) {
    const list = neighbours.get(edge[key]) ?? [];
    if (!list.includes(edge[value])) {
      list.push(edge[value]);
    }
    neighbours.set(edge[key], list);
  }
  return neighbours;
}

function compareBarycenter(
  left: string,
  right: string,
  neighbours: Map<string, string[]>,
  rows: Map<string, number>,
) {
  const delta = barycenter(left, neighbours, rows) - barycenter(right, neighbours, rows);
  return Number.isNaN(delta) ? 0 : delta;
}

function barycenter(name: string, neighbours: Map<string, string[]>, rows: Map<string, number>) {
  const list = neighbours.get(name) ?? [];
  if (list.length === 0) {
    return Number.POSITIVE_INFINITY;
  }
  return list.reduce((sum, neighbour) => sum + (rows.get(neighbour) ?? 0), 0) / list.length;
}
