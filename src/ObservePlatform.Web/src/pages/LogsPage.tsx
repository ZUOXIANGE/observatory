import { useCallback, useEffect, useState, type FormEvent } from "react";
import {
  Box,
  Button,
  Chip,
  IconButton,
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
  Typography
} from "@mui/material";
import { ExternalLink, RefreshCw, Search, Waypoints } from "lucide-react";
import { useNavigate } from "react-router-dom";
import { useSearchParams } from "react-router-dom";
import { toQueryString } from "../api/client";
import { useAuth } from "../auth/AuthProvider";
import { PageHeader } from "../components/PageHeader";
import { EmptyState, ErrorState, LoadingState } from "../components/PageState";
import type { TelemetryQueryResult, TelemetryRow } from "../types";
import { formatTimestamp, timeRange } from "../utils";

export function LogsPage() {
  const { activeTenant, request } = useAuth();
  const navigate = useNavigate();
  const [searchParams] = useSearchParams();
  const traceId = searchParams.get("traceId") ?? undefined;
  const [service, setService] = useState(traceId ? "" : "checkout");
  const [severity, setSeverity] = useState("error");
  const [hours, setHours] = useState(1);
  const [result, setResult] = useState<TelemetryQueryResult | null>(null);
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState("");
  const [refreshKey, setRefreshKey] = useState(0);

  const search = useCallback(async () => {
    if (!activeTenant) {
      return;
    }
    setLoading(true);
    setError("");
    const range = timeRange(hours);
    try {
      const data = await request<TelemetryQueryResult>(
        `/api/v1/logs${toQueryString({
          tenantId: activeTenant.id,
          service,
          severity: severity || undefined,
          traceId,
          ...range,
          limit: 200
        })}`
      );
      setResult(data);
    } catch (exception) {
      setError(exception instanceof Error ? exception.message : "日志查询失败。");
    } finally {
      setLoading(false);
    }
  }, [activeTenant, hours, request, service, severity, traceId]);

  useEffect(() => {
    void search();
  }, [search, refreshKey]);

  const handleSubmit = (event: FormEvent) => {
    event.preventDefault();
    setRefreshKey((value) => value + 1);
  };

  return (
    <>
      <PageHeader
        eyebrow="LOG SEARCH"
        title="日志检索"
        description={
          traceId
            ? `${activeTenant?.name ?? "未选择租户"} · Trace ${traceId}`
            : `${activeTenant?.name ?? "未选择租户"} · 日志行按写入顺序展示`
        }
        actions={
          <>
            <Tooltip title="重新查询">
              <IconButton
                aria-label="重新查询"
                onClick={() => setRefreshKey((value) => value + 1)}
                sx={{ border: "1px solid", borderColor: "divider", bgcolor: "background.paper" }}
              >
                <RefreshCw size={18} />
              </IconButton>
            </Tooltip>
            <Chip
              label={result?.notice ? "Demo 数据" : "生产查询"}
              variant="outlined"
              color={result?.notice ? "warning" : "success"}
            />
          </>
        }
      />

      <Paper
        component="form"
        onSubmit={handleSubmit}
        variant="outlined"
        sx={{ p: 1.5, borderColor: "divider", mb: 2 }}
      >
        <Stack
          direction={{ xs: "column", md: "row" }}
          spacing={1.25}
          alignItems={{ xs: "stretch", md: "center" }}
        >
          <TextField
            label="服务名"
            size="small"
            value={service}
            onChange={(event) => setService(event.target.value)}
            sx={{ minWidth: { md: 220 } }}
          />
          <Select
            size="small"
            value={severity}
            onChange={(event) => setSeverity(event.target.value)}
            sx={{ minWidth: 140 }}
            inputProps={{ "aria-label": "日志级别" }}
          >
            <MenuItem value="error">Error</MenuItem>
            <MenuItem value="warn">Warning</MenuItem>
            <MenuItem value="info">Info</MenuItem>
          </Select>
          <Select
            size="small"
            value={hours}
            onChange={(event) => setHours(Number(event.target.value))}
            sx={{ minWidth: 140 }}
            inputProps={{ "aria-label": "时间范围" }}
          >
            <MenuItem value={1}>最近 1 小时</MenuItem>
            <MenuItem value={6}>最近 6 小时</MenuItem>
            <MenuItem value={24}>最近 24 小时</MenuItem>
            <MenuItem value={168}>最近 7 天</MenuItem>
          </Select>
          <Box sx={{ flex: 1 }} />
          <Button
            type="submit"
            variant="contained"
            startIcon={<Search size={17} />}
            disabled={loading}
            sx={{ minWidth: 112 }}
          >
            查询
          </Button>
        </Stack>
      </Paper>

      {error && <ErrorState message={error} onRetry={() => setRefreshKey((value) => value + 1)} />}
      {loading && !result && <LoadingState label="正在检索日志" />}

      <Paper variant="outlined" sx={{ borderColor: "divider", overflow: "hidden" }}>
        <Stack
          direction="row"
          justifyContent="space-between"
          alignItems="center"
          sx={{ px: 2, py: 1.25, borderBottom: "1px solid", borderColor: "divider" }}
        >
          <Stack direction="row" spacing={1} alignItems="baseline">
            <Typography variant="h3">查询结果</Typography>
            <Typography variant="caption" color="text.secondary">
              {result?.rows.length ?? 0} 条
            </Typography>
          </Stack>
          {result?.truncated && <Chip size="small" color="warning" label="已截断" />}
        </Stack>

        {result && result.rows.length === 0 ? (
          <Box sx={{ p: 2 }}>
            <EmptyState
              title="没有匹配日志"
              description="调整服务、级别或时间范围后重新查询。"
            />
          </Box>
        ) : (
          <TableContainer sx={{ maxHeight: "calc(100vh - 310px)" }}>
            <Table stickyHeader size="small" sx={{ minWidth: 980 }}>
              <TableHead>
                <TableRow>
                  <TableCell sx={{ width: 160 }}>时间</TableCell>
                  <TableCell sx={{ width: 130 }}>服务</TableCell>
                  <TableCell sx={{ width: 105 }}>级别</TableCell>
                  <TableCell>消息</TableCell>
                  <TableCell sx={{ width: 100 }} align="right">
                    链路
                  </TableCell>
                </TableRow>
              </TableHead>
              <TableBody>
                {result?.rows.map((row, index) => (
                  <LogRow
                    key={`${String(row.ts)}-${String(row.span_id)}-${index}`}
                    row={row}
                    onTrace={(traceId) => navigate(`/traces/${encodeURIComponent(traceId)}`)}
                  />
                ))}
              </TableBody>
            </Table>
          </TableContainer>
        )}
      </Paper>
      {result?.notice && (
        <Typography variant="caption" color="text.secondary" sx={{ display: "block", mt: 1 }}>
          {result.notice}
        </Typography>
      )}
    </>
  );
}

function LogRow({ row, onTrace }: { row: TelemetryRow; onTrace: (traceId: string) => void }) {
  const severity = String(row.severity ?? "info").toLowerCase();
  const color =
    severity === "error" ? "error" : severity === "warn" ? "warning" : "success";
  const traceId = typeof row.trace_id === "string" ? row.trace_id : "";

  return (
    <TableRow hover>
      <TableCell sx={{ whiteSpace: "nowrap", fontFamily: "monospace", fontSize: 12 }}>
        {formatTimestamp(row.ts)}
      </TableCell>
      <TableCell>
        <Typography variant="body2" fontWeight={650}>
          {String(row.service_name ?? "—")}
        </Typography>
      </TableCell>
      <TableCell>
        <Chip size="small" color={color} variant="outlined" label={severity.toUpperCase()} />
      </TableCell>
      <TableCell>
        <Typography
          variant="body2"
          sx={{
            fontFamily: '"Cascadia Code", "SFMono-Regular", Consolas, monospace',
            fontSize: 12.5,
            lineHeight: 1.55,
            wordBreak: "break-word"
          }}
        >
          {String(row.message ?? "—")}
        </Typography>
      </TableCell>
      <TableCell align="right">
        {traceId ? (
          <Tooltip title={traceId}>
            <IconButton size="small" onClick={() => onTrace(traceId)} aria-label="打开链路">
              <Waypoints size={16} />
            </IconButton>
          </Tooltip>
        ) : (
          <ExternalLink size={14} color="#b5b4ae" />
        )}
      </TableCell>
    </TableRow>
  );
}
