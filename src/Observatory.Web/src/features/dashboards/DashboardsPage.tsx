import { useCallback, useEffect, useMemo, useRef, useState } from "react";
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
  InputAdornment,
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
  Copy,
  Download,
  LayoutDashboard,
  LayoutTemplate,
  Plus,
  RefreshCw,
  Search,
  Trash2,
  Upload,
} from "lucide-react";
import { useNavigate } from "react-router-dom";
import { toQueryString } from "../../shared/api/client";
import { useAuth } from "../../shared/auth/AuthProvider";
import { DashboardTemplateGallery } from "./DashboardTemplateGallery";
import { PageHeader } from "../../shared/components/PageHeader";
import { EmptyState, ErrorState, LoadingState } from "../../shared/components/PageState";
import {
  buildDashboardTemplateDefinition,
  dashboardTemplates,
  getDashboardTemplate,
  type DashboardTemplate,
  type DashboardTemplateId,
} from "./dashboardTemplates";
import { formatTimestamp } from "../../shared/utils";

type DashboardSummary = {
  id: string;
  tenantId: string;
  name: string;
  version: number;
  updatedAt: string;
  folder: string | null;
};

export function DashboardsPage() {
  const { activeTenant, request } = useAuth();
  const navigate = useNavigate();
  const importRef = useRef<HTMLInputElement>(null);
  const [dashboards, setDashboards] = useState<DashboardSummary[]>([]);
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState("");
  const [dialogOpen, setDialogOpen] = useState(false);
  const [refreshKey, setRefreshKey] = useState(0);
  const [filter, setFilter] = useState("");
  const [folderFilter, setFolderFilter] = useState("");

  const load = useCallback(async () => {
    if (!activeTenant) {
      return;
    }
    setLoading(true);
    setError("");
    try {
      setDashboards(
        await request<DashboardSummary[]>(
          `/api/v1/dashboards${toQueryString({ tenantId: activeTenant.id })}`,
        ),
      );
    } catch (exception) {
      setError(exception instanceof Error ? exception.message : "仪表盘加载失败。");
    } finally {
      setLoading(false);
    }
  }, [activeTenant, request]);

  useEffect(() => {
    void load();
  }, [load, refreshKey]);

  const folders = useMemo(
    () => [...new Set(dashboards.map((item) => item.folder).filter(Boolean))].sort() as string[],
    [dashboards],
  );
  const visibleDashboards = useMemo(
    () =>
      dashboards.filter(
        (dashboard) =>
          dashboard.name.toLowerCase().includes(filter.trim().toLowerCase()) &&
          (!folderFilter || dashboard.folder === folderFilter),
      ),
    [dashboards, filter, folderFilter],
  );

  return (
    <>
      <PageHeader
        eyebrow="DASHBOARDS"
        title="仪表盘"
        description={`${activeTenant?.name ?? "未选择租户"} · ${dashboards.length} 个仪表盘 · ${dashboardTemplates.length - 1} 个内置模板`}
        actions={
          <>
            <Button
              variant="contained"
              startIcon={<Plus size={17} />}
              onClick={() => setDialogOpen(true)}
            >
              新建仪表盘
            </Button>
            <Button
              variant="outlined"
              startIcon={<Upload size={17} />}
              onClick={() => importRef.current?.click()}
            >
              导入
            </Button>
            <Button
              variant="outlined"
              startIcon={<RefreshCw size={17} />}
              onClick={() => setRefreshKey((value) => value + 1)}
            >
              刷新
            </Button>
            <input
              ref={importRef}
              type="file"
              accept="application/json,.json"
              hidden
              onChange={(event) => {
                const file = event.target.files?.[0];
                event.target.value = "";
                if (file) {
                  void importDashboard(file);
                }
              }}
            />
          </>
        }
      />

      {error && <ErrorState message={error} onRetry={() => setRefreshKey((value) => value + 1)} />}
      {loading && dashboards.length === 0 && <LoadingState label="正在加载仪表盘" />}

      <Paper variant="outlined" sx={{ p: 1.5, mb: 2 }}>
        <Stack direction={{ xs: "column", sm: "row" }} spacing={1.5}>
          <TextField
            size="small"
            value={filter}
            onChange={(event) => setFilter(event.target.value)}
            placeholder="搜索仪表盘"
            sx={{ minWidth: { sm: 280 }, flex: 1 }}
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
          <Select
            size="small"
            value={folderFilter}
            onChange={(event) => setFolderFilter(event.target.value)}
            displayEmpty
            sx={{ minWidth: 180 }}
            inputProps={{ "aria-label": "仪表盘文件夹" }}
          >
            <MenuItem value="">全部文件夹</MenuItem>
            {folders.map((folder) => (
              <MenuItem key={folder} value={folder}>
                {folder}
              </MenuItem>
            ))}
          </Select>
        </Stack>
      </Paper>

      <Paper variant="outlined" sx={{ borderColor: "divider", overflow: "hidden" }}>
        {visibleDashboards.length === 0 && !loading ? (
          <Box sx={{ p: 2 }}>
            <EmptyState
              title="当前租户还没有仪表盘"
              description="可从内置模板创建，也可以从空白画布开始。"
              action={
                <Button
                  variant="contained"
                  startIcon={<LayoutTemplate size={16} />}
                  onClick={() => setDialogOpen(true)}
                >
                  选择模板
                </Button>
              }
            />
          </Box>
        ) : (
          <TableContainer>
            <Table size="small" sx={{ minWidth: 680 }}>
              <TableHead>
                <TableRow>
                  <TableCell>名称</TableCell>
                  <TableCell>版本</TableCell>
                  <TableCell>文件夹</TableCell>
                  <TableCell>格式</TableCell>
                  <TableCell>更新时间</TableCell>
                  <TableCell align="right">操作</TableCell>
                </TableRow>
              </TableHead>
              <TableBody>
                {visibleDashboards.map((dashboard) => (
                  <TableRow
                    key={dashboard.id}
                    hover
                    onClick={() => navigate(`/dashboards/${dashboard.id}`)}
                    sx={{ cursor: "pointer" }}
                  >
                    <TableCell>
                      <Stack
                        direction="row"
                        spacing={1}
                        sx={{
                          alignItems: "center",
                        }}
                      >
                        <LayoutDashboard size={17} color="#2f7565" />
                        <Typography
                          variant="body2"
                          sx={{
                            fontWeight: 650,
                          }}
                        >
                          {dashboard.name}
                        </Typography>
                      </Stack>
                    </TableCell>
                    <TableCell>
                      <Chip size="small" variant="outlined" label={`v${dashboard.version}`} />
                    </TableCell>
                    <TableCell>{dashboard.folder ?? "—"}</TableCell>
                    <TableCell>Perses Dashboard JSON</TableCell>
                    <TableCell>{formatTimestamp(dashboard.updatedAt)}</TableCell>
                    <TableCell align="right">
                      <Tooltip title="克隆">
                        <IconButton
                          size="small"
                          aria-label="克隆仪表盘"
                          onClick={(event) => {
                            event.stopPropagation();
                            void cloneDashboard(dashboard);
                          }}
                        >
                          <Copy size={16} />
                        </IconButton>
                      </Tooltip>
                      <Tooltip title="导出">
                        <IconButton
                          size="small"
                          aria-label="导出仪表盘"
                          onClick={(event) => {
                            event.stopPropagation();
                            void exportDashboard(dashboard);
                          }}
                        >
                          <Download size={16} />
                        </IconButton>
                      </Tooltip>
                      <Tooltip title="删除">
                        <IconButton
                          size="small"
                          color="error"
                          aria-label="删除仪表盘"
                          onClick={(event) => {
                            event.stopPropagation();
                            void deleteDashboard(dashboard);
                          }}
                        >
                          <Trash2 size={16} />
                        </IconButton>
                      </Tooltip>
                    </TableCell>
                  </TableRow>
                ))}
              </TableBody>
            </Table>
          </TableContainer>
        )}
      </Paper>

      <CreateDashboardDialog
        open={dialogOpen}
        onClose={() => setDialogOpen(false)}
        onCreated={(dashboardId) => {
          setDialogOpen(false);
          setRefreshKey((value) => value + 1);
          navigate(`/dashboards/${dashboardId}`);
        }}
      />
    </>
  );

  async function importDashboard(file: File) {
    if (!activeTenant) {
      return;
    }
    try {
      const text = await file.text();
      const definition = JSON.parse(text) as {
        metadata?: { name?: string };
      };
      const name =
        definition.metadata?.name?.trim() ||
        file.name.replace(/\.json$/i, "") ||
        "Imported dashboard";
      const created = await request<DashboardSummary>("/api/v1/dashboards", {
        method: "POST",
        body: JSON.stringify({
          tenantId: activeTenant.id,
          name,
          definitionJson: text,
        }),
      });
      navigate(`/dashboards/${created.id}`);
    } catch (exception) {
      setError(exception instanceof Error ? exception.message : "仪表盘导入失败。");
    }
  }

  async function cloneDashboard(dashboard: DashboardSummary) {
    if (!activeTenant) {
      return;
    }
    try {
      const detail = await request<{ definitionJson: string }>(
        `/api/v1/dashboards/${dashboard.id}?tenantId=${activeTenant.id}`,
      );
      const created = await request<DashboardSummary>("/api/v1/dashboards", {
        method: "POST",
        body: JSON.stringify({
          tenantId: activeTenant.id,
          name: `${dashboard.name} Copy`,
          definitionJson: detail.definitionJson,
        }),
      });
      navigate(`/dashboards/${created.id}`);
    } catch (exception) {
      setError(exception instanceof Error ? exception.message : "仪表盘克隆失败。");
    }
  }

  async function exportDashboard(dashboard: DashboardSummary) {
    if (!activeTenant) {
      return;
    }
    try {
      const detail = await request<{ definitionJson: string }>(
        `/api/v1/dashboards/${dashboard.id}?tenantId=${activeTenant.id}`,
      );
      const blob = new Blob([detail.definitionJson], {
        type: "application/json;charset=utf-8",
      });
      const url = URL.createObjectURL(blob);
      const anchor = document.createElement("a");
      anchor.href = url;
      anchor.download = `${dashboard.name}.json`;
      anchor.click();
      URL.revokeObjectURL(url);
    } catch (exception) {
      setError(exception instanceof Error ? exception.message : "仪表盘导出失败。");
    }
  }

  async function deleteDashboard(dashboard: DashboardSummary) {
    if (!activeTenant || !window.confirm(`删除仪表盘 ${dashboard.name}？`)) {
      return;
    }
    try {
      await request<unknown>(`/api/v1/dashboards/${dashboard.id}?tenantId=${activeTenant.id}`, {
        method: "DELETE",
      });
      setRefreshKey((value) => value + 1);
    } catch (exception) {
      setError(exception instanceof Error ? exception.message : "仪表盘删除失败。");
    }
  }
}

function CreateDashboardDialog({
  open,
  onClose,
  onCreated,
}: {
  open: boolean;
  onClose: () => void;
  onCreated: (dashboardId: string) => void;
}) {
  const { activeTenant, request } = useAuth();
  const [name, setName] = useState("");
  const [folder, setFolder] = useState("");
  const [selectedTemplateId, setSelectedTemplateId] = useState<DashboardTemplateId>("blank");
  const [suggestedName, setSuggestedName] = useState("");
  const [suggestedFolder, setSuggestedFolder] = useState("");
  const [error, setError] = useState("");
  const [saving, setSaving] = useState(false);
  const selectedTemplate = getDashboardTemplate(selectedTemplateId);

  useEffect(() => {
    if (!open) {
      return;
    }
    setName("");
    setFolder("");
    setSelectedTemplateId("blank");
    setSuggestedName("");
    setSuggestedFolder("");
    setError("");
  }, [open]);

  const selectTemplate = (template: DashboardTemplate) => {
    setSelectedTemplateId(template.id);
    if (!name.trim() || name === suggestedName) {
      setName(template.id === "blank" ? "" : template.name);
    }
    if (!folder.trim() || folder === suggestedFolder) {
      setFolder(template.folder);
    }
    setSuggestedName(template.id === "blank" ? "" : template.name);
    setSuggestedFolder(template.folder);
  };

  const submit = async () => {
    if (!activeTenant) {
      return;
    }
    setSaving(true);
    setError("");
    try {
      const created = await request<DashboardSummary>("/api/v1/dashboards", {
        method: "POST",
        body: JSON.stringify({
          tenantId: activeTenant.id,
          name,
          definitionJson: JSON.stringify(
            buildDashboardTemplateDefinition(selectedTemplateId, name, folder),
          ),
        }),
      });
      onCreated(created.id);
    } catch (exception) {
      setError(exception instanceof Error ? exception.message : "仪表盘创建失败。");
    } finally {
      setSaving(false);
    }
  };

  return (
    <Dialog open={open} onClose={onClose} fullWidth maxWidth="lg">
      <DialogTitle>新建仪表盘</DialogTitle>
      <DialogContent dividers>
        <Stack spacing={2} sx={{ pt: 1 }}>
          {error && <Alert severity="error">{error}</Alert>}
          <Stack
            direction={{ xs: "column", sm: "row" }}
            spacing={0.5}
            sx={{
              alignItems: { xs: "flex-start", sm: "center" },
              justifyContent: "space-between",
            }}
          >
            <Box>
              <Typography variant="h3">选择模板</Typography>
              <Typography variant="caption" color="text.secondary">
                {selectedTemplate.name} ·{" "}
                {selectedTemplate.panels.length
                  ? `${selectedTemplate.panels.length} 个预置面板`
                  : "从空白开始"}
              </Typography>
            </Box>
            <Chip size="small" variant="outlined" label={selectedTemplate.category} />
          </Stack>
          <DashboardTemplateGallery selectedId={selectedTemplateId} onSelect={selectTemplate} />
          <Box
            sx={{
              display: "grid",
              gridTemplateColumns: { xs: "1fr", sm: "minmax(0, 2fr) minmax(180px, 1fr)" },
              gap: 1.5,
            }}
          >
            <TextField
              label="仪表盘名称"
              value={name}
              onChange={(event) => setName(event.target.value)}
              fullWidth
            />
            <TextField
              label="文件夹"
              value={folder}
              onChange={(event) => setFolder(event.target.value)}
              fullWidth
            />
          </Box>
          <Typography variant="caption" color="text.secondary">
            模板生成可编辑、可版本化的 Perses Dashboard JSON。
          </Typography>
        </Stack>
      </DialogContent>
      <DialogActions sx={{ px: 3, pb: 2 }}>
        <Button onClick={onClose}>取消</Button>
        <Button
          variant="contained"
          disabled={saving || !name.trim() || !activeTenant}
          onClick={() => void submit()}
        >
          {saving ? "正在保存" : "创建"}
        </Button>
      </DialogActions>
    </Dialog>
  );
}
