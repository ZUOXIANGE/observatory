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
  Typography
} from "@mui/material";
import { BellPlus, RefreshCw } from "lucide-react";
import { toQueryString } from "../api/client";
import { useAuth } from "../auth/AuthProvider";
import { PageHeader } from "../components/PageHeader";
import { EmptyState, ErrorState, LoadingState } from "../components/PageState";
import { formatTimestamp } from "../utils";

type AlertRule = {
  id: string;
  tenantId: string;
  name: string;
  queryTemplateId: string;
  variablesJson: string;
  severity: string;
  periodSeconds: number;
  enabled: boolean;
  createdAt: string;
};

export function AlertsPage() {
  const { activeTenant, request } = useAuth();
  const [rules, setRules] = useState<AlertRule[]>([]);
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
      setRules(
        await request<AlertRule[]>(
          `/api/v1/alerts/rules${toQueryString({ tenantId: activeTenant.id })}`
        )
      );
    } catch (exception) {
      setError(exception instanceof Error ? exception.message : "告警规则加载失败。");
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
        eyebrow="ALERT RULES"
        title="告警规则"
        description={`${activeTenant?.name ?? "未选择租户"} · 规则定义与调度周期`}
        actions={
          <>
            <Button
              variant="contained"
              startIcon={<BellPlus size={17} />}
              onClick={() => setDialogOpen(true)}
            >
              新建规则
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
      {loading && rules.length === 0 && <LoadingState label="正在加载告警规则" />}

      <Paper variant="outlined" sx={{ borderColor: "divider", overflow: "hidden" }}>
        {rules.length === 0 && !loading ? (
          <Box sx={{ p: 2 }}>
            <EmptyState title="当前租户还没有告警规则" />
          </Box>
        ) : (
          <TableContainer>
            <Table size="small" sx={{ minWidth: 760 }}>
              <TableHead>
                <TableRow>
                  <TableCell>规则</TableCell>
                  <TableCell>查询模板</TableCell>
                  <TableCell>级别</TableCell>
                  <TableCell>周期</TableCell>
                  <TableCell>状态</TableCell>
                  <TableCell>创建时间</TableCell>
                </TableRow>
              </TableHead>
              <TableBody>
                {rules.map((rule) => (
                  <TableRow key={rule.id} hover>
                    <TableCell>
                      <Typography variant="body2" fontWeight={650}>
                        {rule.name}
                      </Typography>
                      <Typography
                        variant="caption"
                        color="text.secondary"
                        sx={{ fontFamily: "monospace" }}
                      >
                        {rule.variablesJson}
                      </Typography>
                    </TableCell>
                    <TableCell>{rule.queryTemplateId}</TableCell>
                    <TableCell>
                      <Chip
                        size="small"
                        variant="outlined"
                        color={
                          rule.severity === "critical"
                            ? "error"
                            : rule.severity === "warning"
                              ? "warning"
                              : "default"
                        }
                        label={rule.severity.toUpperCase()}
                      />
                    </TableCell>
                    <TableCell>{rule.periodSeconds}s</TableCell>
                    <TableCell>
                      <Chip
                        size="small"
                        color={rule.enabled ? "success" : "default"}
                        label={rule.enabled ? "已启用" : "已停用"}
                      />
                    </TableCell>
                    <TableCell>{formatTimestamp(rule.createdAt)}</TableCell>
                  </TableRow>
                ))}
              </TableBody>
            </Table>
          </TableContainer>
        )}
      </Paper>

      <CreateAlertDialog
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

function CreateAlertDialog({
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
  const [service, setService] = useState("checkout");
  const [severity, setSeverity] = useState("critical");
  const [period, setPeriod] = useState("60");
  const [error, setError] = useState("");
  const [saving, setSaving] = useState(false);

  const submit = async () => {
    if (!activeTenant) {
      return;
    }
    setSaving(true);
    setError("");
    try {
      await request<unknown>("/api/v1/alerts/rules", {
        method: "POST",
        body: JSON.stringify({
          tenantId: activeTenant.id,
          name,
          queryTemplateId: "logs.search",
          variablesJson: JSON.stringify({ service, severity: "error" }),
          severity,
          periodSeconds: Number(period)
        })
      });
      onCreated();
    } catch (exception) {
      setError(exception instanceof Error ? exception.message : "规则创建失败。");
    } finally {
      setSaving(false);
    }
  };

  return (
    <Dialog open={open} onClose={onClose} fullWidth maxWidth="sm">
      <DialogTitle>新建告警规则</DialogTitle>
      <DialogContent>
        <Stack spacing={2} sx={{ pt: 1 }}>
          {error && <Alert severity="error">{error}</Alert>}
          <TextField
            label="规则名称"
            value={name}
            onChange={(event) => setName(event.target.value)}
            autoFocus
            fullWidth
          />
          <TextField
            label="服务名"
            value={service}
            onChange={(event) => setService(event.target.value)}
            fullWidth
          />
          <Stack direction={{ xs: "column", sm: "row" }} spacing={1.5}>
            <Select
              size="small"
              value={severity}
              onChange={(event) => setSeverity(event.target.value)}
              fullWidth
              inputProps={{ "aria-label": "严重级别" }}
            >
              <MenuItem value="critical">Critical</MenuItem>
              <MenuItem value="warning">Warning</MenuItem>
              <MenuItem value="info">Info</MenuItem>
            </Select>
            <TextField
              label="评估周期（秒）"
              type="number"
              size="small"
              value={period}
              onChange={(event) => setPeriod(event.target.value)}
              fullWidth
            />
          </Stack>
        </Stack>
      </DialogContent>
      <DialogActions sx={{ px: 3, pb: 2 }}>
        <Button onClick={onClose}>取消</Button>
        <Button
          variant="contained"
          disabled={saving || !name.trim() || !activeTenant}
          onClick={() => void submit()}
        >
          {saving ? "正在保存" : "创建规则"}
        </Button>
      </DialogActions>
    </Dialog>
  );
}

