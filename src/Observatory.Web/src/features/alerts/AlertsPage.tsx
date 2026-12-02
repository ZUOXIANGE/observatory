import { useCallback, useEffect, useState } from "react";
import {
  Alert,
  Box,
  Button,
  Checkbox,
  Chip,
  Dialog,
  DialogActions,
  DialogContent,
  DialogTitle,
  FormControlLabel,
  IconButton,
  MenuItem,
  Paper,
  Select,
  Stack,
  Switch,
  Tab,
  Table,
  TableBody,
  TableCell,
  TableContainer,
  TableHead,
  TableRow,
  Tabs,
  TextField,
  Tooltip,
  Typography,
} from "@mui/material";
import {
  BellPlus,
  BellRing,
  Eye,
  FlaskConical,
  History,
  Pencil,
  Play,
  Plus,
  RefreshCw,
  Send,
  Trash2,
  VolumeX,
} from "lucide-react";
import { toQueryString } from "../../shared/api/client";
import { useAuth } from "../../shared/auth/AuthProvider";
import { PageHeader } from "../../shared/components/PageHeader";
import { EmptyState, ErrorState, LoadingState } from "../../shared/components/PageState";
import { formatTimestamp } from "../../shared/utils";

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
  state: string;
  stateChangedAt: string | null;
  lastEvaluatedAt: string | null;
  lastValue: number | null;
  lastError: string | null;
  querySql: string | null;
  comparison: string;
  threshold: number;
  forSeconds: number;
  repeatIntervalSeconds: number;
  notifyOnResolve: boolean;
  notificationChannelsJson: string;
  labelsJson: string;
  noDataPolicy: "ignore" | "notify" | "resolve";
};

type AlertInstance = {
  id: string;
  tenantId: string;
  ruleId: string;
  ruleName: string;
  severity: string;
  status: string;
  value: number;
  summary: string;
  startedAt: string;
  resolvedAt: string | null;
  updatedAt: string;
};

type NotificationChannel = {
  id: string;
  tenantId: string;
  name: string;
  type: string;
  configJson: string;
  enabled: boolean;
  createdAt: string;
};

type AlertSilence = {
  id: string;
  tenantId: string;
  ruleId: string | null;
  ruleName: string | null;
  reason: string;
  startsAt: string;
  endsAt: string;
  createdByUserId: string;
  createdAt: string;
  active: boolean;
};

type NotificationDelivery = {
  id: string;
  ruleName: string;
  channelName: string | null;
  status: string;
  error: string | null;
  attemptCount: number;
  attemptedAt: string;
  nextAttemptAt: string | null;
  deliveredAt: string | null;
  deadLetteredAt: string | null;
  groupedIntoDeliveryId: string | null;
};

type AlertDryRunResult = {
  value: number | null;
  condition: boolean;
  sql: string;
  evaluatedAt: string;
};

export function AlertsPage() {
  const { activeTenant, request } = useAuth();
  const [tab, setTab] = useState(0);
  const [rules, setRules] = useState<AlertRule[]>([]);
  const [instances, setInstances] = useState<AlertInstance[]>([]);
  const [channels, setChannels] = useState<NotificationChannel[]>([]);
  const [silences, setSilences] = useState<AlertSilence[]>([]);
  const [deliveries, setDeliveries] = useState<NotificationDelivery[]>([]);
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState("");
  const [ruleDialog, setRuleDialog] = useState(false);
  const [editingRule, setEditingRule] = useState<AlertRule | null>(null);
  const [channelDialog, setChannelDialog] = useState(false);
  const [editingChannel, setEditingChannel] = useState<NotificationChannel | null>(null);
  const [detailChannel, setDetailChannel] = useState<NotificationChannel | null>(null);
  const [silenceDialog, setSilenceDialog] = useState(false);
  const [refreshKey, setRefreshKey] = useState(0);

  const load = useCallback(async () => {
    if (!activeTenant) {
      return;
    }
    setLoading(true);
    setError("");
    const tenantQuery = toQueryString({ tenantId: activeTenant.id });
    try {
      const [nextRules, nextInstances] = await Promise.all([
        request<AlertRule[]>(`/api/v1/alerts/rules${tenantQuery}`),
        request<AlertInstance[]>(`/api/v1/alerts/instances${tenantQuery}&limit=200`),
      ]);
      setRules(nextRules);
      setInstances(nextInstances);
    } catch (exception) {
      setError(exception instanceof Error ? exception.message : "告警数据加载失败。");
    }

    try {
      const [nextChannels, nextSilences, nextDeliveries] = await Promise.all([
        request<NotificationChannel[]>(`/api/v1/alerts/channels${tenantQuery}`),
        request<AlertSilence[]>(`/api/v1/alerts/silences${tenantQuery}`),
        request<NotificationDelivery[]>(`/api/v1/alerts/deliveries${tenantQuery}&limit=100`),
      ]);
      setChannels(nextChannels);
      setSilences(nextSilences);
      setDeliveries(nextDeliveries);
    } catch {
      setChannels([]);
      setSilences([]);
      setDeliveries([]);
    } finally {
      setLoading(false);
    }
  }, [activeTenant, request]);

  useEffect(() => {
    void load();
  }, [load, refreshKey]);

  const toggleRule = async (rule: AlertRule) => {
    if (!activeTenant) {
      return;
    }
    try {
      await request<AlertRule>(
        `/api/v1/alerts/rules/${rule.id}/enabled?tenantId=${activeTenant.id}&enabled=${!rule.enabled}`,
        { method: "PATCH" },
      );
      setRefreshKey((value) => value + 1);
    } catch (exception) {
      setError(exception instanceof Error ? exception.message : "规则状态更新失败。");
    }
  };

  const evaluate = async (rule: AlertRule) => {
    if (!activeTenant) {
      return;
    }
    try {
      await request<unknown>(
        `/api/v1/alerts/rules/${rule.id}/evaluate?tenantId=${activeTenant.id}`,
        { method: "POST" },
      );
      setRefreshKey((value) => value + 1);
    } catch (exception) {
      setError(exception instanceof Error ? exception.message : "告警评估失败。");
    }
  };

  const deleteRule = async (rule: AlertRule) => {
    if (!activeTenant || !window.confirm(`删除告警规则 ${rule.name}？`)) {
      return;
    }
    try {
      await request<unknown>(`/api/v1/alerts/rules/${rule.id}?tenantId=${activeTenant.id}`, {
        method: "DELETE",
      });
      setRefreshKey((value) => value + 1);
    } catch (exception) {
      setError(exception instanceof Error ? exception.message : "告警规则删除失败。");
    }
  };

  const deleteChannel = async (channel: NotificationChannel) => {
    if (!activeTenant || !window.confirm(`删除通知渠道 ${channel.name}？`)) {
      return;
    }
    try {
      await request<unknown>(`/api/v1/alerts/channels/${channel.id}?tenantId=${activeTenant.id}`, {
        method: "DELETE",
      });
      setRefreshKey((value) => value + 1);
    } catch (exception) {
      setError(exception instanceof Error ? exception.message : "通知渠道删除失败。");
    }
  };

  const toggleChannel = async (channel: NotificationChannel) => {
    if (!activeTenant) {
      return;
    }
    try {
      await request<unknown>(
        `/api/v1/alerts/channels/${channel.id}/enabled?tenantId=${activeTenant.id}&enabled=${!channel.enabled}`,
        { method: "PATCH" },
      );
      setRefreshKey((value) => value + 1);
    } catch (exception) {
      setError(exception instanceof Error ? exception.message : "通知渠道状态更新失败。");
    }
  };

  const loadChannelDetail = async (channel: NotificationChannel) => {
    if (!activeTenant) {
      return null;
    }
    return request<NotificationChannel>(
      `/api/v1/alerts/channels/${channel.id}?tenantId=${activeTenant.id}`,
    );
  };

  const openChannelDetail = async (channel: NotificationChannel) => {
    setError("");
    try {
      setDetailChannel(await loadChannelDetail(channel));
    } catch (exception) {
      setError(exception instanceof Error ? exception.message : "通知渠道详情加载失败。");
    }
  };

  const editChannel = async (channel: NotificationChannel) => {
    setError("");
    try {
      setEditingChannel(await loadChannelDetail(channel));
      setChannelDialog(true);
    } catch (exception) {
      setError(exception instanceof Error ? exception.message : "通知渠道详情加载失败。");
    }
  };

  const deleteSilence = async (silence: AlertSilence) => {
    if (!activeTenant) {
      return;
    }
    try {
      await request<unknown>(`/api/v1/alerts/silences/${silence.id}?tenantId=${activeTenant.id}`, {
        method: "DELETE",
      });
      setRefreshKey((value) => value + 1);
    } catch (exception) {
      setError(exception instanceof Error ? exception.message : "静默规则删除失败。");
    }
  };

  if (!activeTenant) {
    return <EmptyState title="当前账号没有可访问的租户" />;
  }

  return (
    <>
      <PageHeader
        eyebrow="ALERTING"
        title="告警"
        description={`${activeTenant.name} · 规则评估、告警历史、通知与静默`}
        actions={
          <>
            <Button
              variant="contained"
              startIcon={<BellPlus size={17} />}
              onClick={() => {
                setEditingRule(null);
                setRuleDialog(true);
              }}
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
      {loading && rules.length === 0 && <LoadingState label="正在加载告警" />}

      <Paper variant="outlined" sx={{ overflow: "hidden" }}>
        <Tabs
          value={tab}
          onChange={(_, value: number) => setTab(value)}
          variant="scrollable"
          scrollButtons="auto"
          sx={{ px: 1.5, borderBottom: "1px solid", borderColor: "divider" }}
        >
          <Tab icon={<BellRing size={16} />} iconPosition="start" label={`规则 ${rules.length}`} />
          <Tab
            icon={<History size={16} />}
            iconPosition="start"
            label={`历史 ${instances.length}`}
          />
          <Tab icon={<Send size={16} />} iconPosition="start" label={`通知 ${channels.length}`} />
          <Tab
            icon={<VolumeX size={16} />}
            iconPosition="start"
            label={`静默 ${silences.length}`}
          />
        </Tabs>

        {tab === 0 && (
          <RulesTable
            rules={rules}
            onToggle={(rule) => void toggleRule(rule)}
            onEvaluate={(rule) => void evaluate(rule)}
            onEdit={(rule) => {
              setEditingRule(rule);
              setRuleDialog(true);
            }}
            onDelete={(rule) => void deleteRule(rule)}
          />
        )}
        {tab === 1 && <HistoryTable rows={instances} />}
        {tab === 2 && (
          <ChannelsWorkspace
            channels={channels}
            deliveries={deliveries}
            onCreate={() => {
              setEditingChannel(null);
              setChannelDialog(true);
            }}
            onDelete={(channel) => void deleteChannel(channel)}
            onToggle={(channel) => void toggleChannel(channel)}
            onDetail={(channel) => void openChannelDetail(channel)}
            onEdit={(channel) => void editChannel(channel)}
          />
        )}
        {tab === 3 && (
          <SilencesWorkspace
            silences={silences}
            onCreate={() => setSilenceDialog(true)}
            onDelete={(silence) => void deleteSilence(silence)}
          />
        )}
      </Paper>

      <CreateRuleDialog
        open={ruleDialog}
        rule={editingRule}
        channels={channels}
        onClose={() => {
          setRuleDialog(false);
          setEditingRule(null);
        }}
        onCreated={() => {
          setRuleDialog(false);
          setEditingRule(null);
          setRefreshKey((value) => value + 1);
        }}
      />
      <ChannelFormDialog
        open={channelDialog}
        channel={editingChannel}
        onClose={() => {
          setChannelDialog(false);
          setEditingChannel(null);
        }}
        onSaved={() => {
          setChannelDialog(false);
          setEditingChannel(null);
          setRefreshKey((value) => value + 1);
        }}
      />
      <ChannelDetailDialog channel={detailChannel} onClose={() => setDetailChannel(null)} />
      <CreateSilenceDialog
        open={silenceDialog}
        rules={rules}
        onClose={() => setSilenceDialog(false)}
        onCreated={() => {
          setSilenceDialog(false);
          setRefreshKey((value) => value + 1);
        }}
      />
    </>
  );
}

function RulesTable({
  rules,
  onToggle,
  onEvaluate,
  onEdit,
  onDelete,
}: {
  rules: AlertRule[];
  onToggle: (rule: AlertRule) => void;
  onEvaluate: (rule: AlertRule) => void;
  onEdit: (rule: AlertRule) => void;
  onDelete: (rule: AlertRule) => void;
}) {
  if (!rules.length) {
    return (
      <Box sx={{ p: 2 }}>
        <EmptyState title="当前租户还没有告警规则" />
      </Box>
    );
  }

  return (
    <TableContainer>
      <Table size="small" sx={{ minWidth: 1060 }}>
        <TableHead>
          <TableRow>
            <TableCell>规则</TableCell>
            <TableCell>状态</TableCell>
            <TableCell>条件</TableCell>
            <TableCell>最近值</TableCell>
            <TableCell>周期</TableCell>
            <TableCell>最近评估</TableCell>
            <TableCell align="right">操作</TableCell>
          </TableRow>
        </TableHead>
        <TableBody>
          {rules.map((rule) => (
            <TableRow key={rule.id} hover>
              <TableCell>
                <Typography
                  variant="body2"
                  sx={{
                    fontWeight: 650,
                  }}
                >
                  {rule.name}
                </Typography>
                <Stack direction="row" spacing={0.75} sx={{ mt: 0.5 }}>
                  <Chip
                    size="small"
                    variant="outlined"
                    color={severityColor(rule.severity)}
                    label={rule.severity.toUpperCase()}
                  />
                  <Chip
                    size="small"
                    color={rule.enabled ? "success" : "default"}
                    label={rule.enabled ? "ENABLED" : "PAUSED"}
                  />
                </Stack>
              </TableCell>
              <TableCell>
                <Chip
                  size="small"
                  variant="outlined"
                  color={alertStateColor(rule.state)}
                  label={rule.state.toUpperCase()}
                />
                {rule.lastError && (
                  <Typography
                    variant="caption"
                    color="error"
                    sx={{
                      display: "block",
                      mt: 0.5,
                    }}
                  >
                    {rule.lastError}
                  </Typography>
                )}
              </TableCell>
              <TableCell sx={{ fontFamily: "monospace", fontSize: 12 }}>
                value {comparisonLabel(rule.comparison)} {rule.threshold}
                {rule.forSeconds > 0 ? ` · for ${rule.forSeconds}s` : ""}
                {` · repeat ${rule.repeatIntervalSeconds}s`}
              </TableCell>
              <TableCell>{rule.lastValue ?? "—"}</TableCell>
              <TableCell>{rule.periodSeconds}s</TableCell>
              <TableCell>
                {rule.lastEvaluatedAt ? formatTimestamp(rule.lastEvaluatedAt) : "—"}
              </TableCell>
              <TableCell align="right">
                <Tooltip title="立即评估">
                  <IconButton size="small" onClick={() => onEvaluate(rule)} aria-label="立即评估">
                    <Play size={16} />
                  </IconButton>
                </Tooltip>
                <Tooltip title="编辑规则">
                  <IconButton size="small" onClick={() => onEdit(rule)} aria-label="编辑规则">
                    <Pencil size={16} />
                  </IconButton>
                </Tooltip>
                <Button
                  size="small"
                  color={rule.enabled ? "warning" : "primary"}
                  onClick={() => onToggle(rule)}
                >
                  {rule.enabled ? "暂停" : "启用"}
                </Button>
                <Tooltip title="删除规则">
                  <IconButton
                    size="small"
                    color="error"
                    aria-label="删除规则"
                    onClick={() => onDelete(rule)}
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
  );
}

function HistoryTable({ rows }: { rows: AlertInstance[] }) {
  if (!rows.length) {
    return (
      <Box sx={{ p: 2 }}>
        <EmptyState title="还没有告警触发历史" />
      </Box>
    );
  }
  return (
    <TableContainer>
      <Table size="small" sx={{ minWidth: 920 }}>
        <TableHead>
          <TableRow>
            <TableCell>告警</TableCell>
            <TableCell>状态</TableCell>
            <TableCell>值</TableCell>
            <TableCell>开始</TableCell>
            <TableCell>恢复</TableCell>
            <TableCell>摘要</TableCell>
          </TableRow>
        </TableHead>
        <TableBody>
          {rows.map((row) => (
            <TableRow key={row.id} hover>
              <TableCell>
                <Typography
                  variant="body2"
                  sx={{
                    fontWeight: 650,
                  }}
                >
                  {row.ruleName}
                </Typography>
                <Chip
                  size="small"
                  variant="outlined"
                  color={severityColor(row.severity)}
                  label={row.severity.toUpperCase()}
                />
              </TableCell>
              <TableCell>
                <Chip
                  size="small"
                  color={row.status === "firing" ? "error" : "success"}
                  label={row.status.toUpperCase()}
                />
              </TableCell>
              <TableCell>{row.value}</TableCell>
              <TableCell>{formatTimestamp(row.startedAt)}</TableCell>
              <TableCell>{row.resolvedAt ? formatTimestamp(row.resolvedAt) : "—"}</TableCell>
              <TableCell sx={{ maxWidth: 360 }}>{row.summary}</TableCell>
            </TableRow>
          ))}
        </TableBody>
      </Table>
    </TableContainer>
  );
}

function ChannelsWorkspace({
  channels,
  deliveries,
  onCreate,
  onDelete,
  onToggle,
  onDetail,
  onEdit,
}: {
  channels: NotificationChannel[];
  deliveries: NotificationDelivery[];
  onCreate: () => void;
  onDelete: (channel: NotificationChannel) => void;
  onToggle: (channel: NotificationChannel) => void;
  onDetail: (channel: NotificationChannel) => void;
  onEdit: (channel: NotificationChannel) => void;
}) {
  return (
    <>
      <Stack
        direction="row"
        sx={{
          justifyContent: "space-between",
          alignItems: "center",
          p: 1.5,
        }}
      >
        <Typography variant="body2" color="text.secondary">
          Webhook 接收 firing 与 recovered 事件。
        </Typography>
        <Button variant="outlined" startIcon={<Plus size={16} />} onClick={onCreate}>
          新建渠道
        </Button>
      </Stack>
      {!channels.length ? (
        <Box sx={{ p: 2 }}>
          <EmptyState title="还没有通知渠道" />
        </Box>
      ) : (
        <TableContainer>
          <Table size="small" sx={{ minWidth: 760 }}>
            <TableHead>
              <TableRow>
                <TableCell>渠道</TableCell>
                <TableCell>类型</TableCell>
                <TableCell>配置</TableCell>
                <TableCell>状态</TableCell>
                <TableCell>创建时间</TableCell>
                <TableCell align="right">操作</TableCell>
              </TableRow>
            </TableHead>
            <TableBody>
              {channels.map((channel) => (
                <TableRow key={channel.id} hover>
                  <TableCell>{channel.name}</TableCell>
                  <TableCell>{channel.type}</TableCell>
                  <TableCell
                    sx={{
                      maxWidth: 360,
                      overflow: "hidden",
                      textOverflow: "ellipsis",
                      whiteSpace: "nowrap",
                      fontFamily: "monospace",
                      fontSize: 12,
                    }}
                  >
                    {channel.configJson}
                  </TableCell>
                  <TableCell>
                    <Switch
                      size="small"
                      checked={channel.enabled}
                      onChange={() => onToggle(channel)}
                      slotProps={{
                        input: { "aria-label": `启用渠道 ${channel.name}` },
                      }}
                    />
                  </TableCell>
                  <TableCell>{formatTimestamp(channel.createdAt)}</TableCell>
                  <TableCell align="right">
                    <Tooltip title="查看详情">
                      <IconButton
                        size="small"
                        aria-label="查看通知渠道详情"
                        onClick={() => onDetail(channel)}
                      >
                        <Eye size={16} />
                      </IconButton>
                    </Tooltip>
                    <Tooltip title="编辑渠道">
                      <IconButton
                        size="small"
                        aria-label="编辑通知渠道"
                        onClick={() => onEdit(channel)}
                      >
                        <Pencil size={16} />
                      </IconButton>
                    </Tooltip>
                    <IconButton
                      size="small"
                      color="error"
                      aria-label="删除通知渠道"
                      onClick={() => onDelete(channel)}
                    >
                      <Trash2 size={16} />
                    </IconButton>
                  </TableCell>
                </TableRow>
              ))}
            </TableBody>
          </Table>
        </TableContainer>
      )}
      <Stack
        direction="row"
        sx={{
          justifyContent: "space-between",
          alignItems: "center",
          px: 1.5,
          py: 1.25,
          borderTop: "1px solid",
          borderColor: "divider",
        }}
      >
        <Typography variant="h3">最近投递</Typography>
        <Typography variant="caption" color="text.secondary">
          {deliveries.length} 条
        </Typography>
      </Stack>
      {!deliveries.length ? (
        <Box sx={{ p: 2 }}>
          <EmptyState title="还没有通知投递记录" />
        </Box>
      ) : (
        <TableContainer>
          <Table size="small" sx={{ minWidth: 820 }}>
            <TableHead>
              <TableRow>
                <TableCell>时间</TableCell>
                <TableCell>规则</TableCell>
                <TableCell>渠道</TableCell>
                <TableCell>状态</TableCell>
                <TableCell>尝试</TableCell>
                <TableCell>下次重试 / 分组</TableCell>
                <TableCell>错误</TableCell>
              </TableRow>
            </TableHead>
            <TableBody>
              {deliveries.map((delivery) => (
                <TableRow key={delivery.id} hover>
                  <TableCell>{formatTimestamp(delivery.attemptedAt)}</TableCell>
                  <TableCell>{delivery.ruleName}</TableCell>
                  <TableCell>{delivery.channelName ?? "—"}</TableCell>
                  <TableCell>
                    <Chip
                      size="small"
                      variant="outlined"
                      color={
                        delivery.status === "sent"
                          ? "success"
                          : delivery.status === "failed" || delivery.status === "dead_letter"
                            ? "error"
                            : delivery.status === "grouped"
                              ? "info"
                              : "default"
                      }
                      label={delivery.status.toUpperCase()}
                    />
                  </TableCell>
                  <TableCell>{delivery.attemptCount}</TableCell>
                  <TableCell>
                    {delivery.nextAttemptAt
                      ? formatTimestamp(delivery.nextAttemptAt)
                      : delivery.groupedIntoDeliveryId
                        ? `并入 ${delivery.groupedIntoDeliveryId.slice(0, 8)}`
                        : "—"}
                  </TableCell>
                  <TableCell sx={{ maxWidth: 320 }}>{delivery.error ?? "—"}</TableCell>
                </TableRow>
              ))}
            </TableBody>
          </Table>
        </TableContainer>
      )}
    </>
  );
}

function SilencesWorkspace({
  silences,
  onCreate,
  onDelete,
}: {
  silences: AlertSilence[];
  onCreate: () => void;
  onDelete: (silence: AlertSilence) => void;
}) {
  return (
    <>
      <Stack
        direction="row"
        sx={{
          justifyContent: "space-between",
          alignItems: "center",
          p: 1.5,
        }}
      >
        <Typography variant="body2" color="text.secondary">
          静默期内不会触发新告警或恢复通知。
        </Typography>
        <Button variant="outlined" startIcon={<Plus size={16} />} onClick={onCreate}>
          新建静默
        </Button>
      </Stack>
      {!silences.length ? (
        <Box sx={{ p: 2 }}>
          <EmptyState title="还没有静默规则" />
        </Box>
      ) : (
        <TableContainer>
          <Table size="small" sx={{ minWidth: 820 }}>
            <TableHead>
              <TableRow>
                <TableCell>范围</TableCell>
                <TableCell>原因</TableCell>
                <TableCell>开始</TableCell>
                <TableCell>结束</TableCell>
                <TableCell>状态</TableCell>
                <TableCell align="right">操作</TableCell>
              </TableRow>
            </TableHead>
            <TableBody>
              {silences.map((silence) => (
                <TableRow key={silence.id} hover>
                  <TableCell>{silence.ruleName ?? "全部规则"}</TableCell>
                  <TableCell>{silence.reason}</TableCell>
                  <TableCell>{formatTimestamp(silence.startsAt)}</TableCell>
                  <TableCell>{formatTimestamp(silence.endsAt)}</TableCell>
                  <TableCell>
                    <Chip
                      size="small"
                      color={silence.active ? "warning" : "default"}
                      label={silence.active ? "ACTIVE" : "EXPIRED"}
                    />
                  </TableCell>
                  <TableCell align="right">
                    <IconButton
                      size="small"
                      aria-label="删除静默"
                      onClick={() => onDelete(silence)}
                    >
                      <Trash2 size={16} />
                    </IconButton>
                  </TableCell>
                </TableRow>
              ))}
            </TableBody>
          </Table>
        </TableContainer>
      )}
    </>
  );
}

function CreateRuleDialog({
  open,
  rule,
  channels,
  onClose,
  onCreated,
}: {
  open: boolean;
  rule: AlertRule | null;
  channels: NotificationChannel[];
  onClose: () => void;
  onCreated: () => void;
}) {
  const { activeTenant, request } = useAuth();
  const [name, setName] = useState("");
  const [severity, setSeverity] = useState("critical");
  const [period, setPeriod] = useState("60");
  const [forSeconds, setForSeconds] = useState("0");
  const [repeatInterval, setRepeatInterval] = useState("300");
  const [notifyOnResolve, setNotifyOnResolve] = useState(true);
  const [noDataPolicy, setNoDataPolicy] = useState<"ignore" | "notify" | "resolve">("notify");
  const [comparison, setComparison] = useState("gt");
  const [threshold, setThreshold] = useState("0");
  const [querySql, setQuerySql] = useState(
    `SELECT COUNT(*) AS value
FROM opentelemetry_logs
WHERE timestamp >= now() - INTERVAL '10 minute'
  AND severity_text = 'error'`,
  );
  const [selectedChannels, setSelectedChannels] = useState<string[]>([]);
  const [error, setError] = useState("");
  const [saving, setSaving] = useState(false);
  const [dryRunning, setDryRunning] = useState(false);
  const [dryRunResult, setDryRunResult] = useState<AlertDryRunResult | null>(null);

  useEffect(() => {
    if (!open) {
      return;
    }
    setName(rule?.name ?? "");
    setSeverity(rule?.severity ?? "critical");
    setPeriod(String(rule?.periodSeconds ?? 60));
    setForSeconds(String(rule?.forSeconds ?? 0));
    setRepeatInterval(String(rule?.repeatIntervalSeconds ?? 300));
    setNotifyOnResolve(rule?.notifyOnResolve ?? true);
    setNoDataPolicy(rule?.noDataPolicy ?? "notify");
    setComparison(rule?.comparison ?? "gt");
    setThreshold(String(rule?.threshold ?? 0));
    setQuerySql(
      rule?.querySql ??
        `SELECT COUNT(*) AS value
FROM opentelemetry_logs
WHERE timestamp >= now() - INTERVAL '10 minute'
  AND severity_text = 'error'`,
    );
    try {
      setSelectedChannels(rule ? (JSON.parse(rule.notificationChannelsJson) as string[]) : []);
    } catch {
      setSelectedChannels([]);
    }
    setError("");
    setDryRunResult(null);
  }, [open, rule]);

  const payload = () => ({
    tenantId: activeTenant!.id,
    name,
    queryTemplateId: rule?.queryTemplateId ?? "custom.sql",
    variablesJson: rule?.variablesJson ?? "{}",
    severity,
    periodSeconds: Number(period),
    querySql,
    comparison,
    threshold: Number(threshold),
    forSeconds: Number(forSeconds),
    repeatIntervalSeconds: Number(repeatInterval),
    notifyOnResolve,
    noDataPolicy,
    notificationChannelsJson: JSON.stringify(selectedChannels),
    labelsJson: rule?.labelsJson ?? "{}",
  });

  const submit = async () => {
    if (!activeTenant) {
      return;
    }
    setSaving(true);
    setError("");
    try {
      await request<AlertRule>(rule ? `/api/v1/alerts/rules/${rule.id}` : "/api/v1/alerts/rules", {
        method: rule ? "PUT" : "POST",
        body: JSON.stringify(payload()),
      });
      onCreated();
    } catch (exception) {
      setError(exception instanceof Error ? exception.message : "规则创建失败。");
    } finally {
      setSaving(false);
    }
  };

  const dryRun = async () => {
    if (!activeTenant) {
      return;
    }
    setDryRunning(true);
    setError("");
    setDryRunResult(null);
    try {
      setDryRunResult(
        await request<AlertDryRunResult>("/api/v1/alerts/rules/dry-run", {
          method: "POST",
          body: JSON.stringify(payload()),
        }),
      );
    } catch (exception) {
      setError(exception instanceof Error ? exception.message : "试运行失败。");
    } finally {
      setDryRunning(false);
    }
  };

  return (
    <Dialog open={open} onClose={onClose} fullWidth maxWidth="md">
      <DialogTitle>{rule ? "编辑告警规则" : "新建告警规则"}</DialogTitle>
      <DialogContent>
        <Stack spacing={2} sx={{ pt: 1 }}>
          {error && <Alert severity="error">{error}</Alert>}
          {dryRunResult && (
            <Alert severity={dryRunResult.condition ? "warning" : "success"}>
              查询值 {dryRunResult.value ?? "无数据"}，
              {dryRunResult.condition ? "当前条件会触发" : "当前条件未触发"}。
            </Alert>
          )}
          <TextField
            label="规则名称"
            value={name}
            onChange={(event) => setName(event.target.value)}
            autoFocus
            fullWidth
          />
          <Stack direction={{ xs: "column", sm: "row" }} spacing={1.5}>
            <Select
              value={severity}
              onChange={(event) => setSeverity(event.target.value)}
              inputProps={{ "aria-label": "告警级别" }}
              fullWidth
            >
              <MenuItem value="critical">Critical</MenuItem>
              <MenuItem value="warning">Warning</MenuItem>
              <MenuItem value="info">Info</MenuItem>
            </Select>
            <TextField
              label="评估周期（秒）"
              type="number"
              value={period}
              onChange={(event) => setPeriod(event.target.value)}
              fullWidth
            />
            <TextField
              label="持续时间（秒）"
              type="number"
              value={forSeconds}
              onChange={(event) => setForSeconds(event.target.value)}
              fullWidth
            />
            <TextField
              label="重复通知（秒）"
              type="number"
              value={repeatInterval}
              onChange={(event) => setRepeatInterval(event.target.value)}
              fullWidth
            />
          </Stack>
          <TextField
            label="查询 SQL"
            value={querySql}
            onChange={(event) => setQuerySql(event.target.value)}
            multiline
            minRows={7}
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
          <Stack direction={{ xs: "column", sm: "row" }} spacing={1.5}>
            <Select
              value={comparison}
              onChange={(event) => setComparison(event.target.value)}
              inputProps={{ "aria-label": "比较运算符" }}
              sx={{ minWidth: 130 }}
            >
              <MenuItem value="gt">&gt;</MenuItem>
              <MenuItem value="gte">≥</MenuItem>
              <MenuItem value="lt">&lt;</MenuItem>
              <MenuItem value="lte">≤</MenuItem>
              <MenuItem value="eq">=</MenuItem>
              <MenuItem value="neq">≠</MenuItem>
            </Select>
            <TextField
              label="阈值"
              type="number"
              value={threshold}
              onChange={(event) => setThreshold(event.target.value)}
              fullWidth
            />
            <Select
              multiple
              value={selectedChannels}
              onChange={(event) =>
                setSelectedChannels(
                  typeof event.target.value === "string"
                    ? event.target.value.split(",")
                    : event.target.value,
                )
              }
              displayEmpty
              fullWidth
              renderValue={(selected) =>
                selected.length
                  ? selected
                      .map((id) => channels.find((channel) => channel.id === id)?.name ?? id)
                      .join(", ")
                  : "通知渠道"
              }
              inputProps={{ "aria-label": "通知渠道" }}
            >
              {channels.map((channel) => (
                <MenuItem key={channel.id} value={channel.id}>
                  {channel.name}
                </MenuItem>
              ))}
            </Select>
          </Stack>
          <FormControlLabel
            control={
              <Checkbox
                checked={notifyOnResolve}
                onChange={(event) => setNotifyOnResolve(event.target.checked)}
              />
            }
            label="恢复时发送通知"
          />
          <Select
            value={noDataPolicy}
            onChange={(event) =>
              setNoDataPolicy(event.target.value as "ignore" | "notify" | "resolve")
            }
            inputProps={{ "aria-label": "NoData 策略" }}
          >
            <MenuItem value="ignore">NoData：保持状态</MenuItem>
            <MenuItem value="notify">NoData：发送通知</MenuItem>
            <MenuItem value="resolve">NoData：按恢复处理</MenuItem>
          </Select>
        </Stack>
      </DialogContent>
      <DialogActions sx={{ px: 3, pb: 2 }}>
        <Button onClick={onClose}>取消</Button>
        <Button
          startIcon={<FlaskConical size={16} />}
          disabled={dryRunning || querySql.trim().length < 8}
          onClick={() => void dryRun()}
        >
          {dryRunning ? "试运行中" : "试运行"}
        </Button>
        <Button
          variant="contained"
          disabled={saving || name.trim().length < 2 || querySql.trim().length < 8}
          onClick={() => void submit()}
        >
          {saving ? "正在保存" : rule ? "保存修改" : "创建规则"}
        </Button>
      </DialogActions>
    </Dialog>
  );
}

function ChannelFormDialog({
  open,
  channel,
  onClose,
  onSaved,
}: {
  open: boolean;
  channel: NotificationChannel | null;
  onClose: () => void;
  onSaved: () => void;
}) {
  const { activeTenant, request } = useAuth();
  const [name, setName] = useState("");
  const [type, setType] = useState("webhook");
  const [url, setUrl] = useState("");
  const [host, setHost] = useState("");
  const [port, setPort] = useState("587");
  const [from, setFrom] = useState("");
  const [to, setTo] = useState("");
  const [username, setUsername] = useState("");
  const [password, setPassword] = useState("");
  const [secret, setSecret] = useState("");
  const [signingSecret, setSigningSecret] = useState("");
  const [enableSsl, setEnableSsl] = useState("true");
  const [error, setError] = useState("");
  const [saving, setSaving] = useState(false);

  useEffect(() => {
    if (!open) {
      return;
    }
    let config: Record<string, unknown> = {};
    if (channel) {
      try {
        config = JSON.parse(channel.configJson) as Record<string, unknown>;
      } catch {
        config = {};
      }
    }
    setError("");
    setSaving(false);
    setName(channel?.name ?? "");
    setType(channel?.type ?? "webhook");
    setUrl(typeof config.url === "string" ? config.url : "");
    setHost(typeof config.host === "string" ? config.host : "");
    setPort(typeof config.port === "number" ? String(config.port) : "587");
    setFrom(typeof config.from === "string" ? config.from : "");
    setTo(Array.isArray(config.to) ? config.to.join(", ") : "");
    setUsername(typeof config.username === "string" ? config.username : "");
    setPassword(typeof config.password === "string" ? config.password : "");
    setSecret(typeof config.secret === "string" ? config.secret : "");
    setSigningSecret(typeof config.signingSecret === "string" ? config.signingSecret : "");
    setEnableSsl(config.enableSsl === false ? "false" : "true");
  }, [open, channel]);

  const submit = async () => {
    if (!activeTenant) {
      return;
    }
    setSaving(true);
    setError("");
    try {
      await request<NotificationChannel>(
        channel ? `/api/v1/alerts/channels/${channel.id}` : "/api/v1/alerts/channels",
        {
          method: channel ? "PUT" : "POST",
          body: JSON.stringify({
            tenantId: activeTenant.id,
            name,
            type,
            configJson: JSON.stringify(
              type === "email"
                ? {
                    host,
                    port: Number(port),
                    from,
                    to: to
                      .split(",")
                      .map((value) => value.trim())
                      .filter(Boolean),
                    username: username || undefined,
                    password: password || undefined,
                    enableSsl: enableSsl === "true",
                  }
                : {
                    url,
                    secret:
                      type === "dingtalk" || type === "feishu" ? secret || undefined : undefined,
                    signingSecret: type === "webhook" ? signingSecret || undefined : undefined,
                  },
            ),
          }),
        },
      );
      onSaved();
    } catch (exception) {
      setError(exception instanceof Error ? exception.message : "通知渠道保存失败。");
    } finally {
      setSaving(false);
    }
  };

  return (
    <Dialog open={open} onClose={onClose} fullWidth maxWidth="sm">
      <DialogTitle>{channel ? "编辑通知渠道" : "新建通知渠道"}</DialogTitle>
      <DialogContent>
        <Stack spacing={2} sx={{ pt: 1 }}>
          {error && <Alert severity="error">{error}</Alert>}
          <TextField
            label="渠道名称"
            value={name}
            onChange={(event) => setName(event.target.value)}
            autoFocus
            fullWidth
          />
          <Select
            value={type}
            onChange={(event) => setType(event.target.value)}
            inputProps={{ "aria-label": "通知渠道类型" }}
          >
            <MenuItem value="webhook">Webhook</MenuItem>
            <MenuItem value="slack">Slack Webhook</MenuItem>
            <MenuItem value="teams">Microsoft Teams</MenuItem>
            <MenuItem value="dingtalk">钉钉 Webhook</MenuItem>
            <MenuItem value="feishu">飞书 Webhook</MenuItem>
            <MenuItem value="wecom">企业微信机器人</MenuItem>
            <MenuItem value="email">SMTP Email</MenuItem>
          </Select>
          {type === "email" ? (
            <>
              <Stack direction={{ xs: "column", sm: "row" }} spacing={1.5}>
                <TextField
                  label="SMTP 主机"
                  value={host}
                  onChange={(event) => setHost(event.target.value)}
                  fullWidth
                />
                <TextField
                  label="端口"
                  type="number"
                  value={port}
                  onChange={(event) => setPort(event.target.value)}
                  sx={{ width: 130 }}
                />
                <Select
                  value={enableSsl}
                  onChange={(event) => setEnableSsl(event.target.value)}
                  inputProps={{ "aria-label": "SMTP TLS" }}
                  sx={{ minWidth: 110 }}
                >
                  <MenuItem value="true">TLS</MenuItem>
                  <MenuItem value="false">明文</MenuItem>
                </Select>
              </Stack>
              <TextField
                label="发件人"
                value={from}
                onChange={(event) => setFrom(event.target.value)}
                placeholder="alerts@example.com"
                fullWidth
              />
              <TextField
                label="收件人"
                value={to}
                onChange={(event) => setTo(event.target.value)}
                helperText="多个地址用逗号分隔"
                fullWidth
              />
              <Stack direction={{ xs: "column", sm: "row" }} spacing={1.5}>
                <TextField
                  label="SMTP 用户名"
                  value={username}
                  onChange={(event) => setUsername(event.target.value)}
                  helperText={channel ? "留空表示保持原值" : undefined}
                  fullWidth
                />
                <TextField
                  label="SMTP 密码"
                  type="password"
                  value={password}
                  onChange={(event) => setPassword(event.target.value)}
                  helperText={channel ? "留空表示保持原值" : undefined}
                  fullWidth
                />
              </Stack>
            </>
          ) : (
            <>
              <TextField
                label={
                  type === "slack"
                    ? "Slack Webhook URL"
                    : type === "teams"
                      ? "Teams Webhook URL"
                      : type === "dingtalk"
                        ? "钉钉 Webhook URL"
                        : type === "feishu"
                          ? "飞书 Webhook URL"
                          : type === "wecom"
                            ? "企业微信机器人 Webhook URL"
                            : "Webhook URL"
                }
                value={url}
                onChange={(event) => setUrl(event.target.value)}
                placeholder={
                  type === "wecom"
                    ? "https://qyapi.weixin.qq.com/cgi-bin/webhook/send?key=..."
                    : "https://example.com/alerts"
                }
                fullWidth
              />
              {(type === "dingtalk" || type === "feishu") && (
                <TextField
                  label="机器人签名密钥"
                  type="password"
                  value={secret}
                  onChange={(event) => setSecret(event.target.value)}
                  helperText={channel ? "留空表示保持原值" : "填写后自动按对应平台规则追加签名"}
                  fullWidth
                />
              )}
              {type === "webhook" && (
                <TextField
                  label="Webhook HMAC 密钥"
                  type="password"
                  value={signingSecret}
                  onChange={(event) => setSigningSecret(event.target.value)}
                  helperText={
                    channel
                      ? "留空表示保持原值"
                      : "发送 X-Observatory-Timestamp 与 X-Observatory-Signature"
                  }
                  fullWidth
                />
              )}
            </>
          )}
        </Stack>
      </DialogContent>
      <DialogActions sx={{ px: 3, pb: 2 }}>
        <Button onClick={onClose}>取消</Button>
        <Button
          variant="contained"
          disabled={
            saving ||
            name.trim().length < 2 ||
            (type === "email"
              ? !host.trim() || !from.trim() || !to.trim()
              : !url.startsWith("http"))
          }
          onClick={() => void submit()}
        >
          {saving ? "正在保存" : channel ? "保存修改" : "创建渠道"}
        </Button>
      </DialogActions>
    </Dialog>
  );
}

function ChannelDetailDialog({
  channel,
  onClose,
}: {
  channel: NotificationChannel | null;
  onClose: () => void;
}) {
  const [testDialogOpen, setTestDialogOpen] = useState(false);

  const close = () => {
    setTestDialogOpen(false);
    onClose();
  };

  useEffect(() => {
    setTestDialogOpen(false);
  }, [channel]);

  return (
    <>
      <Dialog open={channel !== null} onClose={close} fullWidth maxWidth="sm">
        <DialogTitle>通知渠道详情</DialogTitle>
        <DialogContent>
          {channel && (
            <Stack spacing={1.5} sx={{ pt: 1 }}>
              <Typography variant="body2">名称：{channel.name}</Typography>
              <Typography variant="body2">类型：{channel.type}</Typography>
              <Stack
                direction="row"
                spacing={1}
                sx={{
                  alignItems: "center",
                }}
              >
                <Typography variant="body2">状态：</Typography>
                <Chip
                  size="small"
                  color={channel.enabled ? "success" : "default"}
                  label={channel.enabled ? "已启用" : "已停用"}
                />
              </Stack>
              <Typography variant="body2">
                创建时间：{formatTimestamp(channel.createdAt)}
              </Typography>
              <Typography variant="body2" sx={{ wordBreak: "break-all" }}>
                ID：{channel.id}
              </Typography>
              <Typography variant="body2" color="text.secondary">
                配置
              </Typography>
              <Box
                component="pre"
                sx={{
                  m: 0,
                  p: 1.5,
                  borderRadius: 1,
                  bgcolor: "action.hover",
                  fontSize: 12,
                  overflowX: "auto",
                }}
              >
                {formatChannelConfig(channel.configJson)}
              </Box>
            </Stack>
          )}
        </DialogContent>
        <DialogActions>
          <Button onClick={close}>关闭</Button>
          <Button
            variant="contained"
            startIcon={<FlaskConical size={16} />}
            disabled={!channel?.enabled}
            onClick={() => setTestDialogOpen(true)}
          >
            发送测试消息
          </Button>
        </DialogActions>
      </Dialog>
      <SendTestDialog
        open={testDialogOpen && channel !== null}
        channel={channel}
        onClose={() => setTestDialogOpen(false)}
      />
    </>
  );
}

function SendTestDialog({
  open,
  channel,
  onClose,
}: {
  open: boolean;
  channel: NotificationChannel | null;
  onClose: () => void;
}) {
  const { activeTenant, request } = useAuth();
  const [message, setMessage] = useState("");
  const [sending, setSending] = useState(false);
  const [result, setResult] = useState<{
    severity: "success" | "error";
    message: string;
  } | null>(null);

  useEffect(() => {
    if (!open) {
      return;
    }
    setMessage("");
    setSending(false);
    setResult(null);
  }, [open, channel]);

  const send = async () => {
    if (!activeTenant || !channel) {
      return;
    }
    setSending(true);
    setResult(null);
    try {
      await request<{ channelId: string }>(
        `/api/v1/alerts/channels/${channel.id}/test?tenantId=${activeTenant.id}`,
        {
          method: "POST",
          body: JSON.stringify({ message: message.trim() || null }),
        },
      );
      setResult({ severity: "success", message: "测试消息已发送，请检查渠道是否收到。" });
    } catch (exception) {
      setResult({
        severity: "error",
        message: exception instanceof Error ? exception.message : "测试消息发送失败。",
      });
    } finally {
      setSending(false);
    }
  };

  return (
    <Dialog open={open} onClose={onClose} fullWidth maxWidth="sm">
      <DialogTitle>发送测试消息</DialogTitle>
      <DialogContent>
        <Stack spacing={2} sx={{ pt: 1 }}>
          <Typography variant="body2" color="text.secondary">
            渠道：{channel?.name ?? "—"}
          </Typography>
          <TextField
            label="自定义消息内容"
            value={message}
            onChange={(event) => setMessage(event.target.value)}
            placeholder={
              channel
                ? `${channel.name} 测试消息：通知渠道连通性正常。`
                : "测试消息：通知渠道连通性正常。"
            }
            helperText="留空则使用默认测试消息，最多 500 个字符"
            multiline
            minRows={3}
            autoFocus
            fullWidth
            slotProps={{
              htmlInput: { maxLength: 500 },
            }}
          />
          {result && <Alert severity={result.severity}>{result.message}</Alert>}
        </Stack>
      </DialogContent>
      <DialogActions>
        <Button onClick={onClose}>关闭</Button>
        <Button
          variant="contained"
          startIcon={<FlaskConical size={16} />}
          disabled={sending}
          onClick={() => void send()}
        >
          {sending ? "正在发送" : "发送"}
        </Button>
      </DialogActions>
    </Dialog>
  );
}

function formatChannelConfig(json: string) {
  try {
    return JSON.stringify(JSON.parse(json), null, 2);
  } catch {
    return json;
  }
}

function CreateSilenceDialog({
  open,
  rules,
  onClose,
  onCreated,
}: {
  open: boolean;
  rules: AlertRule[];
  onClose: () => void;
  onCreated: () => void;
}) {
  const { activeTenant, request } = useAuth();
  const [ruleId, setRuleId] = useState("");
  const [reason, setReason] = useState("");
  // oxlint-disable-next-line react/purity -- 弹窗默认时间按打开时刻计算
  const [startsAt, setStartsAt] = useState(toLocalInput(new Date()));
  // oxlint-disable-next-line react/purity -- 弹窗默认结束时间按打开时刻计算
  const [endsAt, setEndsAt] = useState(toLocalInput(new Date(Date.now() + 60 * 60 * 1000)));
  const [error, setError] = useState("");
  const [saving, setSaving] = useState(false);

  const submit = async () => {
    if (!activeTenant) {
      return;
    }
    setSaving(true);
    setError("");
    try {
      await request<AlertSilence>("/api/v1/alerts/silences", {
        method: "POST",
        body: JSON.stringify({
          tenantId: activeTenant.id,
          ruleId: ruleId || null,
          reason,
          startsAt: new Date(startsAt).toISOString(),
          endsAt: new Date(endsAt).toISOString(),
        }),
      });
      setReason("");
      onCreated();
    } catch (exception) {
      setError(exception instanceof Error ? exception.message : "静默创建失败。");
    } finally {
      setSaving(false);
    }
  };

  return (
    <Dialog open={open} onClose={onClose} fullWidth maxWidth="sm">
      <DialogTitle>新建告警静默</DialogTitle>
      <DialogContent>
        <Stack spacing={2} sx={{ pt: 1 }}>
          {error && <Alert severity="error">{error}</Alert>}
          <Select
            value={ruleId}
            onChange={(event) => setRuleId(event.target.value)}
            displayEmpty
            inputProps={{ "aria-label": "告警规则" }}
          >
            <MenuItem value="">全部规则</MenuItem>
            {rules.map((rule) => (
              <MenuItem key={rule.id} value={rule.id}>
                {rule.name}
              </MenuItem>
            ))}
          </Select>
          <TextField
            label="原因"
            value={reason}
            onChange={(event) => setReason(event.target.value)}
            multiline
            minRows={2}
            fullWidth
          />
          <Stack direction={{ xs: "column", sm: "row" }} spacing={1.5}>
            <TextField
              label="开始时间"
              type="datetime-local"
              value={startsAt}
              onChange={(event) => setStartsAt(event.target.value)}
              fullWidth
              slotProps={{
                inputLabel: { shrink: true },
              }}
            />
            <TextField
              label="结束时间"
              type="datetime-local"
              value={endsAt}
              onChange={(event) => setEndsAt(event.target.value)}
              fullWidth
              slotProps={{
                inputLabel: { shrink: true },
              }}
            />
          </Stack>
        </Stack>
      </DialogContent>
      <DialogActions sx={{ px: 3, pb: 2 }}>
        <Button onClick={onClose}>取消</Button>
        <Button
          variant="contained"
          disabled={saving || reason.trim().length < 2}
          onClick={() => void submit()}
        >
          {saving ? "正在保存" : "创建静默"}
        </Button>
      </DialogActions>
    </Dialog>
  );
}

function severityColor(value: string): "error" | "warning" | "default" {
  return value === "critical" ? "error" : value === "warning" ? "warning" : "default";
}

function alertStateColor(value: string): "error" | "warning" | "success" | "default" {
  if (value === "firing") {
    return "error";
  }
  if (value === "pending" || value === "nodata") {
    return "warning";
  }
  if (value === "ok") {
    return "success";
  }
  return "default";
}

function comparisonLabel(value: string) {
  return { gt: ">", gte: "≥", lt: "<", lte: "≤", eq: "=", neq: "≠" }[value] ?? value;
}

function toLocalInput(date: Date) {
  const pad = (value: number) => String(value).padStart(2, "0");
  return `${date.getFullYear()}-${pad(date.getMonth() + 1)}-${pad(date.getDate())}T${pad(
    date.getHours(),
  )}:${pad(date.getMinutes())}`;
}
