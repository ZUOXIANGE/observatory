import { useEffect, useMemo, useState } from "react";
import {
  Box,
  Button,
  Chip,
  CircularProgress,
  Divider,
  Drawer,
  IconButton,
  Stack,
  Table,
  TableBody,
  TableCell,
  TableHead,
  TableRow,
  Typography,
} from "@mui/material";
import { ArrowUpRight, ExternalLink, Waypoints, X } from "lucide-react";
import { useNavigate } from "react-router-dom";
import { toQueryString } from "../../shared/api/client";
import { useAuth } from "../../shared/auth/AuthProvider";
import {
  resolveTimeRange,
  timeRangeNavigationParams,
  type TimeRange,
} from "../../shared/timeRange";
import type { TelemetryQueryResult, TelemetryRow } from "../../shared/types";
import { formatDuration, formatTimestamp } from "../../shared/utils";
import {
  HEALTH_COLORS,
  HEALTH_LABELS,
  edgeId,
  formatCompact,
  formatPercent,
  referenceP95,
  resolveHealth,
  type GraphSelection,
  type ServiceGraphEdge,
  type ServiceGraphNode,
} from "./serviceGraphModel";

export type ServiceDetailDrawerProps = {
  open: boolean;
  selection: GraphSelection | null;
  nodes: ServiceGraphNode[];
  edges: ServiceGraphEdge[];
  timeRange: TimeRange;
  onClose: () => void;
  onSelectEdge: (edge: ServiceGraphEdge) => void;
};

export function ServiceDetailDrawer({
  open,
  selection,
  nodes,
  edges,
  timeRange,
  onClose,
  onSelectEdge,
}: ServiceDetailDrawerProps) {
  const { activeTenant, request } = useAuth();
  const navigate = useNavigate();
  const tenantId = activeTenant?.id ?? "";

  const node = useMemo(
    () => (selection?.kind === "node" ? nodes.find((item) => item.name === selection.id) : null),
    [selection, nodes],
  );
  const edge = useMemo(
    () => (selection?.kind === "edge" ? edges.find((item) => edgeId(item) === selection.id) : null),
    [selection, edges],
  );
  const service = node?.name ?? "";

  const [operations, setOperations] = useState<TelemetryQueryResult | null>(null);
  const [errorTraces, setErrorTraces] = useState<TelemetryQueryResult | null>(null);
  const [loading, setLoading] = useState(false);
  const [loadError, setLoadError] = useState("");

  useEffect(() => {
    if (!open || !service || !tenantId) {
      setOperations(null);
      setErrorTraces(null);
      setLoadError("");
      return;
    }

    let cancelled = false;
    const range = resolveTimeRange(timeRange);
    setLoading(true);
    setLoadError("");
    Promise.all([
      request<TelemetryQueryResult>(
        `/api/v1/service-operations${toQueryString({
          tenantId,
          service,
          ...range,
          limit: 10,
        })}`,
      ),
      request<TelemetryQueryResult>(
        `/api/v1/traces${toQueryString({
          tenantId,
          service,
          errorOnly: "true",
          ...range,
          limit: 5,
        })}`,
      ),
    ])
      .then(([operationResult, traceResult]) => {
        if (!cancelled) {
          setOperations(operationResult);
          setErrorTraces(traceResult);
        }
      })
      .catch((exception: unknown) => {
        if (!cancelled) {
          setOperations(null);
          setErrorTraces(null);
          setLoadError(exception instanceof Error ? exception.message : "服务详情加载失败。");
        }
      })
      .finally(() => {
        if (!cancelled) {
          setLoading(false);
        }
      });

    return () => {
      cancelled = true;
    };
  }, [open, service, tenantId, timeRange, request]);

  const incidentEdges = useMemo(() => {
    if (!node) {
      return { incoming: [] as ServiceGraphEdge[], outgoing: [] as ServiceGraphEdge[] };
    }
    return {
      incoming: edges.filter((item) => item.target === node.name),
      outgoing: edges.filter((item) => item.source === node.name),
    };
  }, [node, edges]);

  const baselineP95 = useMemo(() => referenceP95(nodes), [nodes]);

  const openTraceList = (params: Record<string, string | number | undefined>) => {
    navigate(`/traces${toQueryString(params)}`);
  };
  const openLogs = (params: Record<string, string | number | undefined>) => {
    navigate(`/logs${toQueryString(params)}`);
  };

  return (
    <Drawer
      anchor="right"
      open={open}
      onClose={onClose}
      hideBackdrop
      slotProps={{
        paper: {
          sx: {
            width: { xs: "100%", sm: 460 },
            bgcolor: "background.paper",
            borderLeft: "1px solid",
            borderColor: "divider",
          },
        },
      }}
    >
      <Stack
        direction="row"
        sx={{
          alignItems: "flex-start",
          justifyContent: "space-between",
          px: 2,
          py: 1.5,
          borderBottom: "1px solid",
          borderColor: "divider",
          position: "sticky",
          top: 0,
          bgcolor: "background.paper",
          zIndex: 2,
        }}
      >
        <Box sx={{ minWidth: 0 }}>
          <Typography variant="caption" color="text.secondary">
            {node ? "服务详情" : "调用关系详情"}
          </Typography>
          <Typography variant="h3" sx={{ wordBreak: "break-all" }}>
            {node?.name ??
              (edge
                ? `${edge.source} → ${edge.target}`
                : selection?.kind === "edge"
                  ? selection.id
                  : "")}
          </Typography>
          {node && (
            <Stack direction="row" spacing={1} sx={{ alignItems: "center", mt: 0.75 }}>
              <HealthChip health={resolveHealth(node.errorRate, node.p95DurationMs, baselineP95)} />
              <Typography variant="caption" color="text.secondary">
                {formatCompact(node.spanCount)} spans
              </Typography>
            </Stack>
          )}
          {edge && (
            <Stack direction="row" spacing={1} sx={{ alignItems: "center", mt: 0.75 }}>
              <HealthChip health={resolveHealth(edge.errorRate, edge.p95DurationMs, baselineP95)} />
              <Typography variant="caption" color="text.secondary">
                {formatCompact(edge.calls)} 次调用
              </Typography>
            </Stack>
          )}
        </Box>
        <IconButton size="small" onClick={onClose} aria-label="关闭详情">
          <X size={18} />
        </IconButton>
      </Stack>

      <Box sx={{ px: 2, py: 2 }}>
        {node && (
          <>
            <Box
              sx={{
                display: "grid",
                gridTemplateColumns: "repeat(2, minmax(0, 1fr))",
                border: "1px solid",
                borderColor: "divider",
                mb: 2,
              }}
            >
              <DetailMetric label="入站调用" value={formatCompact(node.inboundCalls)} />
              <DetailMetric label="出站调用" value={formatCompact(node.outboundCalls)} />
              <DetailMetric
                label="错误率"
                value={formatPercent(node.errorRate)}
                danger={node.errorRate >= 0.05}
              />
              <DetailMetric label="Span 数" value={formatCompact(node.spanCount)} />
              <DetailMetric label="平均耗时" value={formatDuration(node.averageDurationMs)} />
              <DetailMetric label="P95 耗时" value={formatDuration(node.p95DurationMs)} />
            </Box>

            <Stack direction="row" spacing={1} sx={{ mb: 2 }}>
              <Button
                size="small"
                variant="outlined"
                startIcon={<Waypoints size={15} />}
                onClick={() =>
                  openTraceList({
                    service: node.name,
                    ...timeRangeNavigationParams(timeRange),
                    errorOnly: undefined,
                  })
                }
              >
                查看服务 Trace
              </Button>
              <Button
                size="small"
                variant="outlined"
                onClick={() =>
                  openLogs({ service: node.name, ...timeRangeNavigationParams(timeRange) })
                }
              >
                查看服务日志
              </Button>
            </Stack>

            {(incidentEdges.incoming.length > 0 || incidentEdges.outgoing.length > 0) && (
              <>
                <Typography variant="h3" sx={{ mb: 1 }}>
                  关联调用
                </Typography>
                <Stack spacing={0.75} sx={{ mb: 2 }}>
                  {incidentEdges.incoming.map((item) => (
                    <IncidentEdgeRow
                      key={`in-${edgeId(item)}`}
                      direction="上游"
                      edge={item}
                      peer={item.source}
                      onClick={() => onSelectEdge(item)}
                    />
                  ))}
                  {incidentEdges.outgoing.map((item) => (
                    <IncidentEdgeRow
                      key={`out-${edgeId(item)}`}
                      direction="下游"
                      edge={item}
                      peer={item.target}
                      onClick={() => onSelectEdge(item)}
                    />
                  ))}
                </Stack>
              </>
            )}

            <SectionTitle title="TOP 操作" loading={loading} count={operations?.rows.length} />
            {loadError && (
              <Typography variant="caption" color="error.main">
                {loadError}
              </Typography>
            )}
            {operations && operations.rows.length > 0 && (
              <Table size="small" sx={{ mb: 2 }}>
                <TableHead>
                  <TableRow>
                    <TableCell>操作</TableCell>
                    <TableCell align="right">调用</TableCell>
                    <TableCell align="right">错误</TableCell>
                    <TableCell align="right">P95</TableCell>
                  </TableRow>
                </TableHead>
                <TableBody>
                  {operations.rows.map((row, index) => (
                    <TableRow key={`${stringValue(row, "span_name")}-${index}`}>
                      <TableCell sx={{ maxWidth: 180 }}>
                        <Typography variant="caption" noWrap title={stringValue(row, "span_name")}>
                          {stringValue(row, "span_name") || "—"}
                        </Typography>
                      </TableCell>
                      <TableCell align="right">
                        <Typography variant="caption">
                          {formatCompact(numberValue(row, "call_count"))}
                        </Typography>
                      </TableCell>
                      <TableCell align="right">
                        <Typography
                          variant="caption"
                          color={numberValue(row, "error_count") > 0 ? "error.main" : undefined}
                        >
                          {formatCompact(numberValue(row, "error_count"))}
                        </Typography>
                      </TableCell>
                      <TableCell align="right">
                        <Typography variant="caption">
                          {formatDuration(numberValue(row, "p95_duration_ms"))}
                        </Typography>
                      </TableCell>
                    </TableRow>
                  ))}
                </TableBody>
              </Table>
            )}

            <SectionTitle title="最近错误 Trace" count={errorTraces?.rows.length} />
            {errorTraces && errorTraces.rows.length > 0 ? (
              <Stack spacing={0.75}>
                {errorTraces.rows.map((row) => {
                  const traceId = stringValue(row, "trace_id");
                  return (
                    <Box
                      key={traceId}
                      role="button"
                      tabIndex={0}
                      onClick={() => traceId && navigate(`/traces/${encodeURIComponent(traceId)}`)}
                      onKeyDown={(event) => {
                        if (event.key === "Enter" && traceId) {
                          navigate(`/traces/${encodeURIComponent(traceId)}`);
                        }
                      }}
                      sx={{
                        border: "1px solid",
                        borderColor: "divider",
                        borderRadius: 1,
                        px: 1.25,
                        py: 1,
                        cursor: "pointer",
                        "&:hover": { bgcolor: "#f5f2ea" },
                      }}
                    >
                      <Stack direction="row" sx={{ justifyContent: "space-between", gap: 1 }}>
                        <Typography variant="caption" noWrap sx={{ fontWeight: 650 }}>
                          {stringValue(row, "span_name") || "—"}
                        </Typography>
                        <ExternalLink size={13} color="#63706b" />
                      </Stack>
                      <Stack direction="row" spacing={1} sx={{ mt: 0.5, alignItems: "center" }}>
                        <Typography variant="caption" color="text.secondary">
                          {formatTimestamp(row.timestamp)}
                        </Typography>
                        <Typography variant="caption" color="text.secondary">
                          {formatDuration(numberValue(row, "duration_nano") / 1_000_000)}
                        </Typography>
                        <Chip size="small" variant="outlined" color="error" label="ERROR" />
                      </Stack>
                    </Box>
                  );
                })}
              </Stack>
            ) : (
              !loading && (
                <Typography variant="caption" color="text.secondary">
                  当前时间窗没有错误 Trace。
                </Typography>
              )
            )}
          </>
        )}

        {edge && (
          <>
            <Box
              sx={{
                display: "grid",
                gridTemplateColumns: "repeat(2, minmax(0, 1fr))",
                border: "1px solid",
                borderColor: "divider",
                mb: 2,
              }}
            >
              <DetailMetric label="调用次数" value={formatCompact(edge.calls)} />
              <DetailMetric
                label="错误"
                value={formatCompact(edge.errors)}
                danger={edge.errors > 0}
              />
              <DetailMetric
                label="错误率"
                value={formatPercent(edge.errorRate)}
                danger={edge.errorRate >= 0.05}
              />
              <DetailMetric label="吞吐" value={`${edge.throughput.toFixed(2)} req/s`} />
              <DetailMetric label="平均耗时" value={formatDuration(edge.averageDurationMs)} />
              <DetailMetric label="P95 耗时" value={formatDuration(edge.p95DurationMs)} />
            </Box>

            <Stack spacing={1}>
              <Button
                variant="outlined"
                size="small"
                endIcon={<ArrowUpRight size={15} />}
                onClick={() =>
                  openTraceList({
                    service: edge.target,
                    ...timeRangeNavigationParams(timeRange),
                    errorOnly: edge.errors > 0 ? "true" : undefined,
                  })
                }
              >
                查看下游服务 Trace
              </Button>
              <Button
                variant="outlined"
                size="small"
                endIcon={<ArrowUpRight size={15} />}
                onClick={() =>
                  openLogs({ service: edge.target, ...timeRangeNavigationParams(timeRange) })
                }
              >
                查看下游服务日志
              </Button>
              <Button
                variant="outlined"
                size="small"
                endIcon={<ArrowUpRight size={15} />}
                onClick={() =>
                  openLogs({ service: edge.source, ...timeRangeNavigationParams(timeRange) })
                }
              >
                查看上游服务日志
              </Button>
            </Stack>
          </>
        )}

        {!node && !edge && (
          <Typography variant="body2" color="text.secondary">
            选择一个服务或调用关系查看详情。
          </Typography>
        )}
      </Box>
    </Drawer>
  );
}

function SectionTitle({
  title,
  loading = false,
  count,
}: {
  title: string;
  loading?: boolean;
  count?: number;
}) {
  return (
    <Stack direction="row" spacing={1} sx={{ alignItems: "center", mb: 1, mt: 1.5 }}>
      <Typography variant="h3">{title}</Typography>
      {loading && <CircularProgress size={12} thickness={6} />}
      {typeof count === "number" && (
        <Typography variant="caption" color="text.secondary">
          {count}
        </Typography>
      )}
    </Stack>
  );
}

function DetailMetric({
  label,
  value,
  danger = false,
}: {
  label: string;
  value: string;
  danger?: boolean;
}) {
  return (
    <Box sx={{ px: 1.5, py: 1.25, borderBottom: "1px solid", borderColor: "divider" }}>
      <Typography variant="caption" color="text.secondary">
        {label}
      </Typography>
      <Typography
        sx={{ fontSize: 16, fontWeight: 650, mt: 0.25 }}
        color={danger ? "error.main" : "text.primary"}
      >
        {value}
      </Typography>
    </Box>
  );
}

function HealthChip({ health }: { health: "ok" | "warn" | "error" }) {
  return (
    <Chip
      size="small"
      variant="outlined"
      label={HEALTH_LABELS[health]}
      sx={{
        color: HEALTH_COLORS[health],
        borderColor: HEALTH_COLORS[health],
        bgcolor: `${HEALTH_COLORS[health]}14`,
      }}
    />
  );
}

function IncidentEdgeRow({
  direction,
  edge,
  peer,
  onClick,
}: {
  direction: "上游" | "下游";
  edge: ServiceGraphEdge;
  peer: string;
  onClick: () => void;
}) {
  const health = resolveHealth(edge.errorRate, edge.p95DurationMs, 0);
  return (
    <Box
      role="button"
      tabIndex={0}
      onClick={onClick}
      onKeyDown={(event) => {
        if (event.key === "Enter") {
          onClick();
        }
      }}
      sx={{
        border: "1px solid",
        borderColor: "divider",
        borderRadius: 1,
        px: 1.25,
        py: 0.9,
        cursor: "pointer",
        "&:hover": { bgcolor: "#f5f2ea" },
      }}
    >
      <Stack direction="row" sx={{ justifyContent: "space-between", gap: 1 }}>
        <Stack direction="row" spacing={0.75} sx={{ alignItems: "center", minWidth: 0 }}>
          <Chip size="small" variant="outlined" label={direction} />
          <Typography variant="caption" noWrap sx={{ fontWeight: 650 }}>
            {peer}
          </Typography>
        </Stack>
        <Typography variant="caption" color="text.secondary" sx={{ flexShrink: 0 }}>
          {formatCompact(edge.calls)} · {formatPercent(edge.errorRate)}
        </Typography>
      </Stack>
      <Divider sx={{ my: 0.75 }} />
      <Typography variant="caption" sx={{ color: HEALTH_COLORS[health] }}>
        P95 {formatDuration(edge.p95DurationMs)}
      </Typography>
    </Box>
  );
}

function numberValue(row: TelemetryRow, key: string) {
  const value = Number(row[key] ?? 0);
  return Number.isFinite(value) ? value : 0;
}

function stringValue(row: TelemetryRow, key: string) {
  return String(row[key] ?? "");
}
