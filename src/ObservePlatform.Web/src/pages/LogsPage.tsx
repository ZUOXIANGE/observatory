import { useCallback, useEffect, useMemo, useState, type FormEvent } from "react";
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
import {
  Bookmark,
  Download,
  ExternalLink,
  RefreshCw,
  Save,
  Search,
  Trash2,
  Waypoints
} from "lucide-react";
import { useNavigate } from "react-router-dom";
import { useSearchParams } from "react-router-dom";
import { toQueryString } from "../api/client";
import { useAuth } from "../auth/AuthProvider";
import { PageHeader } from "../components/PageHeader";
import { EmptyState, ErrorState, LoadingState } from "../components/PageState";
import { Dialog, DialogActions, DialogContent, DialogTitle } from "@mui/material";
import type { TelemetryQueryResult, TelemetryRow } from "../types";
import { formatTimestamp, timeRange } from "../utils";

type SavedLogQuery = {
  id: string;
  tenantId: string;
  name: string;
  signal: "logs";
  definition: {
    service: string;
    severity: string;
    searchText: string;
    hours: number;
  };
  createdAt: string;
  updatedAt: string;
};

export function LogsPage() {
  const { activeTenant, request } = useAuth();
  const navigate = useNavigate();
  const [searchParams] = useSearchParams();
  const traceId = searchParams.get("traceId") ?? undefined;
  const [service, setService] = useState(traceId ? "" : "checkout");
  const [severity, setSeverity] = useState("error");
  const [searchText, setSearchText] = useState("");
  const [hours, setHours] = useState(1);
  const [result, setResult] = useState<TelemetryQueryResult | null>(null);
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState("");
  const [refreshKey, setRefreshKey] = useState(0);
  const [savedQueries, setSavedQueries] = useState<SavedLogQuery[]>([]);
  const [selectedSavedId, setSelectedSavedId] = useState("");
  const [saveDialog, setSaveDialog] = useState(false);
  const [saveName, setSaveName] = useState("");
  const [saving, setSaving] = useState(false);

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
          search: searchText || undefined,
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
  }, [activeTenant, hours, request, searchText, service, severity, traceId]);

  useEffect(() => {
    void search();
  }, [search, refreshKey]);

  const loadSavedQueries = useCallback(async () => {
    if (!activeTenant) {
      setSavedQueries([]);
      return;
    }
    try {
      const rows = await request<SavedLogQuery[]>(
        `/api/v1/saved-searches${toQueryString({
          tenantId: activeTenant.id,
          signal: "logs"
        })}`
      );
      setSavedQueries(rows);
      setSelectedSavedId((current) =>
        rows.some((item) => item.id === current) ? current : ""
      );
    } catch (exception) {
      setError(exception instanceof Error ? exception.message : "保存查询加载失败。");
    }
  }, [activeTenant, request]);

  useEffect(() => {
    void loadSavedQueries();
  }, [loadSavedQueries]);

  const handleSubmit = (event: FormEvent) => {
    event.preventDefault();
    setRefreshKey((value) => value + 1);
  };
  const histogram = useMemo(() => buildHistogram(result?.rows ?? [], hours), [hours, result]);

  const saveQuery = async () => {
    if (!activeTenant || !saveName.trim()) {
      return;
    }
    setSaving(true);
    setError("");
    try {
      const created = await request<SavedLogQuery>("/api/v1/saved-searches", {
        method: "POST",
        body: JSON.stringify({
          tenantId: activeTenant.id,
          name: saveName.trim(),
          signal: "logs",
          definition: {
            service,
            severity,
            searchText,
            hours
          }
        })
      });
      setSavedQueries((current) =>
        [...current.filter((item) => item.id !== created.id), created]
          .sort((left, right) => left.name.localeCompare(right.name))
      );
      setSelectedSavedId(created.id);
      setSaveDialog(false);
      setSaveName("");
    } catch (exception) {
      setError(exception instanceof Error ? exception.message : "查询保存失败。");
    } finally {
      setSaving(false);
    }
  };

  const deleteSavedQuery = async () => {
    if (!activeTenant || !selectedSavedId) {
      return;
    }
    setError("");
    try {
      await request<{ savedSearchId: string }>(
        `/api/v1/saved-searches/${encodeURIComponent(selectedSavedId)}${toQueryString({
          tenantId: activeTenant.id
        })}`,
        { method: "DELETE" }
      );
      setSavedQueries((current) =>
        current.filter((item) => item.id !== selectedSavedId)
      );
      setSelectedSavedId("");
    } catch (exception) {
      setError(exception instanceof Error ? exception.message : "查询删除失败。");
    }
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
            <Tooltip title="导出 CSV">
              <span>
                <IconButton
                  aria-label="导出 CSV"
                  disabled={!result?.rows.length}
                  onClick={() => result && downloadLogs(result.rows)}
                  sx={{
                    border: "1px solid",
                    borderColor: "divider",
                    bgcolor: "background.paper"
                  }}
                >
                  <Download size={17} />
                </IconButton>
              </span>
            </Tooltip>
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
          flexWrap="wrap"
          useFlexGap
        >
          <Select
            size="small"
            value={selectedSavedId}
            onChange={(event) => {
              const query = savedQueries.find((item) => item.id === event.target.value);
              setSelectedSavedId(event.target.value);
              if (query) {
                setService(query.definition.service);
                setSeverity(query.definition.severity);
                setSearchText(query.definition.searchText);
                setHours(query.definition.hours);
                setRefreshKey((value) => value + 1);
              }
            }}
            displayEmpty
            sx={{ minWidth: 170 }}
            inputProps={{ "aria-label": "保存的查询" }}
          >
            <MenuItem value="">已保存查询</MenuItem>
            {savedQueries.map((query) => (
              <MenuItem key={query.id} value={query.id}>
                {query.name}
              </MenuItem>
            ))}
          </Select>
          <Tooltip title="删除选中的保存查询">
            <span>
              <IconButton
                aria-label="删除保存查询"
                disabled={!selectedSavedId}
                onClick={() => void deleteSavedQuery()}
                sx={{ border: "1px solid", borderColor: "divider" }}
              >
                <Trash2 size={16} />
              </IconButton>
            </span>
          </Tooltip>
          <TextField
            label="服务名"
            size="small"
            value={service}
            onChange={(event) => setService(event.target.value)}
            sx={{ minWidth: { md: 220 } }}
          />
          <TextField
            label="全文搜索"
            size="small"
            value={searchText}
            onChange={(event) => setSearchText(event.target.value)}
            sx={{ minWidth: { md: 240 }, flex: 1 }}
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
          <Button
            variant="outlined"
            startIcon={<Save size={16} />}
            onClick={() => setSaveDialog(true)}
          >
            保存
          </Button>
        </Stack>
      </Paper>

      {error && <ErrorState message={error} onRetry={() => setRefreshKey((value) => value + 1)} />}
      {loading && !result && <LoadingState label="正在检索日志" />}

      {result && result.rows.length > 0 && (
        <Paper variant="outlined" sx={{ mb: 2, p: 1.5 }}>
          <Stack direction="row" justifyContent="space-between" alignItems="center" sx={{ mb: 1 }}>
            <Typography variant="h3">日志直方图</Typography>
            <Typography variant="caption" color="text.secondary">
              {histogram.bucketLabel}
            </Typography>
          </Stack>
          <Box
            sx={{
              display: "flex",
              alignItems: "flex-end",
              gap: "2px",
              height: 76,
              borderBottom: "1px solid",
              borderColor: "divider"
            }}
          >
            {histogram.buckets.map((bucket, index) => (
              <Tooltip
                key={index}
                title={`${bucket.label} · ${bucket.count} 条`}
                placement="top"
              >
                <Box
                  sx={{
                    flex: 1,
                    minWidth: 3,
                    height: `${Math.max(3, bucket.percent)}%`,
                    bgcolor:
                      bucket.errors > 0
                        ? "error.main"
                        : bucket.warnings > 0
                          ? "warning.main"
                          : "primary.main",
                    opacity: bucket.count ? 0.9 : 0.2
                  }}
                />
              </Tooltip>
            ))}
          </Box>
        </Paper>
      )}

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
      <Dialog open={saveDialog} onClose={() => setSaveDialog(false)} fullWidth maxWidth="xs">
        <DialogTitle>保存查询</DialogTitle>
        <DialogContent>
          <TextField
            label="查询名称"
            value={saveName}
            onChange={(event) => setSaveName(event.target.value)}
            autoFocus
            fullWidth
            sx={{ mt: 1 }}
          />
          <Stack direction="row" spacing={1} sx={{ mt: 1.5 }}>
            <Bookmark size={15} />
            <Typography variant="caption" color="text.secondary">
              {service || "全部服务"} · {severity || "全部级别"} · 最近 {hours} 小时
            </Typography>
          </Stack>
        </DialogContent>
        <DialogActions>
          <Button onClick={() => setSaveDialog(false)}>取消</Button>
          <Button
            variant="contained"
            disabled={!saveName.trim() || saving}
            onClick={() => void saveQuery()}
          >
            {saving ? "保存中" : "保存"}
          </Button>
        </DialogActions>
      </Dialog>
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

function buildHistogram(rows: TelemetryRow[], hours: number) {
  const bucketCount = Math.min(48, Math.max(12, hours * 4));
  const timestamps = rows
    .map((row) => Date.parse(String(row.ts ?? "")))
    .filter((value) => Number.isFinite(value));
  if (!timestamps.length) {
    return {
      bucketLabel: "",
      buckets: Array.from({ length: bucketCount }, () => ({
        count: 0,
        errors: 0,
        warnings: 0,
        percent: 0,
        label: ""
      }))
    };
  }

  const minimum = Math.min(...timestamps);
  const maximum = Math.max(...timestamps);
  const span = Math.max(maximum - minimum, 1);
  const counts = Array.from({ length: bucketCount }, () => ({
    count: 0,
    errors: 0,
    warnings: 0
  }));
  for (const row of rows) {
    const timestamp = Date.parse(String(row.ts ?? ""));
    if (!Number.isFinite(timestamp)) {
      continue;
    }
    const index = Math.min(
      bucketCount - 1,
      Math.floor(((timestamp - minimum) / span) * bucketCount)
    );
    counts[index].count++;
    const severity = String(row.severity ?? "").toLowerCase();
    if (severity === "error") {
      counts[index].errors++;
    } else if (severity === "warn" || severity === "warning") {
      counts[index].warnings++;
    }
  }
  const maximumCount = Math.max(...counts.map((item) => item.count), 1);
  return {
    bucketLabel: `${bucketCount} 个时间桶`,
    buckets: counts.map((item, index) => ({
      ...item,
      percent: (item.count / maximumCount) * 100,
      label: new Date(minimum + (index / bucketCount) * span).toLocaleTimeString()
    }))
  };
}

function downloadLogs(rows: TelemetryRow[]) {
  const columns = ["ts", "service_name", "severity", "message", "trace_id", "span_id"];
  const escape = (value: unknown) => `"${String(value ?? "").replaceAll('"', '""')}"`;
  const csv = [
    columns.join(","),
    ...rows.map((row) => columns.map((column) => escape(row[column])).join(","))
  ].join("\n");
  const blob = new Blob([csv], { type: "text/csv;charset=utf-8" });
  const url = URL.createObjectURL(blob);
  const anchor = document.createElement("a");
  anchor.href = url;
  anchor.download = `logs-${new Date().toISOString().slice(0, 19)}.csv`;
  anchor.click();
  URL.revokeObjectURL(url);
}
