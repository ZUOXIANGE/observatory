import {
  useCallback,
  useEffect,
  useMemo,
  useRef,
  useState,
  type KeyboardEvent
} from "react";
import {
  Alert,
  Box,
  Button,
  Chip,
  IconButton,
  InputAdornment,
  MenuItem,
  Paper,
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
  Typography
} from "@mui/material";
import {
  ChartNoAxesCombined,
  Play,
  Plus,
  RefreshCw,
  Search,
  Table2,
  Trash2
} from "lucide-react";
import { toQueryString } from "../api/client";
import { useAuth } from "../auth/AuthProvider";
import { PageHeader } from "../components/PageHeader";
import { EmptyState, ErrorState } from "../components/PageState";
import { SavedSearchBar } from "../components/SavedSearchBar";
import {
  MultiSeriesChart
} from "../components/MultiSeriesChart";
import { evaluateMetricFormula, type FormulaSeries } from "../metricExpression";
import {
  aggregateResultSeries,
  buildResultSeries
} from "../telemetrySeries";
import type {
  MetricCatalogItem,
  MetricMetadata,
  MetricTagValue,
  TelemetryQueryResult
} from "../types";

type QueryMode = "sql" | "promql";

type MetricQuery = {
  id: string;
  label: "A" | "B" | "C" | "D";
  mode: QueryMode;
  sql: string;
  promql: string;
  table: string;
  columns: string[];
  hours: number;
  result: TelemetryQueryResult | null;
  error: string;
  loading: boolean;
};

const labels = ["A", "B", "C", "D"] as const;
const defaultPromql = "sum(http_server_request_duration_milliseconds_count)";
export function MetricsPage() {
  const { activeTenant, request } = useAuth();
  const [metricCatalog, setMetricCatalog] = useState<MetricCatalogItem[]>([]);
  const [metricMetadata, setMetricMetadata] = useState<MetricMetadata | null>(null);
  const [tagValues, setTagValues] = useState<MetricTagValue[]>([]);
  const [selectedTagKey, setSelectedTagKey] = useState("");
  const [filter, setFilter] = useState("");
  const [groupFilter, setGroupFilter] = useState("");
  const [queries, setQueries] = useState<MetricQuery[]>(() => [
    createQuery("A")
  ]);
  const [activeQueryId, setActiveQueryId] = useState("metric-query-a");
  const [formula, setFormula] = useState("");
  const [view, setView] = useState(0);
  const [executing, setExecuting] = useState(false);
  const [loadingTables, setLoadingTables] = useState(false);
  const [error, setError] = useState("");
  const initializedRef = useRef(false);
  const queriesRef = useRef(queries);
  queriesRef.current = queries;

  const updateQuery = useCallback(
    (queryId: string, updater: (query: MetricQuery) => MetricQuery) => {
      setQueries((current) =>
        current.map((query) => (query.id === queryId ? updater(query) : query))
      );
    },
    []
  );

  const executeQuery = useCallback(
    async (query: MetricQuery) => {
      if (!activeTenant) {
        return;
      }
      const source = query.mode === "sql" ? query.sql : query.promql;
      if (!source.trim()) {
        updateQuery(query.id, (current) => ({
          ...current,
          error: "请输入查询语句。",
          result: null
        }));
        return;
      }

      updateQuery(query.id, (current) => ({
        ...current,
        loading: true,
        error: ""
      }));
      try {
        const result =
          query.mode === "sql"
            ? await request<TelemetryQueryResult>("/api/v1/query/sql", {
                method: "POST",
                body: JSON.stringify({
                  tenantId: activeTenant.id,
                  sql: query.sql,
                  limit: 500
                })
              })
            : await request<TelemetryQueryResult>("/api/v1/query/promql", {
                method: "POST",
                body: JSON.stringify({
                  tenantId: activeTenant.id,
                  query: query.promql,
                  from: new Date(
                    Date.now() - query.hours * 60 * 60 * 1000
                  ).toISOString(),
                  to: new Date().toISOString(),
                  stepSeconds:
                    query.hours <= 1 ? 30 : query.hours <= 24 ? 300 : 1800,
                  limit: 2000
                })
              });
        updateQuery(query.id, (current) => ({
          ...current,
          result,
          error: "",
          loading: false
        }));
      } catch (exception) {
        updateQuery(query.id, (current) => ({
          ...current,
          result: null,
          error:
            exception instanceof Error
              ? exception.message
              : `${query.label} 查询失败。`,
          loading: false
        }));
      }
    },
    [activeTenant, request, updateQuery]
  );

  const selectTable = useCallback(
    async (table: string, queryId: string) => {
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
              limit: 200
            })
          }),
          request<MetricMetadata>(
            `/api/v1/metrics/${encodeURIComponent(table)}/metadata${toQueryString({
              tenantId: activeTenant.id
            })}`
          )
        ]);
        setMetricMetadata(metadata);
        setTagValues([]);
        setSelectedTagKey("");
        const columns = schema.rows
          .map((row) =>
            String(
              row.column_name ?? row.Field ?? Object.values(row)[0] ?? ""
            )
          )
          .filter(Boolean);
        const timeColumn =
          columns.find((column) => /^(timestamp|time|ts)$/i.test(column)) ??
          columns.find((column) => /timestamp|time/i.test(column));
        const nextQuery: MetricQuery = {
          ...(queriesRef.current.find((query) => query.id === queryId) ??
            createQuery("A")),
          id: queryId,
          mode: "sql",
          table,
          columns,
          sql: timeColumn
            ? `SELECT * FROM ${table}\nORDER BY ${timeColumn} DESC\nLIMIT 500`
            : `SELECT * FROM ${table}\nLIMIT 500`,
          result: null,
          error: ""
        };
        updateQuery(queryId, () => nextQuery);
        setActiveQueryId(queryId);
        await executeQuery(nextQuery);
      } catch (exception) {
        setError(
          exception instanceof Error
            ? exception.message
            : "指标 Schema 加载失败。"
        );
      }
    },
    [activeTenant, executeQuery, request, updateQuery]
  );

  const loadTables = useCallback(async () => {
    if (!activeTenant) {
      return;
    }
    setLoadingTables(true);
    setError("");
    try {
      const catalog = await request<MetricCatalogItem[]>(
        `/api/v1/metrics/catalog${toQueryString({
          tenantId: activeTenant.id
        })}`
      );
      const names = catalog.map((item) => item.table);
      setMetricCatalog(catalog);
      if (names.length && !initializedRef.current) {
        initializedRef.current = true;
        await selectTable(
          names.find((name) => name === "traces_span_metrics_calls_total") ??
            names[0],
          "metric-query-a"
        );
      }
    } catch (exception) {
      setError(
        exception instanceof Error
          ? exception.message
          : "指标目录加载失败。"
      );
    } finally {
      setLoadingTables(false);
    }
  }, [activeTenant, request, selectTable]);

  useEffect(() => {
    void loadTables();
  }, [loadTables]);

  const visibleCatalog = useMemo(
    () =>
      metricCatalog.filter(
        (metric) =>
          (metric.table
            .toLowerCase()
            .includes(filter.trim().toLowerCase()) ||
            metric.name.toLowerCase().includes(filter.trim().toLowerCase())) &&
          (!groupFilter || metric.group === groupFilter)
      ),
    [filter, groupFilter, metricCatalog]
  );
  const groups = useMemo(
    () => [...new Set(metricCatalog.map((metric) => metric.group))].sort(),
    [metricCatalog]
  );
  const activeQuery =
    queries.find((query) => query.id === activeQueryId) ?? queries[0];
  const formulaEvaluation = useMemo(() => {
    const inputs = Object.fromEntries(
      queries.map((query) => [
        query.label,
        aggregateResultSeries(query.result, query.label)
      ])
    ) as Record<string, FormulaSeries>;
    return evaluateMetricFormula(formula, inputs);
  }, [formula, queries]);
  const querySeries = useMemo(
    () =>
      queries.flatMap((query) =>
        buildResultSeries(query.result, query.label)
      ),
    [queries]
  );
  const chartSeries =
    formulaEvaluation.result?.points.length
      ? [formulaEvaluation.result]
      : querySeries;
  const totalRows = queries.reduce(
    (sum, query) => sum + (query.result?.rows.length ?? 0),
    0
  );
  const loadTagValues = async (tag: string) => {
    if (!activeTenant || !activeQuery.table) {
      return;
    }
    try {
      setTagValues(
        await request<MetricTagValue[]>(
          `/api/v1/metrics/${encodeURIComponent(activeQuery.table)}/tags${toQueryString({
            tenantId: activeTenant.id,
            tag,
            hours: 24
          })}`
        )
      );
    } catch {
      setTagValues([]);
    }
  };

  const executeAll = async () => {
    const runnable = queries.filter((query) =>
      query.mode === "sql" ? query.sql.trim() : query.promql.trim()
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
      void executeAll();
    }
  };

  const addQuery = () => {
    if (queries.length >= labels.length) {
      return;
    }
    const used = new Set(queries.map((query) => query.label));
    const label = labels.find((candidate) => !used.has(candidate));
    if (!label) {
      return;
    }
    const next = {
      ...activeQuery,
      id: `metric-query-${label.toLowerCase()}`,
      label,
      result: null,
      error: "",
      loading: false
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
      setActiveQueryId(remaining[0].id);
    }
  };

  return (
    <>
      <PageHeader
        eyebrow="METRICS EXPLORER"
        title="指标"
        description={`${activeTenant?.name ?? "未选择租户"} · ${queries.length} 路查询与公式组合`}
        actions={
          <>
            <SavedSearchBar
              signal="metrics"
              disabled={!activeQuery.sql.trim() && !activeQuery.promql.trim()}
              buildDefinition={() => ({
                queryId: activeQuery.id,
                mode: activeQuery.mode,
                sql: activeQuery.sql,
                promql: activeQuery.promql,
                table: activeQuery.table,
                hours: activeQuery.hours
              })}
              onApply={(definition) => {
                const next = {
                  ...activeQuery,
                  mode: (definition.mode === "promql" ? "promql" : "sql") as QueryMode,
                  sql: String(definition.sql ?? activeQuery.sql),
                  promql: String(definition.promql ?? activeQuery.promql),
                  table: String(definition.table ?? activeQuery.table),
                  hours: Number(definition.hours ?? activeQuery.hours)
                };
                updateQuery(activeQuery.id, () => next);
                void executeQuery(next);
              }}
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
          gridTemplateColumns: { xs: "1fr", lg: "280px minmax(0, 1fr)" },
          gap: 2,
          alignItems: "start"
        }}
      >
        <Paper
          variant="outlined"
          sx={{ overflow: "hidden", position: { lg: "sticky" }, top: 76 }}
        >
          <Box
            sx={{
              p: 1.5,
              borderBottom: "1px solid",
              borderColor: "divider"
            }}
          >
            <TextField
              size="small"
              value={filter}
              onChange={(event) => setFilter(event.target.value)}
              placeholder="筛选指标"
              fullWidth
              InputProps={{
                startAdornment: (
                  <InputAdornment position="start">
                    <Search size={15} />
                  </InputAdornment>
                )
              }}
            />
            <TextField
              select
              size="small"
              value={groupFilter}
              onChange={(event) => setGroupFilter(event.target.value)}
              fullWidth
              sx={{ mt: 1 }}
              inputProps={{ "aria-label": "指标分组" }}
            >
              <MenuItem value="">全部分组</MenuItem>
              {groups.map((groupName) => (
                <MenuItem key={groupName} value={groupName}>
                  {groupName}
                </MenuItem>
              ))}
            </TextField>
          </Box>
          <Stack sx={{ maxHeight: 520, overflowY: "auto", p: 0.75 }}>
            {visibleCatalog.map((metric) => (
              <Box
                key={metric.table}
                component="button"
                onClick={() => void selectTable(metric.table, activeQuery.id)}
                sx={{
                  width: "100%",
                  border: 0,
                  borderRadius: 1,
                  bgcolor:
                    activeQuery.table === metric.table ? "#e3eee9" : "transparent",
                  color:
                    activeQuery.table === metric.table
                      ? "primary.dark"
                      : "text.primary",
                  textAlign: "left",
                  px: 1.25,
                  py: 1,
                  cursor: "pointer",
                  "&:hover": { bgcolor: "#f2eee5" }
                }}
              >
                <Stack direction="row" spacing={0.75} alignItems="center">
                  <Box sx={{ minWidth: 0, flex: 1 }}>
                    <Typography variant="body2" fontWeight={650} noWrap>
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
                  <Chip
                    size="small"
                    variant="outlined"
                    label={`${metric.type} · ${metric.unit}`}
                  />
                </Stack>
              </Box>
            ))}
            {!visibleCatalog.length && !loadingTables && (
              <Typography
                variant="caption"
                color="text.secondary"
                sx={{ p: 1.5 }}
              >
                没有匹配的指标表。
              </Typography>
            )}
          </Stack>
        </Paper>

        <Stack spacing={2} sx={{ minWidth: 0 }}>
          <Paper variant="outlined" sx={{ overflow: "hidden" }}>
            <Stack
              direction="row"
              alignItems="center"
              sx={{
                pl: 1.5,
                pr: 1,
                borderBottom: "1px solid",
                borderColor: "divider"
              }}
            >
              <Tabs
                value={activeQuery.id}
                onChange={(_, value: string) => setActiveQueryId(value)}
                variant="scrollable"
                scrollButtons="auto"
                sx={{ minHeight: 48, flex: 1 }}
              >
                {queries.map((query) => (
                  <Tab
                    key={query.id}
                    value={query.id}
                    label={`${query.label}${query.loading ? " ···" : query.error ? " !" : ""}`}
                  />
                ))}
              </Tabs>
              <Tooltip title="添加查询">
                <span>
                  <IconButton
                    size="small"
                    aria-label="添加指标查询"
                    onClick={addQuery}
                    disabled={queries.length >= labels.length}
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
              direction={{ xs: "column", sm: "row" }}
              justifyContent="space-between"
              spacing={1}
              sx={{
                px: 2,
                py: 1.25,
                borderBottom: "1px solid",
                borderColor: "divider"
              }}
            >
              <Box sx={{ minWidth: 0 }}>
                <Typography variant="h3" noWrap>
                  {activeQuery.mode === "sql"
                    ? activeQuery.table || `${activeQuery.label} · SQL`
                    : `${activeQuery.label} · PromQL`}
                </Typography>
                <Typography variant="caption" color="text.secondary">
                  {activeQuery.mode === "sql"
                    ? `${activeQuery.columns.length} 个字段`
                    : `最近 ${activeQuery.hours} 小时`}
                </Typography>
              </Box>
              <Stack direction="row" spacing={1} alignItems="center">
                <ToggleButtonGroup
                  exclusive
                  size="small"
                  value={activeQuery.mode}
                  onChange={(_, value: QueryMode | null) => {
                    if (value) {
                      updateQuery(activeQuery.id, (current) => ({
                        ...current,
                        mode: value
                      }));
                    }
                  }}
                >
                  <ToggleButton value="sql">SQL</ToggleButton>
                  <ToggleButton value="promql">PromQL</ToggleButton>
                </ToggleButtonGroup>
                {activeQuery.mode === "promql" && (
                  <TextField
                    select
                    size="small"
                    value={activeQuery.hours}
                    onChange={(event) =>
                      updateQuery(activeQuery.id, (current) => ({
                        ...current,
                        hours: Number(event.target.value)
                      }))
                    }
                    sx={{ width: 130 }}
                    inputProps={{ "aria-label": "PromQL 时间范围" }}
                  >
                    <MenuItem value={1}>1 小时</MenuItem>
                    <MenuItem value={6}>6 小时</MenuItem>
                    <MenuItem value={24}>24 小时</MenuItem>
                    <MenuItem value={168}>7 天</MenuItem>
                  </TextField>
                )}
              </Stack>
            </Stack>

            <Box sx={{ p: 1.5 }}>
              {metricMetadata && (
                <Box sx={{ mb: 1.5 }}>
                  <Stack
                    direction={{ xs: "column", sm: "row" }}
                    spacing={1}
                    alignItems={{ xs: "stretch", sm: "center" }}
                  >
                    <Chip
                      size="small"
                      color="primary"
                      variant="outlined"
                      label={`${metricMetadata.metric.type} · ${metricMetadata.metric.unit}`}
                    />
                    <Typography variant="caption" color="text.secondary">
                      标签：{metricMetadata.tagKeys.join(", ") || "无"}
                    </Typography>
                  </Stack>
                  <Stack
                    direction="row"
                    spacing={0.75}
                    flexWrap="wrap"
                    useFlexGap
                    sx={{ mt: 1 }}
                  >
                    {metricMetadata.tagKeys.map((tag) => (
                      <Chip
                        key={tag}
                        size="small"
                        variant={selectedTagKey === tag ? "filled" : "outlined"}
                        label={tag}
                        onClick={() => {
                          setSelectedTagKey(tag);
                          void loadTagValues(tag);
                        }}
                      />
                    ))}
                    {metricMetadata.suggestedQueries.map((suggestion) => (
                      <Chip
                        key={suggestion}
                        size="small"
                        label={suggestion}
                        onClick={() =>
                          updateQuery(activeQuery.id, (current) => ({
                            ...current,
                            mode: suggestion.trimStart().toUpperCase().startsWith("SELECT")
                              ? "sql"
                              : "promql",
                            sql: suggestion.trimStart().toUpperCase().startsWith("SELECT")
                              ? suggestion
                              : current.sql,
                            promql: suggestion.trimStart().toUpperCase().startsWith("SELECT")
                              ? current.promql
                              : suggestion
                          }))
                        }
                      />
                    ))}
                  </Stack>
                  {selectedTagKey && tagValues.length > 0 && (
                    <Stack
                      direction="row"
                      spacing={0.75}
                      flexWrap="wrap"
                      useFlexGap
                      sx={{ mt: 1 }}
                    >
                      {tagValues.slice(0, 20).map((item) => (
                        <Chip
                          key={item.value}
                          size="small"
                          label={`${item.value} · ${item.count}`}
                          onClick={() =>
                            updateQuery(activeQuery.id, (current) => ({
                              ...current,
                              mode: "sql",
                              sql: `${current.sql.trimEnd()}\nAND ${selectedTagKey} = '${item.value.replaceAll("'", "''")}'`
                            }))
                          }
                        />
                      ))}
                    </Stack>
                  )}
                </Box>
              )}
              {activeQuery.mode === "sql" ? (
                <TextField
                  value={activeQuery.sql}
                  onChange={(event) => {
                    const value = event.target.value;
                    updateQuery(activeQuery.id, (current) => ({
                      ...current,
                      sql: value
                    }));
                  }}
                  onKeyDown={onEditorKeyDown}
                  multiline
                  minRows={5}
                  maxRows={14}
                  fullWidth
                  spellCheck={false}
                  inputProps={{
                    "aria-label": "指标 SQL",
                    style: {
                      fontFamily:
                        '"Cascadia Code", "SFMono-Regular", Consolas, monospace',
                      fontSize: 12.5,
                      lineHeight: 1.6
                    }
                  }}
                />
              ) : (
                <TextField
                  value={activeQuery.promql}
                  onChange={(event) => {
                    const value = event.target.value;
                    updateQuery(activeQuery.id, (current) => ({
                      ...current,
                      promql: value
                    }));
                  }}
                  onKeyDown={onEditorKeyDown}
                  multiline
                  minRows={5}
                  maxRows={14}
                  fullWidth
                  spellCheck={false}
                  inputProps={{
                    "aria-label": "PromQL 查询",
                    style: {
                      fontFamily:
                        '"Cascadia Code", "SFMono-Regular", Consolas, monospace',
                      fontSize: 12.5,
                      lineHeight: 1.6
                    }
                  }}
                />
              )}
              <Stack
                direction="row"
                gap={0.75}
                flexWrap="wrap"
                useFlexGap
                sx={{ mt: 1 }}
              >
                {activeQuery.mode === "sql" &&
                  activeQuery.columns.slice(0, 8).map((column) => (
                    <Chip
                      key={column}
                      size="small"
                      variant="outlined"
                      label={column}
                    />
                  ))}
                {activeQuery.mode === "sql" &&
                  activeQuery.columns.length > 8 && (
                    <Chip
                      size="small"
                      label={`+${activeQuery.columns.length - 8}`}
                    />
                  )}
              </Stack>
              {activeQuery.error && (
                <Alert severity="error" sx={{ mt: 1.5 }}>
                  {activeQuery.error}
                </Alert>
              )}
            </Box>

            <Box
              sx={{
                px: 1.5,
                py: 1.25,
                borderTop: "1px solid",
                borderColor: "divider"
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
                  formulaEvaluation.error ??
                  "支持 A-D、数字、括号与 + - * /，按时间点对齐计算。"
                }
                inputProps={{ "aria-label": "指标公式" }}
              />
            </Box>
          </Paper>

          <Paper variant="outlined" sx={{ overflow: "hidden" }}>
            <Stack
              direction="row"
              alignItems="center"
              justifyContent="space-between"
              sx={{ borderBottom: "1px solid", borderColor: "divider" }}
            >
              <Tabs
                value={view}
                onChange={(_, value: number) => setView(value)}
              >
                <Tab
                  icon={<ChartNoAxesCombined size={16} />}
                  iconPosition="start"
                  label="趋势"
                />
                <Tab
                  icon={<Table2 size={16} />}
                  iconPosition="start"
                  label={`数据 · ${activeQuery.label}`}
                />
              </Tabs>
              <Typography
                variant="caption"
                color="text.secondary"
                sx={{ pr: 2 }}
              >
                {totalRows} 行 · {queries.length} 路查询
              </Typography>
            </Stack>

            {view === 0 ? (
              <MultiSeriesChart
                title={formula.trim() ? `公式 · ${formula.trim()}` : "组合查询"}
                series={chartSeries}
              />
            ) : activeQuery.result ? (
              <MetricTable result={activeQuery.result} />
            ) : (
              <Box sx={{ p: 2 }}>
                <EmptyState title={`查询 ${activeQuery.label} 暂无结果`} />
              </Box>
            )}
          </Paper>
        </Stack>
      </Box>
    </>
  );
}

function createQuery(label: (typeof labels)[number]): MetricQuery {
  return {
    id: `metric-query-${label.toLowerCase()}`,
    label,
    mode: "sql",
    sql: "",
    promql: defaultPromql,
    table: "",
    columns: [],
    hours: 1,
    result: null,
    error: "",
    loading: false
  };
}

export function pickDefaultMetricTable(tables: string[]) {
  return (
    tables.find((table) => table === "traces_span_metrics_calls_total") ??
    tables.find((table) => !table.toLowerCase().startsWith("demo_")) ??
    tables[0]
  );
}

function MetricTable({ result }: { result: TelemetryQueryResult }) {
  const columns = result.columns.length
    ? result.columns
    : Object.keys(result.rows[0] ?? {});
  if (!result.rows.length) {
    return (
      <Box sx={{ p: 2 }}>
        <EmptyState title="查询没有返回数据" />
      </Box>
    );
  }

  return (
    <TableContainer sx={{ maxHeight: 520 }}>
      <Table
        stickyHeader
        size="small"
        sx={{ minWidth: Math.max(760, columns.length * 150) }}
      >
        <TableHead>
          <TableRow>
            {columns.map((column) => (
              <TableCell key={column}>{column}</TableCell>
            ))}
          </TableRow>
        </TableHead>
        <TableBody>
          {result.rows.map((row, index) => (
            <TableRow key={index} hover>
              {columns.map((column) => (
                <TableCell
                  key={column}
                  sx={{
                    maxWidth: 320,
                    overflow: "hidden",
                    textOverflow: "ellipsis",
                    whiteSpace: "nowrap",
                    fontSize: 12.5
                  }}
                >
                  {formatMetricCell(row[column])}
                </TableCell>
              ))}
            </TableRow>
          ))}
        </TableBody>
      </Table>
    </TableContainer>
  );
}

function formatMetricCell(value: unknown) {
  if (value === null || value === undefined || value === "") {
    return "—";
  }
  return typeof value === "object" ? JSON.stringify(value) : String(value);
}
