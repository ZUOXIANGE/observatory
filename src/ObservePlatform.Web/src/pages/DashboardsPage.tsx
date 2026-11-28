import { useCallback, useEffect, useState } from "react";
import {
  Alert,
  Box,
  Button,
  Chip,
  Dialog,
  DialogActions,
  DialogContent,
  DialogTitle,
  Paper,
  Stack,
  Table,
  TableBody,
  TableCell,
  TableContainer,
  TableHead,
  TableRow,
  TextField,
  Typography
} from "@mui/material";
import { LayoutDashboard, Plus, RefreshCw } from "lucide-react";
import { toQueryString } from "../api/client";
import { useAuth } from "../auth/AuthProvider";
import { PageHeader } from "../components/PageHeader";
import { EmptyState, ErrorState, LoadingState } from "../components/PageState";
import { formatTimestamp } from "../utils";

type DashboardSummary = {
  id: string;
  tenantId: string;
  name: string;
  version: number;
  updatedAt: string;
};

export function DashboardsPage() {
  const { activeTenant, request } = useAuth();
  const [dashboards, setDashboards] = useState<DashboardSummary[]>([]);
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState("");
  const [dialogOpen, setDialogOpen] = useState(false);
  const [refreshKey, setRefreshKey] = useState(0);

  const load = useCallback(async () => {
    if (!activeTenant) {
      return;
    }
    setLoading(true);
    setError("");
    try {
      setDashboards(
        await request<DashboardSummary[]>(
          `/api/v1/dashboards${toQueryString({ tenantId: activeTenant.id })}`
        )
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

  return (
    <>
      <PageHeader
        eyebrow="DASHBOARDS"
        title="仪表盘"
        description={`${activeTenant?.name ?? "未选择租户"} · Perses Dashboard 定义与版本`}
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
              startIcon={<RefreshCw size={17} />}
              onClick={() => setRefreshKey((value) => value + 1)}
            >
              刷新
            </Button>
          </>
        }
      />

      {error && <ErrorState message={error} onRetry={() => setRefreshKey((value) => value + 1)} />}
      {loading && dashboards.length === 0 && <LoadingState label="正在加载仪表盘" />}

      <Paper variant="outlined" sx={{ borderColor: "divider", overflow: "hidden" }}>
        {dashboards.length === 0 && !loading ? (
          <Box sx={{ p: 2 }}>
            <EmptyState title="当前租户还没有仪表盘" />
          </Box>
        ) : (
          <TableContainer>
            <Table size="small" sx={{ minWidth: 680 }}>
              <TableHead>
                <TableRow>
                  <TableCell>名称</TableCell>
                  <TableCell>版本</TableCell>
                  <TableCell>格式</TableCell>
                  <TableCell>更新时间</TableCell>
                </TableRow>
              </TableHead>
              <TableBody>
                {dashboards.map((dashboard) => (
                  <TableRow key={dashboard.id} hover>
                    <TableCell>
                      <Stack direction="row" spacing={1} alignItems="center">
                        <LayoutDashboard size={17} color="#2f7565" />
                        <Typography variant="body2" fontWeight={650}>
                          {dashboard.name}
                        </Typography>
                      </Stack>
                    </TableCell>
                    <TableCell>
                      <Chip size="small" variant="outlined" label={`v${dashboard.version}`} />
                    </TableCell>
                    <TableCell>Perses Dashboard JSON</TableCell>
                    <TableCell>{formatTimestamp(dashboard.updatedAt)}</TableCell>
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
        onCreated={() => {
          setDialogOpen(false);
          setRefreshKey((value) => value + 1);
        }}
      />
    </>
  );
}

function CreateDashboardDialog({
  open,
  onClose,
  onCreated
}: {
  open: boolean;
  onClose: () => void;
  onCreated: () => void;
}) {
  const { activeTenant, request } = useAuth();
  const [name, setName] = useState("");
  const [error, setError] = useState("");
  const [saving, setSaving] = useState(false);

  const submit = async () => {
    if (!activeTenant) {
      return;
    }
    setSaving(true);
    setError("");
    try {
      await request<unknown>("/api/v1/dashboards", {
        method: "POST",
        body: JSON.stringify({
          tenantId: activeTenant.id,
          name,
          definitionJson: JSON.stringify({
            apiVersion: "perses.dev/v1alpha1",
            kind: "Dashboard",
            metadata: { name: name.toLowerCase().replace(/\s+/g, "-") },
            spec: { panels: [] }
          })
        })
      });
      onCreated();
    } catch (exception) {
      setError(exception instanceof Error ? exception.message : "仪表盘创建失败。");
    } finally {
      setSaving(false);
    }
  };

  return (
    <Dialog open={open} onClose={onClose} fullWidth maxWidth="sm">
      <DialogTitle>新建仪表盘</DialogTitle>
      <DialogContent>
        <Stack spacing={2} sx={{ pt: 1 }}>
          {error && <Alert severity="error">{error}</Alert>}
          <TextField
            label="仪表盘名称"
            value={name}
            onChange={(event) => setName(event.target.value)}
            autoFocus
            fullWidth
          />
          <Typography variant="caption" color="text.secondary">
            创建后存储为可版本化的 Perses Dashboard JSON 草稿。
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
