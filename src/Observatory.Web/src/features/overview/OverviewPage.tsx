import { useCallback, useEffect, useMemo, useState } from "react";
import {
  Box,
  Button,
  Chip,
  Divider,
  IconButton,
  LinearProgress,
  Paper,
  Stack,
  Table,
  TableBody,
  TableCell,
  TableContainer,
  TableHead,
  TableRow,
  Tooltip,
  Typography,
} from "@mui/material";
import {
  Activity,
  ArrowRight,
  BellRing,
  CircleAlert,
  RefreshCw,
  ScrollText,
  Siren,
  Waypoints,
} from "lucide-react";
import { Link, useNavigate } from "react-router-dom";
import { toQueryString } from "../../shared/api/client";
import { useAuth } from "../../shared/auth/AuthProvider";
import { EmptyState, ErrorState, LoadingState } from "../../shared/components/PageState";
import { PageHeader } from "../../shared/components/PageHeader";
import type { TelemetryQueryResult, TelemetryRow } from "../../shared/types";
import { formatDuration, formatNumber, formatTimestamp, timeRange } from "../../shared/utils";

type OverviewData = {
  summary: TelemetryQueryResult;
  logs: TelemetryQueryResult;
  traces: TelemetryQueryResult;
  incidents: IncidentSummary[];
  alerts: AlertInstance[];
};

type IncidentSummary = {
  id: string;
  title: string;
  severity: string;
  status: string;
  updatedAt: string;
};

type AlertInstance = {
  id: string;
  ruleName: string;
  severity: string;
  status: string;
  value: number;
  startedAt: string;
  resolvedAt: string | null;
};

export function OverviewPage() {
  const { activeTenant, request } = useAuth();
  const navigate = useNavigate();
  const [data, setData] = useState<OverviewData | null>(null);
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState("");
  const [refreshKey, setRefreshKey] = useState(0);

  const load = useCallback(async () => {
    if (!activeTenant) {
      return;
    }
    setLoading(true);
    setError("");
    const range = timeRange(1);
    try {
      const tenant = activeTenant.id;
      const [summary, logs, traces, incidents, alerts] = await Promise.all([
        request<TelemetryQueryResult>(
          `/api/v1/overview${toQueryString({ tenantId: tenant, ...range })}`,
        ),
        request<TelemetryQueryResult>(
          `/api/v1/logs${toQueryString({
            tenantId: tenant,
            severity: "error",
            ...range,
            limit: 8,
          })}`,
        ),
        request<TelemetryQueryResult>(
          `/api/v1/traces${toQueryString({
            tenantId: tenant,
            service: "checkout",
            orderByDuration: "true",
            ...range,
            limit: 8,
          })}`,
        ),
        request<IncidentSummary[]>(`/api/v1/incidents${toQueryString({ tenantId: tenant })}`),
        request<AlertInstance[]>(
          `/api/v1/alerts/instances${toQueryString({ tenantId: tenant, limit: 8 })}`,
        ),
      ]);
      setData({ summary, logs, traces, incidents, alerts });
    } catch (exception) {
      setError(exception instanceof Error ? exception.message : "加载总览失败。");
    } finally {
      setLoading(false);
    }
  }, [activeTenant, request]);

  useEffect(() => {
    void load();
  }, [load, refreshKey]);

  const metrics = useMemo(() => summarize(data?.summary.rows ?? []), [data]);
  const logByService = useMemo(() => groupLogs(data?.logs.rows ?? []), [data]);
  const activeIncidents = data?.incidents.filter((item) => item.status !== "resolved") ?? [];

  if (!activeTenant) {
    return (
      <>
        <PageHeader eyebrow="SIGNAL OVERVIEW" title="运行总览" />
        <EmptyState title="当前账号没有可访问的租户" />
      </>
    );
  }

  return (
    <>
      <PageHeader
        eyebrow="SIGNAL OVERVIEW"
        title="运行总览"
        description={`${activeTenant.name} · 最近 1 小时`}
        actions={
          <Tooltip title="刷新数据">
            <IconButton
              onClick={() => setRefreshKey((value) => value + 1)}
              aria-label="刷新数据"
              sx={{ border: "1px solid", borderColor: "divider", bgcolor: "background.paper" }}
            >
              <RefreshCw size={18} />
            </IconButton>
          </Tooltip>
        }
      />

      {error && <ErrorState message={error} onRetry={() => setRefreshKey((value) => value + 1)} />}

      <Box
        sx={{
          display: "grid",
          gridTemplateColumns: { xs: "1fr 1fr", lg: "repeat(4, 1fr)" },
          border: "1px solid",
          borderColor: "divider",
          bgcolor: "background.paper",
          borderRadius: 1,
          overflow: "hidden",
        }}
      >
        <SignalMetric
          label="日志总量"
          value={formatNumber(metrics.logs)}
          detail="近似计数"
          icon={<ScrollText size={18} />}
          accent="#2f7565"
        />
        <SignalMetric
          label="错误日志"
          value={formatNumber(metrics.logErrors)}
          detail={metrics.logs ? `${((metrics.logErrors / metrics.logs) * 100).toFixed(1)}%` : "0%"}
          icon={<CircleAlert size={18} />}
          accent="#b75242"
        />
        <SignalMetric
          label="根 Span"
          value={formatNumber(metrics.traces)}
          detail="最近 1 小时"
          icon={<Waypoints size={18} />}
          accent="#46748b"
        />
        <SignalMetric
          label="错误链路"
          value={formatNumber(metrics.traceErrors)}
          detail={
            metrics.traces ? `${((metrics.traceErrors / metrics.traces) * 100).toFixed(1)}%` : "0%"
          }
          icon={<Activity size={18} />}
          accent="#b77a24"
        />
      </Box>

      {loading && !data ? (
        <LoadingState label="正在汇总遥测信号" />
      ) : (
        <Box
          sx={{
            display: "grid",
            gridTemplateColumns: { xs: "1fr", xl: "minmax(0, 1.4fr) minmax(320px, .8fr)" },
            gap: 2,
            mt: 2,
          }}
        >
          <Panel
            title="最近错误日志"
            meta="按时间倒序"
            action={
              <Button component={Link} to="/logs" size="small" endIcon={<ArrowRight size={15} />}>
                全部日志
              </Button>
            }
          >
            {data?.logs.rows.length ? (
              <TableContainer sx={{ overflowX: "auto" }}>
                <Table size="small" sx={{ minWidth: 680 }}>
                  <TableHead>
                    <TableRow>
                      <TableCell>时间</TableCell>
                      <TableCell>服务</TableCell>
                      <TableCell>级别</TableCell>
                      <TableCell>消息</TableCell>
                      <TableCell align="right">追踪</TableCell>
                    </TableRow>
                  </TableHead>
                  <TableBody>
                    {data.logs.rows.slice(0, 6).map((row, index) => (
                      <TableRow key={`${String(row.ts)}-${index}`} hover>
                        <TableCell sx={{ whiteSpace: "nowrap" }}>
                          {formatTimestamp(row.ts)}
                        </TableCell>
                        <TableCell>{String(row.service_name ?? "—")}</TableCell>
                        <TableCell>
                          <SeverityChip value={String(row.severity ?? "info")} />
                        </TableCell>
                        <TableCell
                          sx={{
                            maxWidth: 360,
                            overflow: "hidden",
                            textOverflow: "ellipsis",
                            whiteSpace: "nowrap",
                          }}
                          title={String(row.message ?? "")}
                        >
                          {String(row.message ?? "—")}
                        </TableCell>
                        <TableCell align="right">
                          {typeof row.trace_id === "string" && (
                            <Tooltip title="查看链路">
                              <IconButton
                                size="small"
                                onClick={() =>
                                  navigate(`/traces/${encodeURIComponent(String(row.trace_id))}`)
                                }
                                aria-label="查看链路"
                              >
                                <Waypoints size={15} />
                              </IconButton>
                            </Tooltip>
                          )}
                        </TableCell>
                      </TableRow>
                    ))}
                  </TableBody>
                </Table>
              </TableContainer>
            ) : (
              <EmptyState title="当前时间窗没有错误日志" />
            )}
          </Panel>

          <Stack spacing={2}>
            <Panel
              title="未解决事件"
              meta={`${activeIncidents.length} 个`}
              action={
                <Button component={Link} to="/incidents" size="small">
                  事件中心
                </Button>
              }
            >
              <Stack divider={<Divider flexItem />}>
                {activeIncidents.slice(0, 4).map((incident) => (
                  <Stack
                    key={incident.id}
                    component={Link}
                    to="/incidents"
                    direction="row"
                    spacing={1}
                    sx={{
                      justifyContent: "space-between",
                      alignItems: "center",
                      px: 2,
                      py: 1.2,
                      color: "inherit",
                      textDecoration: "none",
                      "&:hover": { bgcolor: "#f7f3ea" },
                    }}
                  >
                    <Stack
                      direction="row"
                      spacing={1}
                      sx={{
                        alignItems: "center",
                        minWidth: 0,
                      }}
                    >
                      <Siren
                        size={16}
                        color={incident.severity === "critical" ? "#ba4b3c" : "#b47b24"}
                      />
                      <Typography
                        variant="body2"
                        noWrap
                        sx={{
                          fontWeight: 650,
                        }}
                      >
                        {incident.title}
                      </Typography>
                    </Stack>
                    <Chip
                      size="small"
                      variant="outlined"
                      color={incident.status === "open" ? "error" : "warning"}
                      label={incident.status.toUpperCase()}
                    />
                  </Stack>
                ))}
                {!activeIncidents.length && (
                  <Typography variant="body2" color="text.secondary" sx={{ px: 2, py: 1.5 }}>
                    当前没有未解决事件。
                  </Typography>
                )}
              </Stack>
            </Panel>

            <Panel title="错误日志分布" meta="按服务">
              <Stack spacing={1.5} sx={{ px: 2, pb: 2 }}>
                {logByService.length ? (
                  logByService.map((item) => (
                    <Box key={item.service}>
                      <Stack
                        direction="row"
                        sx={{
                          justifyContent: "space-between",
                          mb: 0.6,
                        }}
                      >
                        <Typography
                          variant="body2"
                          sx={{
                            fontWeight: 650,
                          }}
                        >
                          {item.service}
                        </Typography>
                        <Typography variant="caption" color="text.secondary">
                          {item.count}
                        </Typography>
                      </Stack>
                      <LinearProgress
                        variant="determinate"
                        value={item.percent}
                        sx={{
                          height: 6,
                          borderRadius: 0,
                          bgcolor: "#ece7dd",
                          "& .MuiLinearProgress-bar": {
                            bgcolor: "#b75242",
                            borderRadius: 0,
                          },
                        }}
                      />
                    </Box>
                  ))
                ) : (
                  <Typography variant="body2" color="text.secondary">
                    当前时间窗没有错误日志。
                  </Typography>
                )}
              </Stack>
            </Panel>

            <Panel
              title="慢链路"
              meta="按耗时倒序"
              action={
                <Button component={Link} to="/traces" size="small">
                  查看链路
                </Button>
              }
            >
              <Stack divider={<Divider flexItem />}>
                {data?.traces.rows.slice(0, 5).map((row) => (
                  <Stack
                    key={String(row.trace_id)}
                    component="button"
                    direction="row"
                    onClick={() => navigate(`/traces/${encodeURIComponent(String(row.trace_id))}`)}
                    sx={{
                      justifyContent: "space-between",
                      alignItems: "center",
                      border: 0,
                      bgcolor: "transparent",
                      textAlign: "left",
                      px: 2,
                      py: 1.25,
                      cursor: "pointer",
                      "&:hover": { bgcolor: "#f7f3ea" },
                    }}
                  >
                    <Box sx={{ minWidth: 0 }}>
                      <Typography
                        variant="body2"
                        noWrap
                        sx={{
                          fontWeight: 650,
                        }}
                      >
                        {String(row.span_name ?? "Span")}
                      </Typography>
                      <Typography variant="caption" color="text.secondary" noWrap>
                        {String(row.service_name ?? "—")} · {String(row.trace_id).slice(0, 12)}
                      </Typography>
                    </Box>
                    <Stack
                      direction="row"
                      spacing={1}
                      sx={{
                        alignItems: "center",
                      }}
                    >
                      {String(row.status_code).toUpperCase() === "ERROR" && (
                        <Chip size="small" color="error" label="ERROR" variant="outlined" />
                      )}
                      <Typography
                        variant="body2"
                        sx={{
                          fontWeight: 700,
                        }}
                      >
                        {formatDuration(Number(row.duration_nano ?? 0) / 1_000_000)}
                      </Typography>
                    </Stack>
                  </Stack>
                ))}
              </Stack>
            </Panel>
          </Stack>
        </Box>
      )}

      <Box sx={{ mt: 2 }}>
        <Panel
          title="最近告警"
          meta="最新触发与恢复"
          action={
            <Button component={Link} to="/alerts" size="small" startIcon={<BellRing size={15} />}>
              告警中心
            </Button>
          }
        >
          <Stack divider={<Divider flexItem />}>
            {(data?.alerts ?? []).slice(0, 6).map((alert) => (
              <Stack
                key={alert.id}
                direction={{ xs: "column", sm: "row" }}
                spacing={1}
                sx={{
                  justifyContent: "space-between",
                  px: 2,
                  py: 1.2,
                }}
              >
                <Stack
                  direction="row"
                  spacing={1}
                  sx={{
                    alignItems: "center",
                  }}
                >
                  <Chip
                    size="small"
                    variant="outlined"
                    color={alert.severity === "critical" ? "error" : "warning"}
                    label={alert.severity.toUpperCase()}
                  />
                  <Typography
                    variant="body2"
                    sx={{
                      fontWeight: 650,
                    }}
                  >
                    {alert.ruleName}
                  </Typography>
                </Stack>
                <Stack
                  direction="row"
                  spacing={1.5}
                  sx={{
                    alignItems: "center",
                  }}
                >
                  <Typography variant="caption" color="text.secondary">
                    {formatTimestamp(alert.startedAt)}
                  </Typography>
                  <Chip
                    size="small"
                    color={alert.status === "firing" ? "error" : "success"}
                    label={alert.status.toUpperCase()}
                  />
                </Stack>
              </Stack>
            ))}
            {!data?.alerts.length && (
              <Typography variant="body2" color="text.secondary" sx={{ px: 2, py: 1.5 }}>
                当前时间窗没有告警实例。
              </Typography>
            )}
          </Stack>
        </Panel>
      </Box>

      {(data?.summary.notice || data?.logs.notice) && (
        <Typography variant="caption" color="text.secondary" sx={{ display: "block", mt: 1.5 }}>
          {data.summary.notice ?? data.logs.notice}
        </Typography>
      )}
    </>
  );
}

function SignalMetric({
  label,
  value,
  detail,
  icon,
  accent,
}: {
  label: string;
  value: string;
  detail: string;
  icon: React.ReactNode;
  accent: string;
}) {
  return (
    <Box
      sx={{
        p: { xs: 2, md: 2.25 },
        minHeight: 126,
        borderRight: { xs: "1px solid #ddd9ce", md: "1px solid #ddd9ce" },
        borderBottom: { xs: "1px solid #ddd9ce", lg: 0 },
        "&:nth-of-type(2n)": { borderRight: { xs: 0, md: "1px solid #ddd9ce" } },
        "&:last-of-type": { borderRight: 0, borderBottom: 0 },
      }}
    >
      <Stack
        direction="row"
        sx={{
          justifyContent: "space-between",
          alignItems: "center",
        }}
      >
        <Typography
          variant="caption"
          color="text.secondary"
          sx={{
            fontWeight: 700,
          }}
        >
          {label}
        </Typography>
        <Box sx={{ color: accent }}>{icon}</Box>
      </Stack>
      <Typography sx={{ mt: 1.2, fontSize: 31, fontWeight: 680, lineHeight: 1 }}>
        {value}
      </Typography>
      <Typography variant="caption" color="text.secondary" sx={{ mt: 1, display: "block" }}>
        {detail}
      </Typography>
    </Box>
  );
}

function Panel({
  title,
  meta,
  action,
  children,
}: {
  title: string;
  meta?: string;
  action?: React.ReactNode;
  children: React.ReactNode;
}) {
  return (
    <Paper variant="outlined" sx={{ borderColor: "divider", minWidth: 0 }}>
      <Stack
        direction="row"
        spacing={1}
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
            alignItems: "baseline",
          }}
        >
          <Typography variant="h3">{title}</Typography>
          {meta && (
            <Typography variant="caption" color="text.secondary">
              {meta}
            </Typography>
          )}
        </Stack>
        {action}
      </Stack>
      {children}
    </Paper>
  );
}

function SeverityChip({ value }: { value: string }) {
  const normalized = value.toLowerCase();
  const color =
    normalized === "error"
      ? "error"
      : normalized === "warn" || normalized === "warning"
        ? "warning"
        : "success";
  return <Chip size="small" variant="outlined" color={color} label={normalized.toUpperCase()} />;
}

function summarize(rows: TelemetryRow[]) {
  let logs = 0;
  let logErrors = 0;
  let traces = 0;
  let traceErrors = 0;
  for (const row of rows) {
    const value = Number(row.value ?? 0);
    if (row.signal === "logs") {
      logs += value;
      if (String(row.dimension).toLowerCase() === "error") {
        logErrors += value;
      }
    }
    if (row.signal === "traces") {
      traces += value;
      if (String(row.dimension).toUpperCase() === "ERROR") {
        traceErrors += value;
      }
    }
  }
  return { logs, logErrors, traces, traceErrors };
}

function groupLogs(rows: TelemetryRow[]) {
  const counts = new Map<string, number>();
  for (const row of rows) {
    const service = String(row.service_name ?? "unknown");
    counts.set(service, (counts.get(service) ?? 0) + 1);
  }
  const max = Math.max(...counts.values(), 1);
  return [...counts.entries()]
    .map(([service, count]) => ({
      service,
      count,
      percent: (count / max) * 100,
    }))
    .sort((left, right) => right.count - left.count);
}
