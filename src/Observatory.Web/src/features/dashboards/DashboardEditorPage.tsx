import {
  useCallback,
  useEffect,
  useRef,
  useState,
  type PointerEvent as ReactPointerEvent,
} from "react";
import {
  Alert,
  Box,
  Button,
  Chip,
  Dialog,
  DialogActions,
  DialogContent,
  DialogTitle,
  IconButton,
  MenuItem,
  Paper,
  Select,
  Stack,
  Tab,
  Table,
  TableBody,
  TableCell,
  TableContainer,
  TableHead,
  TableRow,
  TextField,
  Tabs,
  ToggleButton,
  ToggleButtonGroup,
  Tooltip,
  Typography,
} from "@mui/material";
import {
  ArrowLeft,
  Download,
  FileJson,
  GripVertical,
  History,
  Pencil,
  Plus,
  RefreshCw,
  Save,
  Share2,
  Trash2,
} from "lucide-react";
import { Link, useParams } from "react-router-dom";
import { useAuth } from "../../shared/auth/AuthProvider";
import { JsonTokens } from "../../shared/components/JsonView";
import { EmptyState, ErrorState, LoadingState } from "../../shared/components/PageState";
import { MultiSeriesChart } from "../../shared/components/MultiSeriesChart";
import { dashboardPanelPresets } from "./dashboardTemplates";
import {
  evaluateMetricFormula,
  evaluateMetricScalarFormula,
  type FormulaSeries,
} from "../../shared/metricExpression";
import { aggregateResultSeries, buildResultSeries } from "../../shared/telemetrySeries";
import type { TelemetryQueryResult } from "../../shared/types";
import { runDashboardPanelQuery } from "../../shared/queryConcurrency";

export type PanelType = "stat" | "table" | "timeseries" | "bar" | "gauge";
type QueryLabel = "A" | "B" | "C" | "D";
const panelQueryLabels = ["A", "B", "C", "D"] as const;
const panelTypes: PanelType[] = ["timeseries", "stat", "bar", "gauge", "table"];

const panelTypeLabels: Record<PanelType, string> = {
  timeseries: "时序图",
  stat: "数值",
  bar: "条形图",
  gauge: "仪表盘",
  table: "表格",
};

type DashboardPanelQuery = {
  id: string;
  label: QueryLabel;
  sql: string;
};

export type DashboardPanel = {
  id: string;
  title: string;
  type: PanelType;
  sql: string;
  queries: DashboardPanelQuery[];
  formula: string;
  unit?: string;
  layout: { x: number; y: number; w: number; h: number };
};

type DashboardDetail = {
  id: string;
  tenantId: string;
  name: string;
  definitionJson: string;
  version: number;
  updatedAt: string;
};

type DashboardVersion = {
  version: number;
  name: string;
  createdByUserId: string;
  changeSummary: string | null;
  createdAt: string;
};

type DashboardDiffLine = {
  kind: "context" | "added" | "removed";
  oldLine: number | null;
  newLine: number | null;
  text: string;
};

type ResizeState = {
  id: string;
  startX: number;
  startY: number;
  startW: number;
  startH: number;
};

export function DashboardEditorPage() {
  const { dashboardId = "" } = useParams();
  const { activeTenant, request } = useAuth();
  const [dashboard, setDashboard] = useState<DashboardDetail | null>(null);
  const [name, setName] = useState("");
  const [folder, setFolder] = useState("");
  const [panels, setPanels] = useState<DashboardPanel[]>([]);
  const [service, setService] = useState("");
  const [route, setRoute] = useState("");
  const [hours, setHours] = useState(1);
  const [refreshKey, setRefreshKey] = useState(0);
  const [loading, setLoading] = useState(false);
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState("");
  const [notice, setNotice] = useState("");
  const [draggedId, setDraggedId] = useState("");
  const [editingPanel, setEditingPanel] = useState<DashboardPanel | null>(null);
  const [panelDialog, setPanelDialog] = useState(false);
  const [historyOpen, setHistoryOpen] = useState(false);
  const [versions, setVersions] = useState<DashboardVersion[]>([]);
  const [diffLines, setDiffLines] = useState<DashboardDiffLine[]>([]);
  const [jsonOpen, setJsonOpen] = useState(false);
  const [jsonText, setJsonText] = useState("");
  const [resize, setResize] = useState<ResizeState | null>(null);
  const panelsRef = useRef(panels);
  useEffect(() => {
    panelsRef.current = panels;
  }, [panels]);

  const load = useCallback(async () => {
    if (!activeTenant || !dashboardId) {
      return;
    }
    setLoading(true);
    setError("");
    try {
      const data = await request<DashboardDetail>(
        `/api/v1/dashboards/${dashboardId}?tenantId=${activeTenant.id}`,
      );
      const parsed = parseDefinition(data.definitionJson);
      setDashboard(data);
      setName(data.name);
      setFolder(parsed.folder);
      setPanels(parsed.panels);
      setService(parsed.service);
      setRoute(parsed.route);
      setHours(parsed.hours);
    } catch (exception) {
      setError(exception instanceof Error ? exception.message : "仪表盘加载失败。");
    } finally {
      setLoading(false);
    }
  }, [activeTenant, dashboardId, request]);

  useEffect(() => {
    void load();
  }, [load]);

  useEffect(() => {
    if (!resize) {
      return;
    }
    const onMove = (event: PointerEvent) => {
      const deltaColumns = Math.round((event.clientX - resize.startX) / 80);
      const deltaRows = Math.round((event.clientY - resize.startY) / 64);
      setPanels((current) =>
        current.map((panel) =>
          panel.id === resize.id
            ? {
                ...panel,
                layout: {
                  ...panel.layout,
                  w: Math.max(3, Math.min(12 - panel.layout.x, resize.startW + deltaColumns)),
                  h: Math.max(2, Math.min(10, resize.startH + deltaRows)),
                },
              }
            : panel,
        ),
      );
    };
    const onUp = () => setResize(null);
    window.addEventListener("pointermove", onMove);
    window.addEventListener("pointerup", onUp);
    return () => {
      window.removeEventListener("pointermove", onMove);
      window.removeEventListener("pointerup", onUp);
    };
  }, [resize]);

  const save = async () => {
    if (!activeTenant || !dashboard) {
      return;
    }
    setSaving(true);
    setError("");
    setNotice("");
    try {
      const updated = await request<{
        version: number;
        updatedAt: string;
      }>(`/api/v1/dashboards/${dashboard.id}`, {
        method: "PUT",
        body: JSON.stringify({
          tenantId: activeTenant.id,
          name,
          definitionJson: JSON.stringify(
            buildDefinition(panels, service, hours, folder, name, route),
          ),
          expectedVersion: dashboard.version,
        }),
      });
      setDashboard((current) =>
        current ? { ...current, version: updated.version, updatedAt: updated.updatedAt } : current,
      );
      setNotice(`已保存为 v${updated.version}`);
    } catch (exception) {
      setError(exception instanceof Error ? exception.message : "仪表盘保存失败。");
    } finally {
      setSaving(false);
    }
  };

  const openHistory = async () => {
    if (!activeTenant || !dashboard) {
      return;
    }
    setHistoryOpen(true);
    setError("");
    try {
      const rows = await request<DashboardVersion[]>(
        `/api/v1/dashboards/${dashboard.id}/versions?tenantId=${activeTenant.id}`,
      );
      setVersions(rows);
      if (rows.length >= 2) {
        const fromVersion = rows[1].version;
        const toVersion = rows[0].version;
        setDiffLines(
          await request<DashboardDiffLine[]>(
            `/api/v1/dashboards/${dashboard.id}/diff?tenantId=${activeTenant.id}&from=${fromVersion}&to=${toVersion}`,
          ),
        );
      } else {
        setDiffLines([]);
      }
    } catch (exception) {
      setError(exception instanceof Error ? exception.message : "版本历史加载失败。");
    }
  };

  const showDiff = async (fromVersion: number, toVersion: number) => {
    if (!activeTenant || !dashboard) {
      return;
    }
    setDiffLines(
      await request<DashboardDiffLine[]>(
        `/api/v1/dashboards/${dashboard.id}/diff?tenantId=${activeTenant.id}&from=${fromVersion}&to=${toVersion}`,
      ),
    );
  };

  const rollback = async (version: number) => {
    if (!activeTenant || !dashboard) {
      return;
    }
    const updated = await request<DashboardDetail>(
      `/api/v1/dashboards/${dashboard.id}/rollback/${version}?tenantId=${activeTenant.id}`,
      { method: "POST" },
    );
    const parsed = parseDefinition(updated.definitionJson);
    setDashboard(updated);
    setName(updated.name);
    setFolder(parsed.folder);
    setPanels(parsed.panels);
    setService(parsed.service);
    setRoute(parsed.route);
    setHours(parsed.hours);
    setHistoryOpen(false);
    setNotice(`已回滚并保存为 v${updated.version}`);
  };

  const importPersesJson = () => {
    try {
      const parsed = parseDefinition(jsonText);
      const document = JSON.parse(jsonText) as {
        metadata?: { name?: string; labels?: Record<string, string> };
      };
      setName(document.metadata?.name || name);
      setFolder(parsed.folder);
      setPanels(parsed.panels);
      setService(parsed.service);
      setRoute(parsed.route);
      setHours(parsed.hours);
      setJsonOpen(false);
      setNotice(`已导入 ${parsed.panels.length} 个 Perses 面板，保存后生效。`);
    } catch (exception) {
      setError(exception instanceof Error ? exception.message : "Perses JSON 无效。");
    }
  };

  const createPanel = () => {
    const sql = `SELECT timestamp, COUNT(*) AS value
FROM opentelemetry_logs
WHERE timestamp >= now() - INTERVAL '\${__hours} hour'
  AND ('\${service}' = '' OR service_name = '\${service}')
GROUP BY timestamp
ORDER BY timestamp`;
    setEditingPanel({
      id: crypto.randomUUID(),
      title: "新面板",
      type: "timeseries",
      sql,
      queries: [
        {
          id: crypto.randomUUID(),
          label: "A",
          sql,
        },
      ],
      formula: "",
      unit: "",
      layout: {
        x: 0,
        y: Math.max(...panels.map((panel) => panel.layout.y + panel.layout.h), 0),
        w: 6,
        h: 4,
      },
    });
    setPanelDialog(true);
  };

  const savePanel = (panel: DashboardPanel) => {
    setPanels((current) => {
      const exists = current.some((item) => item.id === panel.id);
      return exists
        ? current.map((item) => (item.id === panel.id ? panel : item))
        : [...current, panel];
    });
    setPanelDialog(false);
    setEditingPanel(null);
  };

  const dropOn = (targetId: string) => {
    if (!draggedId || draggedId === targetId) {
      return;
    }
    setPanels((current) => {
      const source = current.find((item) => item.id === draggedId);
      const target = current.find((item) => item.id === targetId);
      if (!source || !target) {
        return current;
      }
      return current.map((item) => {
        if (item.id === source.id) {
          return {
            ...item,
            layout: { ...item.layout, x: target.layout.x, y: target.layout.y },
          };
        }
        if (item.id === target.id) {
          return {
            ...item,
            layout: { ...item.layout, x: source.layout.x, y: source.layout.y },
          };
        }
        return item;
      });
    });
    setDraggedId("");
  };

  if (!activeTenant) {
    return <EmptyState title="当前账号没有可编辑租户" />;
  }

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
        <Button component={Link} to="/dashboards" size="small" startIcon={<ArrowLeft size={16} />}>
          返回仪表盘
        </Button>
        <Stack direction="row" spacing={1}>
          <Button
            variant="outlined"
            startIcon={<FileJson size={16} />}
            onClick={() => {
              setJsonText(
                JSON.stringify(
                  buildDefinition(panels, service, hours, folder, name, route),
                  null,
                  2,
                ),
              );
              setJsonOpen(true);
            }}
          >
            导入 JSON
          </Button>
          <Tooltip title="版本历史">
            <span>
              <IconButton
                aria-label="版本历史"
                disabled={!dashboard}
                onClick={() => void openHistory()}
                sx={{ border: "1px solid", borderColor: "divider" }}
              >
                <History size={16} />
              </IconButton>
            </span>
          </Tooltip>
          <Tooltip title="刷新面板">
            <IconButton
              aria-label="刷新面板"
              onClick={() => setRefreshKey((value) => value + 1)}
              sx={{ border: "1px solid", borderColor: "divider" }}
            >
              <RefreshCw size={16} />
            </IconButton>
          </Tooltip>
          <Button
            variant="outlined"
            startIcon={<Download size={16} />}
            onClick={() =>
              exportDashboard(name, buildDefinition(panels, service, hours, folder, name, route))
            }
          >
            导出
          </Button>
          <Button
            variant="outlined"
            startIcon={<Share2 size={16} />}
            onClick={() => {
              void navigator.clipboard?.writeText(window.location.href);
              setNotice("分享链接已复制。");
            }}
          >
            分享
          </Button>
          <Button
            variant="contained"
            startIcon={<Save size={16} />}
            disabled={saving || !dashboard}
            onClick={() => void save()}
          >
            {saving ? "保存中" : "保存"}
          </Button>
        </Stack>
      </Stack>

      <Stack
        direction={{ xs: "column", md: "row" }}
        spacing={1.5}
        useFlexGap
        sx={{
          alignItems: { xs: "stretch", md: "center" },
          flexWrap: "wrap",
          mb: 2,
        }}
      >
        <TextField
          label="仪表盘名称"
          value={name}
          onChange={(event) => setName(event.target.value)}
          size="small"
          sx={{ minWidth: { md: 280 }, flex: 1 }}
        />
        <TextField
          label="文件夹"
          value={folder}
          onChange={(event) => setFolder(event.target.value)}
          size="small"
          sx={{ minWidth: 170 }}
        />
        <Chip variant="outlined" label={dashboard ? `v${dashboard.version}` : "—"} />
        <TextField
          label="服务"
          value={service}
          onChange={(event) => setService(event.target.value)}
          size="small"
          placeholder="全部服务"
          sx={{ minWidth: 170 }}
        />
        <TextField
          label="接口路由"
          value={route}
          onChange={(event) => setRoute(event.target.value)}
          size="small"
          placeholder="/api/orders"
          sx={{ minWidth: 190 }}
        />
        <Select
          size="small"
          value={hours}
          onChange={(event) => setHours(Number(event.target.value))}
          inputProps={{ "aria-label": "面板时间范围" }}
          sx={{ minWidth: 145 }}
        >
          <MenuItem value={1}>最近 1 小时</MenuItem>
          <MenuItem value={6}>最近 6 小时</MenuItem>
          <MenuItem value={24}>最近 24 小时</MenuItem>
          <MenuItem value={168}>最近 7 天</MenuItem>
        </Select>
        <Button variant="outlined" startIcon={<Plus size={16} />} onClick={createPanel}>
          添加面板
        </Button>
      </Stack>

      {error && <ErrorState message={error} onRetry={() => void load()} />}
      {notice && (
        <Alert severity="success" sx={{ mb: 2 }}>
          {notice}
        </Alert>
      )}
      {loading && !dashboard && <LoadingState label="正在加载仪表盘" />}

      {dashboard && (
        <Box
          sx={{
            display: "grid",
            gridTemplateColumns: { xs: "1fr", md: "repeat(12, minmax(0, 1fr))" },
            gridAutoRows: { xs: "120px", md: "64px" },
            gap: 1.5,
          }}
        >
          {panels.map((panel) => (
            <Box
              key={panel.id}
              sx={{
                gridColumn: {
                  xs: "1 / -1",
                  md: `${panel.layout.x + 1} / span ${panel.layout.w}`,
                },
                gridRow: {
                  xs: "auto",
                  md: `${panel.layout.y + 1} / span ${panel.layout.h}`,
                },
                minWidth: 0,
                minHeight: 0,
              }}
            >
              <Paper
                variant="outlined"
                draggable
                onDragStart={() => setDraggedId(panel.id)}
                onDragOver={(event) => event.preventDefault()}
                onDrop={() => dropOn(panel.id)}
                sx={{
                  height: "100%",
                  display: "flex",
                  flexDirection: "column",
                  position: "relative",
                  overflow: "hidden",
                  borderColor: draggedId === panel.id ? "primary.main" : "divider",
                }}
              >
                <Stack
                  direction="row"
                  spacing={0.75}
                  sx={{
                    alignItems: "center",
                    px: 1.25,
                    minHeight: 42,
                    borderBottom: "1px solid",
                    borderColor: "divider",
                    cursor: "grab",
                  }}
                >
                  <GripVertical size={15} color="#8b9892" />
                  <Typography
                    variant="body2"
                    noWrap
                    sx={{
                      fontWeight: 700,
                      flex: 1,
                    }}
                  >
                    {panel.title}
                  </Typography>
                  <Chip size="small" variant="outlined" label={panelTypeLabels[panel.type]} />
                  <IconButton
                    size="small"
                    aria-label="编辑面板"
                    onClick={() => {
                      setEditingPanel(panel);
                      setPanelDialog(true);
                    }}
                  >
                    <Pencil size={14} />
                  </IconButton>
                  <IconButton
                    size="small"
                    color="error"
                    aria-label="删除面板"
                    onClick={() =>
                      setPanels((current) => current.filter((item) => item.id !== panel.id))
                    }
                  >
                    <Trash2 size={14} />
                  </IconButton>
                </Stack>
                <Box sx={{ flex: 1, minHeight: 0, overflow: "auto" }}>
                  <DashboardPanelView
                    panel={panel}
                    service={service}
                    route={route}
                    hours={hours}
                    refreshKey={refreshKey}
                  />
                </Box>
                <Box
                  onPointerDown={(event: ReactPointerEvent) => {
                    event.preventDefault();
                    event.stopPropagation();
                    setResize({
                      id: panel.id,
                      startX: event.clientX,
                      startY: event.clientY,
                      startW: panel.layout.w,
                      startH: panel.layout.h,
                    });
                  }}
                  aria-label="调整面板大小"
                  sx={{
                    position: "absolute",
                    right: 2,
                    bottom: 2,
                    width: 16,
                    height: 16,
                    cursor: "nwse-resize",
                    borderRight: "2px solid #9aaba4",
                    borderBottom: "2px solid #9aaba4",
                  }}
                />
              </Paper>
            </Box>
          ))}
          {!panels.length && (
            <Box sx={{ gridColumn: "1 / -1", py: 5 }}>
              <EmptyState
                title="仪表盘还没有面板"
                description="添加 SQL 面板后可拖动换位和缩放。"
                action={
                  <Button variant="contained" startIcon={<Plus size={16} />} onClick={createPanel}>
                    添加面板
                  </Button>
                }
              />
            </Box>
          )}
        </Box>
      )}

      <Dialog open={historyOpen} onClose={() => setHistoryOpen(false)} fullWidth maxWidth="lg">
        <DialogTitle>版本历史与差异</DialogTitle>
        <DialogContent dividers>
          <Box
            sx={{
              display: "grid",
              gridTemplateColumns: { xs: "1fr", md: "260px minmax(0, 1fr)" },
              gap: 2,
            }}
          >
            <Stack spacing={0.75}>
              {versions.map((version, index) => (
                <Stack
                  key={version.version}
                  direction="row"
                  spacing={1}
                  sx={{
                    alignItems: "center",
                  }}
                >
                  <Button
                    fullWidth
                    variant={index === 0 ? "contained" : "outlined"}
                    onClick={() => {
                      if (index < versions.length - 1) {
                        void showDiff(versions[index + 1].version, version.version);
                      }
                    }}
                    sx={{ justifyContent: "space-between" }}
                  >
                    <span>v{version.version}</span>
                    <Typography variant="caption" noWrap>
                      {version.name}
                    </Typography>
                  </Button>
                  {index > 0 && (
                    <Button size="small" onClick={() => void rollback(version.version)}>
                      回滚
                    </Button>
                  )}
                </Stack>
              ))}
            </Stack>
            <Box
              component="pre"
              sx={{
                m: 0,
                p: 1.5,
                minHeight: 320,
                maxHeight: 520,
                overflow: "auto",
                bgcolor: "#f3f0e8",
                borderRadius: 1,
                fontFamily: "monospace",
                fontSize: 12,
              }}
            >
              {diffLines.map((line, index) => (
                <Box
                  key={`${line.kind}-${index}`}
                  component="span"
                  sx={{
                    display: "block",
                    bgcolor:
                      line.kind === "added"
                        ? "rgba(54,123,93,.08)"
                        : line.kind === "removed"
                          ? "rgba(186,75,60,.08)"
                          : undefined,
                  }}
                >
                  <Box
                    component="span"
                    sx={{
                      color:
                        line.kind === "added"
                          ? "success.dark"
                          : line.kind === "removed"
                            ? "error.dark"
                            : "text.secondary",
                    }}
                  >
                    {line.kind === "added" ? "+" : line.kind === "removed" ? "-" : " "}
                  </Box>
                  <JsonTokens text={line.text} />
                </Box>
              ))}
            </Box>
          </Box>
        </DialogContent>
        <DialogActions>
          <Button onClick={() => setHistoryOpen(false)}>关闭</Button>
        </DialogActions>
      </Dialog>

      <Dialog open={jsonOpen} onClose={() => setJsonOpen(false)} fullWidth maxWidth="md">
        <DialogTitle>导入 Perses Dashboard JSON</DialogTitle>
        <DialogContent>
          <TextField
            value={jsonText}
            onChange={(event) => setJsonText(event.target.value)}
            multiline
            minRows={18}
            fullWidth
            sx={{ mt: 1 }}
            slotProps={{
              htmlInput: { style: { fontFamily: "monospace", fontSize: 12 } },
            }}
          />
        </DialogContent>
        <DialogActions>
          <Button onClick={() => setJsonOpen(false)}>取消</Button>
          <Button variant="contained" onClick={importPersesJson}>
            导入
          </Button>
        </DialogActions>
      </Dialog>

      <PanelDialog
        open={panelDialog}
        panel={editingPanel}
        onClose={() => {
          setPanelDialog(false);
          setEditingPanel(null);
        }}
        onSave={savePanel}
      />
    </>
  );
}

function DashboardPanelView({
  panel,
  service,
  route,
  hours,
  refreshKey,
}: {
  panel: DashboardPanel;
  service: string;
  route: string;
  hours: number;
  refreshKey: number;
}) {
  const { activeTenant, request } = useAuth();
  const [results, setResults] = useState<Record<string, TelemetryQueryResult>>({});
  const [errors, setErrors] = useState<Record<string, string>>({});
  const [loading, setLoading] = useState(false);
  const [activeTableQuery, setActiveTableQuery] = useState(panel.queries[0]?.id ?? "");

  useEffect(() => {
    if (!activeTenant) {
      return;
    }
    let cancelled = false;
    const load = async () => {
      setLoading(true);
      const nextResults: Record<string, TelemetryQueryResult> = {};
      const nextErrors: Record<string, string> = {};
      await Promise.all(
        panel.queries.map(async (query) => {
          try {
            nextResults[query.label] = await runDashboardPanelQuery(() =>
              request<TelemetryQueryResult>("/api/v1/query/sql", {
                method: "POST",
                body: JSON.stringify({
                  tenantId: activeTenant.id,
                  sql: substituteVariables(query.sql, service, route, hours),
                  limit: 500,
                }),
              }),
            );
          } catch (exception) {
            nextErrors[query.label] =
              exception instanceof Error ? exception.message : `查询 ${query.label} 失败。`;
          }
        }),
      );
      if (!cancelled) {
        setResults(nextResults);
        setErrors(nextErrors);
        setLoading(false);
      }
    };
    void load();
    return () => {
      cancelled = true;
    };
  }, [activeTenant, hours, panel.queries, refreshKey, request, route, service]);

  useEffect(() => {
    if (!panel.queries.some((query) => query.id === activeTableQuery)) {
      setActiveTableQuery(panel.queries[0]?.id ?? "");
    }
  }, [activeTableQuery, panel.queries]);

  if (loading && !Object.keys(results).length) {
    return (
      <Typography variant="caption" color="text.secondary" sx={{ display: "block", p: 1.5 }}>
        正在查询
      </Typography>
    );
  }

  const series = panel.queries.flatMap((query) =>
    buildResultSeries(results[query.label], query.label),
  );
  const formulaInputs = Object.fromEntries(
    panel.queries.map((query) => [
      query.label,
      aggregateResultSeries(results[query.label], query.label),
    ]),
  ) as Record<string, FormulaSeries>;
  const formula = evaluateMetricFormula(panel.formula, formulaInputs);
  const scalarFormula = evaluateMetricScalarFormula(
    panel.formula,
    Object.fromEntries(
      panel.queries.map((query) => [query.label, findFirstNumber(results[query.label])]),
    ),
  );
  const chartSeries = formula.result?.points.length ? [formula.result] : series;
  const errorEntries = Object.entries(errors);
  const errorNotice = errorEntries.length ? (
    <Typography variant="caption" color="error" sx={{ display: "block", px: 1.5, pt: 1 }}>
      {errorEntries.map(([label, message]) => `${label}: ${message}`).join(" · ")}
    </Typography>
  ) : null;
  const selectedQuery =
    panel.queries.find((query) => query.id === activeTableQuery) ?? panel.queries[0];
  const selectedResult = selectedQuery ? results[selectedQuery.label] : undefined;
  const formulaValue =
    panel.type === "stat" || panel.type === "gauge"
      ? scalarFormula.value
      : (formula.result?.points.at(-1)?.value ?? null);
  const formulaError =
    panel.type === "stat" || panel.type === "gauge" ? scalarFormula.error : formula.error;
  const fallbackValue = Object.values(results)
    .map((result) => findFirstNumber(result))
    .find((value) => value !== null);
  const primaryValue = formulaValue ?? fallbackValue ?? null;

  if (panel.type === "stat") {
    return (
      <Stack
        sx={{
          justifyContent: "center",
          height: "100%",
          px: 2,
        }}
      >
        {errorNotice}
        <Typography sx={{ fontSize: 38, fontWeight: 700, lineHeight: 1 }}>
          {formatPanelNumber(primaryValue, panel.unit)}
        </Typography>
        {formulaError && (
          <Typography variant="caption" color="error" sx={{ mt: 0.5 }}>
            {formulaError}
          </Typography>
        )}
      </Stack>
    );
  }

  if (panel.type === "timeseries") {
    if (!chartSeries.length) {
      return (
        <>
          {errorNotice}
          <Typography variant="caption" color="text.secondary" sx={{ display: "block", p: 1.5 }}>
            没有可绘制的时序数据
          </Typography>
        </>
      );
    }
    return (
      <Box>
        {errorNotice}
        <MultiSeriesChart
          height={170}
          title={
            panel.formula.trim()
              ? `公式 · ${panel.formula}${panel.unit ? ` (${panel.unit})` : ""}`
              : `${panel.title}${panel.unit ? ` · ${panel.unit}` : ""}`
          }
          series={chartSeries}
        />
      </Box>
    );
  }

  if (panel.type === "bar") {
    const rows = buildBarRows(selectedResult);
    if (!rows.length) {
      return (
        <>
          {errorNotice}
          <Typography variant="caption" color="text.secondary" sx={{ display: "block", p: 1.5 }}>
            没有可绘制的排行数据
          </Typography>
        </>
      );
    }
    const maximum = Math.max(...rows.map((row) => Math.abs(row.value)), 1);
    return (
      <>
        {errorNotice}
        {panel.queries.length > 1 && (
          <PanelQueryTabs
            panel={panel}
            activeQueryId={selectedQuery?.id ?? ""}
            errors={errors}
            onChange={setActiveTableQuery}
          />
        )}
        <Stack spacing={1} sx={{ p: 1.5, maxHeight: "100%", overflow: "auto" }}>
          {rows.map((row) => (
            <Box
              key={row.label}
              sx={{
                display: "grid",
                gridTemplateColumns: "minmax(86px, 34%) minmax(0, 1fr) auto",
                gap: 1,
                alignItems: "center",
              }}
            >
              <Typography variant="caption" noWrap title={row.label}>
                {row.label}
              </Typography>
              <Box
                sx={{
                  height: 9,
                  bgcolor: "action.hover",
                  borderRadius: 0.5,
                  overflow: "hidden",
                }}
              >
                <Box
                  sx={{
                    width: `${Math.max(2, (Math.abs(row.value) / maximum) * 100)}%`,
                    height: "100%",
                    bgcolor: "primary.main",
                  }}
                />
              </Box>
              <Typography
                variant="caption"
                color="text.secondary"
                sx={{ minWidth: 52, textAlign: "right" }}
              >
                {formatPanelNumber(row.value, panel.unit)}
              </Typography>
            </Box>
          ))}
        </Stack>
      </>
    );
  }

  if (panel.type === "gauge") {
    return (
      <>
        {errorNotice}
        <GaugePanelView value={primaryValue} unit={panel.unit} formulaError={formulaError} />
      </>
    );
  }

  if (!selectedResult || selectedResult.rows.length === 0) {
    return (
      <>
        {errorNotice}
        <Typography variant="caption" color="text.secondary" sx={{ display: "block", p: 1.5 }}>
          没有数据
        </Typography>
      </>
    );
  }

  const columns = selectedResult.columns.length
    ? selectedResult.columns
    : Object.keys(selectedResult.rows[0] ?? {});
  return (
    <>
      {errorNotice}
      {panel.queries.length > 1 && (
        <PanelQueryTabs
          panel={panel}
          activeQueryId={selectedQuery?.id ?? ""}
          errors={errors}
          onChange={setActiveTableQuery}
        />
      )}
      <TableContainer sx={{ maxHeight: "100%" }}>
        <Table stickyHeader size="small">
          <TableHead>
            <TableRow>
              {columns.map((column) => (
                <TableCell key={column}>{column}</TableCell>
              ))}
            </TableRow>
          </TableHead>
          <TableBody>
            {selectedResult.rows.slice(0, 20).map((row, index) => (
              <TableRow key={index}>
                {columns.map((column) => (
                  <TableCell
                    key={column}
                    sx={{
                      maxWidth: 180,
                      overflow: "hidden",
                      textOverflow: "ellipsis",
                      whiteSpace: "nowrap",
                      fontSize: 11.5,
                    }}
                  >
                    {String(row[column] ?? "—")}
                  </TableCell>
                ))}
              </TableRow>
            ))}
          </TableBody>
        </Table>
      </TableContainer>
    </>
  );
}

function PanelQueryTabs({
  panel,
  activeQueryId,
  errors,
  onChange,
}: {
  panel: DashboardPanel;
  activeQueryId: string;
  errors: Record<string, string>;
  onChange: (queryId: string) => void;
}) {
  return (
    <Tabs
      value={activeQueryId}
      onChange={(_, value: string) => onChange(value)}
      variant="scrollable"
      sx={{ minHeight: 36, borderBottom: "1px solid", borderColor: "divider" }}
    >
      {panel.queries.map((query) => (
        <Tab
          key={query.id}
          value={query.id}
          label={`${query.label}${errors[query.label] ? " !" : ""}`}
          sx={{ minHeight: 36, py: 0 }}
        />
      ))}
    </Tabs>
  );
}

function GaugePanelView({
  value,
  unit,
  formulaError,
}: {
  value: number | null;
  unit?: string;
  formulaError?: string | null;
}) {
  const normalized = Math.max(0, Math.min(100, value ?? 0));
  const circumference = 2 * Math.PI * 54;
  return (
    <Stack
      sx={{
        alignItems: "center",
        justifyContent: "center",
        height: "100%",
        minHeight: 150,
        px: 2,
      }}
    >
      <Box
        sx={{ position: "relative", width: 150, height: 150, maxWidth: "100%" }}
        role="img"
        aria-label={`仪表盘值 ${value ?? "无数据"}${unit ?? ""}`}
      >
        <Box
          component="svg"
          viewBox="0 0 140 140"
          sx={{ display: "block", width: "100%", height: "100%" }}
        >
          <circle cx="70" cy="70" r="54" fill="none" stroke="#e2ddd2" strokeWidth="11" />
          <circle
            cx="70"
            cy="70"
            r="54"
            fill="none"
            stroke="#2f7565"
            strokeWidth="11"
            strokeLinecap="round"
            strokeDasharray={`${(normalized / 100) * circumference} ${circumference}`}
            transform="rotate(-90 70 70)"
          />
        </Box>
        <Stack
          sx={{
            alignItems: "center",
            justifyContent: "center",
            position: "absolute",
            inset: 0,
          }}
        >
          <Typography sx={{ fontSize: 28, fontWeight: 750, lineHeight: 1 }}>
            {formatPanelNumber(value, unit)}
          </Typography>
        </Stack>
      </Box>
      {formulaError && (
        <Typography variant="caption" color="error" sx={{ mt: 0.5 }}>
          {formulaError}
        </Typography>
      )}
    </Stack>
  );
}

function buildBarRows(result: TelemetryQueryResult | undefined) {
  if (!result?.rows.length) {
    return [];
  }
  const columns = result.columns.length ? result.columns : Object.keys(result.rows[0] ?? {});
  const valueKey =
    columns.find((column) => column.toLowerCase() === "value") ??
    columns.find((column) =>
      result.rows.some(
        (row) => row[column] !== null && row[column] !== "" && Number.isFinite(Number(row[column])),
      ),
    );
  if (!valueKey) {
    return [];
  }
  const labelKey =
    columns.find(
      (column) =>
        column !== valueKey &&
        result.rows.some(
          (row) =>
            row[column] !== null && row[column] !== "" && !Number.isFinite(Number(row[column])),
        ),
    ) ?? columns.find((column) => column !== valueKey);
  return result.rows
    .map((row) => ({
      label: String(row[labelKey ?? ""] ?? row.series ?? "—"),
      value: Number(row[valueKey]),
    }))
    .filter((row) => Number.isFinite(row.value))
    .sort((left, right) => right.value - left.value)
    .slice(0, 12);
}

function formatPanelNumber(value: number | null, unit?: string) {
  if (value === null || !Number.isFinite(value)) {
    return "—";
  }
  return `${formatNumber(value)}${unit ?? ""}`;
}

function PanelDialog({
  open,
  panel,
  onClose,
  onSave,
}: {
  open: boolean;
  panel: DashboardPanel | null;
  onClose: () => void;
  onSave: (panel: DashboardPanel) => void;
}) {
  const [title, setTitle] = useState("");
  const [type, setType] = useState<PanelType>("timeseries");
  const [queries, setQueries] = useState<DashboardPanelQuery[]>([]);
  const [formula, setFormula] = useState("");
  const [unit, setUnit] = useState("");
  const [presetId, setPresetId] = useState("");
  const [activeQueryId, setActiveQueryId] = useState("");
  const [width, setWidth] = useState("6");
  const [height, setHeight] = useState("4");

  useEffect(() => {
    if (panel) {
      const normalizedQueries = panel.queries.length
        ? panel.queries
        : [
            {
              id: `${panel.id}-a`,
              label: "A" as const,
              sql: panel.sql || "SHOW TABLES",
            },
          ];
      setTitle(panel.title);
      setType(panel.type);
      setQueries(normalizedQueries);
      setFormula(panel.formula);
      setUnit(panel.unit ?? "");
      setPresetId("");
      setActiveQueryId(normalizedQueries[0].id);
      setWidth(String(panel.layout.w));
      setHeight(String(panel.layout.h));
    }
  }, [panel]);

  if (!panel) {
    return null;
  }

  const activeQuery = queries.find((query) => query.id === activeQueryId) ?? queries[0];
  const activePreset = dashboardPanelPresets.find((preset) => preset.id === presetId);

  const applyPreset = (nextPresetId: string) => {
    setPresetId(nextPresetId);
    const preset = dashboardPanelPresets.find((candidate) => candidate.id === nextPresetId);
    if (!preset) {
      return;
    }
    const nextQueries = preset.queries.map((item) => ({
      ...item,
      id: crypto.randomUUID(),
    }));
    setTitle(preset.name);
    setType(preset.type);
    setQueries(nextQueries);
    setFormula(preset.formula);
    setUnit(preset.unit ?? "");
    setActiveQueryId(nextQueries[0]?.id ?? "");
    setWidth(String(preset.width));
    setHeight(String(preset.height));
  };

  const addQuery = () => {
    if (queries.length >= panelQueryLabels.length) {
      return;
    }
    const used = new Set(queries.map((query) => query.label));
    const label = panelQueryLabels.find((candidate) => !used.has(candidate));
    if (!label) {
      return;
    }
    const query = {
      id: crypto.randomUUID(),
      label,
      sql: activeQuery?.sql ?? "SHOW TABLES",
    };
    setQueries((current) => [...current, query]);
    setActiveQueryId(query.id);
  };

  const removeQuery = () => {
    if (!activeQuery || queries.length === 1) {
      return;
    }
    const remaining = queries.filter((query) => query.id !== activeQuery.id);
    setQueries(remaining);
    setActiveQueryId(remaining[0].id);
  };

  return (
    <Dialog open={open} onClose={onClose} fullWidth maxWidth="md">
      <DialogTitle>{panel.title === "新面板" ? "添加面板" : "编辑面板"}</DialogTitle>
      <DialogContent>
        <Stack spacing={2} sx={{ pt: 1 }}>
          <Stack direction={{ xs: "column", sm: "row" }} spacing={1.5}>
            <TextField
              select
              label="面板预设"
              value={presetId}
              onChange={(event) => applyPreset(event.target.value)}
              fullWidth
            >
              <MenuItem value="">自定义面板</MenuItem>
              {dashboardPanelPresets.map((preset) => (
                <MenuItem key={preset.id} value={preset.id}>
                  {preset.label}
                </MenuItem>
              ))}
            </TextField>
            <Typography
              variant="caption"
              color="text.secondary"
              sx={{ flex: 1, alignSelf: "center" }}
            >
              {activePreset?.description ?? "从空白查询开始配置面板。"}
            </Typography>
          </Stack>
          <Stack direction={{ xs: "column", sm: "row" }} spacing={1.5}>
            <TextField
              label="标题"
              value={title}
              onChange={(event) => setTitle(event.target.value)}
              fullWidth
            />
            <ToggleButtonGroup
              exclusive
              size="small"
              value={type}
              onChange={(_, value: PanelType | null) => {
                if (value) {
                  setType(value);
                }
              }}
              aria-label="面板类型"
              sx={{ flexWrap: "wrap" }}
            >
              {panelTypes.map((item) => (
                <ToggleButton key={item} value={item} sx={{ px: 1.2, py: 0.7 }}>
                  {panelTypeLabels[item]}
                </ToggleButton>
              ))}
            </ToggleButtonGroup>
          </Stack>
          <Stack
            direction="row"
            sx={{
              alignItems: "center",
              borderBottom: "1px solid",
              borderColor: "divider",
            }}
          >
            <Tabs
              value={activeQuery?.id ?? ""}
              onChange={(_, value: string) => setActiveQueryId(value)}
              sx={{ flex: 1, minHeight: 42 }}
            >
              {queries.map((query) => (
                <Tab key={query.id} value={query.id} label={query.label} sx={{ minHeight: 42 }} />
              ))}
            </Tabs>
            <Tooltip title="添加面板查询">
              <span>
                <IconButton
                  size="small"
                  aria-label="添加面板查询"
                  onClick={addQuery}
                  disabled={queries.length >= panelQueryLabels.length}
                >
                  <Plus size={16} />
                </IconButton>
              </span>
            </Tooltip>
            <Tooltip title="删除当前面板查询">
              <span>
                <IconButton
                  size="small"
                  color="error"
                  aria-label="删除当前面板查询"
                  onClick={removeQuery}
                  disabled={queries.length === 1}
                >
                  <Trash2 size={16} />
                </IconButton>
              </span>
            </Tooltip>
          </Stack>
          <TextField
            label={`SQL · ${activeQuery?.label ?? "A"}`}
            value={activeQuery?.sql ?? ""}
            onChange={(event) => {
              const value = event.target.value;
              setQueries((current) =>
                current.map((query) =>
                  query.id === activeQuery?.id ? { ...query, sql: value } : query,
                ),
              );
            }}
            multiline
            minRows={8}
            fullWidth
            spellCheck={false}
            slotProps={{
              htmlInput: {
                style: {
                  fontFamily: '"Cascadia Code", "SFMono-Regular", Consolas, monospace',
                  fontSize: 12.5,
                },
              },
            }}
          />
          {["timeseries", "stat", "gauge"].includes(type) && (
            <TextField
              label="公式（可选）"
              value={formula}
              onChange={(event) => setFormula(event.target.value)}
              fullWidth
              placeholder="例如 A / B"
              helperText={
                type === "timeseries"
                  ? "支持 A-D、数字、括号与 + - * /，按时间点对齐计算。"
                  : "支持 A-D、数字、括号与 + - * /，按查询结果标量计算。"
              }
            />
          )}
          <Stack direction={{ xs: "column", sm: "row" }} spacing={1.5}>
            <TextField
              label="宽度（3-12）"
              type="number"
              value={width}
              onChange={(event) => setWidth(event.target.value)}
              fullWidth
              slotProps={{
                htmlInput: { min: 3, max: 12 },
              }}
            />
            <TextField
              label="高度（2-10 行）"
              type="number"
              value={height}
              onChange={(event) => setHeight(event.target.value)}
              fullWidth
              slotProps={{
                htmlInput: { min: 2, max: 10 },
              }}
            />
            <TextField
              label="单位"
              value={unit}
              onChange={(event) => setUnit(event.target.value)}
              placeholder="例如 % / ms / MiB"
              fullWidth
              slotProps={{
                htmlInput: { maxLength: 16 },
              }}
            />
          </Stack>
          <Typography variant="caption" color="text.secondary">
            可用变量：{"${service}"}、{"${route}"}、{"${__hours}"}
          </Typography>
        </Stack>
      </DialogContent>
      <DialogActions sx={{ px: 3, pb: 2 }}>
        <Button onClick={onClose}>取消</Button>
        <Button
          variant="contained"
          disabled={
            title.trim().length < 1 ||
            !queries.length ||
            queries.some((query) => query.sql.trim().length < 8)
          }
          onClick={() => {
            const normalizedQueries = queries.map((query) => ({
              ...query,
              sql: query.sql.trim(),
            }));
            onSave({
              ...panel,
              title,
              type,
              sql: normalizedQueries[0]?.sql ?? "",
              queries: normalizedQueries,
              formula,
              unit: unit.trim(),
              layout: {
                ...panel.layout,
                w: Math.min(12 - panel.layout.x, Math.max(3, Number(width) || 6)),
                h: Math.min(10, Math.max(2, Number(height) || 4)),
              },
            });
          }}
        >
          保存面板
        </Button>
      </DialogActions>
    </Dialog>
  );
}

export function parseDefinition(definitionJson: string): {
  panels: DashboardPanel[];
  folder: string;
  service: string;
  route: string;
  hours: number;
} {
  try {
    const definition = JSON.parse(definitionJson) as {
      metadata?: { labels?: Record<string, string> };
      spec?: {
        duration?: string;
        panels?: DashboardPanel[];
        variables?: Array<{ name?: string; value?: unknown }>;
      };
    };
    const variables = definition.spec?.variables ?? [];
    const readVariable = (name: string) => {
      const value = variables.find((item) => item.name === name)?.value;
      return typeof value === "string" ? value : "";
    };
    const durationMatch = definition.spec?.duration?.match(/^(\d+)h$/i);
    return {
      folder:
        definition.metadata?.labels?.["observatory.folder"] ??
        definition.metadata?.labels?.["observe.folder"] ??
        "",
      service: readVariable("service"),
      route: readVariable("route"),
      hours: durationMatch ? Math.max(1, Number(durationMatch[1])) : 1,
      panels: (definition.spec?.panels ?? []).map((panel, index) => {
        const id = panel.id || crypto.randomUUID();
        const legacySql = panel.sql || "SHOW TABLES";
        const rawQueries = Array.isArray(panel.queries) ? panel.queries : [];
        const usedLabels = new Set<QueryLabel>();
        const queries = rawQueries.length
          ? rawQueries.slice(0, panelQueryLabels.length).map((query, queryIndex) => {
              let label = normalizePanelQueryLabel(query.label, queryIndex);
              if (usedLabels.has(label)) {
                label = panelQueryLabels.find((candidate) => !usedLabels.has(candidate)) ?? "A";
              }
              usedLabels.add(label);
              return {
                id: query.id || crypto.randomUUID(),
                label,
                sql: query.sql || legacySql,
              };
            })
          : [
              {
                id: `${id}-a`,
                label: "A" as const,
                sql: legacySql,
              },
            ];
        return {
          id,
          title: panel.title || `Panel ${index + 1}`,
          type: normalizePanelType(panel.type),
          sql: queries[0].sql,
          queries,
          formula: typeof panel.formula === "string" ? panel.formula : "",
          unit: typeof panel.unit === "string" ? panel.unit : "",
          layout: {
            x: clamp(Number(panel.layout?.x ?? 0), 0, 11),
            y: Math.max(0, Number(panel.layout?.y ?? index * 4)),
            w: clamp(Number(panel.layout?.w ?? 6), 3, 12),
            h: clamp(Number(panel.layout?.h ?? 4), 2, 10),
          },
        };
      }),
    };
  } catch {
    return { panels: [], folder: "", service: "", route: "", hours: 1 };
  }
}

export function buildDefinition(
  panels: DashboardPanel[],
  service: string,
  hours: number,
  folder: string,
  name = "observatory-dashboard",
  route = "",
) {
  const resourceName =
    name
      .trim()
      .toLowerCase()
      .replace(/[^a-z0-9]+/g, "-")
      .replace(/^-+|-+$/g, "") || "observatory-dashboard";
  return {
    apiVersion: "perses.dev/v1alpha1",
    kind: "Dashboard",
    metadata: {
      name: resourceName,
      labels: {
        "observatory.dashboard.editor": "true",
        ...(folder.trim() ? { "observatory.folder": folder.trim() } : {}),
      },
    },
    spec: {
      duration: `${hours}h`,
      variables: [
        { name: "service", value: service },
        { name: "route", value: route },
      ],
      panels,
    },
  };
}

function substituteVariables(sql: string, service: string, route: string, hours: number) {
  const escapedService = service.replaceAll("'", "''");
  const escapedRoute = route.replaceAll("'", "''");
  return sql
    .replaceAll("${__hours}", String(Math.max(1, Math.floor(hours))))
    .replaceAll("${service}", escapedService)
    .replaceAll("${route}", escapedRoute);
}

function normalizePanelQueryLabel(value: unknown, fallbackIndex: number): QueryLabel {
  return panelQueryLabels.includes(value as QueryLabel)
    ? (value as QueryLabel)
    : panelQueryLabels[fallbackIndex % panelQueryLabels.length];
}

function normalizePanelType(value: unknown): PanelType {
  return panelTypes.includes(value as PanelType) ? (value as PanelType) : "table";
}

function findFirstNumber(result: TelemetryQueryResult | null | undefined) {
  for (const row of result?.rows ?? []) {
    for (const value of Object.values(row)) {
      const number = Number(value);
      if (Number.isFinite(number) && value !== null && value !== "") {
        return number;
      }
    }
  }
  return null;
}

function formatNumber(value: number) {
  if (value >= 1_000_000) {
    return `${(value / 1_000_000).toFixed(2)}M`;
  }
  if (value >= 1_000) {
    return `${(value / 1_000).toFixed(1)}k`;
  }
  return Number.isInteger(value) ? String(value) : value.toFixed(2);
}

function clamp(value: number, minimum: number, maximum: number) {
  return Math.min(maximum, Math.max(minimum, Number.isFinite(value) ? value : minimum));
}

function exportDashboard(name: string, definition: object) {
  const blob = new Blob([JSON.stringify(definition, null, 2)], {
    type: "application/json;charset=utf-8",
  });
  const url = URL.createObjectURL(blob);
  const anchor = document.createElement("a");
  anchor.href = url;
  anchor.download = `${name || "dashboard"}.json`;
  anchor.click();
  URL.revokeObjectURL(url);
}
