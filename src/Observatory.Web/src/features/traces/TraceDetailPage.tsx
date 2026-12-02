import { useCallback, useEffect, useState } from "react";
import {
  Box,
  Button,
  Chip,
  IconButton,
  Paper,
  Stack,
  Tab,
  Tabs,
  Tooltip,
  Typography,
} from "@mui/material";
import { ArrowLeft, Copy, ExternalLink, RefreshCw, TriangleAlert } from "lucide-react";
import { Link, useParams } from "react-router-dom";
import { toQueryString } from "../../shared/api/client";
import { useAuth } from "../../shared/auth/AuthProvider";
import { ErrorState, LoadingState } from "../../shared/components/PageState";
import { TraceWaterfall } from "./TraceWaterfall";
import { TraceFlameGraph } from "./TraceFlameGraph";
import { TraceTimingSummary } from "./TraceTimingSummary";
import type { TraceResponse } from "../../shared/types";
import { formatDuration, formatTimestamp } from "../../shared/utils";

export function TraceDetailPage() {
  const { traceId = "" } = useParams();
  const { activeTenant, request } = useAuth();
  const [trace, setTrace] = useState<TraceResponse | null>(null);
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState("");
  const [refreshKey, setRefreshKey] = useState(0);
  const [traceView, setTraceView] = useState(0);

  const load = useCallback(async () => {
    if (!activeTenant || !traceId) {
      return;
    }
    setLoading(true);
    setError("");
    try {
      const data = await request<TraceResponse>(
        `/api/v1/traces/${encodeURIComponent(traceId)}${toQueryString({
          tenantId: activeTenant.id,
          limit: 2000,
        })}`,
      );
      setTrace(data);
    } catch (exception) {
      setError(exception instanceof Error ? exception.message : "链路加载失败。");
    } finally {
      setLoading(false);
    }
  }, [activeTenant, request, traceId]);

  useEffect(() => {
    void load();
  }, [load, refreshKey]);

  return (
    <>
      <Stack
        direction="row"
        sx={{
          justifyContent: "space-between",
          alignItems: "center",
          mb: 1,
        }}
      >
        <Button component={Link} to="/traces" startIcon={<ArrowLeft size={17} />} size="small">
          返回链路列表
        </Button>
        <Stack direction="row" spacing={1}>
          <Tooltip title="复制 Trace ID">
            <IconButton
              size="small"
              aria-label="复制 Trace ID"
              onClick={() => void navigator.clipboard?.writeText(traceId)}
            >
              <Copy size={16} />
            </IconButton>
          </Tooltip>
          <Tooltip title="刷新链路">
            <IconButton
              size="small"
              aria-label="刷新链路"
              onClick={() => setRefreshKey((value) => value + 1)}
            >
              <RefreshCw size={16} />
            </IconButton>
          </Tooltip>
        </Stack>
      </Stack>

      <Box sx={{ mb: 2 }}>
        <Typography
          variant="overline"
          color="primary.main"
          sx={{
            fontWeight: 750,
          }}
        >
          TRACE DETAIL
        </Typography>
        <Typography component="h1" variant="h2" sx={{ wordBreak: "break-all" }}>
          {traceId}
        </Typography>
        <Typography color="text.secondary" sx={{ mt: 0.5 }}>
          {activeTenant?.name} · 平铺 Span 按父级关系在浏览器端组装
        </Typography>
      </Box>

      {error && <ErrorState message={error} onRetry={() => setRefreshKey((value) => value + 1)} />}
      {loading && !trace && <LoadingState label="正在加载 Trace" />}

      {trace && trace.spans.length === 0 && (
        <Paper variant="outlined" sx={{ mt: 2, px: 2.5, py: 3, borderColor: "divider" }}>
          <Typography variant="h3">未找到这条 Trace 的 Span 数据</Typography>
          <Typography color="text.secondary" sx={{ mt: 1, maxWidth: 720 }}>
            日志已写入，但当前租户的链路采样率为 {activeTenant?.traceSamplePercent ?? 0}%， 这条
            Trace 可能未被采样，或已超出链路保留期。可以改用 Trace ID 在日志中继续排查。
          </Typography>
          <Stack direction="row" spacing={1} useFlexGap sx={{ mt: 2, flexWrap: "wrap" }}>
            <Button
              component={Link}
              to={`/logs?traceId=${encodeURIComponent(traceId)}`}
              variant="contained"
              size="small"
              startIcon={<ExternalLink size={15} />}
            >
              查看该 Trace 的日志
            </Button>
            <Button component={Link} to="/traces" size="small" startIcon={<ArrowLeft size={15} />}>
              返回链路列表
            </Button>
            <Button
              size="small"
              startIcon={<Copy size={15} />}
              onClick={() => void navigator.clipboard?.writeText(traceId)}
            >
              复制 Trace ID
            </Button>
          </Stack>
        </Paper>
      )}

      {trace && trace.spans.length > 0 && (
        <>
          <Paper
            variant="outlined"
            sx={{
              borderColor: "divider",
              px: 2,
              py: 1.5,
              display: "grid",
              gridTemplateColumns: {
                xs: "repeat(2, minmax(0, 1fr))",
                md: "repeat(5, minmax(0, 1fr))",
              },
              gap: 2,
            }}
          >
            <SummaryItem label="总耗时" value={formatDuration(trace.summary.durationMs)} />
            <SummaryItem label="Span 数" value={String(trace.summary.spanCount)} />
            <SummaryItem label="服务数" value={String(trace.summary.serviceCount)} />
            <SummaryItem
              label="错误 Span"
              value={String(trace.summary.errorCount)}
              danger={trace.summary.errorCount > 0}
            />
            <SummaryItem
              label="开始时间"
              value={trace.summary.startTime ? formatTimestamp(trace.summary.startTime) : "—"}
            />
          </Paper>

          {trace.warnings.length > 0 && (
            <Stack
              direction="row"
              spacing={1}
              sx={{
                alignItems: "center",
                mt: 1.5,
                px: 1.5,
                py: 1,
                border: "1px solid #dfc591",
                bgcolor: "#fbf3df",
                borderRadius: 1,
              }}
            >
              <TriangleAlert size={17} color="#9c6a1e" />
              <Typography variant="body2" color="warning.dark">
                {trace.warnings.join("；")}
              </Typography>
            </Stack>
          )}

          <TraceTimingSummary spans={trace.spans} />

          <Stack
            direction={{ xs: "column", md: "row" }}
            spacing={1}
            sx={{
              alignItems: { xs: "flex-start", md: "center" },
              justifyContent: "space-between",
              mt: 2,
            }}
          >
            <Typography variant="h3">Trace 分析</Typography>
            <Stack direction="row" spacing={1}>
              <Chip
                component={Link}
                clickable
                to={`/logs?traceId=${encodeURIComponent(traceId)}`}
                size="small"
                variant="outlined"
                icon={<ExternalLink size={14} />}
                label="查看关联日志"
              />
            </Stack>
          </Stack>
          <Tabs
            value={traceView}
            onChange={(_, value: number) => setTraceView(value)}
            sx={{ mt: 1.5, borderBottom: "1px solid", borderColor: "divider" }}
          >
            <Tab label="瀑布图" />
            <Tab label="火焰图" />
            <Tab label="甘特图" />
          </Tabs>
          {traceView === 0 && <TraceWaterfall trace={trace} />}
          {traceView === 1 && <TraceFlameGraph trace={trace} variant="flame" />}
          {traceView === 2 && <TraceFlameGraph trace={trace} variant="gantt" />}
        </>
      )}
    </>
  );
}

function SummaryItem({
  label,
  value,
  danger = false,
}: {
  label: string;
  value: string;
  danger?: boolean;
}) {
  return (
    <Box>
      <Typography variant="caption" color="text.secondary">
        {label}
      </Typography>
      <Typography
        variant="body1"
        color={danger ? "error.main" : "text.primary"}
        noWrap
        sx={{
          fontWeight: 700,
        }}
      >
        {value}
      </Typography>
    </Box>
  );
}
