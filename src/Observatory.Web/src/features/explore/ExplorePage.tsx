import {
  useCallback,
  useEffect,
  useMemo,
  useRef,
  useState,
  type MouseEvent as ReactMouseEvent,
} from "react";
import {
  Box,
  Button,
  Chip,
  CircularProgress,
  IconButton,
  MenuItem,
  Paper,
  Select,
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
  Tooltip,
  Typography,
} from "@mui/material";
import {
  AlertCircle,
  ArrowDown,
  ArrowUp,
  ArrowUpDown,
  Braces,
  CheckCircle2,
  Clock3,
  Copy,
  Download,
  History,
  Play,
  Search,
  Trash2,
} from "lucide-react";
import { useAuth } from "../../shared/auth/AuthProvider";
import { JsonInline } from "../../shared/components/JsonView";
import { isJsonLike } from "../../shared/jsonHighlight";
import { PageHeader } from "../../shared/components/PageHeader";
import { EmptyState, ErrorState } from "../../shared/components/PageState";
import type { TelemetryQueryResult, TelemetryRow } from "../../shared/types";
import { QueryResultDrawer } from "./QueryResultDrawer";
import { SqlEditor } from "./SqlEditor";
import {
  cellText,
  clampColumnWidth,
  DEFAULT_COLUMN_WIDTH,
  filterResultRows,
  readColumnWidths,
  sortResultRows,
  toggleResultSort,
  writeColumnWidths,
  type ResultSort,
} from "./queryResultTable";

const queryPresets = [
  {
    label: "日志",
    sql: `SELECT timestamp AS ts, service_name, severity_text AS severity,
       body AS message, trace_id, span_id
FROM opentelemetry_logs
WHERE timestamp >= now() - INTERVAL '1 hour'
ORDER BY timestamp DESC
LIMIT 100`,
  },
  {
    label: "链路",
    sql: `SELECT timestamp, trace_id, span_id, parent_span_id, span_name,
       service_name, span_kind, duration_nano, span_status_code
FROM opentelemetry_traces
WHERE timestamp >= now() - INTERVAL '1 hour'
ORDER BY timestamp DESC
LIMIT 100`,
  },
  {
    label: "指标",
    sql: `SELECT greptime_timestamp, service_name, span_name, span_kind,
       status_code, greptime_value AS call_count
FROM traces_span_metrics_calls_total
WHERE greptime_timestamp >= now() - INTERVAL '1 hour'
ORDER BY greptime_timestamp DESC
LIMIT 100`,
  },
  {
    label: "表",
    sql: "SHOW TABLES",
  },
] as const;

type QueryHistory = {
  id: string;
  sql: string;
  rowLimit: number;
  rowCount: number;
  truncated: boolean;
  durationMs: number;
  outcome: "succeeded" | "failed" | "rejected";
  error: string | null;
  executedAt: string;
};

type SqlValidation = {
  status: "idle" | "checking" | "valid" | "invalid" | "error";
  reason: string;
  isSelect: boolean;
};

type StreamCatalogEntry = {
  name: string;
  fields: Array<{ name: string }>;
};

export function ExplorePage() {
  const { activeTenant, request } = useAuth();
  const [preset, setPreset] = useState(0);
  const [sql, setSql] = useState<string>(queryPresets[0].sql);
  const [limit, setLimit] = useState(200);
  const [result, setResult] = useState<TelemetryQueryResult | null>(null);
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState("");
  const [history, setHistory] = useState<QueryHistory[]>([]);
  const [historyLoading, setHistoryLoading] = useState(false);
  const [schema, setSchema] = useState<Record<string, string[]>>({});
  const [validation, setValidation] = useState<SqlValidation>({
    status: "idle",
    reason: "",
    isSelect: false,
  });
  const [sort, setSort] = useState<ResultSort | null>(null);
  const [rowFilter, setRowFilter] = useState("");
  const [selectedRow, setSelectedRow] = useState<TelemetryRow | null>(null);
  const [snack, setSnack] = useState("");
  const [elapsedMs, setElapsedMs] = useState<number | null>(null);
  const [columnWidths, setColumnWidths] = useState<Record<string, number>>(readColumnWidths);
  const columnWidthsRef = useRef(columnWidths);

  useEffect(() => {
    columnWidthsRef.current = columnWidths;
  }, [columnWidths]);

  const loadHistory = useCallback(async () => {
    if (!activeTenant) {
      setHistory([]);
      return;
    }
    setHistoryLoading(true);
    try {
      setHistory(
        await request<QueryHistory[]>(
          `/api/v1/query/history?tenantId=${encodeURIComponent(activeTenant.id)}&limit=50`,
        ),
      );
    } catch {
      // The main query error state remains focused on query execution.
    } finally {
      setHistoryLoading(false);
    }
  }, [activeTenant, request]);

  useEffect(() => {
    void loadHistory();
  }, [loadHistory]);

  useEffect(() => {
    let cancelled = false;
    if (!activeTenant) {
      setSchema({});
      return;
    }
    void (async () => {
      try {
        const streams = await request<StreamCatalogEntry[]>(
          `/api/v1/streams?tenantId=${encodeURIComponent(activeTenant.id)}`,
        );
        if (cancelled) {
          return;
        }
        setSchema(
          Object.fromEntries(
            streams.map((stream) => [stream.name, stream.fields.map((field) => field.name)]),
          ),
        );
      } catch {
        if (!cancelled) {
          setSchema({});
        }
      }
    })();
    return () => {
      cancelled = true;
    };
  }, [activeTenant, request]);

  useEffect(() => {
    if (!activeTenant || !sql.trim()) {
      setValidation({ status: "idle", reason: "", isSelect: false });
      return;
    }
    const controller = new AbortController();
    const timer = window.setTimeout(async () => {
      setValidation((current) => ({ ...current, status: "checking" }));
      try {
        const body = await request<{ allowed: boolean; reason: string; isSelect: boolean }>(
          "/api/v1/query/validate",
          {
            method: "POST",
            body: JSON.stringify({ tenantId: activeTenant.id, sql }),
            signal: controller.signal,
          },
        );
        setValidation(
          body.allowed
            ? { status: "valid", reason: "", isSelect: body.isSelect }
            : { status: "invalid", reason: body.reason, isSelect: body.isSelect },
        );
      } catch (exception) {
        if (controller.signal.aborted) {
          return;
        }
        setValidation({
          status: "error",
          reason: exception instanceof Error ? exception.message : "SQL 校验请求失败。",
          isSelect: false,
        });
      }
    }, 450);
    return () => {
      controller.abort();
      window.clearTimeout(timer);
    };
  }, [activeTenant, request, sql]);

  const execute = async () => {
    if (!activeTenant || !sql.trim()) {
      return;
    }
    setLoading(true);
    setError("");
    setSort(null);
    setRowFilter("");
    setSelectedRow(null);
    const started = performance.now();
    try {
      setResult(
        await request<TelemetryQueryResult>("/api/v1/query/sql", {
          method: "POST",
          body: JSON.stringify({
            tenantId: activeTenant.id,
            sql,
            limit,
          }),
        }),
      );
    } catch (exception) {
      setResult(null);
      setError(exception instanceof Error ? exception.message : "SQL 查询失败。");
    } finally {
      setElapsedMs(performance.now() - started);
      setLoading(false);
      await loadHistory();
    }
  };

  const clearHistory = async () => {
    if (!activeTenant || !history.length) {
      return;
    }
    try {
      await request<unknown>(
        `/api/v1/query/history?tenantId=${encodeURIComponent(activeTenant.id)}`,
        { method: "DELETE" },
      );
      setHistory([]);
    } catch (exception) {
      setError(exception instanceof Error ? exception.message : "查询历史清理失败。");
    }
  };

  const copyText = useCallback(async (text: string, message: string) => {
    try {
      await navigator.clipboard.writeText(text);
      setSnack(message);
    } catch {
      setSnack("复制失败，请检查浏览器剪贴板权限。");
    }
  }, []);

  const columns = useMemo(() => {
    if (result?.columns.length) {
      return result.columns;
    }
    return Object.keys(result?.rows[0] ?? {});
  }, [result]);

  const filteredRows = useMemo(
    () => filterResultRows(result?.rows ?? [], rowFilter),
    [result, rowFilter],
  );
  const sortedRows = useMemo(() => sortResultRows(filteredRows, sort), [filteredRows, sort]);

  const tableWidth = useMemo(
    () =>
      Math.max(
        720,
        columns.reduce(
          (total, column) => total + (columnWidths[column] ?? DEFAULT_COLUMN_WIDTH),
          0,
        ),
      ),
    [columnWidths, columns],
  );

  const selectPreset = (index: number) => {
    setPreset(index);
    setSql(queryPresets[index].sql);
  };

  const selectHistory = (entry: QueryHistory) => {
    setSql(entry.sql);
    setLimit(entry.rowLimit);
  };

  const startResize = (event: ReactMouseEvent, column: string) => {
    event.preventDefault();
    event.stopPropagation();
    const startX = event.clientX;
    const startWidth = columnWidthsRef.current[column] ?? DEFAULT_COLUMN_WIDTH;
    const onMove = (moveEvent: MouseEvent) => {
      const next = {
        ...columnWidthsRef.current,
        [column]: clampColumnWidth(startWidth + moveEvent.clientX - startX),
      };
      columnWidthsRef.current = next;
      setColumnWidths(next);
    };
    const onUp = () => {
      window.removeEventListener("mousemove", onMove);
      window.removeEventListener("mouseup", onUp);
      writeColumnWidths(columnWidthsRef.current);
    };
    window.addEventListener("mousemove", onMove);
    window.addEventListener("mouseup", onUp);
  };

  const resetColumnWidth = (column: string) => {
    const next = { ...columnWidthsRef.current };
    delete next[column];
    columnWidthsRef.current = next;
    setColumnWidths(next);
    writeColumnWidths(next);
  };

  const validationChip =
    validation.status === "valid"
      ? { color: "success" as const, label: "校验通过" }
      : validation.status === "invalid"
        ? { color: "error" as const, label: "校验未通过" }
        : validation.status === "error"
          ? { color: "warning" as const, label: "校验不可用" }
          : {
              color: "default" as const,
              label: validation.status === "checking" ? "校验中" : "AST 校验",
            };

  return (
    <>
      <PageHeader
        eyebrow="DATA EXPLORER"
        title="查询"
        description={`${activeTenant?.name ?? "未选择租户"} · 当前租户只读 SQL`}
      />

      {error && <ErrorState message={error} onRetry={() => void execute()} />}

      <Box
        sx={{
          display: "grid",
          gridTemplateColumns: { xs: "1fr", lg: "minmax(0, 1fr) 310px" },
          gap: 2,
          alignItems: "start",
        }}
      >
        <Stack spacing={2} sx={{ minWidth: 0 }}>
          <Paper variant="outlined" sx={{ overflow: "visible" }}>
            <Tabs
              value={preset}
              onChange={(_, value: number) => selectPreset(value)}
              variant="scrollable"
              scrollButtons="auto"
              sx={{ px: 1.25, borderBottom: "1px solid", borderColor: "divider" }}
            >
              {queryPresets.map((item) => (
                <Tab key={item.label} label={item.label} sx={{ minHeight: 46 }} />
              ))}
            </Tabs>
            <Box sx={{ p: 1.5 }}>
              <Box
                sx={{
                  border: "1px solid",
                  borderColor: "divider",
                  borderRadius: 1,
                  overflow: "hidden",
                }}
              >
                <SqlEditor
                  value={sql}
                  schema={schema}
                  onChange={setSql}
                  onExecute={() => void execute()}
                />
              </Box>
              <Stack
                direction="row"
                spacing={0.75}
                sx={{ alignItems: "center", mt: 0.85, minHeight: 22 }}
              >
                {validation.status === "checking" && <CircularProgress size={12} thickness={6} />}
                {validation.status === "valid" && <CheckCircle2 size={14} color="#2f7565" />}
                {(validation.status === "invalid" || validation.status === "error") && (
                  <AlertCircle size={14} color="#b3402f" />
                )}
                <Typography
                  variant="caption"
                  color={
                    validation.status === "invalid" || validation.status === "error"
                      ? "error.main"
                      : "text.secondary"
                  }
                  sx={{ minWidth: 0, overflowWrap: "anywhere" }}
                >
                  {validation.status === "idle"
                    ? "编辑后自动校验语法与安全规则，无需先执行"
                    : validation.status === "checking"
                      ? "正在校验 SQL…"
                      : validation.status === "valid"
                        ? validation.isSelect
                          ? "校验通过：只读查询且包含时间范围条件"
                          : "校验通过：只读语句"
                        : validation.reason || "SQL 校验未通过。"}
                </Typography>
              </Stack>
              <Stack
                direction="row"
                spacing={1}
                sx={{
                  alignItems: "center",
                  flexWrap: "wrap",
                  mt: 1.25,
                }}
              >
                <Select
                  size="small"
                  value={limit}
                  onChange={(event) => setLimit(Number(event.target.value))}
                  inputProps={{ "aria-label": "结果行数上限" }}
                  sx={{ minWidth: 140 }}
                >
                  <MenuItem value={100}>100 行</MenuItem>
                  <MenuItem value={200}>200 行</MenuItem>
                  <MenuItem value={500}>500 行</MenuItem>
                  <MenuItem value={1000}>1000 行</MenuItem>
                </Select>
                <Box sx={{ flex: 1 }} />
                <Stack direction="row" spacing={1} sx={{ alignItems: "center" }}>
                  <Tooltip title="清空查询">
                    <IconButton
                      aria-label="清空查询"
                      onClick={() => {
                        setSql("");
                        setResult(null);
                        setError("");
                        setSelectedRow(null);
                        setSort(null);
                        setRowFilter("");
                      }}
                    >
                      <Trash2 size={17} />
                    </IconButton>
                  </Tooltip>
                  <Tooltip title={validation.reason || "编辑 SQL 后自动执行服务端 AST 校验"}>
                    <Chip
                      size="small"
                      variant="outlined"
                      color={validationChip.color}
                      label={validationChip.label}
                    />
                  </Tooltip>
                  <Button
                    variant="contained"
                    startIcon={<Play size={17} />}
                    disabled={loading || !activeTenant}
                    onClick={() => void execute()}
                  >
                    {loading ? "执行中" : "执行查询"}
                  </Button>
                </Stack>
              </Stack>
            </Box>
          </Paper>

          <Paper variant="outlined" sx={{ overflow: "hidden" }}>
            <Stack
              direction={{ xs: "column", md: "row" }}
              spacing={1}
              sx={{
                alignItems: { xs: "stretch", md: "center" },
                justifyContent: "space-between",
                px: 2,
                py: 1,
                minHeight: 50,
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
                <Typography variant="h3">结果</Typography>
                <Typography variant="caption" color="text.secondary">
                  {sortedRows.length} 行{rowFilter ? ` / 共 ${result?.rows.length ?? 0} 行` : ""}
                </Typography>
                {result && elapsedMs !== null && (
                  <Typography variant="caption" color="text.secondary">
                    · {Math.round(elapsedMs)} ms
                  </Typography>
                )}
              </Stack>
              <Stack direction="row" spacing={0.75} sx={{ alignItems: "center" }}>
                {result?.truncated && <Chip size="small" color="warning" label="已截断" />}
                <TextField
                  size="small"
                  value={rowFilter}
                  onChange={(event) => setRowFilter(event.target.value)}
                  disabled={!result?.rows.length}
                  placeholder="过滤结果"
                  slotProps={{
                    htmlInput: {
                      "aria-label": "过滤结果",
                      style: { fontSize: 13 },
                    },
                    input: {
                      startAdornment: <Search size={14} style={{ marginRight: 4, opacity: 0.6 }} />,
                    },
                  }}
                  sx={{ width: { xs: "100%", md: 190 } }}
                />
                <Tooltip title="导出 CSV">
                  <span>
                    <IconButton
                      aria-label="导出 CSV"
                      disabled={!sortedRows.length}
                      onClick={() => exportCsv(columns, sortedRows)}
                    >
                      <Download size={17} />
                    </IconButton>
                  </span>
                </Tooltip>
                <Tooltip title="导出 JSON">
                  <span>
                    <IconButton
                      aria-label="导出 JSON"
                      disabled={!sortedRows.length}
                      onClick={() => exportJson(sortedRows)}
                    >
                      <Braces size={17} />
                    </IconButton>
                  </span>
                </Tooltip>
              </Stack>
            </Stack>

            {!result ? (
              <Box sx={{ p: 2 }}>
                <EmptyState title="尚未执行查询" />
              </Box>
            ) : result.rows.length === 0 ? (
              <Box sx={{ p: 2 }}>
                <EmptyState title="查询没有返回数据" />
              </Box>
            ) : sortedRows.length === 0 ? (
              <Box sx={{ p: 2 }}>
                <EmptyState
                  title="没有匹配过滤条件的结果"
                  description="修改过滤关键字或清空过滤框。"
                />
              </Box>
            ) : (
              <TableContainer
                sx={{ maxHeight: "calc(100vh - 460px)", minHeight: 180, overflow: "auto" }}
              >
                <Table
                  stickyHeader
                  size="small"
                  sx={{ tableLayout: "fixed", width: tableWidth, minWidth: "100%" }}
                >
                  <TableHead>
                    <TableRow>
                      {columns.map((column) => {
                        const width = columnWidths[column] ?? DEFAULT_COLUMN_WIDTH;
                        const direction = sort?.column === column ? sort.direction : null;
                        return (
                          <TableCell
                            key={column}
                            sx={{
                              p: 0,
                              width,
                              minWidth: width,
                              maxWidth: width,
                              userSelect: "none",
                            }}
                          >
                            <Box sx={{ position: "relative" }}>
                              <Box
                                component="button"
                                type="button"
                                onClick={() =>
                                  setSort((current) => toggleResultSort(current, column))
                                }
                                title={`按 ${column} 排序`}
                                sx={{
                                  display: "flex",
                                  alignItems: "center",
                                  gap: 0.5,
                                  width: "100%",
                                  px: 1.5,
                                  py: 1.35,
                                  border: 0,
                                  bgcolor: "transparent",
                                  color: "inherit",
                                  font: "inherit",
                                  textAlign: "left",
                                  cursor: "pointer",
                                  "&:hover": { color: "primary.main" },
                                }}
                              >
                                <Box
                                  component="span"
                                  sx={{
                                    flex: 1,
                                    minWidth: 0,
                                    overflow: "hidden",
                                    textOverflow: "ellipsis",
                                    whiteSpace: "nowrap",
                                  }}
                                >
                                  {column}
                                </Box>
                                <Box
                                  component="span"
                                  sx={{
                                    display: "flex",
                                    color: direction ? "primary.main" : "text.disabled",
                                  }}
                                >
                                  {direction === "asc" ? (
                                    <ArrowUp size={13} />
                                  ) : direction === "desc" ? (
                                    <ArrowDown size={13} />
                                  ) : (
                                    <ArrowUpDown size={13} />
                                  )}
                                </Box>
                              </Box>
                              <Box
                                role="separator"
                                aria-orientation="vertical"
                                onMouseDown={(event) => startResize(event, column)}
                                onDoubleClick={() => resetColumnWidth(column)}
                                sx={{
                                  position: "absolute",
                                  top: 0,
                                  bottom: 0,
                                  right: 0,
                                  width: 6,
                                  cursor: "col-resize",
                                  "&:hover": { bgcolor: "primary.main", opacity: 0.35 },
                                }}
                              />
                            </Box>
                          </TableCell>
                        );
                      })}
                    </TableRow>
                  </TableHead>
                  <TableBody>
                    {sortedRows.map((row, index) => (
                      <TableRow
                        key={index}
                        hover
                        onClick={() => setSelectedRow(row)}
                        sx={{
                          cursor: "pointer",
                          ".cell-copy": { opacity: 0, transition: "opacity .15s ease" },
                          "&:hover .cell-copy": { opacity: 1 },
                        }}
                      >
                        {columns.map((column) => {
                          const width = columnWidths[column] ?? DEFAULT_COLUMN_WIDTH;
                          return (
                            <TableCell
                              key={column}
                              sx={{
                                width,
                                minWidth: width,
                                maxWidth: width,
                                pr: 3,
                                position: "relative",
                                whiteSpace: "nowrap",
                                overflow: "hidden",
                                textOverflow: "ellipsis",
                                fontFamily:
                                  typeof row[column] === "object"
                                    ? '"Cascadia Code", "SFMono-Regular", Consolas, monospace'
                                    : undefined,
                                fontSize: 12.5,
                              }}
                            >
                              {isJsonLike(row[column]) ? (
                                <JsonInline value={row[column]} />
                              ) : (
                                formatCell(row[column])
                              )}
                              <Tooltip title="复制单元格">
                                <IconButton
                                  className="cell-copy"
                                  size="small"
                                  aria-label={`复制 ${column} 单元格`}
                                  onClick={(event) => {
                                    event.stopPropagation();
                                    void copyText(cellText(row[column]), `已复制 ${column}`);
                                  }}
                                  sx={{
                                    position: "absolute",
                                    right: 2,
                                    top: "50%",
                                    transform: "translateY(-50%)",
                                    bgcolor: "background.paper",
                                  }}
                                >
                                  <Copy size={12} />
                                </IconButton>
                              </Tooltip>
                            </TableCell>
                          );
                        })}
                      </TableRow>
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
        </Stack>

        <Paper variant="outlined" sx={{ overflow: "hidden", position: { lg: "sticky" }, top: 76 }}>
          <Stack
            direction="row"
            spacing={1}
            sx={{
              alignItems: "center",
              px: 1.5,
              minHeight: 50,
              borderBottom: "1px solid",
              borderColor: "divider",
            }}
          >
            <History size={17} color="#2f7565" />
            <Typography variant="h3" sx={{ flex: 1 }}>
              执行历史
            </Typography>
            <Typography variant="caption" color="text.secondary">
              {history.length}
            </Typography>
            <Tooltip title="清空个人查询历史">
              <span>
                <IconButton
                  size="small"
                  aria-label="清空查询历史"
                  disabled={!history.length}
                  onClick={() => void clearHistory()}
                >
                  <Trash2 size={16} />
                </IconButton>
              </span>
            </Tooltip>
          </Stack>
          {historyLoading && !history.length ? (
            <Typography variant="caption" color="text.secondary" sx={{ display: "block", p: 1.5 }}>
              正在加载历史
            </Typography>
          ) : !history.length ? (
            <Box sx={{ p: 1.5 }}>
              <EmptyState title="还没有执行记录" />
            </Box>
          ) : (
            <Stack
              spacing={0.75}
              sx={{ p: 1, maxHeight: "calc(100vh - 190px)", overflowY: "auto" }}
            >
              {history.map((entry) => (
                <Box
                  key={entry.id}
                  component="button"
                  onClick={() => selectHistory(entry)}
                  sx={{
                    width: "100%",
                    textAlign: "left",
                    border: "1px solid",
                    borderColor: "divider",
                    borderRadius: 1,
                    bgcolor: "background.paper",
                    p: 1.25,
                    cursor: "pointer",
                    "&:hover": { bgcolor: "#f7f4ec" },
                  }}
                >
                  <Stack
                    direction="row"
                    spacing={0.75}
                    sx={{
                      alignItems: "center",
                    }}
                  >
                    <Chip
                      size="small"
                      variant="outlined"
                      color={
                        entry.outcome === "succeeded"
                          ? "success"
                          : entry.outcome === "rejected"
                            ? "warning"
                            : "error"
                      }
                      label={entry.outcome.toUpperCase()}
                    />
                    <Typography variant="caption" color="text.secondary" sx={{ flex: 1 }}>
                      {formatHistoryTime(entry.executedAt)}
                    </Typography>
                    <Clock3 size={13} color="#7e8d86" />
                    <Typography variant="caption" color="text.secondary">
                      {Math.round(entry.durationMs)} ms
                    </Typography>
                  </Stack>
                  <Typography
                    variant="caption"
                    color="text.secondary"
                    sx={{
                      display: "block",
                      mt: 0.65,
                    }}
                  >
                    {entry.rowCount} 行{entry.truncated ? " · 已截断" : ""}
                  </Typography>
                  <Typography
                    variant="caption"
                    sx={{
                      display: "block",
                      mt: 0.6,
                      fontFamily: '"Cascadia Code", "SFMono-Regular", Consolas, monospace',
                      whiteSpace: "nowrap",
                      overflow: "hidden",
                      textOverflow: "ellipsis",
                    }}
                  >
                    {entry.sql.replace(/\s+/g, " ")}
                  </Typography>
                  {entry.error && (
                    <Typography
                      variant="caption"
                      color="error"
                      sx={{
                        display: "block",
                        mt: 0.5,
                        whiteSpace: "normal",
                      }}
                    >
                      {entry.error}
                    </Typography>
                  )}
                </Box>
              ))}
            </Stack>
          )}
        </Paper>
      </Box>

      <QueryResultDrawer
        row={selectedRow}
        columns={columns}
        onClose={() => setSelectedRow(null)}
        onCopy={(text, message) => void copyText(text, message)}
      />

      <Snackbar
        open={Boolean(snack)}
        autoHideDuration={1800}
        onClose={() => setSnack("")}
        message={snack}
        anchorOrigin={{ vertical: "bottom", horizontal: "center" }}
      />
    </>
  );
}

function formatCell(value: unknown) {
  if (value === null || value === undefined || value === "") {
    return "—";
  }
  if (typeof value === "object") {
    return JSON.stringify(value);
  }
  return String(value);
}

function formatHistoryTime(value: string) {
  const date = new Date(value);
  return Number.isNaN(date.getTime())
    ? value
    : date.toLocaleString("zh-CN", {
        month: "2-digit",
        day: "2-digit",
        hour: "2-digit",
        minute: "2-digit",
        second: "2-digit",
      });
}

function exportCsv(columns: string[], rows: TelemetryRow[]) {
  const escape = (value: unknown) => {
    const text = value === null || value === undefined ? "" : String(value);
    return `"${text.replaceAll('"', '""')}"`;
  };
  const lines = [
    columns.map(escape).join(","),
    ...rows.map((row) => columns.map((column) => escape(row[column])).join(",")),
  ];
  downloadBlob(
    new Blob([lines.join("\n")], { type: "text/csv;charset=utf-8" }),
    `observatory-query-${new Date().toISOString().slice(0, 19)}.csv`,
  );
}

function exportJson(rows: TelemetryRow[]) {
  downloadBlob(
    new Blob([JSON.stringify(rows, null, 2)], { type: "application/json;charset=utf-8" }),
    `observatory-query-${new Date().toISOString().slice(0, 19)}.json`,
  );
}

function downloadBlob(blob: Blob, filename: string) {
  const url = URL.createObjectURL(blob);
  const anchor = document.createElement("a");
  anchor.href = url;
  anchor.download = filename;
  anchor.click();
  URL.revokeObjectURL(url);
}
