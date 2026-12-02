import { useCallback, useEffect, useMemo, useRef, useState, type KeyboardEvent } from "react";
import {
  Alert,
  Box,
  Button,
  Chip,
  CircularProgress,
  Dialog,
  DialogActions,
  DialogContent,
  DialogTitle,
  Divider,
  Drawer,
  IconButton,
  InputAdornment,
  MenuItem,
  Pagination,
  Paper,
  Snackbar,
  Stack,
  Tab,
  Tabs,
  Table,
  TableBody,
  TableCell,
  TableContainer,
  TableHead,
  TableRow,
  TextField,
  ToggleButton,
  ToggleButtonGroup,
  Tooltip,
  Typography,
} from "@mui/material";
import {
  ArrowDownWideNarrow,
  ArrowUpWideNarrow,
  ChartNoAxesCombined,
  ChevronDown,
  ChevronRight,
  Info,
  Play,
  Plus,
  RefreshCw,
  Search,
  Table2,
  Trash2,
  X,
} from "lucide-react";
import { toQueryString } from "../../shared/api/client";
import { useAuth } from "../../shared/auth/AuthProvider";
import { JsonInline } from "../../shared/components/JsonView";
import { isJsonLike } from "../../shared/jsonHighlight";
import { PageHeader } from "../../shared/components/PageHeader";
import { EmptyState, ErrorState } from "../../shared/components/PageState";
import { SavedSearchBar } from "../../shared/components/SavedSearchBar";
import { MultiSeriesChart } from "../../shared/components/MultiSeriesChart";
import {
  addTagCondition,
  buildMetricSql,
  createMetricQuery,
  defaultPromql,
  deserializeMetricView,
  detectTimeColumn,
  getTimeRange,
  queryLabels,
  queriesFromView,
  readMetricViewFromUrl,
  readRecentMetrics,
  rememberMetric,
  rewriteSqlTimeRange,
  serializeMetricView,
  timeRanges,
  writeMetricViewToUrl,
  type MetricQuery,
  type QueryMode,
  type TimeRangeValue,
} from "./metricWorkspace";
import { evaluateMetricFormula, type FormulaSeries } from "../../shared/metricExpression";
import { aggregateResultSeries, buildResultSeries } from "../../shared/telemetrySeries";
import type {
  MetricCatalogItem,
  MetricMetadata,
  MetricTagValue,
  TelemetryQueryResult,
} from "../../shared/types";

type PendingMetric = {
  table: string;
  queryId: string;
};

export function MetricsPage() {
  const { activeTenant, request } = useAuth();
  const [initial] = useState(() => {
    const view = readMetricViewFromUrl();
    return { view, queries: view ? queriesFromView(view) : [createMetricQuery("A")] };
  });
  const [metricCatalog, setMetricCatalog] = useState<MetricCatalogItem[]>([]);
  const [metricMetadata, setMetricMetadata] = useState<MetricMetadata | null>(null);
  const [tagValues, setTagValues] = useState<MetricTagValue[]>([]);
  const [selectedTagKey, setSelectedTagKey] = useState("");
  const [detailsOpen, setDetailsOpen] = useState(false);
  const [filter, setFilter] = useState("");
  const [groupFilter, setGroupFilter] = useState("");
  const [collapsedGroups, setCollapsedGroups] = useState<Set<string>>(() => new Set());
  const [queries, setQueries] = useState<MetricQuery[]>(initial.queries);
  const [activeQueryId, setActiveQueryId] = useState(
    () => `metric-query-${(initial.view?.activeLabel ?? "A").toLowerCase()}`,
  );
  const [formula, setFormula] = useState(initial.view?.formula ?? "");
  const [range, setRange] = useState<TimeRangeValue>(initial.view?.range ?? "1h");
  const [showData, setShowData] = useState(true);
  const [executing, setExecuting] = useState(false);
  const [loadingTables, setLoadingTables] = useState(false);
  const [hydrated, setHydrated] = useState(false);
  const [error, setError] = useState("");
  const [recent, setRecent] = useState<string[]>(() => readRecentMetrics());
  const [pendingMetric, setPendingMetric] = useState<PendingMetric | null>(null);
  const initializedRef = useRef(false);
  const initialViewRef = useRef(initial.view);
  const tenantRef = useRef(activeTenant?.id);
  const queriesRef = useRef(queries);
  queriesRef.current = queries;
  const activeQueryIdRef = useRef(activeQueryId);
  activeQueryIdRef.current = activeQueryId;
  const rangeRef = useRef(range);
  rangeRef.current = range;

  const updateQuery = useCallback(
    (queryId: string, updater: (query: MetricQuery) => MetricQuery) => {
      setQueries((current) =>
        current.map((query) => (query.id === queryId ? updater(query) : query)),
      );
    },
    [],
  );

  const executeQuery = useCallback(
    async (query: MetricQuery, rangeOverride?: TimeRangeValue) => {
      if (!activeTenant) {
        return;
      }
      const source = query.mode === "sql" ? query.sql : query.promql;
      if (!source.trim()) {
        updateQuery(query.id, (current) => ({
          ...current,
          error: "请输入查询语句。",
          result: null,
        }));
        return;
      }

      updateQuery(query.id, (current) => ({
        ...current,
        loading: true,
        error: "",
      }));
      const startedAt = performance.now();
      try {
        const effectiveRange = getTimeRange(rangeOverride ?? rangeRef.current);
        const result =
          query.mode === "sql"
            ? await request<TelemetryQueryResult>("/api/v1/query/sql", {
                method: "POST",
                body: JSON.stringify({
                  tenantId: activeTenant.id,
                  sql: query.sql,
                  limit: 500,
                }),
              })
            : await request<TelemetryQueryResult>("/api/v1/query/promql", {
                method: "POST",
                body: JSON.stringify({
                  tenantId: activeTenant.id,
                  query: query.promql,
                  from: new Date(Date.now() - effectiveRange.minutes * 60 * 1000).toISOString(),
                  to: new Date().toISOString(),
                  stepSeconds: effectiveRange.stepSeconds,
                  limit: 2000,
                }),
              });
        updateQuery(query.id, (current) => ({
          ...current,
          result,
          error: "",
          loading: false,
          elapsedMs: Math.round(performance.now() - startedAt),
        }));
      } catch (exception) {
        updateQuery(query.id, (current) => ({
          ...current,
          result: null,
          error: exception instanceof Error ? exception.message : `${query.label} 查询失败。`,
          loading: false,
          elapsedMs: Math.round(performance.now() - startedAt),
        }));
      }
    },
    [activeTenant, request, updateQuery],
  );

  const loadMetadata = useCallback(
    async (table: string) => {
      if (!activeTenant || !table) {
        setMetricMetadata(null);
        return;
      }
      try {
        const metadata = await request<MetricMetadata>(
          `/api/v1/metrics/${encodeURIComponent(table)}/metadata${toQueryString({
            tenantId: activeTenant.id,
          })}`,
        );
        setMetricMetadata(metadata);
        setTagValues([]);
        setSelectedTagKey("");
      } catch {
        setMetricMetadata(null);
      }
    },
    [activeTenant, request],
  );

  const applyMetric = useCallback(
    async (table: string, target: MetricQuery) => {
      if (!activeTenant || !/^[a-z0-9_]+$/i.test(table)) {
        return;
      }
      setError("");
      try {
        const [schema, metadata] = await Promise.all([
          request<TelemetryQueryResult>("/api/v1/query/sql", {
            method: "POST",
            body: JSON.stringify({
              tenantId: activeTenant.id,
              sql: `DESCRIBE ${table}`,
              limit: 200,
            }),
          }),
          request<MetricMetadata>(
            `/api/v1/metrics/${encodeURIComponent(table)}/metadata${toQueryString({
              tenantId: activeTenant.id,
            })}`,
          ),
        ]);
        const columns = schema.rows
          .map((row) => String(row.column_name ?? row.Field ?? Object.values(row)[0] ?? ""))
          .filter(Boolean);
        const timeColumn = detectTimeColumn(columns);
        const next: MetricQuery = {
          ...target,
          id: target.id,
          label: target.label,
          mode: "sql",
          table,
          columns,
          sql: buildMetricSql(table, timeColumn, rangeRef.current),
          result: null,
          error: "",
          loading: false,
          dirty: false,
          elapsedMs: null,
        };
        if (queriesRef.current.some((query) => query.id === next.id)) {
          updateQuery(next.id, () => next);
        } else {
          setQueries((current) => [...current, next]);
        }
        setActiveQueryId(next.id);
        setMetricMetadata(metadata);
        setTagValues([]);
        setSelectedTagKey("");
        setRecent((current) => rememberMetric(table, current));
        await executeQuery(next);
      } catch (exception) {
        setError(exception instanceof Error ? exception.message : "指标 Schema 加载失败。");
      }
    },
    [activeTenant, executeQuery, request, updateQuery],
  );

  const loadTables = useCallback(async () => {
    if (!activeTenant) {
      return;
    }
    if (tenantRef.current !== activeTenant.id) {
      tenantRef.current = activeTenant.id;
      initializedRef.current = false;
      initialViewRef.current = null;
    }
    setLoadingTables(true);
    setError("");
    try {
      const catalog = await request<MetricCatalogItem[]>(
        `/api/v1/metrics/catalog${toQueryString({
          tenantId: activeTenant.id,
        })}`,
      );
      setMetricCatalog(catalog);
      if (!initializedRef.current) {
        initializedRef.current = true;
        const restored = initialViewRef.current
          ? queriesRef.current.filter((query) =>
              (query.mode === "sql" ? query.sql : query.promql).trim(),
            )
          : [];
        if (restored.length) {
          const active =
            restored.find((query) => query.id === activeQueryIdRef.current) ?? restored[0];
          if (active.table) {
            void loadMetadata(active.table);
          }
          await Promise.all(
            restored
              .filter((query) => (query.mode === "sql" ? query.sql : query.promql).trim())
              .map((query) => executeQuery(query, rangeRef.current)),
          );
        } else {
          const names = catalog.map((item) => item.table);
          if (names.length) {
            await applyMetric(pickDefaultMetricTable(names), queriesRef.current[0]);
          }
        }
      }
      setHydrated(true);
    } catch (exception) {
      setError(exception instanceof Error ? exception.message : "指标目录加载失败。");
    } finally {
      setLoadingTables(false);
    }
  }, [activeTenant, applyMetric, executeQuery, loadMetadata, request]);

  useEffect(() => {
    void loadTables();
  }, [loadTables]);

  useEffect(() => {
    if (!hydrated) {
      return;
    }
    const timer = window.setTimeout(() => {
      writeMetricViewToUrl(
        serializeMetricView(queries, formula, range, activeLabelOf(activeQueryId, queries)),
      );
    }, 500);
    return () => window.clearTimeout(timer);
  }, [activeQueryId, formula, hydrated, queries, range]);

  const visibleCatalog = useMemo(
    () =>
      metricCatalog.filter(
        (metric) =>
          (metric.table.toLowerCase().includes(filter.trim().toLowerCase()) ||
            metric.name.toLowerCase().includes(filter.trim().toLowerCase())) &&
          (!groupFilter || metric.group === groupFilter),
      ),
    [filter, groupFilter, metricCatalog],
  );
  const groups = useMemo(
    () => [...new Set(metricCatalog.map((metric) => metric.group))].sort(),
    [metricCatalog],
  );
  const groupedCatalog = useMemo(() => {
    const grouped = new Map<string, MetricCatalogItem[]>();
    for (const metric of visibleCatalog) {
      const items = grouped.get(metric.group) ?? [];
      items.push(metric);
      grouped.set(metric.group, items);
    }
    return [...grouped.entries()].sort(([left], [right]) => left.localeCompare(right));
  }, [visibleCatalog]);
  const recentMetrics = useMemo(() => {
    if (filter.trim() || groupFilter) {
      return [];
    }
    return recent
      .map((table) => metricCatalog.find((metric) => metric.table === table))
      .filter((metric): metric is MetricCatalogItem => Boolean(metric));
  }, [filter, groupFilter, metricCatalog, recent]);

  const activeQuery = queries.find((query) => query.id === activeQueryId) ?? queries[0];
  const formulaEvaluation = useMemo(() => {
    const inputs = Object.fromEntries(
      queries.map((query) => [query.label, aggregateResultSeries(query.result, query.label)]),
    ) as Record<string, FormulaSeries>;
    return evaluateMetricFormula(formula, inputs);
  }, [formula, queries]);
  const querySeries = useMemo(
    () => queries.flatMap((query) => buildResultSeries(query.result, query.label)),
    [queries],
  );
  const chartSeries = formulaEvaluation.result?.points.length
    ? [formulaEvaluation.result]
    : querySeries;
  const totalRows = queries.reduce((sum, query) => sum + (query.result?.rows.length ?? 0), 0);
  const totalElapsed = queries.reduce((sum, query) => sum + (query.elapsedMs ?? 0), 0);

  const openMetric = (table: string) => {
    if (!activeTenant) {
      return;
    }
    const target = activeQuery;
    if (target && target.dirty && (target.sql.trim() || target.promql.trim())) {
      setPendingMetric({ table, queryId: target.id });
      return;
    }
    void applyMetric(table, target ?? createMetricQuery("A"));
  };

  const replacePendingQuery = () => {
    if (!pendingMetric) {
      return;
    }
    const target =
      queriesRef.current.find((query) => query.id === pendingMetric.queryId) ??
      queriesRef.current[0];
    setPendingMetric(null);
    void applyMetric(pendingMetric.table, target);
  };

  const createQueryWithPendingMetric = () => {
    if (!pendingMetric) {
      return;
    }
    const label = queryLabels.find(
      (candidate) => !queriesRef.current.some((query) => query.label === candidate),
    );
    if (!label) {
      return;
    }
    const draft = createMetricQuery(label);
    const table = pendingMetric.table;
    setPendingMetric(null);
    void applyMetric(table, draft);
  };

  const changeRange = (next: TimeRangeValue) => {
    setRange(next);
    setQueries((current) =>
      current.map((query) => {
        if (query.mode !== "sql" || query.dirty || !query.table) {
          return query;
        }
        const sql = rewriteSqlTimeRange(query.sql, detectTimeColumn(query.columns), next);
        return sql === query.sql ? query : { ...query, sql };
      }),
    );
  };

  const loadTagValues = async (tag: string) => {
    if (!activeTenant || !activeQuery.table) {
      return;
    }
    setSelectedTagKey(tag);
    try {
      setTagValues(
        await request<MetricTagValue[]>(
          `/api/v1/metrics/${encodeURIComponent(activeQuery.table)}/tags${toQueryString({
            tenantId: activeTenant.id,
            tag,
            hours: Math.max(1, Math.round(getTimeRange(range).minutes / 60)),
          })}`,
        ),
      );
    } catch {
      setTagValues([]);
    }
  };

  const appendTagCondition = (tag: string, value: string) => {
    if (!activeQuery.sql.trim()) {
      return;
    }
    updateQuery(activeQuery.id, (current) => ({
      ...current,
      mode: "sql",
      sql: addTagCondition(current.sql, tag, value),
      dirty: true,
    }));
  };

  const applySuggestion = (suggestion: string) => {
    const isSql = /^\s*select\b/i.test(suggestion);
    updateQuery(activeQuery.id, (current) => ({
      ...current,
      mode: isSql ? "sql" : "promql",
      sql: isSql ? suggestion : current.sql,
      promql: isSql ? current.promql : suggestion,
      dirty: true,
    }));
    setDetailsOpen(false);
  };

  const executeAll = async () => {
    const runnable = queriesRef.current.filter((query) =>
      query.mode === "sql" ? query.sql.trim() : query.promql.trim(),
    );
    if (!runnable.length) {
      setError("至少需要一条可执行的查询。");
      return;
    }
    setExecuting(true);
    setError("");
    await Promise.all(runnable.map((query) => executeQuery(query)));
    setExecuting(false);
  };

  const onEditorKeyDown = (event: KeyboardEvent<HTMLDivElement>) => {
    if ((event.ctrlKey || event.metaKey) && event.key === "Enter") {
      event.preventDefault();
      if (event.shiftKey) {
        void executeAll();
      } else {
        void executeQuery(activeQuery);
      }
    }
  };

  const addQuery = () => {
    if (queries.length >= queryLabels.length) {
      return;
    }
    const label = queryLabels.find(
      (candidate) => !queries.some((query) => query.label === candidate),
    );
    if (!label) {
      return;
    }
    const next: MetricQuery = {
      ...activeQuery,
      id: `metric-query-${label.toLowerCase()}`,
      label,
      result: null,
      error: "",
      loading: false,
      elapsedMs: null,
      dirty: true,
    };
    setQueries((current) => [...current, next]);
    setActiveQueryId(next.id);
  };

  const removeQuery = (queryId: string) => {
    if (queries.length === 1) {
      return;
    }
    const remaining = queries.filter((query) => query.id !== queryId);
    setQueries(remaining);
    if (activeQueryId === queryId) {
      const next = remaining[0];
      setActiveQueryId(next.id);
      if (next.table) {
        void loadMetadata(next.table);
      }
    }
  };

  const selectQuery = (queryId: string) => {
    setActiveQueryId(queryId);
    const next = queriesRef.current.find((query) => query.id === queryId);
    if (next?.table && metricMetadata?.metric.table !== next.table) {
      void loadMetadata(next.table);
    }
  };

  const applySavedView = (definition: Record<string, unknown>) => {
    const view = deserializeMetricView(definition);
    if (!view) {
      return;
    }
    const restored = queriesFromView(view);
    setQueries(restored);
    setFormula(view.formula);
    setRange(view.range);
    const nextId = `metric-query-${view.activeLabel.toLowerCase()}`;
    setActiveQueryId(nextId);
    const active = restored.find((query) => query.id === nextId) ?? restored[0];
    if (active.table) {
      void loadMetadata(active.table);
    }
    for (const query of restored) {
      if ((query.mode === "sql" ? query.sql : query.promql).trim()) {
        void executeQuery(query, view.range);
      }
    }
  };

  const toggleGroup = (group: string) => {
    setCollapsedGroups((current) => {
      const next = new Set(current);
      if (next.has(group)) {
        next.delete(group);
      } else {
        next.add(group);
      }
      return next;
    });
  };

  return (
    <>
      <PageHeader
        eyebrow="METRICS EXPLORER"
        title="指标"
        description={`${activeTenant?.name ?? "未选择租户"} · ${queries.length} 路查询 · ${getTimeRange(range).label}`}
        actions={
          <>
            <SavedSearchBar
              signal="metrics"
              disabled={queries.every((query) => !query.sql.trim() && !query.promql.trim())}
              buildDefinition={() =>
                serializeMetricView(queries, formula, range, activeQuery.label)
              }
              onApply={applySavedView}
            />
            <Button
              variant="outlined"
              startIcon={<RefreshCw size={17} />}
              onClick={() => void loadTables()}
              disabled={loadingTables}
            >
              刷新
            </Button>
            <Button
              variant="contained"
              startIcon={<Play size={17} />}
              onClick={() => void executeAll()}
              disabled={executing || queries.every((query) => query.loading)}
            >
              {executing ? "执行中" : "执行全部"}
            </Button>
          </>
        }
      />

      {error && <ErrorState message={error} onRetry={() => void loadTables()} />}

      <Box
        sx={{
          display: "grid",
          gridTemplateColumns: { xs: "1fr", lg: "300px minmax(0, 1fr)" },
          gap: 2,
          alignItems: "start",
        }}
      >
        <Paper
          variant="outlined"
          sx={{
            overflow: "hidden",
            display: "flex",
            flexDirection: "column",
            position: { lg: "sticky" },
            top: 76,
            maxHeight: { lg: "calc(100vh - 96px)" },
          }}
        >
          <Box
            sx={{
              p: 1.5,
              borderBottom: "1px solid",
              borderColor: "divider",
            }}
          >
            <TextField
              size="small"
              value={filter}
              onChange={(event) => setFilter(event.target.value)}
              placeholder="筛选指标"
              fullWidth
              slotProps={{
                input: {
                  startAdornment: (
                    <InputAdornment position="start">
                      <Search size={15} />
                    </InputAdornment>
                  ),
                },
              }}
            />
            <TextField
              select
              size="small"
              value={groupFilter}
              onChange={(event) => setGroupFilter(event.target.value)}
              fullWidth
              sx={{ mt: 1 }}
              slotProps={{
                htmlInput: { "aria-label": "指标分组" },
              }}
            >
              <MenuItem value="">全部分组</MenuItem>
              {groups.map((groupName) => (
                <MenuItem key={groupName} value={groupName}>
                  {groupName}
                </MenuItem>
              ))}
            </TextField>
          </Box>
          <Box sx={{ overflowY: "auto", p: 0.75, flex: 1 }}>
            {recentMetrics.length > 0 && (
              <CatalogGroup
                title="最近使用"
                items={recentMetrics}
                collapsed={false}
                collapsible={false}
                activeTable={activeQuery.table}
                onToggle={() => undefined}
                onSelect={openMetric}
              />
            )}
            {groupedCatalog.map(([group, items]) => (
              <CatalogGroup
                key={group}
                title={`${group} · ${items.length}`}
                items={items}
                collapsed={collapsedGroups.has(group)}
                collapsible
                activeTable={activeQuery.table}
                onToggle={() => toggleGroup(group)}
                onSelect={openMetric}
              />
            ))}
            {!visibleCatalog.length && !loadingTables && (
              <Typography variant="caption" color="text.secondary" sx={{ p: 1.5 }}>
                没有匹配的指标表。
              </Typography>
            )}
            {loadingTables && (
              <Stack direction="row" spacing={1} sx={{ alignItems: "center", p: 1.5 }}>
                <CircularProgress size={14} />
                <Typography variant="caption" color="text.secondary">
                  正在加载指标目录
                </Typography>
              </Stack>
            )}
          </Box>
        </Paper>

        <Stack spacing={2} sx={{ minWidth: 0 }}>
          <Paper variant="outlined" sx={{ overflow: "hidden" }}>
            <Stack
              direction="row"
              sx={{
                alignItems: "center",
                pl: 1.5,
                pr: 1,
                borderBottom: "1px solid",
                borderColor: "divider",
              }}
            >
              <Tabs
                value={activeQuery.id}
                onChange={(_, value: string) => selectQuery(value)}
                variant="scrollable"
                scrollButtons="auto"
                sx={{ minHeight: 48, flex: 1 }}
              >
                {queries.map((query) => (
                  <Tab
                    key={query.id}
                    value={query.id}
                    label={
                      <Stack direction="row" spacing={0.625} sx={{ alignItems: "center" }}>
                        <span>{query.label}</span>
                        {query.loading && <CircularProgress size={10} thickness={6} />}
                        {!query.loading && query.error && (
                          <Box
                            sx={{
                              width: 6,
                              height: 6,
                              borderRadius: "50%",
                              bgcolor: "error.main",
                            }}
                          />
                        )}
                        {!query.loading && !query.error && query.dirty && (
                          <Box
                            sx={{
                              width: 6,
                              height: 6,
                              borderRadius: "50%",
                              bgcolor: "warning.main",
                            }}
                          />
                        )}
                      </Stack>
                    }
                  />
                ))}
              </Tabs>
              <Tooltip title="添加查询">
                <span>
                  <IconButton
                    size="small"
                    aria-label="添加指标查询"
                    onClick={addQuery}
                    disabled={queries.length >= queryLabels.length}
                  >
                    <Plus size={17} />
                  </IconButton>
                </span>
              </Tooltip>
              <Tooltip title="删除当前查询">
                <span>
                  <IconButton
                    size="small"
                    color="error"
                    aria-label="删除指标查询"
                    onClick={() => removeQuery(activeQuery.id)}
                    disabled={queries.length === 1}
                  >
                    <Trash2 size={16} />
                  </IconButton>
                </span>
              </Tooltip>
            </Stack>

            <Stack
              direction={{ xs: "column", md: "row" }}
              spacing={1}
              sx={{
                justifyContent: "space-between",
                px: 2,
                py: 1.25,
                borderBottom: "1px solid",
                borderColor: "divider",
              }}
            >
              <Box sx={{ minWidth: 0 }}>
                <Stack direction="row" spacing={1} sx={{ alignItems: "center" }}>
                  <Typography variant="h3" noWrap>
                    {activeQuery.mode === "sql"
                      ? activeQuery.table || `${activeQuery.label} · SQL`
                      : `${activeQuery.label} · PromQL`}
                  </Typography>
                  {activeQuery.dirty && (
                    <Chip size="small" variant="outlined" color="warning" label="已修改" />
                  )}
                </Stack>
                <Typography variant="caption" color="text.secondary">
                  {activeQuery.mode === "sql"
                    ? `${activeQuery.columns.length} 个字段`
                    : `最近 ${getTimeRange(range).label.replace("最近 ", "")}`}
                </Typography>
              </Box>
              <Stack
                direction="row"
                spacing={1}
                useFlexGap
                sx={{ alignItems: "center", flexWrap: "wrap" }}
              >
                <ToggleButtonGroup
                  exclusive
                  size="small"
                  value={activeQuery.mode}
                  onChange={(_, value: QueryMode | null) => {
                    if (value) {
                      updateQuery(activeQuery.id, (current) => ({
                        ...current,
                        mode: value,
                      }));
                    }
                  }}
                >
                  <ToggleButton value="sql">SQL</ToggleButton>
                  <ToggleButton value="promql">PromQL</ToggleButton>
                </ToggleButtonGroup>
                <TextField
                  select
                  size="small"
                  value={range}
                  onChange={(event) => changeRange(event.target.value as TimeRangeValue)}
                  sx={{ width: 150 }}
                  slotProps={{
                    htmlInput: { "aria-label": "时间范围" },
                  }}
                >
                  {timeRanges.map((item) => (
                    <MenuItem key={item.value} value={item.value}>
                      {item.label}
                    </MenuItem>
                  ))}
                </TextField>
                <Button
                  size="small"
                  variant="text"
                  startIcon={<Info size={16} />}
                  disabled={!activeQuery.table}
                  onClick={() => setDetailsOpen(true)}
                >
                  指标详情
                </Button>
                <Button
                  size="small"
                  variant="contained"
                  startIcon={
                    activeQuery.loading ? <CircularProgress size={14} /> : <Play size={16} />
                  }
                  disabled={activeQuery.loading}
                  onClick={() => void executeQuery(activeQuery)}
                >
                  运行
                </Button>
              </Stack>
            </Stack>

            <Box sx={{ p: 1.5 }}>
              {activeQuery.mode === "sql" ? (
                <TextField
                  value={activeQuery.sql}
                  onChange={(event) => {
                    const value = event.target.value;
                    updateQuery(activeQuery.id, (current) => ({
                      ...current,
                      sql: value,
                      dirty: true,
                    }));
                  }}
                  onKeyDown={onEditorKeyDown}
                  multiline
                  minRows={5}
                  maxRows={14}
                  fullWidth
                  spellCheck={false}
                  placeholder="从左侧选择指标，或直接输入 SQL；Ctrl/Cmd+Enter 运行当前，Shift 同时运行全部。"
                  slotProps={{
                    htmlInput: {
                      "aria-label": "指标 SQL",
                      style: {
                        fontFamily: '"Cascadia Code", "SFMono-Regular", Consolas, monospace',
                        fontSize: 12.5,
                        lineHeight: 1.6,
                      },
                    },
                  }}
                />
              ) : (
                <TextField
                  value={activeQuery.promql}
                  onChange={(event) => {
                    const value = event.target.value;
                    updateQuery(activeQuery.id, (current) => ({
                      ...current,
                      promql: value,
                      dirty: true,
                    }));
                  }}
                  onKeyDown={onEditorKeyDown}
                  multiline
                  minRows={5}
                  maxRows={14}
                  fullWidth
                  spellCheck={false}
                  placeholder={defaultPromql}
                  slotProps={{
                    htmlInput: {
                      "aria-label": "PromQL 查询",
                      style: {
                        fontFamily: '"Cascadia Code", "SFMono-Regular", Consolas, monospace',
                        fontSize: 12.5,
                        lineHeight: 1.6,
                      },
                    },
                  }}
                />
              )}
              <Stack direction="row" useFlexGap sx={{ gap: 0.75, flexWrap: "wrap", mt: 1 }}>
                {activeQuery.mode === "sql" &&
                  activeQuery.columns
                    .slice(0, 8)
                    .map((column) => (
                      <Chip key={column} size="small" variant="outlined" label={column} />
                    ))}
                {activeQuery.mode === "sql" && activeQuery.columns.length > 8 && (
                  <Chip size="small" label={`+${activeQuery.columns.length - 8}`} />
                )}
              </Stack>
              {activeQuery.error && (
                <Alert
                  severity="error"
                  sx={{ mt: 1.5 }}
                  action={
                    <Button
                      color="inherit"
                      size="small"
                      onClick={() => void executeQuery(activeQuery)}
                    >
                      重试
                    </Button>
                  }
                >
                  {activeQuery.error}
                </Alert>
              )}
            </Box>

            <Box
              sx={{
                px: 1.5,
                py: 1.25,
                borderTop: "1px solid",
                borderColor: "divider",
              }}
            >
              <TextField
                label="公式（可选）"
                value={formula}
                onChange={(event) => setFormula(event.target.value)}
                size="small"
                fullWidth
                placeholder="例如 A / B 或 (A - B) * 100"
                error={Boolean(formulaEvaluation.error)}
                helperText={
                  formulaEvaluation.error ?? "支持 A-D、数字、括号与 + - * /，按时间点对齐计算。"
                }
                slotProps={{
                  htmlInput: { "aria-label": "指标公式" },
                }}
              />
            </Box>
          </Paper>

          <Paper variant="outlined" sx={{ overflow: "hidden" }}>
            <Stack
              direction={{ xs: "column", sm: "row" }}
              spacing={1}
              sx={{
                alignItems: { xs: "stretch", sm: "center" },
                justifyContent: "space-between",
                px: 2,
                py: 1.25,
                borderBottom: "1px solid",
                borderColor: "divider",
              }}
            >
              <Box>
                <Stack direction="row" spacing={1} sx={{ alignItems: "center" }}>
                  <ChartNoAxesCombined size={16} />
                  <Typography variant="h3">结果</Typography>
                  {activeQuery.result?.truncated && (
                    <Chip size="small" color="warning" variant="outlined" label="已截断" />
                  )}
                </Stack>
                <Typography variant="caption" color="text.secondary">
                  {totalRows} 行 · {queries.length} 路查询
                  {totalElapsed > 0 ? ` · ${totalElapsed} ms` : ""}
                </Typography>
              </Box>
              <Button
                size="small"
                variant="outlined"
                startIcon={<Table2 size={16} />}
                onClick={() => setShowData((current) => !current)}
              >
                {showData ? "隐藏数据" : "显示数据"}
              </Button>
            </Stack>

            <MultiSeriesChart
              title={formula.trim() ? `公式 · ${formula.trim()}` : "组合查询"}
              series={chartSeries}
              unit={
                !formula.trim() && queries.length === 1 ? metricMetadata?.metric.unit : undefined
              }
            />

            {showData && (
              <>
                <Divider />
                <Stack
                  direction="row"
                  sx={{
                    alignItems: "center",
                    justifyContent: "space-between",
                    px: 2,
                    py: 1,
                  }}
                >
                  <Typography variant="body2" sx={{ fontWeight: 700 }}>
                    数据 · {activeQuery.label}
                  </Typography>
                  <Typography variant="caption" color="text.secondary">
                    {activeQuery.result?.rows.length ?? 0} 行
                  </Typography>
                </Stack>
                {activeQuery.result ? (
                  <MetricTable key={activeQuery.id} result={activeQuery.result} />
                ) : (
                  <Box sx={{ p: 2 }}>
                    <EmptyState
                      title={`查询 ${activeQuery.label} 暂无结果`}
                      description="运行查询后，数据会显示在这里。"
                    />
                  </Box>
                )}
              </>
            )}
          </Paper>
        </Stack>
      </Box>

      <Drawer anchor="right" open={detailsOpen} onClose={() => setDetailsOpen(false)}>
        <Box sx={{ width: { xs: "100vw", sm: 400 }, p: 2 }}>
          <Stack direction="row" sx={{ alignItems: "center", justifyContent: "space-between" }}>
            <Typography variant="h3">指标详情</Typography>
            <IconButton
              size="small"
              aria-label="关闭指标详情"
              onClick={() => setDetailsOpen(false)}
            >
              <X size={18} />
            </IconButton>
          </Stack>
          {metricMetadata ? (
            <Stack spacing={2} sx={{ mt: 1.5 }}>
              <Box>
                <Typography variant="body2" sx={{ fontWeight: 700, wordBreak: "break-all" }}>
                  {metricMetadata.metric.table}
                </Typography>
                <Stack direction="row" spacing={0.75} sx={{ mt: 0.75 }}>
                  <Chip
                    size="small"
                    color="primary"
                    variant="outlined"
                    label={metricMetadata.metric.type}
                  />
                  <Chip size="small" variant="outlined" label={metricMetadata.metric.unit} />
                </Stack>
              </Box>
              <Box>
                <Typography variant="caption" color="text.secondary">
                  标签（点击加载候选值）
                </Typography>
                <Stack
                  direction="row"
                  spacing={0.75}
                  useFlexGap
                  sx={{ flexWrap: "wrap", mt: 0.75 }}
                >
                  {metricMetadata.tagKeys.map((tag) => (
                    <Chip
                      key={tag}
                      size="small"
                      variant={selectedTagKey === tag ? "filled" : "outlined"}
                      label={tag}
                      onClick={() => void loadTagValues(tag)}
                    />
                  ))}
                  {!metricMetadata.tagKeys.length && (
                    <Typography variant="caption" color="text.secondary">
                      无可用标签
                    </Typography>
                  )}
                </Stack>
              </Box>
              {selectedTagKey && (
                <Box>
                  <Typography variant="caption" color="text.secondary">
                    {selectedTagKey} 候选值（点击加入查询条件）
                  </Typography>
                  <Stack
                    direction="row"
                    spacing={0.75}
                    useFlexGap
                    sx={{ flexWrap: "wrap", mt: 0.75 }}
                  >
                    {tagValues.slice(0, 30).map((item) => (
                      <Chip
                        key={item.value}
                        size="small"
                        label={`${item.value} · ${item.count}`}
                        onClick={() => appendTagCondition(selectedTagKey, item.value)}
                      />
                    ))}
                    {!tagValues.length && (
                      <Typography variant="caption" color="text.secondary">
                        正在加载或暂无候选值
                      </Typography>
                    )}
                  </Stack>
                </Box>
              )}
              <Box>
                <Typography variant="caption" color="text.secondary">
                  示例查询（点击填入编辑器）
                </Typography>
                <Stack spacing={0.75} sx={{ mt: 0.75 }}>
                  {metricMetadata.suggestedQueries.map((suggestion) => (
                    <Box
                      key={suggestion}
                      component="button"
                      type="button"
                      onClick={() => applySuggestion(suggestion)}
                      sx={{
                        textAlign: "left",
                        border: "1px solid",
                        borderColor: "divider",
                        borderRadius: 1,
                        bgcolor: "transparent",
                        px: 1,
                        py: 0.75,
                        cursor: "pointer",
                        fontFamily: '"Cascadia Code", "SFMono-Regular", Consolas, monospace',
                        fontSize: 12,
                        color: "text.primary",
                        "&:hover": { bgcolor: "action.hover" },
                      }}
                    >
                      {suggestion}
                    </Box>
                  ))}
                </Stack>
              </Box>
              <Box>
                <Typography variant="caption" color="text.secondary">
                  可用字段
                </Typography>
                <Stack
                  direction="row"
                  spacing={0.75}
                  useFlexGap
                  sx={{ flexWrap: "wrap", mt: 0.75 }}
                >
                  {metricMetadata.columns.map((column) => (
                    <Chip key={column} size="small" variant="outlined" label={column} />
                  ))}
                </Stack>
              </Box>
            </Stack>
          ) : (
            <Box sx={{ mt: 2 }}>
              <EmptyState title="尚未选择指标" description="从左侧目录选择一个指标后再查看详情。" />
            </Box>
          )}
        </Box>
      </Drawer>

      <Dialog
        open={Boolean(pendingMetric)}
        onClose={() => setPendingMetric(null)}
        maxWidth="xs"
        fullWidth
      >
        <DialogTitle>当前查询已修改</DialogTitle>
        <DialogContent>
          <Typography variant="body2" color="text.secondary">
            打开新指标会替换当前编辑器的内容。可以替换当前查询，或把它作为一条新的查询打开。
          </Typography>
        </DialogContent>
        <DialogActions>
          <Button onClick={() => setPendingMetric(null)}>取消</Button>
          <Button
            onClick={createQueryWithPendingMetric}
            disabled={queries.length >= queryLabels.length}
          >
            作为新查询
          </Button>
          <Button variant="contained" color="warning" onClick={replacePendingQuery}>
            替换当前查询
          </Button>
        </DialogActions>
      </Dialog>
    </>
  );
}

function CatalogGroup({
  title,
  items,
  collapsed,
  collapsible,
  activeTable,
  onToggle,
  onSelect,
}: {
  title: string;
  items: MetricCatalogItem[];
  collapsed: boolean;
  collapsible: boolean;
  activeTable: string;
  onToggle: () => void;
  onSelect: (table: string) => void;
}) {
  return (
    <Box sx={{ mb: 0.5 }}>
      <Box
        component={collapsible ? "button" : "div"}
        type={collapsible ? "button" : undefined}
        onClick={collapsible ? onToggle : undefined}
        sx={{
          width: "100%",
          display: "flex",
          alignItems: "center",
          gap: 0.5,
          border: 0,
          bgcolor: "transparent",
          px: 1,
          py: 0.75,
          cursor: collapsible ? "pointer" : "default",
          color: "text.secondary",
        }}
      >
        {collapsible && (collapsed ? <ChevronRight size={14} /> : <ChevronDown size={14} />)}
        <Typography
          variant="caption"
          sx={{ fontWeight: 700, letterSpacing: "0.04em", textTransform: "uppercase" }}
        >
          {title}
        </Typography>
      </Box>
      {!collapsed &&
        items.map((metric) => (
          <Box
            key={`${title}-${metric.table}`}
            component="button"
            type="button"
            onClick={() => onSelect(metric.table)}
            sx={{
              width: "100%",
              border: 0,
              borderRadius: 1,
              bgcolor: activeTable === metric.table ? "#e3eee9" : "transparent",
              color: activeTable === metric.table ? "primary.dark" : "text.primary",
              textAlign: "left",
              px: 1.25,
              py: 1,
              cursor: "pointer",
              "&:hover": { bgcolor: "#f2eee5" },
            }}
          >
            <Stack direction="row" spacing={0.75} sx={{ alignItems: "center" }}>
              <Box sx={{ minWidth: 0, flex: 1 }}>
                <Typography variant="body2" noWrap sx={{ fontWeight: 650 }}>
                  {metric.name}
                </Typography>
                <Typography
                  variant="caption"
                  color="text.secondary"
                  sx={{ display: "block", wordBreak: "break-all" }}
                >
                  {metric.table}
                </Typography>
              </Box>
              <Chip size="small" variant="outlined" label={`${metric.type} · ${metric.unit}`} />
            </Stack>
          </Box>
        ))}
    </Box>
  );
}

function MetricTable({ result }: { result: TelemetryQueryResult }) {
  const columns = result.columns.length ? result.columns : Object.keys(result.rows[0] ?? {});
  const [sort, setSort] = useState<{ column: string; direction: "asc" | "desc" } | null>(null);
  const [filter, setFilter] = useState("");
  const [page, setPage] = useState(1);
  const [copied, setCopied] = useState(false);
  const pageSize = 100;

  const filteredRows = useMemo(() => {
    const keyword = filter.trim().toLowerCase();
    if (!keyword) {
      return result.rows;
    }
    return result.rows.filter((row) =>
      columns.some((column) => formatMetricCell(row[column]).toLowerCase().includes(keyword)),
    );
  }, [columns, filter, result.rows]);

  const sortedRows = useMemo(() => {
    if (!sort) {
      return filteredRows;
    }
    return [...filteredRows].sort((left, right) => {
      const leftValue = left[sort.column];
      const rightValue = right[sort.column];
      const leftNumber = Number(leftValue);
      const rightNumber = Number(rightValue);
      const comparison =
        Number.isFinite(leftNumber) && Number.isFinite(rightNumber)
          ? leftNumber - rightNumber
          : formatMetricCell(leftValue).localeCompare(formatMetricCell(rightValue));
      return sort.direction === "asc" ? comparison : -comparison;
    });
  }, [filteredRows, sort]);

  const pageCount = Math.max(1, Math.ceil(sortedRows.length / pageSize));
  const currentPage = Math.min(page, pageCount);
  const pagedRows = sortedRows.slice((currentPage - 1) * pageSize, currentPage * pageSize);

  if (!result.rows.length) {
    return (
      <Box sx={{ p: 2 }}>
        <EmptyState title="查询没有返回数据" />
      </Box>
    );
  }

  const toggleSort = (column: string) => {
    setSort((current) => {
      if (current?.column !== column) {
        return { column, direction: "asc" };
      }
      if (current.direction === "asc") {
        return { column, direction: "desc" };
      }
      return null;
    });
  };

  const copyCell = async (value: unknown) => {
    try {
      await navigator.clipboard.writeText(formatMetricCell(value));
      setCopied(true);
    } catch {
      // Clipboard access can be unavailable in insecure contexts.
    }
  };

  return (
    <>
      <Stack
        direction={{ xs: "column", sm: "row" }}
        spacing={1}
        sx={{
          alignItems: { xs: "stretch", sm: "center" },
          justifyContent: "space-between",
          px: 2,
          pb: 1,
        }}
      >
        <TextField
          size="small"
          value={filter}
          onChange={(event) => {
            setFilter(event.target.value);
            setPage(1);
          }}
          placeholder="筛选当前结果"
          sx={{ maxWidth: 280 }}
          slotProps={{
            input: {
              startAdornment: (
                <InputAdornment position="start">
                  <Search size={14} />
                </InputAdornment>
              ),
            },
          }}
        />
        <Typography variant="caption" color="text.secondary">
          {sortedRows.length} / {result.rows.length} 行 · 点击单元格可复制
        </Typography>
      </Stack>
      <TableContainer sx={{ maxHeight: 380 }}>
        <Table stickyHeader size="small" sx={{ minWidth: Math.max(760, columns.length * 150) }}>
          <TableHead>
            <TableRow>
              {columns.map((column) => (
                <TableCell
                  key={column}
                  sortDirection={sort?.column === column ? sort.direction : false}
                  onClick={() => toggleSort(column)}
                  sx={{ cursor: "pointer", userSelect: "none", whiteSpace: "nowrap" }}
                >
                  <Stack direction="row" spacing={0.5} sx={{ alignItems: "center" }}>
                    <span>{column}</span>
                    {sort?.column === column &&
                      (sort.direction === "asc" ? (
                        <ArrowUpWideNarrow size={13} />
                      ) : (
                        <ArrowDownWideNarrow size={13} />
                      ))}
                  </Stack>
                </TableCell>
              ))}
            </TableRow>
          </TableHead>
          <TableBody>
            {pagedRows.map((row, index) => (
              <TableRow key={index} hover>
                {columns.map((column) => (
                  <TableCell
                    key={column}
                    onClick={() => void copyCell(row[column])}
                    sx={{
                      maxWidth: 320,
                      overflow: "hidden",
                      textOverflow: "ellipsis",
                      whiteSpace: "nowrap",
                      fontSize: 12.5,
                      cursor: "pointer",
                    }}
                  >
                    {isJsonLike(row[column]) ? (
                      <JsonInline value={row[column]} />
                    ) : (
                      formatMetricCell(row[column])
                    )}
                  </TableCell>
                ))}
              </TableRow>
            ))}
          </TableBody>
        </Table>
      </TableContainer>
      {pageCount > 1 && (
        <Stack direction="row" sx={{ justifyContent: "center", py: 1 }}>
          <Pagination
            size="small"
            count={pageCount}
            page={currentPage}
            onChange={(_, value) => setPage(value)}
          />
        </Stack>
      )}
      <Snackbar
        open={copied}
        autoHideDuration={1500}
        onClose={() => setCopied(false)}
        message="已复制单元格内容"
        anchorOrigin={{ vertical: "bottom", horizontal: "center" }}
      />
    </>
  );
}

export function pickDefaultMetricTable(tables: string[]): string {
  return (
    tables.find((table) => table === "traces_span_metrics_calls_total") ??
    tables.find((table) => !table.toLowerCase().startsWith("demo_")) ??
    tables[0] ??
    ""
  );
}

function activeLabelOf(queryId: string, queries: MetricQuery[]): MetricQuery["label"] {
  return queries.find((query) => query.id === queryId)?.label ?? queries[0]?.label ?? "A";
}

function formatMetricCell(value: unknown) {
  if (value === null || value === undefined || value === "") {
    return "—";
  }
  return typeof value === "object" ? JSON.stringify(value) : String(value);
}
