import {
  useCallback,
  useEffect,
  useMemo,
  useRef,
  useState,
  type FormEvent,
  type ReactNode
} from "react";
import {
  Autocomplete,
  Box,
  Button,
  Chip,
  Drawer,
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
  Copy,
  Download,
  Eye,
  ExternalLink,
  Filter,
  RefreshCw,
  RotateCcw,
  Save,
  Search,
  Trash2,
  Waypoints,
  X
} from "lucide-react";
import { useNavigate } from "react-router-dom";
import { useSearchParams } from "react-router-dom";
import { toQueryString } from "../api/client";
import { useAuth } from "../auth/AuthProvider";
import { PageHeader } from "../components/PageHeader";
import { EmptyState, ErrorState, LoadingState } from "../components/PageState";
import { Dialog, DialogActions, DialogContent, DialogTitle } from "@mui/material";
import type { TelemetryQueryResult, TelemetryRow } from "../types";
import { parseTelemetryTime } from "../telemetryTime";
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
    traceId?: string;
    hours: number;
  };
  createdAt: string;
  updatedAt: string;
};

export function LogsPage() {
  const { activeTenant, request } = useAuth();
  const navigate = useNavigate();
  const [searchParams] = useSearchParams();
  const linkedTraceId = searchParams.get("traceId") ?? undefined;
  const [traceId, setTraceId] = useState(linkedTraceId ?? "");
  const [service, setService] = useState(linkedTraceId ? "" : "frontend");
  const [severity, setSeverity] = useState(linkedTraceId ? "" : "info");
  const [searchText, setSearchText] = useState("");
  const [hours, setHours] = useState(1);
  const [result, setResult] = useState<TelemetryQueryResult | null>(null);
  const [histogramResult, setHistogramResult] =
    useState<TelemetryQueryResult | null>(null);
  const [facets, setFacets] = useState<TelemetryQueryResult | null>(null);
  const [histogramRange, setHistogramRange] = useState(() => {
    const range = timeRange(1);
    return { from: Date.parse(range.from), to: Date.parse(range.to) };
  });
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState("");
  const [refreshKey, setRefreshKey] = useState(0);
  const [savedQueries, setSavedQueries] = useState<SavedLogQuery[]>([]);
  const [selectedSavedId, setSelectedSavedId] = useState("");
  const [saveDialog, setSaveDialog] = useState(false);
  const [saveName, setSaveName] = useState("");
  const [saving, setSaving] = useState(false);
  const [selectedLog, setSelectedLog] = useState<TelemetryRow | null>(null);
  const [appliedQueryKey, setAppliedQueryKey] = useState("");
  const appliedLinkedTraceId = useRef<string | undefined>(undefined);
  const queryKey = JSON.stringify([
    activeTenant?.id ?? "",
    service.trim(),
    severity,
    searchText.trim(),
    traceId.trim(),
    hours
  ]);

  const search = useCallback(async () => {
    if (!activeTenant) {
      return;
    }
    const normalizedService = service.trim();
    const normalizedSearch = searchText.trim();
    const normalizedTraceId = traceId.trim();
    if (
      !normalizedService &&
      !severity &&
      !normalizedSearch &&
      !normalizedTraceId
    ) {
      setError("请至少填写服务名、日志级别、Trace ID 或全文搜索条件。");
      return;
    }
    setLoading(true);
    setError("");
    const range = timeRange(hours);
    const intervalMinutes = histogramIntervalMinutes(hours);
    try {
      const filters = {
        tenantId: activeTenant.id,
        service: normalizedService,
        severity: severity || undefined,
        search: normalizedSearch || undefined,
        traceId: normalizedTraceId,
        ...range
      };
      const [data, nextHistogram] = await Promise.all([
        request<TelemetryQueryResult>(
          `/api/v1/logs${toQueryString({
            ...filters,
            limit: 200
          })}`
        ),
        request<TelemetryQueryResult>(
          `/api/v1/logs/histogram${toQueryString({
            ...filters,
            intervalMinutes,
            limit: 200
          })}`
        )
      ]);
      setResult(data);
      setHistogramResult(nextHistogram);
      setAppliedQueryKey(queryKey);
      setHistogramRange({
        from: Date.parse(range.from),
        to: Date.parse(range.to)
      });
    } catch (exception) {
      setResult(null);
      setHistogramResult(null);
      setError(exception instanceof Error ? exception.message : "日志查询失败。");
    } finally {
      setLoading(false);
    }
  }, [
    activeTenant,
    hours,
    queryKey,
    request,
    searchText,
    service,
    severity,
    traceId
  ]);

  useEffect(() => {
    void search();
  }, [activeTenant?.id, refreshKey]);

  useEffect(() => {
    if (!linkedTraceId) {
      appliedLinkedTraceId.current = undefined;
      return;
    }
    if (appliedLinkedTraceId.current === linkedTraceId) {
      return;
    }
    appliedLinkedTraceId.current = linkedTraceId;
    if (linkedTraceId !== traceId) {
      setTraceId(linkedTraceId);
      setRefreshKey((value) => value + 1);
    }
  }, [linkedTraceId, traceId]);

  const loadFacets = useCallback(async () => {
    if (!activeTenant) {
      setFacets(null);
      return;
    }
    try {
      const range = timeRange(Math.max(1, hours));
      setFacets(
        await request<TelemetryQueryResult>(
          `/api/v1/logs/facets${toQueryString({
            tenantId: activeTenant.id,
            ...range
          })}`
        )
      );
    } catch {
      setFacets(null);
    }
  }, [activeTenant, hours, request]);

  useEffect(() => {
    void loadFacets();
  }, [activeTenant?.id, hours, refreshKey]);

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
  const canSearch = Boolean(
    service.trim() || severity || searchText.trim() || traceId.trim()
  );
  const hasPendingFilterChanges = Boolean(
    appliedQueryKey && appliedQueryKey !== queryKey
  );
  const serviceOptions = useMemo(
    () =>
      [
        ...new Set(
          (facets?.rows ?? [])
            .map((row) => String(row.service_name ?? "").trim())
            .filter(Boolean)
        )
      ].sort((left, right) => left.localeCompare(right)),
    [facets]
  );
  const histogram = useMemo(
    () =>
      buildAggregatedHistogram(
        histogramResult?.rows ?? [],
        hours,
        histogramRange.from,
        histogramRange.to
      ),
    [histogramRange, histogramResult, hours]
  );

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
            traceId,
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
        sx={{ p: 2, borderColor: "divider", mb: 2 }}
      >
        <Stack spacing={1.5}>
          <Stack
            direction={{ xs: "column", sm: "row" }}
            spacing={1}
            alignItems={{ xs: "stretch", sm: "center" }}
          >
            <Typography variant="caption" color="text.secondary">
              已保存筛选
            </Typography>
            <Select
              size="small"
              value={selectedSavedId}
              onChange={(event) => {
                const query = savedQueries.find(
                  (item) => item.id === event.target.value
                );
                setSelectedSavedId(event.target.value);
                if (query) {
                  setService(query.definition.service);
                  setSeverity(query.definition.severity);
                  setSearchText(query.definition.searchText);
                  setTraceId(query.definition.traceId ?? "");
                  setHours(query.definition.hours);
                  setRefreshKey((value) => value + 1);
                }
              }}
              displayEmpty
              sx={{ minWidth: { sm: 240 } }}
              inputProps={{ "aria-label": "保存的查询" }}
            >
              <MenuItem value="">选择已保存筛选</MenuItem>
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
            <Box sx={{ flex: 1 }} />
            <Typography variant="caption" color="text.secondary">
              {serviceOptions.length
                ? `${serviceOptions.length} 个服务可选`
                : "服务名支持直接输入"}
            </Typography>
          </Stack>

          <Box sx={{ height: 1, bgcolor: "divider" }} />

          <Box
            sx={{
              display: "grid",
              gap: 1.25,
              alignItems: "center",
              gridTemplateColumns: {
                xs: "repeat(2, minmax(0, 1fr))",
                sm: "repeat(3, minmax(0, 1fr))",
                lg: "minmax(180px, 1.2fr) minmax(130px, 0.7fr) minmax(130px, 0.7fr) minmax(230px, 1.2fr) minmax(260px, 1.6fr)"
              }
            }}
          >
            <Autocomplete
              freeSolo
              size="small"
              options={serviceOptions}
              value={service || null}
              inputValue={service}
              onChange={(_, value) => setService(value ?? "")}
              onInputChange={(_, value) => setService(value)}
              sx={{ gridColumn: { xs: "1 / -1", sm: "auto", lg: "auto" } }}
              renderInput={(params) => (
                <TextField
                  {...params}
                  label="服务名"
                  placeholder="全部服务"
                  inputProps={{
                    ...params.inputProps,
                    "aria-label": "服务名"
                  }}
                />
              )}
            />
            <Select
              size="small"
              value={severity}
              onChange={(event) => setSeverity(event.target.value)}
              sx={{ minWidth: 0 }}
              inputProps={{ "aria-label": "日志级别" }}
            >
              <MenuItem value="">全部级别</MenuItem>
              <MenuItem value="error">Error</MenuItem>
              <MenuItem value="warn">Warning</MenuItem>
              <MenuItem value="info">Info</MenuItem>
              <MenuItem value="debug">Debug</MenuItem>
              <MenuItem value="trace">Trace</MenuItem>
              <MenuItem value="fatal">Fatal</MenuItem>
            </Select>
            <Select
              size="small"
              value={hours}
              onChange={(event) => setHours(Number(event.target.value))}
              sx={{ minWidth: 0 }}
              inputProps={{ "aria-label": "时间范围" }}
            >
              <MenuItem value={1}>最近 1 小时</MenuItem>
              <MenuItem value={6}>最近 6 小时</MenuItem>
              <MenuItem value={12}>最近 12 小时</MenuItem>
              <MenuItem value={24}>最近 24 小时</MenuItem>
              <MenuItem value={168}>最近 7 天</MenuItem>
            </Select>
            <TextField
              label="Trace ID"
              size="small"
              value={traceId}
              onChange={(event) => setTraceId(event.target.value)}
              placeholder="精确匹配"
              sx={{
                minWidth: 0,
                gridColumn: { xs: "1 / -1", sm: "span 1", lg: "auto" }
              }}
              inputProps={{
                style: { fontFamily: "monospace" },
                "aria-label": "Trace ID"
              }}
            />
            <TextField
              label="全文搜索"
              size="small"
              value={searchText}
              onChange={(event) => setSearchText(event.target.value)}
              placeholder="搜索日志正文"
              sx={{
                minWidth: 0,
                gridColumn: { xs: "1 / -1", sm: "span 2", lg: "auto" }
              }}
            />
          </Box>

          <Stack
            direction={{ xs: "column", sm: "row" }}
            spacing={1}
            alignItems={{ xs: "stretch", sm: "center" }}
            flexWrap="wrap"
            useFlexGap
          >
            <Typography variant="caption" color="text.secondary">
              {canSearch
                ? `${service.trim() || "全部服务"} · ${severityLabel(severity)} · ${hoursLabel(hours)}`
                : "至少填写一个筛选条件"}
            </Typography>
            <Stack direction="row" spacing={0.75} flexWrap="wrap" useFlexGap>
              {service && (
                <Chip
                  size="small"
                  label={`服务 ${service}`}
                  onDelete={() => setService("")}
                />
              )}
              {severity && (
                <Chip
                  size="small"
                  label={`级别 ${severityLabel(severity)}`}
                  onDelete={() => setSeverity("")}
                />
              )}
              {traceId && (
                <Chip
                  size="small"
                  label={`Trace ${traceId.slice(0, 12)}`}
                  onDelete={() => {
                    setTraceId("");
                    if (linkedTraceId) {
                      navigate("/logs", { replace: true });
                    }
                  }}
                />
              )}
              {searchText && (
                <Chip
                  size="small"
                  label={`全文 ${searchText.slice(0, 18)}`}
                  onDelete={() => setSearchText("")}
                />
              )}
              <Chip
                size="small"
                label={hoursLabel(hours)}
                onDelete={() => setHours(1)}
              />
              {hasPendingFilterChanges && (
                <Chip
                  size="small"
                  color="info"
                  variant="outlined"
                  label="条件已修改，点击查询生效"
                />
              )}
            </Stack>
            <Box sx={{ flex: 1 }} />
            <Button
              variant="text"
              startIcon={<RotateCcw size={16} />}
              onClick={() => {
                setService("");
                setSeverity("");
                setSearchText("");
                setTraceId("");
                setSelectedLog(null);
                setResult(null);
                setHistogramResult(null);
                setAppliedQueryKey("");
                setError("");
                if (linkedTraceId) {
                  navigate("/logs", { replace: true });
                }
              }}
            >
              清空
            </Button>
            <Button
              variant="outlined"
              startIcon={<Save size={16} />}
              onClick={() => setSaveDialog(true)}
              disabled={!canSearch}
            >
              保存
            </Button>
            <Button
              type="submit"
              variant="contained"
              startIcon={<Search size={17} />}
              disabled={loading || !canSearch}
              sx={{ minWidth: 112 }}
            >
              查询
            </Button>
          </Stack>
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
                  role="img"
                  aria-label={`${bucket.label}，${bucket.count} 条日志，${bucket.errors} 条错误，${bucket.warnings} 条警告`}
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
                  <TableCell sx={{ width: 108 }} align="right">
                    操作
                  </TableCell>
                </TableRow>
              </TableHead>
              <TableBody>
                {result?.rows.map((row, index) => (
                  <LogRow
                    key={`${String(row.ts)}-${String(row.span_id)}-${index}`}
                    row={row}
                    onOpen={() => setSelectedLog(row)}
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
      <LogDetailDrawer
        row={selectedLog}
        tenantName={activeTenant?.name ?? "未选择租户"}
        onClose={() => setSelectedLog(null)}
        onTrace={(traceId) => navigate(`/traces/${encodeURIComponent(traceId)}`)}
        onFilterTrace={(nextTraceId) => {
          setSelectedLog(null);
          setService("");
          setSeverity("");
          setSearchText("");
          setTraceId(nextTraceId);
          setRefreshKey((value) => value + 1);
          if (linkedTraceId) {
            navigate("/logs", { replace: true });
          }
        }}
      />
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
              {service.trim() || "全部服务"} · {severityLabel(severity)} · {hoursLabel(hours)}
              {traceId ? ` · ${traceId}` : ""}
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

function LogRow({
  row,
  onOpen,
  onTrace
}: {
  row: TelemetryRow;
  onOpen: () => void;
  onTrace: (traceId: string) => void;
}) {
  const severity = String(row.severity ?? "info").toLowerCase();
  const color =
    severity === "error" ? "error" : severity === "warn" ? "warning" : "success";
  const traceId = typeof row.trace_id === "string" ? row.trace_id : "";

  return (
    <TableRow hover onClick={onOpen} sx={{ cursor: "pointer" }}>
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
            wordBreak: "break-word",
            display: "-webkit-box",
            WebkitLineClamp: 2,
            WebkitBoxOrient: "vertical",
            overflow: "hidden"
          }}
        >
          {String(row.message ?? "—")}
        </Typography>
      </TableCell>
      <TableCell align="right">
        <Stack direction="row" justifyContent="flex-end" spacing={0.25}>
          <Tooltip title="查看日志详情">
            <IconButton
              size="small"
              onClick={(event) => {
                event.stopPropagation();
                onOpen();
              }}
              aria-label="查看日志详情"
            >
              <Eye size={16} />
            </IconButton>
          </Tooltip>
          {traceId ? (
            <Tooltip title={traceId}>
              <IconButton
                size="small"
                onClick={(event) => {
                  event.stopPropagation();
                  onTrace(traceId);
                }}
                aria-label="打开链路"
              >
                <Waypoints size={16} />
              </IconButton>
            </Tooltip>
          ) : (
            <ExternalLink size={14} color="#b5b4ae" />
          )}
        </Stack>
      </TableCell>
    </TableRow>
  );
}

function LogDetailDrawer({
  row,
  tenantName,
  onClose,
  onTrace,
  onFilterTrace
}: {
  row: TelemetryRow | null;
  tenantName: string;
  onClose: () => void;
  onTrace: (traceId: string) => void;
  onFilterTrace: (traceId: string) => void;
}) {
  const [copied, setCopied] = useState(false);
  useEffect(() => {
    setCopied(false);
  }, [row]);

  if (!row) {
    return null;
  }

  const severity = String(row.severity ?? "info").toLowerCase();
  const severityColor =
    severity === "error"
      ? "error"
      : severity === "warn" || severity === "warning"
        ? "warning"
        : "success";
  const traceId = String(row.trace_id ?? "");
  const spanId = String(row.span_id ?? "");
  const attributes = formatLogDetailValue(row.attributes);
  const rawJson = JSON.stringify(row, null, 2) ?? "{}";

  const copyRawJson = async () => {
    await navigator.clipboard.writeText(rawJson);
    setCopied(true);
  };

  return (
    <Drawer
      anchor="right"
      open
      onClose={onClose}
      slotProps={{
        paper: {
          sx: {
            width: { xs: "100%", sm: 560 },
            maxWidth: "100%"
          }
        }
      }}
    >
      <Stack direction="row" alignItems="center" spacing={1} sx={{ p: 2, borderBottom: "1px solid", borderColor: "divider" }}>
        <Box sx={{ minWidth: 0, flex: 1 }}>
          <Typography variant="h3">日志详情</Typography>
          <Typography variant="caption" color="text.secondary">
            {tenantName} · {String(row.service_name ?? "未知服务")}
          </Typography>
        </Box>
        <Button
          size="small"
          variant="outlined"
          startIcon={<Copy size={15} />}
          onClick={() => void copyRawJson()}
        >
          {copied ? "已复制" : "复制 JSON"}
        </Button>
        <Tooltip title="关闭">
          <IconButton aria-label="关闭日志详情" onClick={onClose}>
            <X size={18} />
          </IconButton>
        </Tooltip>
      </Stack>

      <Box sx={{ p: 2, overflowY: "auto", flex: 1 }}>
        <Stack spacing={2}>
          <Box
            sx={{
              display: "grid",
              gridTemplateColumns: { xs: "1fr", sm: "repeat(2, minmax(0, 1fr))" },
              gap: 1.5
            }}
          >
            <LogDetailField label="时间" value={formatTimestamp(row.ts)} />
            <LogDetailField
              label="级别"
              value={
                <Chip
                  size="small"
                  variant="outlined"
                  color={severityColor}
                  label={severity.toUpperCase()}
                />
              }
            />
            <LogDetailField label="服务" value={String(row.service_name ?? "—")} />
            <LogDetailField label="租户" value={tenantName} />
            <LogDetailField
              label="Trace ID"
              value={traceId || "—"}
              monospace
            />
            <LogDetailField label="Span ID" value={spanId || "—"} monospace />
          </Box>

          {traceId && (
            <Stack direction="row" spacing={1} flexWrap="wrap" useFlexGap>
              <Button
                variant="outlined"
                startIcon={<Filter size={15} />}
                onClick={() => onFilterTrace(traceId)}
              >
                仅看此 Trace
              </Button>
              <Button
                variant="outlined"
                startIcon={<Waypoints size={15} />}
                onClick={() => onTrace(traceId)}
              >
                打开链路
              </Button>
            </Stack>
          )}

          <Box>
            <Typography variant="caption" color="text.secondary">
              日志正文
            </Typography>
            <Box
              component="pre"
              sx={{
                mt: 0.75,
                mb: 0,
                p: 1.5,
                bgcolor: "action.hover",
                border: "1px solid",
                borderColor: "divider",
                borderRadius: 1,
                fontFamily: '"Cascadia Code", "SFMono-Regular", Consolas, monospace',
                fontSize: 12.5,
                lineHeight: 1.65,
                whiteSpace: "pre-wrap",
                overflowWrap: "anywhere"
              }}
            >
              {String(row.message ?? "—")}
            </Box>
          </Box>

          {attributes !== "—" && (
            <Box>
              <Typography variant="caption" color="text.secondary">
                日志属性
              </Typography>
              <Box
                component="pre"
                sx={{
                  mt: 0.75,
                  mb: 0,
                  p: 1.5,
                  bgcolor: "action.hover",
                  border: "1px solid",
                  borderColor: "divider",
                  borderRadius: 1,
                  fontFamily: '"Cascadia Code", "SFMono-Regular", Consolas, monospace',
                  fontSize: 12,
                  lineHeight: 1.6,
                  whiteSpace: "pre-wrap",
                  overflowWrap: "anywhere"
                }}
              >
                {attributes}
              </Box>
            </Box>
          )}

          <Box component="details">
            <Typography component="summary" variant="body2" sx={{ cursor: "pointer", fontWeight: 650 }}>
              原始字段
            </Typography>
            <Box
              component="pre"
              sx={{
                mt: 1,
                mb: 0,
                p: 1.5,
                bgcolor: "action.hover",
                border: "1px solid",
                borderColor: "divider",
                borderRadius: 1,
                fontFamily: '"Cascadia Code", "SFMono-Regular", Consolas, monospace',
                fontSize: 11.5,
                lineHeight: 1.6,
                whiteSpace: "pre-wrap",
                overflowWrap: "anywhere"
              }}
            >
              {rawJson}
            </Box>
          </Box>
        </Stack>
      </Box>
    </Drawer>
  );
}

function LogDetailField({
  label,
  value,
  monospace = false
}: {
  label: string;
  value: ReactNode;
  monospace?: boolean;
}) {
  return (
    <Box sx={{ minWidth: 0 }}>
      <Typography variant="caption" color="text.secondary">
        {label}
      </Typography>
      <Stack direction="row" spacing={0.75} alignItems="center" sx={{ mt: 0.25 }}>
        <Typography
          variant="body2"
          sx={{
            minWidth: 0,
            flex: 1,
            fontFamily: monospace ? "monospace" : undefined,
            overflowWrap: "anywhere"
          }}
        >
          {value}
        </Typography>
      </Stack>
    </Box>
  );
}

export function formatLogDetailValue(value: unknown) {
  if (value === null || value === undefined || value === "") {
    return "—";
  }
  if (typeof value === "string") {
    const trimmed = value.trim();
    if (
      (trimmed.startsWith("{") && trimmed.endsWith("}")) ||
      (trimmed.startsWith("[") && trimmed.endsWith("]"))
    ) {
      try {
        return JSON.stringify(JSON.parse(trimmed), null, 2);
      } catch {
        return value;
      }
    }
    return value;
  }
  try {
    return JSON.stringify(value, null, 2);
  } catch {
    return String(value);
  }
}

export function buildHistogram(
  rows: TelemetryRow[],
  hours: number,
  to = Date.now()
) {
  const bucketCount = Math.min(48, Math.max(12, hours * 4));
  const end = Number.isFinite(to) && to > 0 ? to : Date.now();
  const range = Math.max(1, hours) * 60 * 60 * 1000;
  const start = end - range;
  const span = range / bucketCount;
  const counts = Array.from({ length: bucketCount }, () => ({
    count: 0,
    errors: 0,
    warnings: 0
  }));
  for (const row of rows) {
    const timestamp = parseTelemetryTime(row.ts);
    if (!Number.isFinite(timestamp)) {
      continue;
    }
    const index = Math.trunc((timestamp - start) / span);
    if (index < 0 || index >= bucketCount) {
      continue;
    }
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
    bucketLabel: `${bucketCount} 个时间桶 · 按查询时间范围`,
    buckets: counts.map((item, index) => ({
      ...item,
      percent: (item.count / maximumCount) * 100,
      label: new Date(start + index * span).toLocaleTimeString()
    }))
  };
}

export function histogramIntervalMinutes(hours: number) {
  const bucketCount = histogramBucketCount(hours);
  return Math.max(1, Math.ceil((Math.max(1, hours) * 60) / bucketCount));
}

export function buildAggregatedHistogram(
  rows: TelemetryRow[],
  hours: number,
  from: number,
  to: number
) {
  const bucketCount = histogramBucketCount(hours);
  const start = Number.isFinite(from) ? from : Date.now() - hours * 60 * 60 * 1000;
  const end =
    Number.isFinite(to) && to > start ? to : start + Math.max(1, hours) * 60 * 60 * 1000;
  const span = Math.max(end - start, 1) / bucketCount;
  const counts = Array.from({ length: bucketCount }, () => ({
    count: 0,
    errors: 0,
    warnings: 0
  }));
  for (const row of rows) {
    const timestamp = parseTelemetryTime(row.bucket);
    const index = Math.trunc((timestamp - start) / span);
    if (!Number.isFinite(timestamp) || index < 0 || index >= bucketCount) {
      continue;
    }
    counts[index].count += Number(row.total ?? 0);
    counts[index].errors += Number(row.errors ?? 0);
    counts[index].warnings += Number(row.warnings ?? 0);
  }
  const maximumCount = Math.max(...counts.map((item) => item.count), 1);
  return {
    bucketLabel: `${bucketCount} 个时间桶 · 服务端聚合 · 按查询时间范围`,
    buckets: counts.map((item, index) => ({
      ...item,
      percent: (item.count / maximumCount) * 100,
      label: new Date(start + index * span).toLocaleTimeString()
    }))
  };
}

function histogramBucketCount(hours: number) {
  return Math.min(48, Math.max(12, hours * 4));
}

function severityLabel(value: string) {
  if (!value) {
    return "全部级别";
  }
  return value === "warn"
    ? "Warning"
    : value.charAt(0).toUpperCase() + value.slice(1);
}

function hoursLabel(hours: number) {
  if (hours === 168) {
    return "最近 7 天";
  }
  return `最近 ${hours} 小时`;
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
