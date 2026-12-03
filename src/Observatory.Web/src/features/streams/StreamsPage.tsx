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
  Snackbar,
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
  CheckCircle2,
  ClipboardCheck,
  Copy,
  Database,
  Pencil,
  RefreshCw,
  Search,
  Settings2,
  XCircle,
} from "lucide-react";
import { useAuth } from "../../shared/auth/AuthProvider";
import { JsonInline } from "../../shared/components/JsonView";
import { isJsonLike } from "../../shared/jsonHighlight";
import { PageHeader } from "../../shared/components/PageHeader";
import { EmptyState, ErrorState, LoadingState } from "../../shared/components/PageState";
import type { TelemetryQueryResult } from "../../shared/types";
import { formatTimestamp } from "../../shared/utils";

type Stream = {
  name: string;
  displayName: string;
  description: string | null;
  signal: "logs" | "traces" | "metrics";
  fieldCount: number;
  retentionDays: number | null;
  rowCount: number | null;
  dataBytes: number | null;
  fields: StreamField[];
  updatedAt: string | null;
};

type StreamField = {
  name: string;
  dataType: string;
  key: string;
  nullable: boolean;
  semanticType: string;
};

type IngestCheckResponse = {
  tenantId: number;
  steps: Array<{
    step: string;
    passed: boolean;
    message: string;
  }>;
};

type CollectorConfigVersion = {
  id: string;
  version: number;
  checksum: string;
  status: string;
  createdAt: string;
};

type CollectorConfigPreview = {
  config: string;
  sha256: string;
};

export function StreamsPage() {
  const {
    activeTenant,
    tenants,
    setActiveTenantId,
    user,
    request,
    loading: identityLoading,
  } = useAuth();
  const [streams, setStreams] = useState<Stream[]>([]);
  const [filter, setFilter] = useState("");
  const [signalFilter, setSignalFilter] = useState<"all" | Stream["signal"]>("all");
  const [selected, setSelected] = useState<Stream | null>(null);
  const [preview, setPreview] = useState<TelemetryQueryResult | null>(null);
  const [previewLoading, setPreviewLoading] = useState(false);
  const [loading, setLoading] = useState(false);
  const [listError, setListError] = useState("");
  const [toast, setToast] = useState<{
    severity: "success" | "error" | "info";
    message: string;
  } | null>(null);
  const [check, setCheck] = useState<IngestCheckResponse | null>(null);
  const [checking, setChecking] = useState(false);
  const [editing, setEditing] = useState(false);
  const [configOpen, setConfigOpen] = useState(false);
  const [configLoading, setConfigLoading] = useState(false);
  const [configSaving, setConfigSaving] = useState(false);
  const [configPreview, setConfigPreview] = useState<CollectorConfigPreview | null>(null);
  const [configVersions, setConfigVersions] = useState<CollectorConfigVersion[]>([]);
  const [saving, setSaving] = useState(false);
  const [draft, setDraft] = useState({
    displayName: "",
    description: "",
    signal: "logs" as Stream["signal"],
    retentionDays: "30",
  });

  const activeTenantId = activeTenant?.id ?? null;
  const previewAbortRef = useRef<AbortController | null>(null);
  const tenantIdRef = useRef<number | null>(activeTenantId);

  const notify = useCallback((severity: "success" | "error" | "info", message: string) => {
    setToast({ severity, message });
  }, []);

  useEffect(() => {
    tenantIdRef.current = activeTenantId;
    previewAbortRef.current?.abort();
    previewAbortRef.current = null;
    setStreams([]);
    setSelected(null);
    setPreview(null);
    setPreviewLoading(false);
    setEditing(false);
    setCheck(null);
    setConfigOpen(false);
    setConfigPreview(null);
    setConfigVersions([]);
  }, [activeTenantId]);

  useEffect(() => () => previewAbortRef.current?.abort(), []);

  const selectStream = useCallback(
    async (stream: Stream) => {
      if (!activeTenant) {
        return;
      }
      previewAbortRef.current?.abort();
      previewAbortRef.current = null;
      if (!/^[a-z0-9_]+$/i.test(stream.name)) {
        setSelected(stream);
        setPreview(null);
        setPreviewLoading(false);
        notify("error", "该数据流名称包含不受支持的字符，无法执行受控预览。");
        return;
      }

      setSelected(stream);
      setPreview(null);

      const timeField =
        stream.fields.find((field) => field.semanticType?.toUpperCase() === "TIMESTAMP") ??
        stream.fields.find((field) => /^(timestamp|time|ts|greptime_timestamp)$/i.test(field.name));
      if (!timeField) {
        setPreviewLoading(false);
        notify("error", "该数据流没有可识别的时间字段，无法执行受控预览。");
        return;
      }

      const safeTimeField = timeField.name.replace(/[^a-z0-9_]/gi, "");
      if (!safeTimeField) {
        setPreviewLoading(false);
        notify("error", "该数据流的时间字段名称不受支持，无法执行受控预览。");
        return;
      }

      const controller = new AbortController();
      previewAbortRef.current = controller;
      const tenantId = activeTenant.id;
      setPreviewLoading(true);
      try {
        const rows = await request<TelemetryQueryResult>("/api/v1/query/sql", {
          method: "POST",
          signal: controller.signal,
          body: JSON.stringify({
            tenantId,
            sql: `SELECT * FROM ${stream.name}
WHERE ${safeTimeField} >= now() - INTERVAL '1 hour'
LIMIT 25`,
            limit: 25,
          }),
        });
        if (controller.signal.aborted || tenantIdRef.current !== tenantId) {
          return;
        }
        setPreview(rows);
      } catch (exception) {
        if (controller.signal.aborted || tenantIdRef.current !== tenantId) {
          return;
        }
        notify("error", exception instanceof Error ? exception.message : "数据流详情加载失败。");
      } finally {
        if (!controller.signal.aborted) {
          setPreviewLoading(false);
        }
      }
    },
    [activeTenant, notify, request],
  );

  const loadStreams = useCallback(
    async (preferredName?: string) => {
      if (!activeTenant) {
        return;
      }
      const tenantId = activeTenant.id;
      setLoading(true);
      setListError("");
      try {
        const next = await request<Stream[]>(
          `/api/v1/streams?tenantId=${encodeURIComponent(tenantId)}`,
        );
        if (tenantIdRef.current !== tenantId) {
          return;
        }
        setStreams(next);
        if (!next.length) {
          previewAbortRef.current?.abort();
          setSelected(null);
          setPreview(null);
          setPreviewLoading(false);
          return;
        }

        const target = next.find((stream) => stream.name === preferredName) ?? next[0];
        await selectStream(target);
      } catch (exception) {
        if (tenantIdRef.current !== tenantId) {
          return;
        }
        setListError(exception instanceof Error ? exception.message : "数据流加载失败。");
      } finally {
        if (tenantIdRef.current === tenantId) {
          setLoading(false);
        }
      }
    },
    [activeTenant, request, selectStream],
  );

  useEffect(() => {
    void loadStreams();
  }, [loadStreams]);

  const signalCounts = useMemo(() => {
    const counts: Record<"all" | Stream["signal"], number> = {
      all: streams.length,
      logs: 0,
      traces: 0,
      metrics: 0,
    };
    for (const stream of streams) {
      counts[stream.signal] += 1;
    }
    return counts;
  }, [streams]);

  const visible = useMemo(
    () =>
      streams.filter(
        (stream) =>
          (signalFilter === "all" || stream.signal === signalFilter) &&
          `${stream.name} ${stream.displayName} ${stream.description ?? ""}`
            .toLowerCase()
            .includes(filter.trim().toLowerCase()),
      ),
    [filter, signalFilter, streams],
  );

  const catalogLoading = identityLoading || (loading && !streams.length);

  const endpointBase =
    typeof window === "undefined"
      ? ""
      : `${window.location.protocol}//${window.location.hostname}:4318`;

  const openEditor = () => {
    if (!selected) {
      return;
    }
    setDraft({
      displayName: selected.displayName,
      description: selected.description ?? "",
      signal: selected.signal,
      retentionDays: String(selected.retentionDays ?? 30),
    });
    setEditing(true);
  };

  const saveStream = async () => {
    if (!activeTenant || !selected) {
      return;
    }
    const retentionDays = Number(draft.retentionDays);
    if (
      !draft.displayName.trim() ||
      !Number.isInteger(retentionDays) ||
      retentionDays < 1 ||
      retentionDays > 3650
    ) {
      notify("error", "显示名称和保留天数无效。");
      return;
    }

    setSaving(true);
    try {
      const updated = await request<Stream>(
        `/api/v1/streams/${encodeURIComponent(selected.name)}`,
        {
          method: "PUT",
          body: JSON.stringify({
            tenantId: activeTenant.id,
            displayName: draft.displayName.trim(),
            description: draft.description.trim() || null,
            signal: draft.signal,
            retentionDays,
          }),
        },
      );
      setStreams((current) =>
        current.map((stream) => (stream.name === updated.name ? updated : stream)),
      );
      setSelected(updated);
      setEditing(false);
      notify("success", "数据流配置已保存。");
    } catch (exception) {
      notify("error", exception instanceof Error ? exception.message : "数据流配置保存失败。");
    } finally {
      setSaving(false);
    }
  };

  const loadCollectorConfig = async () => {
    setConfigLoading(true);
    try {
      const [preview, versions] = await Promise.all([
        request<CollectorConfigPreview>("/api/v1/ingestion/config-preview"),
        request<CollectorConfigVersion[]>("/api/v1/ingestion/config-versions?limit=50"),
      ]);
      setConfigPreview(preview);
      setConfigVersions(versions);
    } catch (exception) {
      notify("error", exception instanceof Error ? exception.message : "Collector 配置加载失败。");
    } finally {
      setConfigLoading(false);
    }
  };

  const publishCollectorConfig = async () => {
    setConfigSaving(true);
    try {
      await request<CollectorConfigVersion>("/api/v1/ingestion/config-versions", {
        method: "POST",
      });
      await loadCollectorConfig();
      notify("success", "Collector 配置已发布。");
    } catch (exception) {
      notify("error", exception instanceof Error ? exception.message : "Collector 配置发布失败。");
    } finally {
      setConfigSaving(false);
    }
  };

  const activateCollectorConfig = async (version: CollectorConfigVersion) => {
    setConfigSaving(true);
    try {
      await request<CollectorConfigVersion>(
        `/api/v1/ingestion/config-versions/${version.id}/activate`,
        { method: "POST" },
      );
      await loadCollectorConfig();
      notify("success", `Collector 配置 v${version.version} 已激活。`);
    } catch (exception) {
      notify("error", exception instanceof Error ? exception.message : "Collector 配置激活失败。");
    } finally {
      setConfigSaving(false);
    }
  };

  return (
    <>
      <PageHeader
        eyebrow="STREAMS & INGESTION"
        title="数据流"
        description={`${activeTenant?.name ?? "未选择租户"} · 表结构、数据预览与 OTLP 接入`}
        actions={
          <>
            {user?.isPlatformAdmin && (
              <Button
                variant="outlined"
                startIcon={<Settings2 size={17} />}
                onClick={() => {
                  setConfigOpen(true);
                  void loadCollectorConfig();
                }}
              >
                Collector 配置
              </Button>
            )}
            <Button
              variant="outlined"
              startIcon={<ClipboardCheck size={17} />}
              disabled={checking || !activeTenant}
              onClick={() => {
                if (!activeTenant) {
                  return;
                }
                setChecking(true);
                void request<IngestCheckResponse>(`/api/v1/tenants/${activeTenant.id}/ingest-check`)
                  .then(setCheck)
                  .catch((exception: unknown) =>
                    notify(
                      "error",
                      exception instanceof Error ? exception.message : "接入自检失败。",
                    ),
                  )
                  .finally(() => setChecking(false));
              }}
            >
              {checking ? "检查中" : "接入自检"}
            </Button>
            <Button
              variant="outlined"
              startIcon={<RefreshCw size={17} />}
              onClick={() => void loadStreams(selected?.name)}
              disabled={loading}
            >
              刷新
            </Button>
          </>
        }
      />

      {listError && (
        <ErrorState message={listError} onRetry={() => void loadStreams(selected?.name)} />
      )}

      <Paper variant="outlined" sx={{ p: 1.5, mb: 2 }}>
        <Stack direction={{ xs: "column", md: "row" }} spacing={1.25}>
          <Stack
            direction="row"
            spacing={0.5}
            sx={{
              alignItems: "center",
              width: { xs: "100%", md: 240 },
              flexShrink: 0,
            }}
          >
            <TextField
              select
              label="租户标识"
              value={activeTenant?.id ?? ""}
              onChange={(event) => setActiveTenantId(Number(event.target.value))}
              size="small"
              sx={{ flex: 1, minWidth: 0 }}
            >
              {tenants.map((tenant) => (
                <MenuItem key={tenant.id} value={tenant.id}>
                  {tenant.name}
                </MenuItem>
              ))}
            </TextField>
            <Tooltip title="复制租户标识">
              <IconButton
                size="small"
                aria-label="复制租户标识"
                onClick={() =>
                  activeTenant && void navigator.clipboard?.writeText(String(activeTenant.id))
                }
              >
                <Copy size={15} />
              </IconButton>
            </Tooltip>
          </Stack>
          <TextField
            label="OTLP HTTP"
            value={endpointBase}
            size="small"
            fullWidth
            slotProps={{
              input: { readOnly: true },
            }}
          />
          <TextField
            label="本地 OTLP gRPC"
            value={endpointBase.replace(":4318", ":4317")}
            size="small"
            fullWidth
            slotProps={{
              input: { readOnly: true },
            }}
          />
        </Stack>
      </Paper>

      <Box
        sx={{
          display: "grid",
          gridTemplateColumns: { xs: "1fr", lg: "320px minmax(0, 1fr)" },
          gap: 2,
          alignItems: "start",
        }}
      >
        <Paper variant="outlined" sx={{ overflow: "hidden", position: { lg: "sticky" }, top: 76 }}>
          <Box sx={{ p: 1.5, borderBottom: "1px solid", borderColor: "divider" }}>
            <TextField
              size="small"
              fullWidth
              value={filter}
              onChange={(event) => setFilter(event.target.value)}
              placeholder="筛选数据流"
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
            <Stack direction="row" useFlexGap spacing={0.75} sx={{ mt: 1.25, flexWrap: "wrap" }}>
              <SignalFilterChip
                label="全部"
                count={signalCounts.all}
                active={signalFilter === "all"}
                onClick={() => setSignalFilter("all")}
              />
              <SignalFilterChip
                label="LOGS"
                count={signalCounts.logs}
                color="success"
                active={signalFilter === "logs"}
                onClick={() => setSignalFilter("logs")}
              />
              <SignalFilterChip
                label="TRACES"
                count={signalCounts.traces}
                color="info"
                active={signalFilter === "traces"}
                onClick={() => setSignalFilter("traces")}
              />
              <SignalFilterChip
                label="METRICS"
                count={signalCounts.metrics}
                color="warning"
                active={signalFilter === "metrics"}
                onClick={() => setSignalFilter("metrics")}
              />
            </Stack>
          </Box>
          <Stack sx={{ maxHeight: 560, overflowY: "auto", p: 0.75 }}>
            {visible.map((stream) => (
              <Box
                key={stream.name}
                component="button"
                onClick={() => void selectStream(stream)}
                sx={{
                  width: "100%",
                  border: 0,
                  borderRadius: 1,
                  textAlign: "left",
                  bgcolor: selected?.name === stream.name ? "#e3eee9" : "transparent",
                  px: 1.25,
                  py: 1,
                  cursor: "pointer",
                  "&:hover": { bgcolor: "#f2eee5" },
                }}
              >
                <Stack
                  direction="row"
                  spacing={1}
                  sx={{
                    alignItems: "center",
                  }}
                >
                  <Database size={15} color="#2f7565" />
                  <Typography
                    variant="body2"
                    noWrap
                    sx={{
                      fontWeight: 650,
                      flex: 1,
                    }}
                  >
                    {stream.displayName}
                  </Typography>
                  <SignalChip signal={stream.signal} />
                </Stack>
                <Typography
                  variant="caption"
                  color="text.secondary"
                  noWrap
                  sx={{
                    display: "block",
                    mt: 0.25,
                    pl: 3,
                    fontFamily: '"Cascadia Code", Consolas, monospace',
                  }}
                >
                  {stream.name}
                </Typography>
              </Box>
            ))}
            {catalogLoading && (
              <Box sx={{ px: 0.75, py: 0.5 }}>
                <LoadingState label="正在加载数据流" />
              </Box>
            )}
            {!catalogLoading && !visible.length && (
              <Typography variant="caption" color="text.secondary" sx={{ p: 1.5 }}>
                {streams.length
                  ? "没有匹配的数据流。"
                  : "当前租户还没有数据流，接入 OTLP 后会自动出现。"}
              </Typography>
            )}
          </Stack>
        </Paper>

        <Stack spacing={2} sx={{ minWidth: 0 }}>
          <Paper variant="outlined" sx={{ p: 2 }}>
            <Stack
              direction={{ xs: "column", md: "row" }}
              spacing={1.5}
              sx={{
                justifyContent: "space-between",
                alignItems: { xs: "flex-start", md: "center" },
              }}
            >
              <Box sx={{ minWidth: 0 }}>
                <Stack
                  direction="row"
                  spacing={1}
                  useFlexGap
                  sx={{
                    alignItems: "center",
                    flexWrap: "wrap",
                  }}
                >
                  <Typography variant="h3" sx={{ wordBreak: "break-all" }}>
                    {selected?.displayName ?? "选择数据流"}
                  </Typography>
                  {selected && <SignalChip signal={selected.signal} />}
                </Stack>
                <Typography
                  variant="caption"
                  color="text.secondary"
                  sx={{
                    display: "block",
                    mt: 0.35,
                    fontFamily: '"Cascadia Code", Consolas, monospace',
                  }}
                >
                  {selected?.name ?? "—"}
                </Typography>
                {selected?.description && (
                  <Typography variant="body2" color="text.secondary" sx={{ mt: 1 }}>
                    {selected.description}
                  </Typography>
                )}
              </Box>
              {selected && (
                <Button
                  variant="outlined"
                  size="small"
                  startIcon={<Pencil size={15} />}
                  onClick={openEditor}
                >
                  编辑配置
                </Button>
              )}
            </Stack>
            {selected && (
              <Box
                sx={{
                  mt: 1.75,
                  pt: 1.5,
                  borderTop: "1px solid",
                  borderColor: "divider",
                  display: "grid",
                  gridTemplateColumns: {
                    xs: "repeat(2, minmax(0, 1fr))",
                    md: "repeat(4, minmax(0, 1fr))",
                  },
                  gap: 1.25,
                }}
              >
                <StreamStat label="字段" value={String(selected.fieldCount)} />
                <StreamStat
                  label="保留"
                  value={selected.retentionDays ? `${selected.retentionDays} 天` : "未设置"}
                />
                <StreamStat
                  label="行数"
                  value={
                    selected.rowCount === null ? "—" : selected.rowCount.toLocaleString("zh-CN")
                  }
                />
                <StreamStat label="数据量" value={formatBytes(selected.dataBytes)} />
              </Box>
            )}
          </Paper>

          <Paper variant="outlined" sx={{ overflow: "hidden" }}>
            <Stack
              direction="row"
              sx={{
                justifyContent: "space-between",
                alignItems: "center",
                px: 2,
                minHeight: 52,
                borderBottom: "1px solid",
                borderColor: "divider",
              }}
            >
              <Typography variant="h3">字段结构</Typography>
              <Typography variant="caption" color="text.secondary">
                {selected?.fieldCount ?? 0} 个字段
              </Typography>
            </Stack>
            {!selected ? (
              <Box sx={{ p: 2 }}>
                <EmptyState title="选择数据流以查看字段结构" />
              </Box>
            ) : !selected.fields.length ? (
              <Box sx={{ p: 2 }}>
                <EmptyState title="暂无字段信息" />
              </Box>
            ) : (
              <TableContainer sx={{ maxHeight: 360 }}>
                <Table stickyHeader size="small" sx={{ minWidth: 680 }}>
                  <TableHead>
                    <TableRow>
                      <TableCell>字段</TableCell>
                      <TableCell>类型</TableCell>
                      <TableCell>语义</TableCell>
                      <TableCell>键</TableCell>
                      <TableCell>可空</TableCell>
                    </TableRow>
                  </TableHead>
                  <TableBody>
                    {selected.fields.map((field) => (
                      <TableRow key={field.name} hover>
                        <TableCell
                          sx={{
                            fontFamily: '"Cascadia Code", Consolas, monospace',
                            fontSize: 12.5,
                          }}
                        >
                          {field.name}
                        </TableCell>
                        <TableCell>{field.dataType}</TableCell>
                        <TableCell>
                          <Typography variant="caption" color="text.secondary">
                            {field.semanticType || "—"}
                          </Typography>
                        </TableCell>
                        <TableCell>{field.key || "—"}</TableCell>
                        <TableCell>{field.nullable ? "是" : "否"}</TableCell>
                      </TableRow>
                    ))}
                  </TableBody>
                </Table>
              </TableContainer>
            )}
          </Paper>

          <Paper variant="outlined" sx={{ overflow: "hidden" }}>
            <Stack
              direction="row"
              sx={{
                justifyContent: "space-between",
                alignItems: "center",
                px: 2,
                minHeight: 52,
                borderBottom: "1px solid",
                borderColor: "divider",
              }}
            >
              <Typography variant="h3">数据预览</Typography>
              <Typography variant="caption" color="text.secondary">
                {previewLoading ? "加载中" : `${preview?.rows.length ?? 0} 行`}
              </Typography>
            </Stack>
            {previewLoading ? (
              <Box sx={{ p: 2 }}>
                <LoadingState label="正在加载预览" />
              </Box>
            ) : !selected ? (
              <Box sx={{ p: 2 }}>
                <EmptyState title="选择数据流以查看预览" />
              </Box>
            ) : !preview ? (
              <Box sx={{ p: 2 }}>
                <EmptyState
                  title="预览加载失败"
                  description="请重试，或检查该数据流的查询权限。"
                  action={
                    <Button
                      size="small"
                      variant="outlined"
                      onClick={() => void selectStream(selected)}
                    >
                      重试
                    </Button>
                  }
                />
              </Box>
            ) : !preview.rows.length ? (
              <Box sx={{ p: 2 }}>
                <EmptyState title="该数据流暂无数据" />
              </Box>
            ) : (
              <StreamPreview result={preview} />
            )}
          </Paper>
        </Stack>
      </Box>

      <Dialog open={editing} onClose={() => !saving && setEditing(false)} fullWidth maxWidth="sm">
        <DialogTitle>编辑数据流</DialogTitle>
        <DialogContent>
          <Stack spacing={1.5} sx={{ pt: 1 }}>
            <TextField
              label="原始名称"
              value={selected?.name ?? ""}
              size="small"
              fullWidth
              slotProps={{
                input: { readOnly: true },
              }}
            />
            <TextField
              label="显示名称"
              value={draft.displayName}
              onChange={(event) =>
                setDraft((current) => ({ ...current, displayName: event.target.value }))
              }
              size="small"
              fullWidth
              required
            />
            <TextField
              label="描述"
              value={draft.description}
              onChange={(event) =>
                setDraft((current) => ({ ...current, description: event.target.value }))
              }
              size="small"
              fullWidth
              multiline
              minRows={2}
              maxRows={5}
            />
            <TextField
              select
              label="信号类型"
              value={draft.signal}
              onChange={(event) =>
                setDraft((current) => ({
                  ...current,
                  signal: event.target.value as Stream["signal"],
                }))
              }
              size="small"
              fullWidth
            >
              <MenuItem value="logs">日志</MenuItem>
              <MenuItem value="traces">链路</MenuItem>
              <MenuItem value="metrics">指标</MenuItem>
            </TextField>
            <TextField
              label="保留天数"
              value={draft.retentionDays}
              onChange={(event) =>
                setDraft((current) => ({
                  ...current,
                  retentionDays: event.target.value,
                }))
              }
              type="number"
              size="small"
              fullWidth
              helperText="写入 GreptimeDB 表 TTL；可设置 1–3650 天。"
              slotProps={{
                htmlInput: { min: 1, max: 3650, step: 1 },
              }}
            />
          </Stack>
        </DialogContent>
        <DialogActions sx={{ px: 3, pb: 2 }}>
          <Button onClick={() => setEditing(false)} disabled={saving}>
            取消
          </Button>
          <Button variant="contained" onClick={() => void saveStream()} disabled={saving}>
            {saving ? "保存中" : "保存"}
          </Button>
        </DialogActions>
      </Dialog>

      <Dialog open={Boolean(check)} onClose={() => setCheck(null)} fullWidth maxWidth="sm">
        <DialogTitle>接入自检</DialogTitle>
        <DialogContent>
          <Stack spacing={1.25} sx={{ pt: 1 }}>
            {check?.steps.map((step) => (
              <Stack
                key={step.step}
                direction="row"
                spacing={1.25}
                sx={{
                  alignItems: "flex-start",
                  p: 1.25,
                  border: "1px solid",
                  borderColor: "divider",
                  borderRadius: 1,
                }}
              >
                {step.passed ? (
                  <CheckCircle2 size={18} color="#367b5d" />
                ) : (
                  <XCircle size={18} color="#ba4b3c" />
                )}
                <Box>
                  <Typography
                    variant="body2"
                    sx={{
                      fontWeight: 700,
                    }}
                  >
                    {step.step}
                  </Typography>
                  <Typography variant="caption" color="text.secondary">
                    {step.message}
                  </Typography>
                </Box>
              </Stack>
            ))}
          </Stack>
        </DialogContent>
        <DialogActions sx={{ px: 3, pb: 2 }}>
          <Button onClick={() => setCheck(null)}>关闭</Button>
        </DialogActions>
      </Dialog>

      <Dialog
        open={configOpen}
        onClose={() => !configSaving && setConfigOpen(false)}
        fullWidth
        maxWidth="lg"
      >
        <DialogTitle>Collector 配置版本</DialogTitle>
        <DialogContent>
          <Stack spacing={2} sx={{ pt: 1 }}>
            <Stack
              direction={{ xs: "column", sm: "row" }}
              spacing={1}
              sx={{
                alignItems: { xs: "stretch", sm: "center" },
              }}
            >
              <Chip
                size="small"
                color="success"
                label={`ACTIVE v${
                  configVersions.find((version) => version.status === "active")?.version ?? "—"
                }`}
              />
              <Typography
                variant="caption"
                color="text.secondary"
                sx={{ fontFamily: "monospace", wordBreak: "break-all", flex: 1 }}
              >
                {configPreview?.sha256 ?? "正在加载校验值"}
              </Typography>
              <Button
                variant="contained"
                onClick={() => void publishCollectorConfig()}
                disabled={configSaving || configLoading}
              >
                {configSaving ? "处理中" : "发布当前配置"}
              </Button>
            </Stack>

            <TextField
              value={configPreview?.config ?? ""}
              multiline
              minRows={10}
              maxRows={18}
              fullWidth
              slotProps={{
                input: { readOnly: true },

                htmlInput: {
                  style: {
                    fontFamily: '"Cascadia Code", Consolas, monospace',
                    fontSize: 12,
                  },
                },
              }}
            />

            <TableContainer
              sx={{
                maxHeight: 280,
                border: "1px solid",
                borderColor: "divider",
              }}
            >
              <Table stickyHeader size="small">
                <TableHead>
                  <TableRow>
                    <TableCell>版本</TableCell>
                    <TableCell>状态</TableCell>
                    <TableCell>校验值</TableCell>
                    <TableCell>创建时间</TableCell>
                    <TableCell align="right">操作</TableCell>
                  </TableRow>
                </TableHead>
                <TableBody>
                  {configVersions.map((version) => (
                    <TableRow key={version.id} hover>
                      <TableCell>v{version.version}</TableCell>
                      <TableCell>
                        <Chip
                          size="small"
                          color={version.status === "active" ? "success" : "default"}
                          label={version.status.toUpperCase()}
                        />
                      </TableCell>
                      <TableCell
                        sx={{
                          maxWidth: 220,
                          overflow: "hidden",
                          textOverflow: "ellipsis",
                          whiteSpace: "nowrap",
                          fontFamily: "monospace",
                          fontSize: 12,
                        }}
                      >
                        {version.checksum}
                      </TableCell>
                      <TableCell>{formatTimestamp(version.createdAt)}</TableCell>
                      <TableCell align="right">
                        <Button
                          size="small"
                          disabled={configSaving || version.status === "active"}
                          onClick={() => void activateCollectorConfig(version)}
                        >
                          激活
                        </Button>
                      </TableCell>
                    </TableRow>
                  ))}
                </TableBody>
              </Table>
            </TableContainer>
          </Stack>
        </DialogContent>
        <DialogActions sx={{ px: 3, pb: 2 }}>
          <Button onClick={() => setConfigOpen(false)} disabled={configSaving}>
            关闭
          </Button>
        </DialogActions>
      </Dialog>

      <Snackbar
        open={Boolean(toast)}
        autoHideDuration={4000}
        onClose={() => setToast(null)}
        anchorOrigin={{ vertical: "bottom", horizontal: "center" }}
      >
        <Alert
          severity={toast?.severity ?? "info"}
          variant="filled"
          onClose={() => setToast(null)}
          sx={{ width: "100%" }}
        >
          {toast?.message ?? ""}
        </Alert>
      </Snackbar>
    </>
  );
}

function StreamPreview({ result }: { result: TelemetryQueryResult }) {
  const columns = result.columns.length ? result.columns : Object.keys(result.rows[0] ?? {});
  return (
    <TableContainer sx={{ maxHeight: 450 }}>
      <Table stickyHeader size="small" sx={{ minWidth: Math.max(760, columns.length * 150) }}>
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
                    fontSize: 12.5,
                  }}
                >
                  {isJsonLike(row[column]) ? (
                    <JsonInline value={row[column]} />
                  ) : (
                    formatValue(row[column])
                  )}
                </TableCell>
              ))}
            </TableRow>
          ))}
        </TableBody>
      </Table>
    </TableContainer>
  );
}

function SignalFilterChip({
  label,
  count,
  color,
  active,
  onClick,
}: {
  label: string;
  count: number;
  color?: "success" | "info" | "warning";
  active: boolean;
  onClick: () => void;
}) {
  return (
    <Chip
      size="small"
      variant={active ? "filled" : "outlined"}
      color={active ? (color ?? "default") : "default"}
      label={`${label} ${count.toLocaleString("zh-CN")}`}
      onClick={onClick}
      clickable
      aria-pressed={active}
    />
  );
}

function SignalChip({ signal }: { signal: Stream["signal"] }) {
  const labels = { logs: "LOGS", traces: "TRACES", metrics: "METRICS" };
  const colors = { logs: "success", traces: "info", metrics: "warning" } as const;
  return <Chip size="small" variant="outlined" color={colors[signal]} label={labels[signal]} />;
}

function StreamStat({ label, value }: { label: string; value: string }) {
  return (
    <Box>
      <Typography
        variant="caption"
        color="text.secondary"
        sx={{ textTransform: "uppercase", letterSpacing: "0.06em" }}
      >
        {label}
      </Typography>
      <Typography
        variant="body2"
        sx={{
          fontWeight: 650,
          mt: 0.25,
        }}
      >
        {value}
      </Typography>
    </Box>
  );
}

function formatBytes(value: number | null) {
  if (value === null || value === undefined) {
    return "—";
  }
  if (value < 1024) {
    return `${value} B`;
  }
  if (value < 1024 * 1024) {
    return `${(value / 1024).toFixed(1)} KB`;
  }
  if (value < 1024 * 1024 * 1024) {
    return `${(value / 1024 / 1024).toFixed(1)} MB`;
  }
  return `${(value / 1024 / 1024 / 1024).toFixed(2)} GB`;
}

function formatValue(value: unknown) {
  if (value === null || value === undefined || value === "") {
    return "—";
  }
  return typeof value === "object" ? JSON.stringify(value) : String(value);
}
