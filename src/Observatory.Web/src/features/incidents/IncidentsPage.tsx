import { useCallback, useEffect, useRef, useState } from "react";
import {
  Alert,
  Box,
  Button,
  Chip,
  Dialog,
  DialogActions,
  DialogContent,
  DialogTitle,
  Divider,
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
  Tabs,
  TextField,
  Typography,
} from "@mui/material";
import { CheckCircle2, CircleAlert, MessageSquare, Plus, RefreshCw, RotateCcw } from "lucide-react";
import { toQueryString } from "../../shared/api/client";
import { useAuth } from "../../shared/auth/AuthProvider";
import { PageHeader } from "../../shared/components/PageHeader";
import { EmptyState, ErrorState, LoadingState } from "../../shared/components/PageState";
import { formatTimestamp } from "../../shared/utils";

type IncidentSummary = {
  id: string;
  tenantId: string;
  title: string;
  severity: string;
  priority: string;
  status: string;
  source: string;
  labelsJson: string;
  eventCount: number;
  assigneeUserId: string | null;
  watcherCount: number;
  mergedIntoIncidentId: string | null;
  createdAt: string;
  updatedAt: string;
  acknowledgedAt: string | null;
  resolvedAt: string | null;
};

type IncidentEvent = {
  id: number;
  eventType: string;
  message: string;
  actorUserId: string;
  createdAt: string;
};

type IncidentDetail = IncidentSummary & {
  description: string | null;
  createdByUserId: string;
  acknowledgedByUserId: string | null;
  resolvedByUserId: string | null;
  assigneeUserId: string | null;
  mergedIntoIncidentId: string | null;
  closedReason: string | null;
  postmortem: string | null;
  watchers: IncidentMember[];
  events: IncidentEvent[];
};

type IncidentMember = {
  userId: string;
  userName: string;
  displayName: string | null;
  email: string | null;
};

export function IncidentsPage() {
  const { activeTenant, request } = useAuth();
  const [incidents, setIncidents] = useState<IncidentSummary[]>([]);
  const [status, setStatus] = useState("");
  const [severity, setSeverity] = useState("");
  const [priority, setPriority] = useState("");
  const [createOpen, setCreateOpen] = useState(false);
  const [selectedId, setSelectedId] = useState("");
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState("");
  const [refreshKey, setRefreshKey] = useState(0);
  const loadVersion = useRef(0);

  const load = useCallback(async () => {
    if (!activeTenant) {
      return;
    }
    const version = ++loadVersion.current;
    setLoading(true);
    setError("");
    try {
      const rows = await request<IncidentSummary[]>(
        `/api/v1/incidents${toQueryString({
          tenantId: activeTenant.id,
          status,
          severity,
          priority,
        })}`,
      );
      if (version === loadVersion.current) {
        setIncidents(rows);
      }
    } catch (exception) {
      if (version === loadVersion.current) {
        setError(exception instanceof Error ? exception.message : "事件加载失败。");
      }
    } finally {
      if (version === loadVersion.current) {
        setLoading(false);
      }
    }
  }, [activeTenant, priority, request, severity, status]);

  useEffect(() => {
    void load();
  }, [load, refreshKey]);

  return (
    <>
      <PageHeader
        eyebrow="INCIDENT RESPONSE"
        title="事件"
        description={`${activeTenant?.name ?? "未选择租户"} · 告警响应、协作与解决时间线`}
        actions={
          <>
            <Button
              variant="contained"
              startIcon={<Plus size={17} />}
              onClick={() => setCreateOpen(true)}
            >
              新建事件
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

      <Paper variant="outlined" sx={{ p: 1.5, mb: 2 }}>
        <Stack
          direction={{ xs: "column", sm: "row" }}
          spacing={1.25}
          useFlexGap
          sx={{
            alignItems: { xs: "stretch", sm: "center" },
            flexWrap: "wrap",
          }}
        >
          <Select
            size="small"
            value={status}
            onChange={(event) => setStatus(event.target.value)}
            displayEmpty
            sx={{ minWidth: 160 }}
            inputProps={{ "aria-label": "事件状态" }}
          >
            <MenuItem value="">全部状态</MenuItem>
            <MenuItem value="open">Open</MenuItem>
            <MenuItem value="acknowledged">Acknowledged</MenuItem>
            <MenuItem value="resolved">Resolved</MenuItem>
          </Select>
          <Select
            size="small"
            value={severity}
            onChange={(event) => setSeverity(event.target.value)}
            displayEmpty
            sx={{ minWidth: 160 }}
            inputProps={{ "aria-label": "严重级别" }}
          >
            <MenuItem value="">全部级别</MenuItem>
            <MenuItem value="critical">Critical</MenuItem>
            <MenuItem value="warning">Warning</MenuItem>
            <MenuItem value="info">Info</MenuItem>
          </Select>
          <Select
            size="small"
            value={priority}
            onChange={(event) => setPriority(event.target.value)}
            displayEmpty
            sx={{ minWidth: 140 }}
            inputProps={{ "aria-label": "优先级" }}
          >
            <MenuItem value="">全部优先级</MenuItem>
            <MenuItem value="P1">P1</MenuItem>
            <MenuItem value="P2">P2</MenuItem>
            <MenuItem value="P3">P3</MenuItem>
            <MenuItem value="P4">P4</MenuItem>
          </Select>
          {status && (
            <Chip
              size="small"
              label={`状态 ${incidentStatusLabel(status)}`}
              onDelete={() => setStatus("")}
            />
          )}
          {severity && (
            <Chip
              size="small"
              label={`级别 ${incidentSeverityLabel(severity)}`}
              onDelete={() => setSeverity("")}
            />
          )}
          {priority && (
            <Chip size="small" label={`优先级 ${priority}`} onDelete={() => setPriority("")} />
          )}
          <Box sx={{ flex: 1 }} />
          <Button
            variant="text"
            startIcon={<RotateCcw size={16} />}
            disabled={!status && !severity && !priority}
            onClick={() => {
              setStatus("");
              setSeverity("");
              setPriority("");
            }}
          >
            清空条件
          </Button>
          <Chip
            variant="outlined"
            color={incidents.some((item) => item.status !== "resolved") ? "warning" : "success"}
            label={`${incidents.filter((item) => item.status !== "resolved").length} 个未解决`}
          />
        </Stack>
      </Paper>

      {error && <ErrorState message={error} onRetry={() => setRefreshKey((value) => value + 1)} />}
      {loading && incidents.length === 0 && <LoadingState label="正在加载事件" />}

      <Paper variant="outlined" sx={{ overflow: "hidden" }}>
        {!incidents.length && !loading ? (
          <Box sx={{ p: 2 }}>
            <EmptyState title="当前筛选条件没有事件" />
          </Box>
        ) : (
          <TableContainer>
            <Table size="small" sx={{ minWidth: 900 }}>
              <TableHead>
                <TableRow>
                  <TableCell>事件</TableCell>
                  <TableCell>级别</TableCell>
                  <TableCell>优先级</TableCell>
                  <TableCell>状态</TableCell>
                  <TableCell>负责人 / 关注</TableCell>
                  <TableCell>来源</TableCell>
                  <TableCell>活动</TableCell>
                  <TableCell>更新时间</TableCell>
                </TableRow>
              </TableHead>
              <TableBody>
                {incidents.map((incident) => (
                  <TableRow
                    key={incident.id}
                    hover
                    onClick={() => setSelectedId(incident.id)}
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
                        <CircleAlert
                          size={17}
                          color={incident.severity === "critical" ? "#ba4b3c" : "#b47b24"}
                        />
                        <Typography
                          variant="body2"
                          sx={{
                            fontWeight: 650,
                          }}
                        >
                          {incident.title}
                        </Typography>
                      </Stack>
                    </TableCell>
                    <TableCell>
                      <Chip size="small" label={incident.priority} />
                    </TableCell>
                    <TableCell>
                      <Chip
                        size="small"
                        variant="outlined"
                        color={severityColor(incident.severity)}
                        label={incident.severity.toUpperCase()}
                      />
                    </TableCell>
                    <TableCell>
                      {incident.assigneeUserId ? incident.assigneeUserId.slice(0, 8) : "未指派"}
                      {` · ${incident.watcherCount} 关注`}
                    </TableCell>
                    <TableCell>
                      <Chip
                        size="small"
                        variant="outlined"
                        color={statusColor(incident.status)}
                        label={incident.status.toUpperCase()}
                      />
                    </TableCell>
                    <TableCell>{incident.source}</TableCell>
                    <TableCell>{incident.eventCount}</TableCell>
                    <TableCell>{formatTimestamp(incident.updatedAt)}</TableCell>
                  </TableRow>
                ))}
              </TableBody>
            </Table>
          </TableContainer>
        )}
      </Paper>

      <IncidentDetailDialog
        incidentId={selectedId}
        onClose={() => setSelectedId("")}
        onChanged={() => setRefreshKey((value) => value + 1)}
      />
      <CreateIncidentDialog
        open={createOpen}
        onClose={() => setCreateOpen(false)}
        onCreated={(incidentId) => {
          setCreateOpen(false);
          setRefreshKey((value) => value + 1);
          setSelectedId(incidentId);
        }}
      />
    </>
  );
}

function IncidentDetailDialog({
  incidentId,
  onClose,
  onChanged,
}: {
  incidentId: string;
  onClose: () => void;
  onChanged: () => void;
}) {
  const { activeTenant, request } = useAuth();
  const [incident, setIncident] = useState<IncidentDetail | null>(null);
  const [loading, setLoading] = useState(false);
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState("");
  const [comment, setComment] = useState("");
  const [tab, setTab] = useState(0);
  const [members, setMembers] = useState<IncidentMember[]>([]);
  const [assigneeUserId, setAssigneeUserId] = useState("");
  const [priority, setPriority] = useState("P3");
  const [watcherIds, setWatcherIds] = useState<string[]>([]);
  const [postmortem, setPostmortem] = useState("");
  const [closedReason, setClosedReason] = useState("");
  const [mergeTargetId, setMergeTargetId] = useState("");

  const load = useCallback(async () => {
    if (!incidentId || !activeTenant) {
      return;
    }
    setLoading(true);
    setError("");
    try {
      const [nextIncident, nextMembers] = await Promise.all([
        request<IncidentDetail>(`/api/v1/incidents/${incidentId}?tenantId=${activeTenant.id}`),
        request<IncidentMember[]>(`/api/v1/incidents/members?tenantId=${activeTenant.id}`),
      ]);
      setIncident(nextIncident);
      setMembers(nextMembers);
      setAssigneeUserId(nextIncident.assigneeUserId ?? "");
      setPriority(nextIncident.priority);
      setWatcherIds(nextIncident.watchers.map((item) => item.userId));
      setPostmortem(nextIncident.postmortem ?? "");
      setClosedReason(nextIncident.closedReason ?? "");
    } catch (exception) {
      setError(exception instanceof Error ? exception.message : "事件详情加载失败。");
    } finally {
      setLoading(false);
    }
  }, [activeTenant, incidentId, request]);

  useEffect(() => {
    if (incidentId) {
      void load();
    } else {
      setIncident(null);
      setComment("");
      setTab(0);
    }
  }, [incidentId, load]);

  const changeStatus = async (nextStatus: string, message?: string) => {
    if (!activeTenant || !incident) {
      return;
    }
    setSaving(true);
    setError("");
    try {
      const updated = await request<IncidentDetail>(`/api/v1/incidents/${incident.id}/status`, {
        method: "PATCH",
        body: JSON.stringify({
          tenantId: activeTenant.id,
          status: nextStatus,
          message,
          closedReason:
            nextStatus === "resolved"
              ? (window.prompt("关闭原因", closedReason || "问题已恢复") ?? message)
              : undefined,
        }),
      });
      setIncident(updated);
      onChanged();
    } catch (exception) {
      setError(exception instanceof Error ? exception.message : "事件状态更新失败。");
    } finally {
      setSaving(false);
    }
  };

  const saveCollaboration = async () => {
    if (!activeTenant || !incident) {
      return;
    }
    setSaving(true);
    setError("");
    try {
      const updated = await request<IncidentDetail>(
        `/api/v1/incidents/${incident.id}/collaboration`,
        {
          method: "PATCH",
          body: JSON.stringify({
            tenantId: activeTenant.id,
            assigneeUserId: assigneeUserId || null,
            priority,
            watcherUserIds: watcherIds,
            postmortem,
            closedReason,
          }),
        },
      );
      setIncident(updated);
      onChanged();
    } catch (exception) {
      setError(exception instanceof Error ? exception.message : "协作信息保存失败。");
    } finally {
      setSaving(false);
    }
  };

  const mergeIncident = async () => {
    if (!activeTenant || !incident || !mergeTargetId) {
      return;
    }
    setSaving(true);
    try {
      await request<IncidentDetail>(`/api/v1/incidents/${incident.id}/merge`, {
        method: "POST",
        body: JSON.stringify({
          tenantId: activeTenant.id,
          targetIncidentId: mergeTargetId,
          message: "重复事件合并",
        }),
      });
      onChanged();
      onClose();
    } catch (exception) {
      setError(exception instanceof Error ? exception.message : "事件合并失败。");
    } finally {
      setSaving(false);
    }
  };

  const addComment = async () => {
    if (!activeTenant || !incident || !comment.trim()) {
      return;
    }
    setSaving(true);
    setError("");
    try {
      const updated = await request<IncidentDetail>(`/api/v1/incidents/${incident.id}/comments`, {
        method: "POST",
        body: JSON.stringify({
          tenantId: activeTenant.id,
          message: comment,
        }),
      });
      setIncident(updated);
      setComment("");
      onChanged();
    } catch (exception) {
      setError(exception instanceof Error ? exception.message : "评论提交失败。");
    } finally {
      setSaving(false);
    }
  };

  return (
    <Dialog open={Boolean(incidentId)} onClose={onClose} fullWidth maxWidth="md">
      <DialogTitle>
        <Stack
          direction="row"
          spacing={2}
          sx={{
            justifyContent: "space-between",
            alignItems: "center",
          }}
        >
          <Box sx={{ minWidth: 0 }}>
            <Typography variant="h3" noWrap>
              {incident?.title ?? "事件详情"}
            </Typography>
            {incident && (
              <Stack direction="row" spacing={0.75} sx={{ mt: 0.75 }}>
                <Chip
                  size="small"
                  color={severityColor(incident.severity)}
                  label={incident.severity.toUpperCase()}
                />
                <Chip size="small" label={incident.priority} />
                <Chip
                  size="small"
                  variant="outlined"
                  color={statusColor(incident.status)}
                  label={incident.status.toUpperCase()}
                />
              </Stack>
            )}
          </Box>
          {incident && (
            <Stack direction="row" spacing={1}>
              {incident.status === "open" && (
                <Button
                  size="small"
                  variant="outlined"
                  disabled={saving}
                  onClick={() => void changeStatus("acknowledged")}
                >
                  确认
                </Button>
              )}
              {incident.status !== "resolved" ? (
                <Button
                  size="small"
                  variant="contained"
                  startIcon={<CheckCircle2 size={16} />}
                  disabled={saving}
                  onClick={() => void changeStatus("resolved")}
                >
                  解决
                </Button>
              ) : (
                <Button
                  size="small"
                  variant="outlined"
                  startIcon={<RotateCcw size={16} />}
                  disabled={saving}
                  onClick={() => void changeStatus("open")}
                >
                  重新打开
                </Button>
              )}
            </Stack>
          )}
        </Stack>
      </DialogTitle>
      <DialogContent dividers>
        {error && (
          <Alert severity="error" sx={{ mb: 2 }}>
            {error}
          </Alert>
        )}
        {loading && !incident && <LoadingState label="正在加载事件时间线" />}
        {incident && (
          <Stack spacing={2}>
            {incident.description && (
              <Typography variant="body2" sx={{ whiteSpace: "pre-wrap" }}>
                {incident.description}
              </Typography>
            )}
            <Stack
              direction="row"
              spacing={2}
              useFlexGap
              sx={{
                flexWrap: "wrap",
              }}
            >
              <Meta label="创建时间" value={formatTimestamp(incident.createdAt)} />
              <Meta
                label="确认时间"
                value={incident.acknowledgedAt ? formatTimestamp(incident.acknowledgedAt) : "—"}
              />
              <Meta
                label="解决时间"
                value={incident.resolvedAt ? formatTimestamp(incident.resolvedAt) : "—"}
              />
              <Meta
                label="负责人"
                value={
                  members.find((member) => member.userId === incident.assigneeUserId)
                    ?.displayName ??
                  members.find((member) => member.userId === incident.assigneeUserId)?.userName ??
                  "未指派"
                }
              />
            </Stack>
            <Divider />
            <Tabs value={tab} onChange={(_, value: number) => setTab(value)}>
              <Tab label="时间线" />
              <Tab label="标签" />
              <Tab label="协作与复盘" />
            </Tabs>
            {tab === 0 ? (
              <Stack spacing={0}>
                {incident.events.map((event, index) => (
                  <Stack key={event.id} direction="row" spacing={1.5}>
                    <Stack
                      sx={{
                        alignItems: "center",
                        width: 24,
                        flexShrink: 0,
                      }}
                    >
                      <Box
                        sx={{
                          width: 9,
                          height: 9,
                          mt: 0.8,
                          borderRadius: "50%",
                          bgcolor: event.eventType === "comment" ? "#46748b" : "#2f7565",
                        }}
                      />
                      {index < incident.events.length - 1 && (
                        <Box sx={{ width: 1, flex: 1, minHeight: 36, bgcolor: "divider" }} />
                      )}
                    </Stack>
                    <Box sx={{ pb: 1.75, minWidth: 0, flex: 1 }}>
                      <Stack
                        direction="row"
                        spacing={1}
                        sx={{
                          justifyContent: "space-between",
                        }}
                      >
                        <Typography
                          variant="body2"
                          sx={{
                            fontWeight: 650,
                          }}
                        >
                          {eventLabel(event.eventType)}
                        </Typography>
                        <Typography variant="caption" color="text.secondary">
                          {formatTimestamp(event.createdAt)}
                        </Typography>
                      </Stack>
                      <Typography variant="body2" color="text.secondary" sx={{ mt: 0.4 }}>
                        {event.message}
                      </Typography>
                    </Box>
                  </Stack>
                ))}
              </Stack>
            ) : tab === 1 ? (
              <Box
                component="pre"
                sx={{
                  m: 0,
                  p: 1.5,
                  bgcolor: "#f3f0e8",
                  borderRadius: 1,
                  fontSize: 12.5,
                  overflow: "auto",
                }}
              >
                {JSON.stringify(JSON.parse(incident.labelsJson || "{}"), null, 2)}
              </Box>
            ) : (
              <Stack spacing={2}>
                <Stack direction={{ xs: "column", sm: "row" }} spacing={1.5}>
                  <Select
                    value={assigneeUserId}
                    onChange={(event) => setAssigneeUserId(event.target.value)}
                    displayEmpty
                    fullWidth
                    inputProps={{ "aria-label": "事件负责人" }}
                  >
                    <MenuItem value="">未指派</MenuItem>
                    {members.map((member) => (
                      <MenuItem key={member.userId} value={member.userId}>
                        {member.displayName || member.userName}
                      </MenuItem>
                    ))}
                  </Select>
                  <Select
                    value={priority}
                    onChange={(event) => setPriority(event.target.value)}
                    sx={{ minWidth: 120 }}
                    inputProps={{ "aria-label": "事件优先级" }}
                  >
                    <MenuItem value="P1">P1</MenuItem>
                    <MenuItem value="P2">P2</MenuItem>
                    <MenuItem value="P3">P3</MenuItem>
                    <MenuItem value="P4">P4</MenuItem>
                  </Select>
                </Stack>
                <Select
                  multiple
                  value={watcherIds}
                  onChange={(event) =>
                    setWatcherIds(
                      typeof event.target.value === "string"
                        ? event.target.value.split(",")
                        : event.target.value,
                    )
                  }
                  displayEmpty
                  renderValue={(selected) =>
                    selected.length ? `${selected.length} 位关注人` : "添加关注人"
                  }
                  inputProps={{ "aria-label": "事件关注人" }}
                >
                  {members.map((member) => (
                    <MenuItem key={member.userId} value={member.userId}>
                      {member.displayName || member.userName}
                    </MenuItem>
                  ))}
                </Select>
                <TextField
                  label="关闭原因"
                  value={closedReason}
                  onChange={(event) => setClosedReason(event.target.value)}
                  fullWidth
                />
                <TextField
                  label="复盘 / Postmortem"
                  value={postmortem}
                  onChange={(event) => setPostmortem(event.target.value)}
                  multiline
                  minRows={5}
                  fullWidth
                />
                <Button
                  variant="contained"
                  disabled={saving}
                  onClick={() => void saveCollaboration()}
                >
                  保存协作信息
                </Button>
                <Divider />
                <Stack direction={{ xs: "column", sm: "row" }} spacing={1}>
                  <TextField
                    label="合并到事件 ID"
                    value={mergeTargetId}
                    onChange={(event) => setMergeTargetId(event.target.value)}
                    fullWidth
                  />
                  <Button
                    variant="outlined"
                    color="warning"
                    disabled={saving || !mergeTargetId}
                    onClick={() => void mergeIncident()}
                  >
                    合并重复事件
                  </Button>
                </Stack>
              </Stack>
            )}
            <Divider />
            <Stack direction={{ xs: "column", sm: "row" }} spacing={1}>
              <TextField
                size="small"
                value={comment}
                onChange={(event) => setComment(event.target.value)}
                placeholder="添加评论"
                fullWidth
                multiline
                maxRows={4}
              />
              <Button
                variant="outlined"
                startIcon={<MessageSquare size={16} />}
                disabled={saving || !comment.trim()}
                onClick={() => void addComment()}
              >
                提交
              </Button>
            </Stack>
          </Stack>
        )}
      </DialogContent>
      <DialogActions sx={{ px: 3, pb: 2 }}>
        <Button onClick={onClose}>关闭</Button>
      </DialogActions>
    </Dialog>
  );
}

function CreateIncidentDialog({
  open,
  onClose,
  onCreated,
}: {
  open: boolean;
  onClose: () => void;
  onCreated: (incidentId: string) => void;
}) {
  const { activeTenant, request } = useAuth();
  const [title, setTitle] = useState("");
  const [description, setDescription] = useState("");
  const [severity, setSeverity] = useState("warning");
  const [priority, setPriority] = useState("P3");
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState("");

  const submit = async () => {
    if (!activeTenant) {
      return;
    }
    setSaving(true);
    setError("");
    try {
      const created = await request<IncidentDetail>("/api/v1/incidents", {
        method: "POST",
        body: JSON.stringify({
          tenantId: activeTenant.id,
          title,
          description,
          severity,
          priority,
          labelsJson: "{}",
        }),
      });
      setTitle("");
      setDescription("");
      onCreated(created.id);
    } catch (exception) {
      setError(exception instanceof Error ? exception.message : "事件创建失败。");
    } finally {
      setSaving(false);
    }
  };

  return (
    <Dialog open={open} onClose={onClose} fullWidth maxWidth="sm">
      <DialogTitle>新建事件</DialogTitle>
      <DialogContent>
        <Stack spacing={2} sx={{ pt: 1 }}>
          {error && <Alert severity="error">{error}</Alert>}
          <TextField
            label="标题"
            value={title}
            onChange={(event) => setTitle(event.target.value)}
            autoFocus
            fullWidth
          />
          <Select
            value={priority}
            onChange={(event) => setPriority(event.target.value)}
            inputProps={{ "aria-label": "优先级" }}
          >
            <MenuItem value="P1">P1 · 紧急</MenuItem>
            <MenuItem value="P2">P2 · 高</MenuItem>
            <MenuItem value="P3">P3 · 中</MenuItem>
            <MenuItem value="P4">P4 · 低</MenuItem>
          </Select>
          <TextField
            label="描述"
            value={description}
            onChange={(event) => setDescription(event.target.value)}
            multiline
            minRows={4}
            fullWidth
          />
          <Select
            value={severity}
            onChange={(event) => setSeverity(event.target.value)}
            inputProps={{ "aria-label": "严重级别" }}
          >
            <MenuItem value="critical">Critical</MenuItem>
            <MenuItem value="warning">Warning</MenuItem>
            <MenuItem value="info">Info</MenuItem>
          </Select>
        </Stack>
      </DialogContent>
      <DialogActions sx={{ px: 3, pb: 2 }}>
        <Button onClick={onClose}>取消</Button>
        <Button
          variant="contained"
          disabled={saving || title.trim().length < 2 || !activeTenant}
          onClick={() => void submit()}
        >
          {saving ? "正在创建" : "创建事件"}
        </Button>
      </DialogActions>
    </Dialog>
  );
}

function Meta({ label, value }: { label: string; value: string }) {
  return (
    <Box>
      <Typography variant="caption" color="text.secondary">
        {label}
      </Typography>
      <Typography
        variant="body2"
        sx={{
          fontWeight: 650,
        }}
      >
        {value}
      </Typography>
    </Box>
  );
}

function statusColor(value: string): "error" | "warning" | "success" | "default" {
  if (value === "open") {
    return "error";
  }
  if (value === "acknowledged") {
    return "warning";
  }
  if (value === "resolved") {
    return "success";
  }
  return "default";
}

function severityColor(value: string): "error" | "warning" | "default" {
  if (value === "critical") {
    return "error";
  }
  if (value === "warning") {
    return "warning";
  }
  return "default";
}

function incidentStatusLabel(value: string) {
  return value === "acknowledged" ? "Acknowledged" : value.charAt(0).toUpperCase() + value.slice(1);
}

function incidentSeverityLabel(value: string) {
  return value.charAt(0).toUpperCase() + value.slice(1);
}

function eventLabel(value: string) {
  if (value === "comment") {
    return "评论";
  }
  if (value === "created") {
    return "创建";
  }
  if (value === "status.acknowledged") {
    return "确认";
  }
  if (value === "status.resolved") {
    return "解决";
  }
  if (value === "status.open") {
    return "重新打开";
  }
  return value;
}
