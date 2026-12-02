import { createContext, useCallback, useContext, useEffect, useMemo, useState } from "react";
import { Box, Button, Chip, Stack, Typography } from "@mui/material";
import {
  Background,
  BackgroundVariant,
  BaseEdge,
  Controls,
  EdgeLabelRenderer,
  Handle,
  MarkerType,
  MiniMap,
  Panel,
  Position,
  ReactFlow,
  ReactFlowProvider,
  getSmoothStepPath,
  useEdgesState,
  useNodesState,
  useReactFlow,
  type Edge,
  type EdgeProps,
  type Node,
  type NodeProps,
} from "@xyflow/react";
import "@xyflow/react/dist/style.css";
import { Maximize2, RotateCcw } from "lucide-react";
import { formatDuration } from "../../shared/utils";
import { layoutServiceGraph, NODE_HEIGHT, NODE_WIDTH } from "./serviceGraphLayout";
import {
  HEALTH_COLORS,
  HEALTH_LABELS,
  edgeId,
  formatCompact,
  formatPercent,
  referenceP95,
  resolveHealth,
  type GraphSelection,
  type Health,
  type ServiceGraphEdge,
  type ServiceGraphNode,
} from "./serviceGraphModel";

type ServiceNodeData = {
  name: string;
  health: Health;
  errorRate: number;
  p95DurationMs: number;
  inboundCalls: number;
  outboundCalls: number;
  trafficRatio: number;
};

type ServiceEdgeData = {
  edge: ServiceGraphEdge;
  health: Health;
};

type ServiceFlowNode = Node<ServiceNodeData>;
type ServiceFlowEdge = Edge<ServiceEdgeData>;

type ServiceGraphInteraction = {
  activeNames: Set<string> | null;
  activeEdgeIds: Set<string> | null;
  selection: GraphSelection | null;
};

const ServiceGraphInteractionContext = createContext<ServiceGraphInteraction>({
  activeNames: null,
  activeEdgeIds: null,
  selection: null,
});

const nodeTypes = { service: ServiceNode };
const edgeTypes = { service: ServiceEdge };

export type ServiceGraphCanvasProps = {
  nodes: ServiceGraphNode[];
  edges: ServiceGraphEdge[];
  selected: GraphSelection | null;
  searchQuery: string;
  height: number;
  showMiniMap?: boolean;
  onSelect: (selection: GraphSelection | null) => void;
};

export function ServiceGraphCanvas(props: ServiceGraphCanvasProps) {
  return (
    <ReactFlowProvider>
      <ServiceGraphCanvasInner {...props} />
    </ReactFlowProvider>
  );
}

function ServiceGraphCanvasInner({
  nodes,
  edges,
  selected,
  searchQuery,
  height,
  showMiniMap = true,
  onSelect,
}: ServiceGraphCanvasProps) {
  const flow = useReactFlow<ServiceFlowNode, ServiceFlowEdge>();
  const [hovered, setHovered] = useState<GraphSelection | null>(null);
  const [offsets, setOffsets] = useState<Record<string, { x: number; y: number }>>({});

  const layout = useMemo(() => layoutServiceGraph(nodes, edges), [nodes, edges]);
  const baselineP95 = useMemo(() => referenceP95(nodes), [nodes]);
  const maxTraffic = useMemo(
    () => Math.max(1, ...nodes.map((node) => node.inboundCalls + node.outboundCalls)),
    [nodes],
  );

  const searchMatched = useMemo(() => {
    const query = searchQuery.trim().toLowerCase();
    if (!query) {
      return null;
    }
    return new Set(
      nodes.filter((node) => node.name.toLowerCase().includes(query)).map((node) => node.name),
    );
  }, [nodes, searchQuery]);

  const focus = hovered ?? selected;
  const activeNames = useMemo(() => {
    if (focus?.kind === "node") {
      const names = new Set([focus.id]);
      for (const edge of edges) {
        if (edge.source === focus.id) {
          names.add(edge.target);
        }
        if (edge.target === focus.id) {
          names.add(edge.source);
        }
      }
      return names;
    }
    if (focus?.kind === "edge") {
      const edge = edges.find((item) => edgeId(item) === focus.id);
      return edge ? new Set([edge.source, edge.target]) : null;
    }
    return searchMatched;
  }, [focus, edges, searchMatched]);

  const activeEdgeIds = useMemo(() => {
    if (focus?.kind === "edge") {
      return new Set([focus.id]);
    }
    if (!activeNames) {
      return null;
    }
    return new Set(
      edges
        .filter((edge) => activeNames.has(edge.source) || activeNames.has(edge.target))
        .map((edge) => edgeId(edge)),
    );
  }, [focus, activeNames, edges]);

  const interaction = useMemo<ServiceGraphInteraction>(
    () => ({ activeNames, activeEdgeIds, selection: selected }),
    [activeNames, activeEdgeIds, selected],
  );

  const derivedNodes = useMemo<ServiceFlowNode[]>(
    () =>
      nodes.map((node) => {
        const position = layout.positions.get(node.name) ?? { x: 0, y: 0, layer: 0 };
        const offset = offsets[node.name];
        const traffic = node.inboundCalls + node.outboundCalls;
        return {
          id: node.name,
          type: "service",
          position: offset ?? { x: position.x, y: position.y },
          draggable: true,
          selectable: false,
          data: {
            name: node.name,
            health: resolveHealth(node.errorRate, node.p95DurationMs, baselineP95),
            errorRate: node.errorRate,
            p95DurationMs: node.p95DurationMs,
            inboundCalls: node.inboundCalls,
            outboundCalls: node.outboundCalls,
            trafficRatio: traffic / maxTraffic,
          },
        };
      }),
    [nodes, layout, offsets, baselineP95, maxTraffic],
  );

  const derivedEdges = useMemo<ServiceFlowEdge[]>(
    () =>
      edges.map((edge) => {
        const health = resolveHealth(edge.errorRate, edge.p95DurationMs, baselineP95);
        return {
          id: edgeId(edge),
          source: edge.source,
          target: edge.target,
          type: "service",
          selectable: false,
          focusable: false,
          interactionWidth: 20,
          data: { edge, health },
          markerEnd: {
            type: MarkerType.ArrowClosed,
            color: HEALTH_COLORS[health],
            width: 14,
            height: 14,
          },
        };
      }),
    [edges, baselineP95],
  );

  const [flowNodes, setFlowNodes, onNodesChange] = useNodesState<ServiceFlowNode>([]);
  const [flowEdges, setFlowEdges, onEdgesChange] = useEdgesState<ServiceFlowEdge>([]);

  useEffect(() => {
    setFlowNodes(derivedNodes);
  }, [derivedNodes, setFlowNodes]);

  useEffect(() => {
    setFlowEdges(derivedEdges);
  }, [derivedEdges, setFlowEdges]);

  const signature = useMemo(
    () =>
      `${nodes
        .map((node) => node.name)
        .sort()
        .join("|")}:${edges.length}`,
    [nodes, edges],
  );

  useEffect(() => {
    if (!signature) {
      return;
    }
    const timer = window.setTimeout(() => {
      void flow.fitView({ padding: 0.22, duration: 260 });
    }, 40);
    return () => window.clearTimeout(timer);
  }, [signature, flow]);

  const fitView = useCallback(() => {
    void flow.fitView({ padding: 0.22, duration: 240 });
  }, [flow]);

  const resetLayout = useCallback(() => {
    setOffsets({});
    window.setTimeout(() => {
      void flow.fitView({ padding: 0.22, duration: 240 });
    }, 40);
  }, [flow]);

  const hoveredDetail = useMemo(() => {
    if (!hovered) {
      return null;
    }
    if (hovered.kind === "node") {
      const node = nodes.find((item) => item.name === hovered.id);
      return node
        ? {
            title: node.name,
            rows: [
              ["入站调用", formatCompact(node.inboundCalls)],
              ["出站调用", formatCompact(node.outboundCalls)],
              ["错误率", formatPercent(node.errorRate)],
              ["平均耗时", formatDuration(node.averageDurationMs)],
              ["P95 耗时", formatDuration(node.p95DurationMs)],
            ] as Array<[string, string]>,
          }
        : null;
    }
    const edge = edges.find((item) => edgeId(item) === hovered.id);
    return edge
      ? {
          title: `${edge.source} → ${edge.target}`,
          rows: [
            ["调用次数", formatCompact(edge.calls)],
            ["错误数", formatCompact(edge.errors)],
            ["错误率", formatPercent(edge.errorRate)],
            ["平均耗时", formatDuration(edge.averageDurationMs)],
            ["P95 耗时", formatDuration(edge.p95DurationMs)],
            ["吞吐", `${edge.throughput.toFixed(2)} req/s`],
          ] as Array<[string, string]>,
        }
      : null;
  }, [hovered, nodes, edges]);

  return (
    <Box sx={{ position: "relative", height, overflow: "hidden" }}>
      <ServiceGraphInteractionContext.Provider value={interaction}>
        <ReactFlow
          nodes={flowNodes}
          edges={flowEdges}
          nodeTypes={nodeTypes}
          edgeTypes={edgeTypes}
          onNodesChange={onNodesChange}
          onEdgesChange={onEdgesChange}
          onNodeClick={(_, node) => onSelect({ kind: "node", id: node.id })}
          onEdgeClick={(_, edge) => onSelect({ kind: "edge", id: edge.id })}
          onPaneClick={() => onSelect(null)}
          onNodeMouseEnter={(_, node) => setHovered({ kind: "node", id: node.id })}
          onNodeMouseLeave={() => setHovered(null)}
          onEdgeMouseEnter={(_, edge) => setHovered({ kind: "edge", id: edge.id })}
          onEdgeMouseLeave={() => setHovered(null)}
          onNodeDragStop={(_, node) =>
            setOffsets((current) => ({
              ...current,
              [node.id]: { x: node.position.x, y: node.position.y },
            }))
          }
          fitView
          fitViewOptions={{ padding: 0.22 }}
          minZoom={0.2}
          maxZoom={1.8}
          nodesConnectable={false}
          proOptions={{ hideAttribution: true }}
          style={{ background: "#fffdf8" }}
        >
          <Background variant={BackgroundVariant.Dots} gap={22} size={1.2} color="#ddd9ce" />
          <Controls showInteractive={false} position="bottom-left" />
          {showMiniMap && (
            <MiniMap
              pannable
              zoomable
              position="bottom-right"
              nodeColor={(node) =>
                HEALTH_COLORS[(node.data as unknown as ServiceNodeData | undefined)?.health ?? "ok"]
              }
              maskColor="rgba(243, 241, 235, 0.72)"
              style={{ width: 140, height: 96 }}
            />
          )}
          <Panel position="top-right">
            <Stack direction="row" spacing={1}>
              <Button
                size="small"
                variant="outlined"
                startIcon={<Maximize2 size={14} />}
                onClick={fitView}
              >
                适应窗口
              </Button>
              <Button
                size="small"
                variant="outlined"
                startIcon={<RotateCcw size={14} />}
                onClick={resetLayout}
              >
                重置布局
              </Button>
            </Stack>
          </Panel>
          <Panel position="top-left" style={{ pointerEvents: "none" }}>
            {hoveredDetail && (
              <Box
                sx={{
                  minWidth: 190,
                  border: "1px solid",
                  borderColor: "divider",
                  borderRadius: 1,
                  bgcolor: "rgba(255, 253, 248, 0.96)",
                  boxShadow: "0 8px 24px rgba(23, 36, 32, 0.12)",
                  px: 1.5,
                  py: 1.25,
                  pointerEvents: "none",
                }}
              >
                <Typography
                  sx={{
                    fontSize: 12,
                    fontWeight: 700,
                    mb: 0.75,
                    wordBreak: "break-all",
                  }}
                >
                  {hoveredDetail.title}
                </Typography>
                <Stack spacing={0.25}>
                  {hoveredDetail.rows.map(([label, value]) => (
                    <Stack key={label} direction="row" sx={{ justifyContent: "space-between" }}>
                      <Typography variant="caption" color="text.secondary">
                        {label}
                      </Typography>
                      <Typography variant="caption" sx={{ fontWeight: 650, ml: 2 }}>
                        {value}
                      </Typography>
                    </Stack>
                  ))}
                </Stack>
              </Box>
            )}
          </Panel>
        </ReactFlow>
      </ServiceGraphInteractionContext.Provider>
    </Box>
  );
}

function ServiceNode({ data }: NodeProps<ServiceFlowNode>) {
  const { activeNames, selection } = useContext(ServiceGraphInteractionContext);
  const dimmed = activeNames ? !activeNames.has(data.name) : false;
  const isSelected = selection?.kind === "node" && selection.id === data.name;
  const color = HEALTH_COLORS[data.health];

  return (
    <Box
      sx={{
        width: NODE_WIDTH,
        height: NODE_HEIGHT,
        px: 1.25,
        py: 0.75,
        borderRadius: 1.25,
        border: "1.5px solid",
        borderColor: isSelected ? "#2f7565" : data.health === "ok" ? "#c9d1ca" : color,
        bgcolor: isSelected ? "#e3eee9" : "#fffdf8",
        boxShadow: isSelected
          ? "0 0 0 3px rgba(47, 117, 101, 0.16)"
          : "0 1px 3px rgba(23, 36, 32, 0.08)",
        opacity: dimmed ? 0.24 : 1,
        position: "relative",
        display: "flex",
        flexDirection: "column",
        justifyContent: "center",
        gap: 0.25,
        transition: "opacity .15s ease, box-shadow .15s ease, border-color .15s ease",
        cursor: "pointer",
        overflow: "hidden",
      }}
    >
      <Handle
        type="target"
        position={Position.Left}
        isConnectable={false}
        style={{ opacity: 0, width: 1, height: 1 }}
      />
      <Stack direction="row" spacing={0.75} sx={{ alignItems: "center", minWidth: 0 }}>
        <Box
          sx={{
            width: 8,
            height: 8,
            borderRadius: "50%",
            bgcolor: color,
            flexShrink: 0,
          }}
        />
        <Typography
          noWrap
          sx={{ fontSize: 12.5, fontWeight: 700, color: "#24332e", lineHeight: 1.2 }}
        >
          {data.name}
        </Typography>
      </Stack>
      <Stack direction="row" spacing={1} sx={{ alignItems: "center", pl: 1.75, minWidth: 0 }}>
        <Typography variant="caption" noWrap sx={{ color: "text.secondary", fontSize: 10.5 }}>
          ↑{formatCompact(data.inboundCalls)} ↓{formatCompact(data.outboundCalls)}
        </Typography>
        {data.errorRate > 0 && (
          <Typography
            variant="caption"
            sx={{ color, fontSize: 10.5, fontWeight: 700, flexShrink: 0 }}
          >
            {formatPercent(data.errorRate)}
          </Typography>
        )}
      </Stack>
      <Box
        sx={{
          position: "absolute",
          left: 0,
          bottom: 0,
          height: 2,
          width: `${Math.max(4, Math.min(100, data.trafficRatio * 100))}%`,
          bgcolor: color,
          opacity: 0.45,
        }}
      />
      <Handle
        type="source"
        position={Position.Right}
        isConnectable={false}
        style={{ opacity: 0, width: 1, height: 1 }}
      />
    </Box>
  );
}

function ServiceEdge({
  id,
  sourceX,
  sourceY,
  targetX,
  targetY,
  sourcePosition,
  targetPosition,
  markerEnd,
  data,
}: EdgeProps<ServiceFlowEdge>) {
  const { activeEdgeIds, selection } = useContext(ServiceGraphInteractionContext);
  const [path, labelX, labelY] = getSmoothStepPath({
    sourceX,
    sourceY,
    sourcePosition,
    targetX,
    targetY,
    targetPosition,
  });

  if (!data) {
    return <BaseEdge id={id} path={path} markerEnd={markerEnd} />;
  }

  const { edge, health } = data;
  const dimmed = activeEdgeIds ? !activeEdgeIds.has(id) : false;
  const focused = selection?.kind === "edge" && selection.id === id;
  const color = HEALTH_COLORS[health];
  const strokeWidth = 1.2 + Math.min(5, Math.log10(edge.calls + 1) * 1.6) + (focused ? 1.6 : 0);
  const label = `${formatCompact(edge.calls)}${
    edge.errorRate > 0 ? ` · ${formatPercent(edge.errorRate)}` : ""
  }`;

  return (
    <>
      <BaseEdge
        id={id}
        path={path}
        markerEnd={markerEnd}
        style={{
          stroke: color,
          strokeWidth,
          opacity: dimmed ? 0.1 : 0.92,
          transition: "opacity .15s ease",
        }}
      />
      {!dimmed && (
        <EdgeLabelRenderer>
          <div
            className="nodrag nopan"
            style={{
              position: "absolute",
              transform: `translate(-50%, -50%) translate(${labelX}px, ${labelY}px)`,
              background: "rgba(255, 253, 248, 0.92)",
              color: "#65756f",
              fontSize: 10,
              fontWeight: 600,
              padding: "1px 3px",
              borderRadius: 3,
              pointerEvents: "none",
            }}
          >
            {label}
          </div>
        </EdgeLabelRenderer>
      )}
    </>
  );
}

export function ServiceGraphLegend() {
  return (
    <Stack direction="row" spacing={1.5} sx={{ alignItems: "center", flexWrap: "wrap" }}>
      {(Object.keys(HEALTH_LABELS) as Array<keyof typeof HEALTH_LABELS>).map((health) => (
        <Stack key={health} direction="row" spacing={0.5} sx={{ alignItems: "center" }}>
          <Box
            sx={{
              width: 8,
              height: 8,
              borderRadius: "50%",
              bgcolor: HEALTH_COLORS[health],
            }}
          />
          <Typography variant="caption" color="text.secondary">
            {HEALTH_LABELS[health]}
          </Typography>
        </Stack>
      ))}
      <Chip size="small" variant="outlined" label="线宽 = 调用量 · 底部色条 = 流量占比" />
    </Stack>
  );
}
