import { useCallback, useEffect, useMemo, useRef, useState } from "react";
import {
  Box,
  Chip,
  Drawer,
  IconButton,
  Paper,
  Snackbar,
  Stack,
  Tooltip,
  Typography,
  useMediaQuery,
  useTheme,
} from "@mui/material";
import { BarChart3, Download, RefreshCw } from "lucide-react";
import { useNavigate, useSearchParams } from "react-router-dom";
import { toQueryString } from "../../shared/api/client";
import { useAuth } from "../../shared/auth/AuthProvider";
import { PageHeader } from "../../shared/components/PageHeader";
import { EmptyState, ErrorState, LoadingState } from "../../shared/components/PageState";
import { SavedSearchBar } from "../../shared/components/SavedSearchBar";
import { parseTelemetryTime } from "../../shared/telemetryTime";
import type {
  LogAttributeFacet,
  LogAttributeFilter,
  TelemetryQueryResult,
  TelemetryRow,
} from "../../shared/types";
import { LogAttributeExplorer } from "./LogAttributeExplorer";
import { LogDetailDrawer } from "./LogDetailDrawer";
import { LogsFacetPanel, type FacetService } from "./LogsFacetPanel";
import { LogsFilterBar } from "./LogsFilterBar";
import { LogsHistogram } from "./LogsHistogram";
import { LogStream } from "./LogStream";
import { normalizeSavedAttributeFilters, serializeLogAttributeFilters } from "./logAttributes";
import { buildServerHistogram, histogramIntervalMinutes } from "./logHistogram";
import {
  countValue,
  defaultLogTimeRange,
  formatLogClock,
  resolveLogTimeRange,
  severityCountsFromRow,
  severityLabel,
  type LogSeverityCounts,
  type LogTimeRange,
} from "./logFormatting";

type DraftQuery = {
  service: string;
  severity: string;
  searchText: string;
  traceId: string;
  attributeFilters: LogAttributeFilter[];
  timeRange: LogTimeRange;
  sortBy: string;
  sortDirection: "asc" | "desc";
};

type AppliedQuery = DraftQuery & {
  tenantId: string;
  key: string;
  range: { from: string; to: string };
};

const sortableFields = new Set(["timestamp", "service_name", "severity"]);

const histogramVisibilityKey = "observatory.logs.histogramVisible";

export function LogsPage() {
  const { activeTenant, request } = useAuth();
  const navigate = useNavigate();
  const theme = useTheme();
  const compactLayout = useMediaQuery(theme.breakpoints.down("lg"));
  const [searchParams, setSearchParams] = useSearchParams();

  const [service, setService] = useState(() => searchParams.get("service") ?? "");
  const [severity, setSeverity] = useState(() => searchParams.get("severity") ?? "");
  const [searchText, setSearchText] = useState(() => searchParams.get("q") ?? "");
  const [traceId, setTraceId] = useState(() => searchParams.get("traceId") ?? "");
  const [attributeFilters, setAttributeFilters] = useState<LogAttributeFilter[]>(() =>
    readInitialAttributeFilters(searchParams.get("attrs")),
  );
  const [timeRange, setTimeRange] = useState<LogTimeRange>(() =>
    readInitialTimeRange(searchParams),
  );
  const [sortBy, setSortBy] = useState(() => readInitialSortBy(searchParams.get("sort")));
  const [sortDirection, setSortDirection] = useState<"asc" | "desc">(() =>
    searchParams.get("dir") === "asc" ? "asc" : "desc",
  );

  const [result, setResult] = useState<TelemetryQueryResult | null>(null);
  const [histogramResult, setHistogramResult] = useState<TelemetryQueryResult | null>(null);
  const [stats, setStats] = useState<TelemetryQueryResult | null>(null);
  const [levelStats, setLevelStats] = useState<TelemetryQueryResult | null>(null);
  const [facets, setFacets] = useState<TelemetryQueryResult | null>(null);
  const [attributeFacets, setAttributeFacets] = useState<LogAttributeFacet[]>([]);
  const [histogramRange, setHistogramRange] = useState(() => {
    const range = resolveLogTimeRange(defaultLogTimeRange);
    return { from: Date.parse(range.from), to: Date.parse(range.to) };
  });
  const [applied, setApplied] = useState<AppliedQuery | null>(null);
  const [loading, setLoading] = useState(false);
  const [loadingMore, setLoadingMore] = useState(false);
  const [sidebarLoading, setSidebarLoading] = useState(false);
  const [error, setError] = useState("");
  const [lastUpdated, setLastUpdated] = useState<number | null>(null);

  const [autoRefresh, setAutoRefresh] = useState(false);
  const [autoRefreshSeconds, setAutoRefreshSeconds] = useState(10);
  const [histogramVisible, setHistogramVisible] = useState(readHistogramVisible);

  const [selectedLog, setSelectedLog] = useState<TelemetryRow | null>(null);
  const [contextResult, setContextResult] = useState<TelemetryQueryResult | null>(null);
  const [contextLoading, setContextLoading] = useState(false);
  const [contextWindowSeconds, setContextWindowSeconds] = useState(60);

  const [explorerOpen, setExplorerOpen] = useState(false);
  const [explorerSeed, setExplorerSeed] = useState<LogAttributeFilter | null>(null);
  const [facetDrawerOpen, setFacetDrawerOpen] = useState(false);
  const [snack, setSnack] = useState("");

  const requestSequence = useRef(0);
  const abortRef = useRef<AbortController | null>(null);
  const appliedDraftKeyRef = useRef("");
  const lastPresetHoursRef = useRef(timeRange.kind === "preset" ? timeRange.hours : 1);
  const lastTextRef = useRef({ searchText, service, traceId });
  const sidebarSequence = useRef(0);
  const debounceTimerRef = useRef<number | undefined>(undefined);
  const appliedUrlTraceRef = useRef<string | undefined>(undefined);
  const lastTenantRef = useRef("");

  const draft = useMemo<DraftQuery>(
    () => ({
      service: service.trim(),
      severity,
      searchText: searchText.trim(),
      traceId: traceId.trim(),
      attributeFilters,
      timeRange,
      sortBy,
      sortDirection,
    }),
    [service, severity, searchText, traceId, attributeFilters, timeRange, sortBy, sortDirection],
  );
  const draftKey = useMemo(() => JSON.stringify(draft), [draft]);
  const snapshotRef = useRef({ draft, tenantId: activeTenant?.id ?? "" });

  const syncUrl = useCallback(
    (query: AppliedQuery) => {
      const params = new URLSearchParams();
      if (query.searchText) {
        params.set("q", query.searchText);
      }
      if (query.service) {
        params.set("service", query.service);
      }
      if (query.severity) {
        params.set("severity", query.severity);
      }
      if (query.traceId) {
        params.set("traceId", query.traceId);
      }
      if (query.attributeFilters.length) {
        params.set("attrs", JSON.stringify(query.attributeFilters));
      }
      if (query.timeRange.kind === "custom") {
        params.set("from", query.timeRange.from);
        params.set("to", query.timeRange.to);
      } else {
        params.set("hours", String(query.timeRange.hours));
      }
      if (query.sortBy !== "timestamp") {
        params.set("sort", query.sortBy);
      }
      if (query.sortDirection !== "desc") {
        params.set("dir", query.sortDirection);
      }
      setSearchParams(params, { replace: true });
    },
    [setSearchParams],
  );

  const runQuery = useCallback(async () => {
    const snapshot = snapshotRef.current;
    const tenantId = snapshot.tenantId;
    if (!tenantId) {
      return;
    }
    const query = snapshot.draft;
    const range = resolveLogTimeRange(query.timeRange);
    const from = Date.parse(range.from);
    const to = Date.parse(range.to);
    const hours = Math.max(0.25, (to - from) / (60 * 60 * 1000));
    const requestId = requestSequence.current + 1;
    requestSequence.current = requestId;
    abortRef.current?.abort();
    const controller = new AbortController();
    abortRef.current = controller;
    setLoading(true);
    setError("");
    const baseParams = {
      tenantId,
      service: query.service || undefined,
      severity: query.severity || undefined,
      traceId: query.traceId || undefined,
      search: query.searchText || undefined,
      attributeFilters: serializeLogAttributeFilters(query.attributeFilters),
      ...range,
    };
    try {
      const [data, histogram, nextStats] = await Promise.all([
        request<TelemetryQueryResult>(
          `/api/v1/logs${toQueryString({
            ...baseParams,
            sortBy: query.sortBy,
            sortDirection: query.sortDirection,
            limit: 200,
          })}`,
          { signal: controller.signal },
        ),
        request<TelemetryQueryResult>(
          `/api/v1/logs/histogram${toQueryString({
            ...baseParams,
            intervalMinutes: histogramIntervalMinutes(hours),
            limit: 200,
          })}`,
          { signal: controller.signal },
        ),
        request<TelemetryQueryResult>(`/api/v1/logs/stats${toQueryString(baseParams)}`, {
          signal: controller.signal,
        }),
      ]);
      if (requestId !== requestSequence.current) {
        return;
      }
      const appliedQuery: AppliedQuery = {
        ...query,
        tenantId,
        key: JSON.stringify(query),
        range,
      };
      setResult(data);
      setHistogramResult(histogram);
      setStats(nextStats);
      setHistogramRange({ from, to });
      setApplied(appliedQuery);
      appliedDraftKeyRef.current = appliedQuery.key;
      setLastUpdated(Date.now());
      syncUrl(appliedQuery);
    } catch (exception) {
      if (requestId !== requestSequence.current || isAbortError(exception)) {
        return;
      }
      setError(exception instanceof Error ? exception.message : "日志查询失败。");
    } finally {
      if (requestId === requestSequence.current) {
        setLoading(false);
      }
    }
  }, [request, syncUrl]);

  const loadSidebar = useCallback(
    async (query: AppliedQuery) => {
      const baseParams = {
        tenantId: query.tenantId,
        service: query.service || undefined,
        traceId: query.traceId || undefined,
        search: query.searchText || undefined,
        attributeFilters: serializeLogAttributeFilters(query.attributeFilters),
        ...query.range,
      };
      const requestId = sidebarSequence.current + 1;
      sidebarSequence.current = requestId;
      setSidebarLoading(true);
      try {
        const [serviceFacet, levelFacet, nextAttributes] = await Promise.all([
          request<TelemetryQueryResult>(
            `/api/v1/logs/facets${toQueryString({
              ...baseParams,
              service: undefined,
              severity: query.severity || undefined,
            })}`,
          ),
          request<TelemetryQueryResult>(
            `/api/v1/logs/stats${toQueryString({ ...baseParams, severity: undefined })}`,
          ),
          request<LogAttributeFacet[]>(
            `/api/v1/logs/attributes${toQueryString({
              ...baseParams,
              severity: query.severity || undefined,
            })}`,
          ),
        ]);
        if (requestId !== sidebarSequence.current) {
          return;
        }
        setFacets(serviceFacet);
        setLevelStats(levelFacet);
        setAttributeFacets(nextAttributes);
      } catch {
        if (requestId === sidebarSequence.current) {
          setFacets(null);
          setLevelStats(null);
          setAttributeFacets([]);
        }
      } finally {
        if (requestId === sidebarSequence.current) {
          setSidebarLoading(false);
        }
      }
    },
    [request],
  );

  useEffect(() => {
    snapshotRef.current = { draft, tenantId: activeTenant?.id ?? "" };
  }, [draft, activeTenant?.id]);

  useEffect(() => {
    if (!activeTenant) {
      return;
    }
    const tenantChanged = lastTenantRef.current !== activeTenant.id;
    lastTenantRef.current = activeTenant.id;
    if (!tenantChanged && draftKey === appliedDraftKeyRef.current) {
      return;
    }
    const textChanged =
      lastTextRef.current.searchText !== searchText ||
      lastTextRef.current.service !== service ||
      lastTextRef.current.traceId !== traceId;
    lastTextRef.current = { searchText, service, traceId };
    const delay = textChanged ? 400 : 0;
    window.clearTimeout(debounceTimerRef.current);
    debounceTimerRef.current = window.setTimeout(() => {
      void runQuery();
    }, delay);
    return () => {
      window.clearTimeout(debounceTimerRef.current);
    };
  }, [activeTenant, draftKey, searchText, service, traceId, runQuery]);

  useEffect(() => {
    if (applied) {
      void loadSidebar(applied);
    }
  }, [applied, loadSidebar]);

  useEffect(() => {
    if (timeRange.kind === "preset") {
      lastPresetHoursRef.current = timeRange.hours;
    }
  }, [timeRange]);

  useEffect(() => {
    try {
      localStorage.setItem(histogramVisibilityKey, String(histogramVisible));
    } catch {
      // localStorage 不可用时只保留当前会话内的显示状态
    }
  }, [histogramVisible]);

  useEffect(() => {
    if (!autoRefresh || selectedLog) {
      return;
    }
    const timer = window.setInterval(() => {
      void runQuery();
    }, autoRefreshSeconds * 1000);
    return () => window.clearInterval(timer);
  }, [autoRefresh, autoRefreshSeconds, runQuery, selectedLog]);

  const urlTraceId = searchParams.get("traceId") ?? undefined;
  useEffect(() => {
    if (!urlTraceId) {
      appliedUrlTraceRef.current = undefined;
      return;
    }
    if (appliedUrlTraceRef.current === urlTraceId) {
      return;
    }
    appliedUrlTraceRef.current = urlTraceId;
    setTraceId((current) => (current === urlTraceId ? current : urlTraceId));
  }, [urlTraceId]);

  const services = useMemo<FacetService[]>(() => {
    const counts = new Map<string, number>();
    for (const row of facets?.rows ?? []) {
      const name = String(row.service_name ?? "").trim();
      if (!name) {
        continue;
      }
      counts.set(name, (counts.get(name) ?? 0) + countValue(row.total));
    }
    return [...counts.entries()]
      .map(([name, count]) => ({ name, count }))
      .sort((left, right) => right.count - left.count || left.name.localeCompare(right.name));
  }, [facets]);

  const levelCounts = useMemo<LogSeverityCounts>(
    () => severityCountsFromRow(levelStats?.rows[0]),
    [levelStats],
  );

  const histogram = useMemo(
    () => buildServerHistogram(histogramResult?.rows ?? [], histogramRange.from, histogramRange.to),
    [histogramRange, histogramResult],
  );

  const statsValue = stats?.rows[0] ?? {};
  const includeDate = useMemo(() => {
    if (!applied) {
      return false;
    }
    return Date.parse(applied.range.to) - Date.parse(applied.range.from) > 24 * 60 * 60 * 1000;
  }, [applied]);

  const applySavedSearch = (definition: Record<string, unknown>) => {
    setService(String(definition.service ?? ""));
    setSeverity(String(definition.severity ?? ""));
    setSearchText(String(definition.searchText ?? ""));
    setTraceId(String(definition.traceId ?? ""));
    setAttributeFilters(normalizeSavedAttributeFilters(definition));
    setTimeRange(readSavedTimeRange(definition));
    const nextSort = readInitialSortBy(
      typeof definition.sortBy === "string" ? definition.sortBy : null,
    );
    setSortBy(nextSort);
    setSortDirection(definition.sortDirection === "asc" ? "asc" : "desc");
  };

  const resetAll = () => {
    setService("");
    setSeverity("");
    setSearchText("");
    setTraceId("");
    setAttributeFilters([]);
    setTimeRange(defaultLogTimeRange);
    setSortBy("timestamp");
    setSortDirection("desc");
    setSelectedLog(null);
    setContextResult(null);
    setExplorerOpen(false);
    setExplorerSeed(null);
    setFacetDrawerOpen(false);
    lastPresetHoursRef.current = 1;
  };

  const applyAttributeFilter = (filter: LogAttributeFilter) => {
    setAttributeFilters((current) => {
      const existingIndex = current.findIndex((item) => item.key === filter.key);
      return existingIndex >= 0
        ? current.map((item, index) => (index === existingIndex ? filter : item))
        : [...current, filter].slice(0, 6);
    });
    setExplorerOpen(false);
    setExplorerSeed(null);
  };

  const removeAttributeFilter = (key: string) => {
    setAttributeFilters((current) => current.filter((item) => item.key !== key));
    setExplorerOpen(false);
    setExplorerSeed(null);
  };

  const toggleSeverity = (level: string) => {
    setSeverity((current) => (current === level ? "" : level));
  };

  const toggleSort = (field: string) => {
    if (!sortableFields.has(field)) {
      return;
    }
    setSortDirection((current) => (sortBy === field && current === "desc" ? "asc" : "desc"));
    setSortBy(field);
  };

  const loadMore = async () => {
    const query = applied;
    if (!query || !result?.nextCursor || loadingMore) {
      return;
    }
    setLoadingMore(true);
    try {
      const data = await request<TelemetryQueryResult>(
        `/api/v1/logs${toQueryString({
          tenantId: query.tenantId,
          service: query.service || undefined,
          severity: query.severity || undefined,
          search: query.searchText || undefined,
          traceId: query.traceId || undefined,
          attributeFilters: serializeLogAttributeFilters(query.attributeFilters),
          cursor: result.nextCursor,
          sortBy: query.sortBy,
          sortDirection: query.sortDirection,
          ...query.range,
          limit: 200,
        })}`,
      );
      const stillCurrent =
        snapshotRef.current.tenantId === query.tenantId &&
        JSON.stringify(snapshotRef.current.draft) === query.key;
      if (!stillCurrent) {
        return;
      }
      setResult((current) =>
        current
          ? {
              ...data,
              rows: [...current.rows, ...data.rows],
            }
          : data,
      );
    } catch (exception) {
      setError(exception instanceof Error ? exception.message : "加载更多日志失败。");
    } finally {
      setLoadingMore(false);
    }
  };

  const loadContext = async (row: TelemetryRow, windowSeconds = contextWindowSeconds) => {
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
            windowSeconds,
          })}`,
        ),
      );
    } catch (exception) {
      setError(exception instanceof Error ? exception.message : "日志上下文加载失败。");
    } finally {
      setContextLoading(false);
    }
  };

  const copyLog = async (row: TelemetryRow) => {
    try {
      await navigator.clipboard.writeText(String(row.message ?? ""));
      setSnack("已复制日志正文");
    } catch {
      setSnack("复制失败，请检查浏览器剪贴板权限");
    }
  };

  const resultRows = result?.rows ?? [];

  return (
    <>
      <PageHeader
        eyebrow="LOG SEARCH"
        title="日志检索"
        description={`${activeTenant?.name ?? "未选择租户"} · ${
          draft.traceId ? `Trace ${draft.traceId}` : "服务端聚合统计 + 分面筛选"
        }`}
        actions={
          <>
            <SavedSearchBar
              signal="logs"
              buildDefinition={() => ({
                ...draft,
                hours: draft.timeRange.kind === "preset" ? draft.timeRange.hours : undefined,
                from: draft.timeRange.kind === "custom" ? draft.timeRange.from : undefined,
                to: draft.timeRange.kind === "custom" ? draft.timeRange.to : undefined,
              })}
              onApply={applySavedSearch}
            />
            <Tooltip title={histogramVisible ? "隐藏趋势图" : "显示趋势图"}>
              <IconButton
                aria-label={histogramVisible ? "隐藏趋势图" : "显示趋势图"}
                aria-pressed={histogramVisible}
                onClick={() => setHistogramVisible((current) => !current)}
                sx={{
                  border: "1px solid",
                  borderColor: histogramVisible ? "primary.main" : "divider",
                  bgcolor: "background.paper",
                  color: histogramVisible ? "primary.main" : "text.secondary",
                }}
              >
                <BarChart3 size={18} />
              </IconButton>
            </Tooltip>
            <Tooltip title="重新查询">
              <IconButton
                aria-label="重新查询"
                onClick={() => void runQuery()}
                sx={{ border: "1px solid", borderColor: "divider", bgcolor: "background.paper" }}
              >
                <RefreshCw size={18} />
              </IconButton>
            </Tooltip>
            <Tooltip title="导出当前结果 CSV">
              <span>
                <IconButton
                  aria-label="导出 CSV"
                  disabled={!resultRows.length}
                  onClick={() => downloadLogs(resultRows)}
                  sx={{ border: "1px solid", borderColor: "divider", bgcolor: "background.paper" }}
                >
                  <Download size={17} />
                </IconButton>
              </span>
            </Tooltip>
          </>
        }
      />

      <LogsFilterBar
        searchText={searchText}
        onSearchTextChange={setSearchText}
        service={service}
        serviceOptions={services.map((item) => item.name)}
        onServiceChange={setService}
        severity={severity}
        onSeverityChange={setSeverity}
        timeRange={timeRange}
        onTimeRangeChange={setTimeRange}
        traceId={traceId}
        onTraceIdChange={setTraceId}
        attributeFilters={attributeFilters}
        onOpenAttributeExplorer={() => {
          setExplorerSeed(null);
          setExplorerOpen(true);
        }}
        onRemoveAttributeFilter={removeAttributeFilter}
        autoRefresh={autoRefresh}
        autoRefreshSeconds={autoRefreshSeconds}
        onToggleAutoRefresh={() => setAutoRefresh((current) => !current)}
        onAutoRefreshSecondsChange={setAutoRefreshSeconds}
        loading={loading}
        onSearch={() => {
          window.clearTimeout(debounceTimerRef.current);
          void runQuery();
        }}
        onReset={resetAll}
        onOpenFacets={() => setFacetDrawerOpen(true)}
        showFacetButton={compactLayout}
      />

      {error && (
        <Box sx={{ mb: 1.5 }}>
          <ErrorState message={error} onRetry={() => void runQuery()} />
        </Box>
      )}

      <Box
        sx={{
          display: "grid",
          gridTemplateColumns: { xs: "minmax(0, 1fr)", lg: "248px minmax(0, 1fr)" },
          gap: 2,
          alignItems: "start",
        }}
      >
        <Box sx={{ display: { xs: "none", lg: "block" }, minWidth: 0 }}>
          <LogsFacetPanel
            loading={sidebarLoading}
            services={services}
            severityCounts={levelCounts}
            attributeFacets={attributeFacets}
            service={service}
            severity={severity}
            attributeFilters={attributeFilters}
            onSelectService={(name) => setService((current) => (current === name ? "" : name))}
            onSelectSeverity={toggleSeverity}
            onOpenAttributeField={(key) => {
              setExplorerSeed({ key, operator: "eq", values: [] });
              setExplorerOpen(true);
            }}
            onClearAll={resetAll}
            onReload={() => void runQuery()}
          />
        </Box>

        <Box sx={{ minWidth: 0 }}>
          {histogramVisible && (
            <LogsHistogram
              buckets={histogram.buckets}
              spanMs={histogram.spanMs}
              intervalMinutes={histogram.intervalMinutes}
              maximumCount={histogram.maximumCount}
              total={histogram.total}
              loading={loading}
              customRangeActive={applied?.timeRange.kind === "custom"}
              onSelectRange={(from, to) => {
                setTimeRange({
                  kind: "custom",
                  from: new Date(from).toISOString(),
                  to: new Date(to).toISOString(),
                });
              }}
              onResetRange={() =>
                setTimeRange({ kind: "preset", hours: lastPresetHoursRef.current })
              }
              onHide={() => setHistogramVisible(false)}
            />
          )}

          <Paper
            variant="outlined"
            sx={{
              borderColor: "divider",
              overflow: "hidden",
              height: {
                xs: 520,
                lg: histogramVisible ? "calc(100vh - 430px)" : "calc(100vh - 300px)",
              },
              minHeight: 340,
              display: "flex",
              flexDirection: "column",
            }}
          >
            {loading && !result ? (
              <Box sx={{ p: 2 }}>
                <LoadingState label="正在检索日志" />
              </Box>
            ) : (
              <LogStream
                rows={resultRows}
                searchText={searchText}
                sortBy={sortBy}
                sortDirection={sortDirection}
                includeDate={includeDate}
                selectedRow={selectedLog}
                hasMore={Boolean(result?.nextCursor)}
                loadingMore={loadingMore}
                totalCount={countValue(statsValue.total)}
                onSort={toggleSort}
                onOpen={(row) => {
                  setSelectedLog(row);
                  setContextResult(null);
                }}
                onTrace={(id) => navigate(`/traces/${encodeURIComponent(id)}`)}
                onCopy={(row) => void copyLog(row)}
                onLoadMore={() => void loadMore()}
                headerExtra={
                  <Stack
                    direction="row"
                    spacing={1.25}
                    useFlexGap
                    sx={{ alignItems: "center", flexWrap: "wrap" }}
                  >
                    <StatChip
                      label="总数"
                      value={countValue(statsValue.total)}
                      onClick={undefined}
                    />
                    <StatChip
                      label="错误"
                      value={countValue(statsValue.errors)}
                      danger
                      active={severity === "error"}
                      onClick={() => toggleSeverity("error")}
                    />
                    <StatChip
                      label="警告"
                      value={countValue(statsValue.warnings)}
                      warning
                      active={severity === "warn"}
                      onClick={() => toggleSeverity("warn")}
                    />
                    <StatChip
                      label="服务"
                      value={countValue(statsValue.services)}
                      onClick={compactLayout ? () => setFacetDrawerOpen(true) : undefined}
                    />
                    <Typography variant="caption" color="text.secondary">
                      {loading
                        ? "查询中…"
                        : lastUpdated
                          ? `更新于 ${formatLogClock(lastUpdated)}`
                          : "—"}
                    </Typography>
                  </Stack>
                }
                emptyState={
                  <EmptyState
                    title="没有匹配日志"
                    description={`当前条件（${severityLabel(severity)}）在该时间范围内没有结果，可尝试扩大时间范围或移除部分筛选。`}
                    action={
                      <Tooltip title="切换到最近 24 小时">
                        <Typography
                          component="button"
                          type="button"
                          onClick={() => setTimeRange({ kind: "preset", hours: 24 })}
                          sx={{
                            border: 0,
                            bgcolor: "transparent",
                            color: "primary.main",
                            cursor: "pointer",
                            font: "inherit",
                          }}
                        >
                          搜索最近 24 小时
                        </Typography>
                      </Tooltip>
                    }
                  />
                }
              />
            )}
          </Paper>
        </Box>
      </Box>

      {result?.notice && (
        <Typography variant="caption" color="text.secondary" sx={{ display: "block", mt: 1 }}>
          {result.notice}
        </Typography>
      )}

      {compactLayout && (
        <Drawer
          anchor="left"
          open={facetDrawerOpen}
          onClose={() => setFacetDrawerOpen(false)}
          slotProps={{ paper: { sx: { width: 300, maxWidth: "100%", p: 1 } } }}
        >
          <LogsFacetPanel
            loading={sidebarLoading}
            services={services}
            severityCounts={levelCounts}
            attributeFacets={attributeFacets}
            service={service}
            severity={severity}
            attributeFilters={attributeFilters}
            onSelectService={(name) => setService((current) => (current === name ? "" : name))}
            onSelectSeverity={toggleSeverity}
            onOpenAttributeField={(key) => {
              setFacetDrawerOpen(false);
              setExplorerSeed({ key, operator: "eq", values: [] });
              setExplorerOpen(true);
            }}
            onClearAll={resetAll}
            onReload={() => void runQuery()}
          />
        </Drawer>
      )}

      <LogAttributeExplorer
        open={explorerOpen}
        onClose={() => {
          setExplorerOpen(false);
          setExplorerSeed(null);
        }}
        facets={attributeFacets}
        facetsLoading={sidebarLoading}
        context={{
          tenantId: activeTenant?.id ?? "",
          service,
          severity,
          traceId,
          search: searchText,
          hours: hoursFromTimeRange(timeRange),
          filters: attributeFilters,
        }}
        seedFilter={explorerSeed}
        onApply={applyAttributeFilter}
        onReloadFacets={() => void runQuery()}
      />

      <LogDetailDrawer
        row={selectedLog}
        contextResult={contextResult}
        contextLoading={contextLoading}
        contextWindowSeconds={contextWindowSeconds}
        tenantName={activeTenant?.name ?? "未选择租户"}
        onClose={() => {
          setSelectedLog(null);
          setContextResult(null);
        }}
        onLoadContext={(row, windowSeconds) => void loadContext(row, windowSeconds)}
        onWindowChange={(seconds) => {
          setContextWindowSeconds(seconds);
          if (selectedLog) {
            void loadContext(selectedLog, seconds);
          }
        }}
        onTrace={(id) => navigate(`/traces/${encodeURIComponent(id)}`)}
        onFilterTrace={(nextTraceId) => {
          setSelectedLog(null);
          setContextResult(null);
          setService("");
          setSeverity("");
          setSearchText("");
          setTraceId(nextTraceId);
        }}
        onAddAttributeFilter={(filter) => {
          applyAttributeFilter(filter);
          setSelectedLog(null);
          setContextResult(null);
        }}
        onSelectRow={(row) => {
          setSelectedLog(row);
          void loadContext(row, contextWindowSeconds);
        }}
      />

      <Snackbar
        open={Boolean(snack)}
        autoHideDuration={2200}
        onClose={() => setSnack("")}
        message={snack}
      />
    </>
  );
}

function StatChip({
  label,
  value,
  danger = false,
  warning = false,
  active = false,
  onClick,
}: {
  label: string;
  value: number;
  danger?: boolean;
  warning?: boolean;
  active?: boolean;
  onClick?: () => void;
}) {
  return (
    <Chip
      size="small"
      variant={active ? "filled" : "outlined"}
      color={active ? (danger ? "error" : "warning") : "default"}
      onClick={onClick}
      clickable={Boolean(onClick)}
      label={
        <Stack direction="row" spacing={0.5} sx={{ alignItems: "baseline" }}>
          <Typography
            variant="caption"
            sx={{
              fontWeight: 700,
              color: danger ? "error.main" : warning ? "warning.main" : "inherit",
            }}
          >
            {value.toLocaleString()}
          </Typography>
          <Typography variant="caption">{label}</Typography>
        </Stack>
      }
    />
  );
}

function readHistogramVisible() {
  try {
    return localStorage.getItem(histogramVisibilityKey) !== "false";
  } catch {
    return true;
  }
}

function readInitialAttributeFilters(raw: string | null): LogAttributeFilter[] {
  if (!raw) {
    return [];
  }
  try {
    const parsed = JSON.parse(raw) as unknown;
    return Array.isArray(parsed)
      ? normalizeSavedAttributeFilters({ attributeFilters: parsed })
      : [];
  } catch {
    return [];
  }
}

function readInitialTimeRange(params: URLSearchParams): LogTimeRange {
  const from = params.get("from");
  const to = params.get("to");
  if (from && to && Date.parse(to) > Date.parse(from)) {
    return { kind: "custom", from, to };
  }
  const hours = Number(params.get("hours"));
  return Number.isFinite(hours) && hours > 0 ? { kind: "preset", hours } : defaultLogTimeRange;
}

function readInitialSortBy(raw: string | null) {
  return raw && sortableFields.has(raw) ? raw : "timestamp";
}

function readSavedTimeRange(definition: Record<string, unknown>): LogTimeRange {
  const from = typeof definition.from === "string" ? definition.from : "";
  const to = typeof definition.to === "string" ? definition.to : "";
  if (from && to && Date.parse(to) > Date.parse(from)) {
    return { kind: "custom", from, to };
  }
  const hours = Number(definition.hours);
  return Number.isFinite(hours) && hours > 0 ? { kind: "preset", hours } : defaultLogTimeRange;
}

function hoursFromTimeRange(range: LogTimeRange) {
  if (range.kind === "custom") {
    const from = Date.parse(range.from);
    const to = Date.parse(range.to);
    if (Number.isFinite(from) && Number.isFinite(to) && to > from) {
      return Math.max(0.25, (to - from) / (60 * 60 * 1000));
    }
    return 1;
  }
  return Math.max(0.25, range.hours);
}

function isAbortError(exception: unknown) {
  return (
    typeof exception === "object" &&
    exception !== null &&
    "name" in exception &&
    (exception as { name?: string }).name === "AbortError"
  );
}

function csvEscape(value: unknown) {
  return `"${String(value ?? "").replaceAll('"', '""')}"`;
}

function downloadLogs(rows: TelemetryRow[]) {
  const columns = ["ts", "service_name", "severity", "message", "trace_id", "span_id"];
  const csv = [
    columns.join(","),
    ...rows.map((row) => columns.map((column) => csvEscape(row[column])).join(",")),
  ].join("\n");
  const blob = new Blob([csv], { type: "text/csv;charset=utf-8" });
  const url = URL.createObjectURL(blob);
  const anchor = document.createElement("a");
  anchor.href = url;
  anchor.download = `logs-${new Date().toISOString().slice(0, 19)}.csv`;
  anchor.click();
  URL.revokeObjectURL(url);
}
