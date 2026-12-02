import { useCallback, useEffect, useMemo, useState } from "react";
import {
  Box,
  Button,
  Chip,
  MenuItem,
  Paper,
  Select,
  Stack,
  Table,
  TableBody,
  TableCell,
  TableContainer,
  TableHead,
  TableRow,
  Typography,
} from "@mui/material";
import { Network, RefreshCw } from "lucide-react";
import { useAuth } from "../../shared/auth/AuthProvider";
import { PageHeader } from "../../shared/components/PageHeader";
import { EmptyState, ErrorState, LoadingState } from "../../shared/components/PageState";
import type { TelemetryQueryResult } from "../../shared/types";

type ServiceEdge = {
  source: string;
  target: string;
  calls: number;
  errors: number;
  averageDurationMs: number;
};

export function ServiceGraphPage() {
  const { activeTenant, request } = useAuth();
  const [hours, setHours] = useState(1);
  const [edges, setEdges] = useState<ServiceEdge[]>([]);
  const [selectedService, setSelectedService] = useState("");
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState("");

  const load = useCallback(async () => {
    if (!activeTenant) {
      return;
    }
    setLoading(true);
    setError("");
    try {
      const result = await request<TelemetryQueryResult>("/api/v1/query/sql", {
        method: "POST",
        body: JSON.stringify({
          tenantId: activeTenant.id,
          sql: serviceGraphSql(hours),
          limit: 500,
        }),
      });
      setEdges(
        result.rows
          .map((row) => ({
            source: String(row.source_service ?? "unknown"),
            target: String(row.target_service ?? "unknown"),
            calls: Number(row.call_count ?? 0),
            errors: Number(row.error_count ?? 0),
            averageDurationMs: Number(row.avg_duration_ms ?? 0),
          }))
          .filter((edge) => edge.source !== edge.target),
      );
    } catch (exception) {
      setEdges([]);
      setError(exception instanceof Error ? exception.message : "服务图加载失败。");
    } finally {
      setLoading(false);
    }
  }, [activeTenant, hours, request]);

  useEffect(() => {
    void load();
  }, [load]);

  const graph = useMemo(() => buildGraph(edges, selectedService), [edges, selectedService]);
  const totals = useMemo(
    () => ({
      calls: edges.reduce((sum, edge) => sum + edge.calls, 0),
      errors: edges.reduce((sum, edge) => sum + edge.errors, 0),
      average:
        edges.length === 0
          ? 0
          : edges.reduce((sum, edge) => sum + edge.averageDurationMs, 0) / edges.length,
    }),
    [edges],
  );

  return (
    <>
      <PageHeader
        eyebrow="SERVICE MAP"
        title="服务图"
        description={`${activeTenant?.name ?? "未选择租户"} · 调用关系、错误与平均耗时`}
        actions={
          <>
            <Select
              size="small"
              value={hours}
              onChange={(event) => setHours(Number(event.target.value))}
              inputProps={{ "aria-label": "时间范围" }}
              sx={{ minWidth: 140 }}
            >
              <MenuItem value={1}>最近 1 小时</MenuItem>
              <MenuItem value={6}>最近 6 小时</MenuItem>
              <MenuItem value={24}>最近 24 小时</MenuItem>
              <MenuItem value={168}>最近 7 天</MenuItem>
            </Select>
            <Button
              variant="outlined"
              startIcon={<RefreshCw size={17} />}
              onClick={() => void load()}
              disabled={loading}
            >
              刷新
            </Button>
          </>
        }
      />

      {error && <ErrorState message={error} onRetry={() => void load()} />}
      {loading && !edges.length && <LoadingState label="正在计算服务依赖" />}

      <Box
        sx={{
          display: "grid",
          gridTemplateColumns: { xs: "repeat(3, 1fr)", md: "repeat(3, minmax(180px, 1fr))" },
          border: "1px solid",
          borderColor: "divider",
          bgcolor: "background.paper",
          mb: 2,
        }}
      >
        <GraphMetric label="服务" value={String(graph.nodes.length)} />
        <GraphMetric label="调用" value={formatCompact(totals.calls)} />
        <GraphMetric label="错误" value={formatCompact(totals.errors)} danger={totals.errors > 0} />
      </Box>

      <Paper variant="outlined" sx={{ overflow: "hidden", mb: 2 }}>
        <Stack
          direction="row"
          sx={{
            alignItems: "center",
            justifyContent: "space-between",
            px: 2,
            minHeight: 52,
            borderBottom: "1px solid",
            borderColor: "divider",
          }}
        >
          <Stack
            direction="row"
            spacing={1}
            sx={{
              alignItems: "center",
            }}
          >
            <Network size={18} color="#2f7565" />
            <Typography variant="h3">调用拓扑</Typography>
          </Stack>
          <Stack direction="row" spacing={1}>
            <Typography variant="caption" color="text.secondary">
              平均耗时 {totals.average.toFixed(1)} ms
            </Typography>
            {selectedService && (
              <Chip
                size="small"
                variant="outlined"
                label={selectedService}
                onDelete={() => setSelectedService("")}
              />
            )}
          </Stack>
        </Stack>
        {edges.length ? (
          <GraphCanvas
            nodes={graph.nodes}
            edges={graph.edges}
            width={graph.width}
            height={graph.height}
            selectedService={selectedService}
            onSelect={(service) =>
              setSelectedService((current) => (current === service ? "" : service))
            }
          />
        ) : (
          <Box sx={{ p: 2 }}>
            <EmptyState
              title="当前时间窗没有服务调用关系"
              description="需要有父子 Span 且两端服务名不同。"
            />
          </Box>
        )}
      </Paper>

      <Paper variant="outlined" sx={{ overflow: "hidden" }}>
        <Stack
          direction="row"
          sx={{
            justifyContent: "space-between",
            alignItems: "center",
            px: 2,
            minHeight: 52,
            borderBottom: "1px solid",
            borderColor: "divider",
          }}
        >
          <Typography variant="h3">调用明细</Typography>
          <Typography variant="caption" color="text.secondary">
            {edges.length} 条关系
          </Typography>
        </Stack>
        <TableContainer>
          <Table size="small" sx={{ minWidth: 760 }}>
            <TableHead>
              <TableRow>
                <TableCell>上游</TableCell>
                <TableCell>下游</TableCell>
                <TableCell align="right">调用次数</TableCell>
                <TableCell align="right">错误</TableCell>
                <TableCell align="right">平均耗时</TableCell>
                <TableCell>状态</TableCell>
              </TableRow>
            </TableHead>
            <TableBody>
              {edges.map((edge) => (
                <TableRow
                  key={`${edge.source}-${edge.target}`}
                  hover
                  selected={
                    Boolean(selectedService) &&
                    (edge.source === selectedService || edge.target === selectedService)
                  }
                >
                  <TableCell>{edge.source}</TableCell>
                  <TableCell>{edge.target}</TableCell>
                  <TableCell align="right">{formatCompact(edge.calls)}</TableCell>
                  <TableCell align="right">{formatCompact(edge.errors)}</TableCell>
                  <TableCell align="right">{edge.averageDurationMs.toFixed(1)} ms</TableCell>
                  <TableCell>
                    <Chip
                      size="small"
                      variant="outlined"
                      color={edge.errors > 0 ? "error" : "success"}
                      label={edge.errors > 0 ? "ERROR" : "OK"}
                    />
                  </TableCell>
                </TableRow>
              ))}
            </TableBody>
          </Table>
        </TableContainer>
      </Paper>
    </>
  );
}

function GraphMetric({
  label,
  value,
  danger = false,
}: {
  label: string;
  value: string;
  danger?: boolean;
}) {
  return (
    <Box sx={{ px: 2, py: 1.75, borderRight: "1px solid", borderColor: "divider" }}>
      <Typography variant="caption" color="text.secondary">
        {label}
      </Typography>
      <Typography variant="h2" color={danger ? "error.main" : "text.primary"} sx={{ mt: 0.4 }}>
        {value}
      </Typography>
    </Box>
  );
}

function GraphCanvas({
  nodes,
  edges,
  width,
  height,
  selectedService,
  onSelect,
}: {
  nodes: Array<{ name: string; x: number; y: number; alert: boolean }>;
  edges: Array<ServiceEdge & { x1: number; y1: number; x2: number; y2: number }>;
  width: number;
  height: number;
  selectedService: string;
  onSelect: (service: string) => void;
}) {
  return (
    <Box sx={{ overflowX: "auto" }}>
      <Box
        component="svg"
        viewBox={`0 0 ${width} ${height}`}
        role="img"
        aria-label="服务调用拓扑"
        sx={{ display: "block", width: "100%", minWidth: 720, minHeight: 420 }}
      >
        <defs>
          <marker
            id="service-edge-arrow"
            markerWidth="8"
            markerHeight="8"
            refX="6"
            refY="4"
            orient="auto"
          >
            <path d="M0,0 L8,4 L0,8 z" fill="#9aafa7" />
          </marker>
        </defs>
        {edges.map((edge) => {
          const highlighted =
            !selectedService || edge.source === selectedService || edge.target === selectedService;
          return (
            <g key={`${edge.source}-${edge.target}`} opacity={highlighted ? 1 : 0.16}>
              <line
                x1={edge.x1}
                y1={edge.y1}
                x2={edge.x2}
                y2={edge.y2}
                stroke={edge.errors > 0 ? "#bc5c4b" : "#8ca99f"}
                strokeWidth={highlighted && selectedService ? 2.8 : 1.7}
                markerEnd="url(#service-edge-arrow)"
              />
              <text
                x={(edge.x1 + edge.x2) / 2}
                y={(edge.y1 + edge.y2) / 2 - 6}
                textAnchor="middle"
                fill="#65756f"
                fontSize="11"
              >
                {formatCompact(edge.calls)}
              </text>
            </g>
          );
        })}
        {nodes.map((node) => {
          const active = !selectedService || selectedService === node.name;
          return (
            <g
              key={node.name}
              onClick={() => onSelect(node.name)}
              role="button"
              tabIndex={0}
              opacity={active ? 1 : 0.36}
              style={{ cursor: "pointer" }}
            >
              <rect
                x={node.x - 70}
                y={node.y - 22}
                width="140"
                height="44"
                rx="7"
                fill={selectedService === node.name ? "#e3eee9" : "#fffdf8"}
                stroke={
                  node.alert ? "#bc5c4b" : selectedService === node.name ? "#2f7565" : "#c9d1ca"
                }
                strokeWidth="1.5"
              />
              <circle
                cx={node.x - 51}
                cy={node.y}
                r="5"
                fill={node.alert ? "#bc5c4b" : "#3f907c"}
              />
              <text
                x={node.x + 8}
                y={node.y + 4}
                textAnchor="middle"
                fill="#24332e"
                fontSize="12"
                fontWeight="650"
              >
                {shorten(node.name, 16)}
              </text>
            </g>
          );
        })}
      </Box>
    </Box>
  );
}

function buildGraph(edges: ServiceEdge[], selectedService: string) {
  const names = [...new Set(edges.flatMap((edge) => [edge.source, edge.target]))];
  const columns = Math.max(1, Math.min(5, Math.ceil(Math.sqrt(names.length))));
  const rows = Math.max(1, Math.ceil(names.length / columns));
  const width = Math.max(1000, columns * 205 + 80);
  const height = Math.max(420, rows * 100 + 100);
  const positions = new Map<string, { name: string; x: number; y: number; alert: boolean }>();
  names.forEach((name, index) => {
    const column = index % columns;
    const row = Math.floor(index / columns);
    positions.set(name, {
      name,
      x: 100 + column * ((width - 200) / Math.max(columns - 1, 1)),
      y: 70 + row * 95,
      alert: edges.some(
        (edge) => edge.errors > 0 && (edge.source === name || edge.target === name),
      ),
    });
  });

  return {
    width,
    height,
    nodes: [...positions.values()],
    edges: edges
      .filter((edge) => positions.has(edge.source) && positions.has(edge.target))
      .map((edge) => {
        const source = positions.get(edge.source)!;
        const target = positions.get(edge.target)!;
        return {
          ...edge,
          x1: source.x,
          y1: source.y,
          x2: target.x,
          y2: target.y,
        };
      })
      .sort((left, right) => {
        const leftSelected =
          selectedService === left.source || selectedService === left.target ? 1 : 0;
        const rightSelected =
          selectedService === right.source || selectedService === right.target ? 1 : 0;
        return rightSelected - leftSelected;
      }),
  };
}

function serviceGraphSql(hours: number) {
  return `SELECT parent.service_name AS source_service,
       child.service_name AS target_service,
       COUNT(*) AS call_count,
       SUM(CASE
             WHEN child.span_status_code IN ('ERROR', 'STATUS_CODE_ERROR') THEN 1
             ELSE 0
           END) AS error_count,
       ROUND(AVG(child.duration_nano) / 1000000.0, 2) AS avg_duration_ms
FROM opentelemetry_traces child
JOIN opentelemetry_traces parent
  ON child.trace_id = parent.trace_id
 AND child.parent_span_id = parent.span_id
WHERE child.timestamp >= now() - INTERVAL '${Math.max(1, hours)} hour'
GROUP BY child.service_name, parent.service_name
ORDER BY call_count DESC
LIMIT 500`;
}

function formatCompact(value: number) {
  if (value >= 1_000_000) {
    return `${(value / 1_000_000).toFixed(1)}M`;
  }
  if (value >= 1_000) {
    return `${(value / 1_000).toFixed(1)}k`;
  }
  return String(value);
}

function shorten(value: string, max: number) {
  return value.length > max ? `${value.slice(0, max - 3)}...` : value;
}
