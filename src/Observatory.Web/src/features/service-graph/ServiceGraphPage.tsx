import { useCallback, useEffect, useMemo, useRef, useState } from "react";
import {
  Box,
  Button,
  Checkbox,
  Chip,
  FormControlLabel,
  LinearProgress,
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
  TextField,
  Tooltip,
  Typography,
  useMediaQuery,
  useTheme,
} from "@mui/material";
import { ChevronDown, ChevronUp, Network, RefreshCw, Search, X } from "lucide-react";
import { useSearchParams } from "react-router-dom";
import { toQueryString } from "../../shared/api/client";
import { useAuth } from "../../shared/auth/AuthProvider";
import { PageHeader } from "../../shared/components/PageHeader";
import { EmptyState, ErrorState, LoadingState } from "../../shared/components/PageState";
import { TimeRangePicker } from "../../shared/components/TimeRangePicker";
import {
  readTimeRangeFromParams,
  resolveTimeRange,
  writeTimeRangeToParams,
  type TimeRange,
} from "../../shared/timeRange";
import { formatDuration } from "../../shared/utils";
import { ServiceDetailDrawer } from "./ServiceDetailDrawer";
import { ServiceGraphCanvas, ServiceGraphLegend } from "./ServiceGraphCanvas";
import {
  edgeId,
  formatCompact,
  formatPercent,
  summarizeEdges,
  type GraphSelection,
  type ServiceGraphResponse,
} from "./serviceGraphModel";

const minCallOptions = [
  { value: 0, label: "不限流量" },
  { value: 10, label: "≥ 10 次" },
  { value: 100, label: "≥ 100 次" },
  { value: 500, label: "≥ 500 次" },
];

const autoRefreshOptions = [
  { value: 0, label: "自动刷新关闭" },
  { value: 15, label: "每 15 秒刷新" },
  { value: 30, label: "每 30 秒刷新" },
  { value: 60, label: "每 60 秒刷新" },
];

type SortKey = "calls" | "errorRate" | "averageDurationMs" | "p95DurationMs";
type SortState = { key: SortKey; direction: "asc" | "desc" };

export function ServiceGraphPage() {
  const { activeTenant, request } = useAuth();
  const theme = useTheme();
  const compact = useMediaQuery(theme.breakpoints.down("md"));
  const [searchParams, setSearchParams] = useSearchParams();

  const [timeRange, setTimeRange] = useState<TimeRange>(() =>
    readTimeRangeFromParams(searchParams),
  );
  const [focusService, setFocusService] = useState(() => searchParams.get("service") ?? "");
  const [errorsOnly, setErrorsOnly] = useState(() => searchParams.get("errorsOnly") === "true");
  const [minCalls, setMinCalls] = useState(() => readMinCalls(searchParams.get("minCalls")));
  const [includeIsolated, setIncludeIsolated] = useState(
    () => searchParams.get("isolated") === "true",
  );
  const [autoRefreshSeconds, setAutoRefreshSeconds] = useState(0);

  const [data, setData] = useState<ServiceGraphResponse>({ nodes: [], edges: [] });
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState("");
  const [lastUpdated, setLastUpdated] = useState<number | null>(null);
  const [selection, setSelection] = useState<GraphSelection | null>(null);
  const [sort, setSort] = useState<SortState>({ key: "calls", direction: "desc" });
  const loadingRef = useRef(false);

  const load = useCallback(async () => {
    if (!activeTenant) {
      return;
    }
    setLoading(true);
    setError("");
    const range = resolveTimeRange(timeRange);
    try {
      const result = await request<ServiceGraphResponse>(
        `/api/v1/service-graph${toQueryString({
          tenantId: activeTenant.id,
          ...range,
        })}`,
      );
      setData({
        nodes: Array.isArray(result?.nodes) ? result.nodes : [],
        edges: Array.isArray(result?.edges) ? result.edges : [],
      });
      setLastUpdated(Date.now());
    } catch (exception) {
      setError(exception instanceof Error ? exception.message : "服务图加载失败。");
    } finally {
      setLoading(false);
    }
  }, [activeTenant, timeRange, request]);

  useEffect(() => {
    void load();
  }, [load]);

  useEffect(() => {
    loadingRef.current = loading;
  }, [loading]);

  useEffect(() => {
    if (autoRefreshSeconds <= 0) {
      return;
    }
    const timer = window.setInterval(() => {
      if (!loadingRef.current) {
        void load();
      }
    }, autoRefreshSeconds * 1000);
    return () => window.clearInterval(timer);
  }, [autoRefreshSeconds, load]);

  useEffect(() => {
    const params = new URLSearchParams();
    writeTimeRangeToParams(params, timeRange);
    if (focusService.trim()) {
      params.set("service", focusService.trim());
    }
    if (errorsOnly) {
      params.set("errorsOnly", "true");
    }
    if (minCalls > 0) {
      params.set("minCalls", String(minCalls));
    }
    if (includeIsolated) {
      params.set("isolated", "true");
    }
    setSearchParams(params, { replace: true });
  }, [timeRange, focusService, errorsOnly, minCalls, includeIsolated, setSearchParams]);

  const visibleEdges = useMemo(
    () => data.edges.filter((edge) => (!errorsOnly || edge.errors > 0) && edge.calls >= minCalls),
    [data.edges, errorsOnly, minCalls],
  );

  const visibleNodes = useMemo(() => {
    const touched = new Set<string>();
    for (const edge of visibleEdges) {
      touched.add(edge.source);
      touched.add(edge.target);
    }
    const filtering = errorsOnly || minCalls > 0;
    return data.nodes.filter((node) => {
      if (errorsOnly && node.errors > 0) {
        return true;
      }
      if (touched.has(node.name)) {
        return true;
      }
      return !filtering && includeIsolated;
    });
  }, [data.nodes, visibleEdges, errorsOnly, minCalls, includeIsolated]);

  const tableEdges = useMemo(() => {
    const query = focusService.trim().toLowerCase();
    const filtered = query
      ? visibleEdges.filter(
          (edge) =>
            edge.source.toLowerCase().includes(query) || edge.target.toLowerCase().includes(query),
        )
      : visibleEdges;
    return [...filtered].sort((left, right) => {
      const delta = left[sort.key] - right[sort.key];
      return sort.direction === "asc" ? delta : -delta;
    });
  }, [visibleEdges, focusService, sort]);

  const totals = useMemo(() => summarizeEdges(visibleEdges), [visibleEdges]);
  const filtersActive = Boolean(focusService.trim()) || errorsOnly || minCalls > 0;

  const resetFilters = () => {
    setFocusService("");
    setErrorsOnly(false);
    setMinCalls(0);
    setIncludeIsolated(false);
  };

  const toggleSort = (key: SortKey) =>
    setSort((current) =>
      current.key === key
        ? { key, direction: current.direction === "asc" ? "desc" : "asc" }
        : { key, direction: key === "calls" ? "desc" : "asc" },
    );

  const selectedLabel =
    selection?.kind === "node" ? selection.id : selection?.kind === "edge" ? selection.id : "";

  return (
    <>
      <PageHeader
        eyebrow="SERVICE MAP"
        title="服务图"
        description={`${activeTenant?.name ?? "未选择租户"} · 调用拓扑、错误率与耗时分布`}
        actions={
          <>
            <TimeRangePicker
              value={timeRange}
              onChange={setTimeRange}
              minWidth={200}
              ariaLabel="服务图时间范围"
            />
            <Select
              size="small"
              value={autoRefreshSeconds}
              onChange={(event) => setAutoRefreshSeconds(Number(event.target.value))}
              inputProps={{ "aria-label": "自动刷新" }}
              sx={{ minWidth: 150 }}
            >
              {autoRefreshOptions.map((option) => (
                <MenuItem key={option.value} value={option.value}>
                  {option.label}
                </MenuItem>
              ))}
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

      <Paper variant="outlined" sx={{ p: 1.5, mb: 2 }}>
        <Stack
          direction={compact ? "column" : "row"}
          spacing={1.5}
          sx={{ alignItems: compact ? "stretch" : "center", flexWrap: "wrap" }}
        >
          <TextField
            size="small"
            value={focusService}
            onChange={(event) => setFocusService(event.target.value)}
            placeholder="聚焦服务..."
            slotProps={{
              input: {
                startAdornment: <Search size={15} style={{ marginRight: 6, color: "#63706b" }} />,
              },
            }}
            sx={{ minWidth: 220 }}
          />
          <FormControlLabel
            control={
              <Checkbox
                size="small"
                checked={errorsOnly}
                onChange={(event) => setErrorsOnly(event.target.checked)}
              />
            }
            label="仅显示异常"
          />
          <FormControlLabel
            control={
              <Checkbox
                size="small"
                checked={includeIsolated}
                onChange={(event) => setIncludeIsolated(event.target.checked)}
              />
            }
            label="包含孤立服务"
          />
          <Select
            size="small"
            value={minCalls}
            onChange={(event) => setMinCalls(Number(event.target.value))}
            inputProps={{ "aria-label": "最小调用量" }}
            sx={{ minWidth: 130 }}
          >
            {minCallOptions.map((option) => (
              <MenuItem key={option.value} value={option.value}>
                {option.label}
              </MenuItem>
            ))}
          </Select>
          {filtersActive && (
            <Button size="small" onClick={resetFilters} startIcon={<X size={14} />}>
              清除筛选
            </Button>
          )}
          <Box sx={{ flexGrow: 1 }} />
          <ServiceGraphLegend />
          {lastUpdated && (
            <Typography variant="caption" color="text.secondary">
              更新于 {formatClock(lastUpdated)}
            </Typography>
          )}
        </Stack>
        {loading && <LinearProgress sx={{ mt: 1.5 }} />}
      </Paper>

      <Box
        sx={{
          display: "grid",
          gridTemplateColumns: {
            xs: "repeat(2, minmax(0, 1fr))",
            md: "repeat(6, minmax(0, 1fr))",
          },
          gap: "1px",
          bgcolor: "divider",
          border: "1px solid",
          borderColor: "divider",
          mb: 2,
        }}
      >
        <GraphMetric label="服务" value={String(visibleNodes.length)} />
        <GraphMetric label="调用" value={formatCompact(totals.calls)} />
        <GraphMetric label="错误" value={formatCompact(totals.errors)} danger={totals.errors > 0} />
        <GraphMetric
          label="错误率"
          value={formatPercent(totals.errorRate)}
          danger={totals.errorRate >= 0.05}
        />
        <GraphMetric label="平均耗时" value={formatDuration(totals.averageDurationMs)} />
        <GraphMetric label="加权 P95" value={formatDuration(totals.p95DurationMs)} />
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
          <Stack direction="row" spacing={1} sx={{ alignItems: "center" }}>
            <Network size={18} color="#2f7565" />
            <Typography variant="h3">调用拓扑</Typography>
            <Typography variant="caption" color="text.secondary">
              {visibleNodes.length} 个服务 · {visibleEdges.length} 条关系
            </Typography>
          </Stack>
          {selection && (
            <Chip
              size="small"
              variant="outlined"
              label={selectedLabel}
              onDelete={() => setSelection(null)}
            />
          )}
        </Stack>

        {loading && data.nodes.length === 0 ? (
          <Box sx={{ p: 2 }}>
            <LoadingState label="正在计算服务依赖" />
          </Box>
        ) : data.nodes.length === 0 ? (
          <Box sx={{ p: 2 }}>
            <EmptyState
              title="当前时间窗没有服务数据"
              description="需要有 Trace 数据，且跨服务的父子 Span 才能形成调用关系。"
            />
          </Box>
        ) : visibleNodes.length === 0 ? (
          <Box sx={{ p: 2 }}>
            <EmptyState
              title="筛选后没有匹配的服务"
              description="尝试清除筛选条件或扩大时间范围。"
              action={
                <Button size="small" onClick={resetFilters}>
                  清除筛选
                </Button>
              }
            />
          </Box>
        ) : (
          <ServiceGraphCanvas
            nodes={visibleNodes}
            edges={visibleEdges}
            selected={selection}
            searchQuery={focusService}
            height={compact ? 430 : 600}
            showMiniMap={!compact}
            onSelect={setSelection}
          />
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
          <Stack direction="row" spacing={1} sx={{ alignItems: "center" }}>
            <Typography variant="h3">调用明细</Typography>
            <Typography variant="caption" color="text.secondary">
              {tableEdges.length} 条关系
            </Typography>
          </Stack>
          <Typography variant="caption" color="text.secondary">
            点击行查看详情
          </Typography>
        </Stack>
        {tableEdges.length === 0 ? (
          <Box sx={{ p: 2 }}>
            <EmptyState
              title={
                data.edges.length === 0 ? "暂无可展示的调用关系" : "没有符合筛选条件的调用关系"
              }
              description={
                data.edges.length === 0
                  ? "扩大时间范围或确认服务是否已上报 Trace。"
                  : "调整筛选条件后可重新查看。"
              }
            />
          </Box>
        ) : (
          <TableContainer>
            <Table size="small" sx={{ minWidth: 820 }}>
              <TableHead>
                <TableRow>
                  <TableCell>上游</TableCell>
                  <TableCell>下游</TableCell>
                  <SortableCell
                    label="调用次数"
                    align="right"
                    active={sort.key === "calls"}
                    direction={sort.direction}
                    onClick={() => toggleSort("calls")}
                  />
                  <TableCell align="right" sx={{ whiteSpace: "nowrap" }}>
                    错误
                  </TableCell>
                  <SortableCell
                    label="错误率"
                    align="right"
                    active={sort.key === "errorRate"}
                    direction={sort.direction}
                    onClick={() => toggleSort("errorRate")}
                  />
                  <SortableCell
                    label="平均耗时"
                    align="right"
                    active={sort.key === "averageDurationMs"}
                    direction={sort.direction}
                    onClick={() => toggleSort("averageDurationMs")}
                  />
                  <SortableCell
                    label="P95"
                    align="right"
                    active={sort.key === "p95DurationMs"}
                    direction={sort.direction}
                    onClick={() => toggleSort("p95DurationMs")}
                  />
                  <TableCell align="right" sx={{ whiteSpace: "nowrap" }}>
                    吞吐
                  </TableCell>
                  <TableCell sx={{ whiteSpace: "nowrap" }}>状态</TableCell>
                </TableRow>
              </TableHead>
              <TableBody>
                {tableEdges.map((edge) => {
                  const id = edgeId(edge);
                  const selectedRow =
                    selection?.kind === "edge"
                      ? selection.id === id
                      : selection?.kind === "node"
                        ? edge.source === selection.id || edge.target === selection.id
                        : false;
                  return (
                    <TableRow
                      key={id}
                      hover
                      selected={selectedRow}
                      onClick={() => setSelection({ kind: "edge", id })}
                      sx={{ cursor: "pointer" }}
                    >
                      <TableCell>{edge.source}</TableCell>
                      <TableCell>{edge.target}</TableCell>
                      <TableCell align="right">{formatCompact(edge.calls)}</TableCell>
                      <TableCell align="right" sx={{ whiteSpace: "nowrap" }}>
                        <Typography
                          variant="caption"
                          color={edge.errors > 0 ? "error.main" : "text.primary"}
                          sx={{ fontWeight: edge.errors > 0 ? 650 : 400 }}
                        >
                          {formatCompact(edge.errors)}
                        </Typography>
                      </TableCell>
                      <TableCell align="right">{formatPercent(edge.errorRate)}</TableCell>
                      <TableCell align="right">{formatDuration(edge.averageDurationMs)}</TableCell>
                      <TableCell align="right">{formatDuration(edge.p95DurationMs)}</TableCell>
                      <TableCell align="right" sx={{ whiteSpace: "nowrap" }}>
                        {edge.throughput.toFixed(2)} req/s
                      </TableCell>
                      <TableCell>
                        <Tooltip title={edge.errors > 0 ? "存在错误 Span" : "窗口内调用正常"}>
                          <Chip
                            size="small"
                            variant="outlined"
                            color={edge.errors > 0 ? "error" : "success"}
                            label={edge.errors > 0 ? "ERROR" : "OK"}
                          />
                        </Tooltip>
                      </TableCell>
                    </TableRow>
                  );
                })}
              </TableBody>
            </Table>
          </TableContainer>
        )}
      </Paper>

      <ServiceDetailDrawer
        open={Boolean(selection)}
        selection={selection}
        nodes={data.nodes}
        edges={data.edges}
        timeRange={timeRange}
        onClose={() => setSelection(null)}
        onSelectEdge={(edge) => setSelection({ kind: "edge", id: edgeId(edge) })}
      />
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
    <Box sx={{ px: 2, py: 1.6, bgcolor: "background.paper" }}>
      <Typography variant="caption" color="text.secondary">
        {label}
      </Typography>
      <Typography
        variant="h2"
        color={danger ? "error.main" : "text.primary"}
        sx={{ mt: 0.35, fontSize: 22 }}
      >
        {value}
      </Typography>
    </Box>
  );
}

function SortableCell({
  label,
  align,
  active,
  direction,
  onClick,
}: {
  label: string;
  align: "left" | "right";
  active: boolean;
  direction: "asc" | "desc";
  onClick: () => void;
}) {
  return (
    <TableCell
      align={align}
      onClick={onClick}
      sx={{ cursor: "pointer", userSelect: "none", whiteSpace: "nowrap" }}
    >
      <Stack
        direction="row"
        spacing={0.25}
        sx={{
          alignItems: "center",
          justifyContent: align === "right" ? "flex-end" : "flex-start",
        }}
      >
        <span>{label}</span>
        {active && (direction === "asc" ? <ChevronUp size={12} /> : <ChevronDown size={12} />)}
      </Stack>
    </TableCell>
  );
}

function readMinCalls(raw: string | null) {
  const value = Number(raw);
  return minCallOptions.some((option) => option.value === value) ? value : 0;
}

function formatClock(timestamp: number) {
  return new Intl.DateTimeFormat("zh-CN", {
    hour: "2-digit",
    minute: "2-digit",
    second: "2-digit",
    hour12: false,
  }).format(new Date(timestamp));
}
