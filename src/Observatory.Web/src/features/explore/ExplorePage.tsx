import { useCallback, useEffect, useMemo, useState, type KeyboardEvent } from "react";
import {
  Box,
  Button,
  Chip,
  IconButton,
  MenuItem,
  Paper,
  Select,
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
import { Clock3, Download, History, Play, Trash2 } from "lucide-react";
import { useAuth } from "../../shared/auth/AuthProvider";
import { JsonInline } from "../../shared/components/JsonView";
import { isJsonLike } from "../../shared/jsonHighlight";
import { PageHeader } from "../../shared/components/PageHeader";
import { EmptyState, ErrorState } from "../../shared/components/PageState";
import type { TelemetryQueryResult, TelemetryRow } from "../../shared/types";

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

  const execute = async () => {
    if (!activeTenant || !sql.trim()) {
      return;
    }
    setLoading(true);
    setError("");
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

  const onEditorKeyDown = (event: KeyboardEvent<HTMLDivElement>) => {
    if ((event.ctrlKey || event.metaKey) && event.key === "Enter") {
      event.preventDefault();
      void execute();
    }
  };

  const columns = useMemo(() => {
    if (result?.columns.length) {
      return result.columns;
    }
    return Object.keys(result?.rows[0] ?? {});
  }, [result]);

  const selectPreset = (index: number) => {
    setPreset(index);
    setSql(queryPresets[index].sql);
  };

  return (
    <>
      <PageHeader
        eyebrow="DATA EXPLORER"
        title="查询"
        description={`${activeTenant?.name ?? "未选择租户"} · 当前租户只读 SQL`}
        actions={
          <>
            <Chip size="small" variant="outlined" color="success" label="AST 校验" />
            <Button
              variant="contained"
              startIcon={<Play size={17} />}
              disabled={loading || !activeTenant}
              onClick={() => void execute()}
            >
              {loading ? "执行中" : "执行"}
            </Button>
          </>
        }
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
          <Paper variant="outlined" sx={{ overflow: "hidden" }}>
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
              <TextField
                value={sql}
                onChange={(event) => setSql(event.target.value)}
                onKeyDown={onEditorKeyDown}
                multiline
                minRows={8}
                maxRows={22}
                fullWidth
                spellCheck={false}
                slotProps={{
                  htmlInput: {
                    "aria-label": "SQL 查询",
                    style: {
                      fontFamily: '"Cascadia Code", "SFMono-Regular", Consolas, monospace',
                      fontSize: 13,
                      lineHeight: 1.65,
                    },
                  },
                }}
              />
              <Stack
                direction={{ xs: "column", sm: "row" }}
                spacing={1}
                sx={{
                  alignItems: { xs: "stretch", sm: "center" },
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
                <Tooltip title="清空查询">
                  <IconButton
                    aria-label="清空查询"
                    onClick={() => {
                      setSql("");
                      setResult(null);
                      setError("");
                    }}
                  >
                    <Trash2 size={17} />
                  </IconButton>
                </Tooltip>
              </Stack>
            </Box>
          </Paper>

          <Paper variant="outlined" sx={{ overflow: "hidden" }}>
            <Stack
              direction="row"
              sx={{
                alignItems: "center",
                justifyContent: "space-between",
                px: 2,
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
                  {result?.rows.length ?? 0} 行
                </Typography>
              </Stack>
              <Stack
                direction="row"
                spacing={1}
                sx={{
                  alignItems: "center",
                }}
              >
                {result?.truncated && <Chip size="small" color="warning" label="已截断" />}
                <Tooltip title="导出 CSV">
                  <span>
                    <IconButton
                      aria-label="导出 CSV"
                      disabled={!result?.rows.length}
                      onClick={() => result && exportCsv(columns, result.rows)}
                    >
                      <Download size={17} />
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
            ) : (
              <TableContainer sx={{ maxHeight: "calc(100vh - 460px)", minHeight: 180 }}>
                <Table
                  stickyHeader
                  size="small"
                  sx={{ minWidth: Math.max(720, columns.length * 160) }}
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
                              maxWidth: 360,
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
                          </TableCell>
                        ))}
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
                  onClick={() => {
                    setSql(entry.sql);
                    setLimit(entry.rowLimit);
                  }}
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
  const blob = new Blob([lines.join("\n")], { type: "text/csv;charset=utf-8" });
  const url = URL.createObjectURL(blob);
  const anchor = document.createElement("a");
  anchor.href = url;
  anchor.download = `observatory-query-${new Date().toISOString().slice(0, 19)}.csv`;
  anchor.click();
  URL.revokeObjectURL(url);
}
