import {
  useCallback,
  useEffect,
  useMemo,
  useRef,
  useState,
  type FormEvent,
  type ReactNode,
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
  Typography,
} from "@mui/material";
import {
  Bookmark,
  ChevronDown,
  ChevronUp,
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
  X,
} from "lucide-react";
import { useNavigate } from "react-router-dom";
import { useSearchParams } from "react-router-dom";
import { toQueryString } from "../../shared/api/client";
import { useAuth } from "../../shared/auth/AuthProvider";
import { PageHeader } from "../../shared/components/PageHeader";
import { EmptyState, ErrorState, LoadingState } from "../../shared/components/PageState";
import { LogAttributeExplorer } from "./LogAttributeExplorer";
import { Dialog, DialogActions, DialogContent, DialogTitle } from "@mui/material";
import type {
  LogAttributeFacet,
  LogAttributeFilter,
  SavedSearch,
  TelemetryQueryResult,
  TelemetryRow,
} from "../../shared/types";
import {
  logAttributeFilterLabel,
  normalizeSavedAttributeFilters,
  serializeLogAttributeFilters,
} from "./logAttributes";
import { parseTelemetryTime } from "../../shared/telemetryTime";
import { formatTimestamp, timeRange } from "../../shared/utils";

export function LogsPage() {
  const { activeTenant, request } = useAuth();
  const navigate = useNavigate();
  const [searchParams] = useSearchParams();
  const linkedTraceId = searchParams.get("traceId") ?? undefined;
  const [traceId, setTraceId] = useState(linkedTraceId ?? "");
  const [service, setService] = useState("");
  const [severity, setSeverity] = useState("");
  const [searchText, setSearchText] = useState("");
  const [attributeFilters, setAttributeFilters] = useState<LogAttributeFilter[]>([]);
  const [hours, setHours] = useState(1);
  const [sortBy, setSortBy] = useState("timestamp");
  const [sortDirection, setSortDirection] = useState<"asc" | "desc">("desc");
  const [result, setResult] = useState<TelemetryQueryResult | null>(null);
  const [stats, setStats] = useState<TelemetryQueryResult | null>(null);
  const [attributeFacets, setAttributeFacets] = useState<LogAttributeFacet[]>([]);
  const [attributeFacetsLoading, setAttributeFacetsLoading] = useState(false);
  const [attributeExplorerOpen, setAttributeExplorerOpen] = useState(false);
  const [editingAttributeFilter, setEditingAttributeFilter] = useState<LogAttributeFilter | null>(
    null,
  );
  const [histogramResult, setHistogramResult] = useState<TelemetryQueryResult | null>(null);
  const [facets, setFacets] = useState<TelemetryQueryResult | null>(null);
  const [histogramRange, setHistogramRange] = useState(() => {
    const range = timeRange(1);
    return { from: Date.parse(range.from), to: Date.parse(range.to) };
  });
  const [resultRange, setResultRange] = useState(() => timeRange(1));
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState("");
  const [refreshKey, setRefreshKey] = useState(0);
  const [savedQueries, setSavedQueries] = useState<SavedSearch[]>([]);
  const [selectedSavedId, setSelectedSavedId] = useState("");
  const [saveDialog, setSaveDialog] = useState(false);
  const [saveName, setSaveName] = useState("");
  const [saveVisibility, setSaveVisibility] = useState<"private" | "shared">("private");
  const [saving, setSaving] = useState(false);
  const [autoRefresh, setAutoRefresh] = useState(false);
  const [autoRefreshSeconds, setAutoRefreshSeconds] = useState(5);
  const [selectedLog, setSelectedLog] = useState<TelemetryRow | null>(null);
  const [contextResult, setContextResult] = useState<TelemetryQueryResult | null>(null);
  const [contextLoading, setContextLoading] = useState(false);
  const [appliedQueryKey, setAppliedQueryKey] = useState("");
  const appliedLinkedTraceId = useRef<string | undefined>(undefined);
  const queryKey = JSON.stringify([
    activeTenant?.id ?? "",
    service.trim(),
    severity,
    searchText.trim(),
    attributeFilters,
    traceId.trim(),
    hours,
    sortBy,
    sortDirection,
  ]);
  const hasPendingFilterChanges = Boolean(appliedQueryKey && appliedQueryKey !== queryKey);

  const search = useCallback(async () => {
    if (!activeTenant) {
      return;
    }
    const normalizedService = service.trim();
    const normalizedSearch = searchText.trim();
    const normalizedTraceId = traceId.trim();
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
        attributeFilters: serializeLogAttributeFilters(attributeFilters),
        sortBy,
        sortDirection,
        ...range,
      };
      const [data, nextHistogram, nextStats] = await Promise.all([
        request<TelemetryQueryResult>(
          `/api/v1/logs${toQueryString({
            ...filters,
            limit: 200,
          })}`,
        ),
        request<TelemetryQueryResult>(
          `/api/v1/logs/histogram${toQueryString({
            ...filters,
            intervalMinutes,
            limit: 200,
          })}`,
        ),
        request<TelemetryQueryResult>(`/api/v1/logs/stats${toQueryString(filters)}`),
      ]);
      setResult(data);
      setHistogramResult(nextHistogram);
      setStats(nextStats);
      setResultRange(range);
      setAppliedQueryKey(queryKey);
      setHistogramRange({
        from: Date.parse(range.from),
        to: Date.parse(range.to),
      });
    } catch (exception) {
      setResult(null);
      setHistogramResult(null);
      setStats(null);
      setError(exception instanceof Error ? exception.message : "日志查询失败。");
    } finally {
      setLoading(false);
    }
  }, [
    activeTenant,
    attributeFilters,
    hours,
    queryKey,
    request,
    searchText,
    service,
    severity,
    sortBy,
    sortDirection,
    traceId,
  ]);

  const loadAttributeFacets = useCallback(async () => {
    if (!activeTenant) {
      setAttributeFacets([]);
      return;
    }
    setAttributeFacetsLoading(true);
    try {
      const range = timeRange(hours);
      setAttributeFacets(
        await request<LogAttributeFacet[]>(
          `/api/v1/logs/attributes${toQueryString({
            tenantId: activeTenant.id,
            service: service.trim() || undefined,
            severity: severity || undefined,
            traceId: traceId.trim() || undefined,
            search: searchText.trim() || undefined,
            attributeFilters: serializeLogAttributeFilters(attributeFilters),
            ...range,
          })}`,
        ),
      );
    } catch {
      setAttributeFacets([]);
    } finally {
      setAttributeFacetsLoading(false);
    }
  }, [activeTenant, attributeFilters, hours, request, searchText, service, severity, traceId]);

  useEffect(() => {
    void search();
  }, [activeTenant?.id, refreshKey]);

  useEffect(() => {
    if (!appliedQueryKey) {
      return;
    }
    void loadAttributeFacets();
  }, [appliedQueryKey]);

  useEffect(() => {
    if (!autoRefresh || hasPendingFilterChanges) {
      return;
    }
    const timer = window.setInterval(() => {
      setRefreshKey((value) => value + 1);
    }, autoRefreshSeconds * 1000);
    return () => window.clearInterval(timer);
  }, [autoRefresh, autoRefreshSeconds, hasPendingFilterChanges]);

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
            ...range,
          })}`,
        ),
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
      const rows = await request<SavedSearch[]>(
        `/api/v1/saved-searches${toQueryString({
          tenantId: activeTenant.id,
          signal: "logs",
        })}`,
      );
      setSavedQueries(rows);
      setSelectedSavedId((current) => (rows.some((item) => item.id === current) ? current : ""));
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
  const applyAttributeFilter = (filter: LogAttributeFilter) => {
    setAttributeFilters((current) => {
      const existingIndex = current.findIndex((item) => item.key === filter.key);
      return existingIndex >= 0
        ? current.map((item, index) => (index === existingIndex ? filter : item))
        : [...current, filter].slice(0, 6);
    });
    setEditingAttributeFilter(null);
    setAttributeExplorerOpen(false);
    setRefreshKey((value) => value + 1);
  };
  const removeAttributeFilter = (key: string) => {
    setAttributeFilters((current) => current.filter((item) => item.key !== key));
    setEditingAttributeFilter(null);
    setRefreshKey((value) => value + 1);
  };
  const canSearch = true;
  const serviceOptions = useMemo(
    () =>
      [
        ...new Set(
          (facets?.rows ?? []).map((row) => String(row.service_name ?? "").trim()).filter(Boolean),
        ),
      ].sort((left, right) => left.localeCompare(right)),
    [facets],
  );
  const histogram = useMemo(
    () =>
      buildAggregatedHistogram(
        histogramResult?.rows ?? [],
        hours,
        histogramRange.from,
        histogramRange.to,
      ),
    [histogramRange, histogramResult, hours],
  );
  const statsValue = stats?.rows[0] ?? {};

  const loadMore = async () => {
    if (!activeTenant || !result?.rows.length || !result.nextCursor) {
      return;
    }
    setLoading(true);
    try {
      const data = await request<TelemetryQueryResult>(
        `/api/v1/logs${toQueryString({
          tenantId: activeTenant.id,
          service: service.trim() || undefined,
          severity: severity || undefined,
          search: searchText.trim() || undefined,
          traceId: traceId.trim() || undefined,
          attributeFilters: serializeLogAttributeFilters(attributeFilters),
          cursor: result.nextCursor,
          sortBy,
          sortDirection,
          ...resultRange,
          limit: 200,
        })}`,
      );
      setResult({
        ...data,
        rows: [...result.rows, ...data.rows],
      });
    } catch (exception) {
      setError(exception instanceof Error ? exception.message : "加载更多日志失败。");
    } finally {
      setLoading(false);
    }
  };

  const loadContext = async (row: TelemetryRow) => {
    if (!activeTenant) {
      return;
    }
    setContextLoading(true);
    setContextResult(null);
    try {
      setContextResult(
        await request<TelemetryQueryResult>(
          `/api/v1/logs/context${toQueryString({
            tenantId: activeTenant.id,
            timestamp: new Date(parseTelemetryTime(row.ts)).toISOString(),
            service: String(row.service_name ?? ""),
            traceId: String(row.trace_id ?? ""),
            windowSeconds: 60,
          })}`,
        ),
      );
    } catch (exception) {
      setError(exception instanceof Error ? exception.message : "日志上下文加载失败。");
    } finally {
      setContextLoading(false);
    }
  };

  const saveQuery = async () => {
    if (!activeTenant || !saveName.trim()) {
      return;
    }
    setSaving(true);
    setError("");
    try {
      const created = await request<SavedSearch>("/api/v1/saved-searches", {
        method: "POST",
        body: JSON.stringify({
          tenantId: activeTenant.id,
          name: saveName.trim(),
          signal: "logs",
          definition: {
            service,
            severity,
            searchText,
            attributeFilters,
            traceId,
            hours,
            sortBy,
            sortDirection,
          },
          visibility: saveVisibility,
        }),
      });
      setSavedQueries((current) =>
        [...current.filter((item) => item.id !== created.id), created].sort((left, right) =>
          left.name.localeCompare(right.name),
        ),
      );
      setSelectedSavedId(created.id);
      setSaveDialog(false);
      setSaveName("");
      setSaveVisibility("private");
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
          tenantId: activeTenant.id,
        })}`,
        { method: "DELETE" },
      );
      setSavedQueries((current) => current.filter((item) => item.id !== selectedSavedId));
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
                onClick={() => {
                  setRefreshKey((value) => value + 1);
                  void loadAttributeFacets();
                }}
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
                    bgcolor: "background.paper",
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
            sx={{
              alignItems: { xs: "stretch", sm: "center" },
            }}
          >
            <Typography variant="caption" color="text.secondary">
              已保存筛选
            </Typography>
            <Select
              size="small"
              value={selectedSavedId}
              onChange={(event) => {
                const query = savedQueries.find((item) => item.id === event.target.value);
                setSelectedSavedId(event.target.value);
                if (query) {
                  const definition = query.definition as {
                    service?: string;
                    severity?: string;
                    searchText?: string;
                    traceId?: string;
                    hours?: number;
                    sortBy?: string;
                    sortDirection?: "asc" | "desc";
                  };
                  setService(definition.service ?? "");
                  setSeverity(definition.severity ?? "");
                  setSearchText(definition.searchText ?? "");
                  setTraceId(definition.traceId ?? "");
                  setAttributeFilters(normalizeSavedAttributeFilters(query.definition));
                  setEditingAttributeFilter(null);
                  setHours(definition.hours ?? 1);
                  setSortBy(definition.sortBy ?? "timestamp");
                  setSortDirection(definition.sortDirection ?? "desc");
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
                  {query.visibility === "shared" ? " · 共享" : ""}
                </MenuItem>
              ))}
            </Select>
            <Tooltip title="删除选中的保存查询">
              <span>
                <IconButton
                  aria-label="删除保存查询"
                  disabled={!savedQueries.find((item) => item.id === selectedSavedId)?.canEdit}
                  onClick={() => void deleteSavedQuery()}
                  sx={{ border: "1px solid", borderColor: "divider" }}
                >
                  <Trash2 size={16} />
                </IconButton>
              </span>
            </Tooltip>
            <Box sx={{ flex: 1 }} />
            <Typography variant="caption" color="text.secondary">
              {serviceOptions.length ? `${serviceOptions.length} 个服务可选` : "服务名支持直接输入"}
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
                lg: "repeat(auto-fit, minmax(160px, 1fr))",
              },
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
                  slotProps={{
                    ...params.slotProps,

                    htmlInput: {
                      ...params.slotProps.htmlInput,
                      "aria-label": "服务名",
                    },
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
                gridColumn: { xs: "1 / -1", sm: "span 1", lg: "auto" },
              }}
              slotProps={{
                htmlInput: {
                  style: { fontFamily: "monospace" },
                  "aria-label": "Trace ID",
                },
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
                gridColumn: { xs: "1 / -1", sm: "span 2", lg: "auto" },
              }}
            />
          </Box>

          <Stack
            direction="row"
            spacing={0.75}
            useFlexGap
            sx={{
              alignItems: "center",
              flexWrap: "wrap",
              border: "1px solid",
              borderColor: "divider",
              borderRadius: 1,
              p: 1.25,
            }}
          >
            <Button
              variant="outlined"
              size="small"
              startIcon={<Filter size={15} />}
              onClick={() => {
                setEditingAttributeFilter(null);
                setAttributeExplorerOpen(true);
              }}
            >
              属性条件
            </Button>
            {attributeFilters.length === 0 ? (
              <Typography variant="caption" color="text.secondary">
                搜索字段并选择一个或多个值
              </Typography>
            ) : (
              attributeFilters.map((filter) => (
                <Chip
                  key={filter.key}
                  size="small"
                  color="primary"
                  variant="outlined"
                  label={logAttributeFilterLabel(filter)}
                  onClick={() => {
                    setEditingAttributeFilter(filter);
                    setAttributeExplorerOpen(true);
                  }}
                  onDelete={() => removeAttributeFilter(filter.key)}
                  sx={{ maxWidth: "100%" }}
                />
              ))
            )}
          </Stack>

          <Stack
            direction={{ xs: "column", sm: "row" }}
            spacing={1}
            useFlexGap
            sx={{
              alignItems: { xs: "stretch", sm: "center" },
              flexWrap: "wrap",
            }}
          >
            <Typography variant="caption" color="text.secondary">
              {canSearch
                ? `${service.trim() || "全部服务"} · ${severityLabel(severity)} · ${hoursLabel(hours)}`
                : "至少填写一个筛选条件"}
            </Typography>
            <Stack
              direction="row"
              spacing={0.75}
              useFlexGap
              sx={{
                flexWrap: "wrap",
              }}
            >
              {service && (
                <Chip size="small" label={`服务 ${service}`} onDelete={() => setService("")} />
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
              <Chip size="small" label={hoursLabel(hours)} onDelete={() => setHours(1)} />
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
                setHours(1);
                setAttributeFilters([]);
                setEditingAttributeFilter(null);
                setAttributeExplorerOpen(false);
                setSortBy("timestamp");
                setSortDirection("desc");
                setSelectedLog(null);
                setContextResult(null);
                setResult(null);
                setHistogramResult(null);
                setStats(null);
                setAppliedQueryKey("");
                setError("");
                setRefreshKey((value) => value + 1);
                if (linkedTraceId) {
                  navigate("/logs", { replace: true });
                }
              }}
            >
              清空
            </Button>
            <Button
              variant={autoRefresh ? "contained" : "outlined"}
              color={autoRefresh ? "success" : "primary"}
              startIcon={<RefreshCw size={16} />}
              onClick={() => setAutoRefresh((value) => !value)}
            >
              {autoRefresh ? "自动刷新中" : "自动刷新"}
            </Button>
            <Select
              size="small"
              value={autoRefreshSeconds}
              onChange={(event) => setAutoRefreshSeconds(Number(event.target.value))}
              inputProps={{ "aria-label": "自动刷新间隔" }}
              sx={{ minWidth: 92, bgcolor: "background.paper" }}
            >
              <MenuItem value={5}>5 秒</MenuItem>
              <MenuItem value={10}>10 秒</MenuItem>
              <MenuItem value={30}>30 秒</MenuItem>
              <MenuItem value={60}>1 分钟</MenuItem>
              <MenuItem value={300}>5 分钟</MenuItem>
              <MenuItem value={600}>10 分钟</MenuItem>
              <MenuItem value={900}>15 分钟</MenuItem>
              <MenuItem value={1800}>30 分钟</MenuItem>
            </Select>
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

      {stats && (
        <Box
          sx={{
            display: "grid",
            gridTemplateColumns: "repeat(4, minmax(0, 1fr))",
            border: "1px solid",
            borderColor: "divider",
            bgcolor: "background.paper",
            mb: 2,
          }}
        >
          <LogMetric label="日志总数" value={Number(statsValue.total ?? 0)} />
          <LogMetric
            label="错误"
            value={Number(statsValue.errors ?? 0)}
            danger={Number(statsValue.errors ?? 0) > 0}
          />
          <LogMetric
            label="警告"
            value={Number(statsValue.warnings ?? 0)}
            warning={Number(statsValue.warnings ?? 0) > 0}
          />
          <LogMetric label="服务数" value={Number(statsValue.services ?? 0)} />
        </Box>
      )}

      {result && result.rows.length > 0 && (
        <Paper variant="outlined" sx={{ mb: 2, p: 1.5 }}>
          <Stack
            direction="row"
            sx={{
              justifyContent: "space-between",
              alignItems: "center",
              mb: 1,
            }}
          >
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
              borderColor: "divider",
            }}
          >
            {histogram.buckets.map((bucket, index) => (
              <Tooltip key={index} title={`${bucket.label} · ${bucket.count} 条`} placement="top">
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
                    opacity: bucket.count ? 0.9 : 0.2,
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
          sx={{
            justifyContent: "space-between",
            alignItems: "center",
            px: 2,
            py: 1.25,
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
            <Typography variant="h3">查询结果</Typography>
            <Typography variant="caption" color="text.secondary">
              {result?.rows.length ?? 0} 条
            </Typography>
          </Stack>
          {result?.truncated && <Chip size="small" color="warning" label="已截断" />}
        </Stack>

        {result && result.rows.length === 0 ? (
          <Box sx={{ p: 2 }}>
            <EmptyState title="没有匹配日志" description="调整服务、级别或时间范围后重新查询。" />
          </Box>
        ) : (
          <TableContainer sx={{ maxHeight: "calc(100vh - 310px)" }}>
            <Table stickyHeader size="small" sx={{ minWidth: 980 }}>
              <TableHead>
                <TableRow>
                  <SortableLogHeader
                    label="时间"
                    field="timestamp"
                    active={sortBy === "timestamp"}
                    direction={sortDirection}
                    onSort={(field) => {
                      setSortBy(field);
                      setSortDirection((current) =>
                        sortBy === field && current === "desc" ? "asc" : "desc",
                      );
                    }}
                    width={160}
                  />
                  <SortableLogHeader
                    label="服务"
                    field="service_name"
                    active={sortBy === "service_name"}
                    direction={sortDirection}
                    onSort={(field) => {
                      setSortBy(field);
                      setSortDirection((current) =>
                        sortBy === field && current === "desc" ? "asc" : "desc",
                      );
                    }}
                    width={130}
                  />
                  <SortableLogHeader
                    label="级别"
                    field="severity"
                    active={sortBy === "severity"}
                    direction={sortDirection}
                    onSort={(field) => {
                      setSortBy(field);
                      setSortDirection((current) =>
                        sortBy === field && current === "desc" ? "asc" : "desc",
                      );
                    }}
                    width={105}
                  />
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
        {result && result.rows.length > 0 && result.nextCursor && (
          <Stack
            sx={{
              alignItems: "center",
              py: 1.25,
            }}
          >
            <Button
              size="small"
              variant="outlined"
              disabled={loading}
              onClick={() => void loadMore()}
            >
              {loading ? "加载中" : "加载下一页"}
            </Button>
          </Stack>
        )}
      </Paper>
      {result?.notice && (
        <Typography variant="caption" color="text.secondary" sx={{ display: "block", mt: 1 }}>
          {result.notice}
        </Typography>
      )}
      <LogAttributeExplorer
        open={attributeExplorerOpen}
        onClose={() => {
          setAttributeExplorerOpen(false);
          setEditingAttributeFilter(null);
        }}
        facets={attributeFacets}
        facetsLoading={attributeFacetsLoading}
        context={{
          tenantId: activeTenant?.id ?? "",
          service,
          severity,
          traceId,
          search: searchText,
          hours,
          filters: attributeFilters,
        }}
        seedFilter={editingAttributeFilter}
        onApply={applyAttributeFilter}
        onReloadFacets={() => void loadAttributeFacets()}
      />
      <LogDetailDrawer
        row={selectedLog}
        contextResult={contextResult}
        contextLoading={contextLoading}
        tenantName={activeTenant?.name ?? "未选择租户"}
        onClose={() => {
          setSelectedLog(null);
          setContextResult(null);
        }}
        onLoadContext={(row) => void loadContext(row)}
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
          <Select
            size="small"
            value={saveVisibility}
            onChange={(event) => setSaveVisibility(event.target.value as "private" | "shared")}
            fullWidth
            sx={{ mt: 1.5 }}
            inputProps={{ "aria-label": "保存查询可见范围" }}
          >
            <MenuItem value="private">仅自己</MenuItem>
            <MenuItem value="shared">租户共享</MenuItem>
          </Select>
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
  onTrace,
}: {
  row: TelemetryRow;
  onOpen: () => void;
  onTrace: (traceId: string) => void;
}) {
  const severity = String(row.severity ?? "info").toLowerCase();
  const color = severity === "error" ? "error" : severity === "warn" ? "warning" : "success";
  const traceId = typeof row.trace_id === "string" ? row.trace_id : "";

  return (
    <TableRow hover onClick={onOpen} sx={{ cursor: "pointer" }}>
      <TableCell sx={{ whiteSpace: "nowrap", fontFamily: "monospace", fontSize: 12 }}>
        {formatTimestamp(row.ts)}
      </TableCell>
      <TableCell>
        <Typography
          variant="body2"
          sx={{
            fontWeight: 650,
          }}
        >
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
            overflow: "hidden",
          }}
        >
          {String(row.message ?? "—")}
        </Typography>
      </TableCell>
      <TableCell align="right">
        <Stack
          direction="row"
          spacing={0.25}
          sx={{
            justifyContent: "flex-end",
          }}
        >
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
  contextResult,
  contextLoading,
  tenantName,
  onClose,
  onLoadContext,
  onTrace,
  onFilterTrace,
}: {
  row: TelemetryRow | null;
  contextResult: TelemetryQueryResult | null;
  contextLoading: boolean;
  tenantName: string;
  onClose: () => void;
  onLoadContext: (row: TelemetryRow) => void;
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
            maxWidth: "100%",
          },
        },
      }}
    >
      <Stack
        direction="row"
        spacing={1}
        sx={{
          alignItems: "center",
          p: 2,
          borderBottom: "1px solid",
          borderColor: "divider",
        }}
      >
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
        <Button
          size="small"
          variant="outlined"
          disabled={contextLoading}
          onClick={() => onLoadContext(row)}
        >
          {contextLoading ? "加载中" : "查看上下文"}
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
              gap: 1.5,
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
            <LogDetailField label="Trace ID" value={traceId || "—"} monospace />
            <LogDetailField label="Span ID" value={spanId || "—"} monospace />
          </Box>

          {traceId && (
            <Stack
              direction="row"
              spacing={1}
              useFlexGap
              sx={{
                flexWrap: "wrap",
              }}
            >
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
                overflowWrap: "anywhere",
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
                  overflowWrap: "anywhere",
                }}
              >
                {attributes}
              </Box>
            </Box>
          )}

          {contextResult && (
            <Box>
              <Typography variant="caption" color="text.secondary">
                前后 60 秒日志上下文
              </Typography>
              <Stack spacing={0.75} sx={{ mt: 0.75 }}>
                {contextResult.rows.map((item, index) => (
                  <Box
                    key={`${String(item.ts)}-${index}`}
                    sx={{
                      p: 1,
                      border: "1px solid",
                      borderColor:
                        String(item.span_id ?? "") === String(row.span_id ?? "")
                          ? "primary.main"
                          : "divider",
                      borderRadius: 1,
                      bgcolor: "background.paper",
                    }}
                  >
                    <Stack
                      direction="row"
                      spacing={1}
                      sx={{
                        alignItems: "center",
                      }}
                    >
                      <Typography variant="caption" sx={{ fontFamily: "monospace" }}>
                        {formatTimestamp(item.ts)}
                      </Typography>
                      <Chip
                        size="small"
                        variant="outlined"
                        label={String(item.severity ?? "info").toUpperCase()}
                      />
                    </Stack>
                    <Typography
                      variant="body2"
                      sx={{
                        mt: 0.5,
                        whiteSpace: "pre-wrap",
                        wordBreak: "break-word",
                      }}
                    >
                      {String(item.message ?? "")}
                    </Typography>
                  </Box>
                ))}
              </Stack>
            </Box>
          )}

          <Box component="details">
            <Typography
              component="summary"
              variant="body2"
              sx={{ cursor: "pointer", fontWeight: 650 }}
            >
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
                overflowWrap: "anywhere",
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
  monospace = false,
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
      <Stack
        direction="row"
        spacing={0.75}
        sx={{
          alignItems: "center",
          mt: 0.25,
        }}
      >
        <Typography
          variant="body2"
          sx={{
            minWidth: 0,
            flex: 1,
            fontFamily: monospace ? "monospace" : undefined,
            overflowWrap: "anywhere",
          }}
        >
          {value}
        </Typography>
      </Stack>
    </Box>
  );
}

function LogMetric({
  label,
  value,
  danger = false,
  warning = false,
}: {
  label: string;
  value: number;
  danger?: boolean;
  warning?: boolean;
}) {
  return (
    <Box
      sx={{
        px: 2,
        py: 1.4,
        minWidth: 0,
        borderRight: "1px solid",
        borderColor: "divider",
      }}
    >
      <Typography variant="caption" color="text.secondary">
        {label}
      </Typography>
      <Typography
        variant="h2"
        color={danger ? "error.main" : warning ? "warning.main" : "text.primary"}
        sx={{ mt: 0.25 }}
      >
        {value.toLocaleString()}
      </Typography>
    </Box>
  );
}

function SortableLogHeader({
  label,
  field,
  active,
  direction,
  onSort,
  width,
}: {
  label: string;
  field: string;
  active: boolean;
  direction: "asc" | "desc";
  onSort: (field: string) => void;
  width: number;
}) {
  return (
    <TableCell sx={{ width }}>
      <Button
        size="small"
        color="inherit"
        onClick={() => onSort(field)}
        endIcon={
          active ? (
            direction === "desc" ? (
              <ChevronDown size={14} />
            ) : (
              <ChevronUp size={14} />
            )
          ) : undefined
        }
        sx={{
          minWidth: 0,
          p: 0,
          justifyContent: "flex-start",
          textTransform: "none",
          fontWeight: 700,
        }}
      >
        {label}
      </Button>
    </TableCell>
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

export function buildHistogram(rows: TelemetryRow[], hours: number, to = Date.now()) {
  const bucketCount = Math.min(48, Math.max(12, hours * 4));
  const end = Number.isFinite(to) && to > 0 ? to : Date.now();
  const range = Math.max(1, hours) * 60 * 60 * 1000;
  const start = end - range;
  const span = range / bucketCount;
  const counts = Array.from({ length: bucketCount }, () => ({
    count: 0,
    errors: 0,
    warnings: 0,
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
      label: new Date(start + index * span).toLocaleTimeString(),
    })),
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
  to: number,
) {
  const bucketCount = histogramBucketCount(hours);
  const start = Number.isFinite(from) ? from : Date.now() - hours * 60 * 60 * 1000;
  const end = Number.isFinite(to) && to > start ? to : start + Math.max(1, hours) * 60 * 60 * 1000;
  const span = Math.max(end - start, 1) / bucketCount;
  const counts = Array.from({ length: bucketCount }, () => ({
    count: 0,
    errors: 0,
    warnings: 0,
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
      label: new Date(start + index * span).toLocaleTimeString(),
    })),
  };
}

function histogramBucketCount(hours: number) {
  return Math.min(48, Math.max(12, hours * 4));
}

function severityLabel(value: string) {
  if (!value) {
    return "全部级别";
  }
  return value === "warn" ? "Warning" : value.charAt(0).toUpperCase() + value.slice(1);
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
    ...rows.map((row) => columns.map((column) => escape(row[column])).join(",")),
  ].join("\n");
  const blob = new Blob([csv], { type: "text/csv;charset=utf-8" });
  const url = URL.createObjectURL(blob);
  const anchor = document.createElement("a");
  anchor.href = url;
  anchor.download = `logs-${new Date().toISOString().slice(0, 19)}.csv`;
  anchor.click();
  URL.revokeObjectURL(url);
}
