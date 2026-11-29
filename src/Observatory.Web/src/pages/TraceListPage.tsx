import { useCallback, useEffect, useMemo, useState, type FormEvent } from "react";
import {
  Autocomplete,
  Box,
  Button,
  Chip,
  Checkbox,
  FormControlLabel,
  IconButton,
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
  Typography
} from "@mui/material";
import { RefreshCw, RotateCcw, Search, Waypoints } from "lucide-react";
import { useNavigate } from "react-router-dom";
import { toQueryString } from "../api/client";
import { useAuth } from "../auth/AuthProvider";
import { PageHeader } from "../components/PageHeader";
import { EmptyState, ErrorState, LoadingState } from "../components/PageState";
import type { TelemetryQueryResult } from "../types";
import { formatDuration, formatTimestamp, timeRange } from "../utils";

export function TraceListPage() {
  const { activeTenant, request } = useAuth();
  const navigate = useNavigate();
  const [service, setService] = useState("checkout");
  const [spanName, setSpanName] = useState("");
  const [spanKind, setSpanKind] = useState("");
  const [errorOnly, setErrorOnly] = useState(false);
  const [hours, setHours] = useState(1);
  const [minDurationMs, setMinDurationMs] = useState("0");
  const [result, setResult] = useState<TelemetryQueryResult | null>(null);
  const [facets, setFacets] = useState<TelemetryQueryResult | null>(null);
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState("");
  const [refreshKey, setRefreshKey] = useState(0);
  const [appliedQueryKey, setAppliedQueryKey] = useState("");
  const queryKey = JSON.stringify([
    activeTenant?.id ?? "",
    service.trim(),
    spanName.trim(),
    spanKind,
    errorOnly,
    minDurationMs,
    hours
  ]);

  const search = useCallback(async () => {
    if (!activeTenant) {
      return;
    }
    const normalizedService = service.trim();
    setLoading(true);
    setError("");
    const range = timeRange(hours);
    try {
      const data = await request<TelemetryQueryResult>(
        `/api/v1/traces${toQueryString({
          tenantId: activeTenant.id,
          service: normalizedService,
          spanName: spanName.trim(),
          spanKind,
          errorOnly: errorOnly ? "true" : undefined,
          minDurationMs: Number(minDurationMs) || 0,
          ...range,
          limit: 200
        })}`
      );
      setResult(data);
      setAppliedQueryKey(queryKey);
    } catch (exception) {
      setResult(null);
      setError(exception instanceof Error ? exception.message : "链路查询失败。");
    } finally {
      setLoading(false);
    }
  }, [
    activeTenant,
    errorOnly,
    hours,
    minDurationMs,
    queryKey,
    request,
    service,
    spanKind,
    spanName
  ]);

  useEffect(() => {
    void search();
  }, [activeTenant?.id, refreshKey]);

  useEffect(() => {
    if (!activeTenant) {
      setFacets(null);
      return;
    }
    let cancelled = false;
    const loadFacets = async () => {
      try {
        const range = timeRange(hours);
        const data = await request<TelemetryQueryResult>(
          `/api/v1/traces/facets${toQueryString({
            tenantId: activeTenant.id,
            ...range
          })}`
        );
        if (!cancelled) {
          setFacets(data);
        }
      } catch {
        if (!cancelled) {
          setFacets(null);
        }
      }
    };
    void loadFacets();
    return () => {
      cancelled = true;
    };
  }, [activeTenant, hours, request, refreshKey]);

  const serviceOptions = useMemo(
    () =>
      [
        ...new Set(
          (facets?.rows ?? [])
            .map((row) => String(row.service_name ?? "").trim())
            .filter(Boolean)
        )
      ].sort((left, right) => left.localeCompare(right)),
    [facets]
  );
  const hasPendingFilterChanges = Boolean(
    appliedQueryKey && appliedQueryKey !== queryKey
  );

  return (
    <>
      <PageHeader
        eyebrow="DISTRIBUTED TRACES"
        title="链路"
        description={`${activeTenant?.name ?? "未选择租户"} · 匹配 Span 列表`}
        actions={
          <Tooltip title="重新查询">
            <IconButton
              aria-label="重新查询"
              onClick={() => setRefreshKey((value) => value + 1)}
              sx={{ border: "1px solid", borderColor: "divider", bgcolor: "background.paper" }}
            >
              <RefreshCw size={18} />
            </IconButton>
          </Tooltip>
        }
      />

      <Paper
        component="form"
        variant="outlined"
        onSubmit={(event: FormEvent) => {
          event.preventDefault();
          if (!service.trim()) {
            setError("请输入服务名。");
            return;
          }
          setRefreshKey((value) => value + 1);
        }}
        sx={{ p: 1.5, borderColor: "divider", mb: 2 }}
      >
        <Stack
          direction={{ xs: "column", md: "row" }}
          spacing={1.25}
          alignItems={{ xs: "stretch", md: "center" }}
        >
          <Autocomplete
            freeSolo
            size="small"
            options={serviceOptions}
            value={service || null}
            inputValue={service}
            onChange={(_, value) => setService(value ?? "")}
            onInputChange={(_, value) => setService(value)}
            sx={{ minWidth: { md: 220 }, flex: { md: "0 1 240px" } }}
            renderInput={(params) => (
              <TextField
                {...params}
                label="服务名"
                placeholder="选择或输入服务"
                inputProps={{
                  ...params.inputProps,
                  "aria-label": "服务名"
                }}
              />
            )}
          />
          <TextField
            label="Span 名称"
            size="small"
            value={spanName}
            onChange={(event) => setSpanName(event.target.value)}
            sx={{ minWidth: { md: 200 } }}
          />
          <Select
            size="small"
            value={hours}
            onChange={(event) => setHours(Number(event.target.value))}
            sx={{ minWidth: 140 }}
            inputProps={{ "aria-label": "时间范围" }}
          >
            <MenuItem value={1}>最近 1 小时</MenuItem>
            <MenuItem value={6}>最近 6 小时</MenuItem>
            <MenuItem value={24}>最近 24 小时</MenuItem>
            <MenuItem value={168}>最近 7 天</MenuItem>
          </Select>
          <Select
            size="small"
            value={spanKind}
            onChange={(event) => setSpanKind(event.target.value)}
            displayEmpty
            sx={{ minWidth: 130 }}
            inputProps={{ "aria-label": "Span 类型" }}
          >
            <MenuItem value="">全部类型</MenuItem>
            <MenuItem value="server">Server</MenuItem>
            <MenuItem value="client">Client</MenuItem>
            <MenuItem value="producer">Producer</MenuItem>
            <MenuItem value="consumer">Consumer</MenuItem>
            <MenuItem value="internal">Internal</MenuItem>
          </Select>
          <TextField
            label="最短耗时 (ms)"
            size="small"
            type="number"
            value={minDurationMs}
            onChange={(event) => setMinDurationMs(event.target.value)}
            sx={{ minWidth: 160 }}
          />
          <FormControlLabel
            control={
              <Checkbox
                checked={errorOnly}
                onChange={(event) => setErrorOnly(event.target.checked)}
              />
            }
            label="仅错误"
          />
          <Typography variant="caption" color="text.secondary">
            {serviceOptions.length
              ? `${serviceOptions.length} 个服务可选`
              : "服务名支持直接输入"}
          </Typography>
          <Box sx={{ flex: 1 }} />
          {hasPendingFilterChanges && (
            <Chip
              size="small"
              color="info"
              variant="outlined"
              label="条件已修改，点击查询生效"
            />
          )}
          <Button
            variant="text"
            startIcon={<RotateCcw size={16} />}
            onClick={() => {
              setService("");
              setSpanName("");
              setSpanKind("");
              setErrorOnly(false);
              setMinDurationMs("0");
              setHours(1);
              setAppliedQueryKey("");
              setResult(null);
              setError("");
            }}
          >
            清空条件
          </Button>
          <Button
            type="submit"
            variant="contained"
            startIcon={<Search size={17} />}
            disabled={loading || !service.trim()}
          >
            查询
          </Button>
        </Stack>
      </Paper>

      {error && <ErrorState message={error} onRetry={() => setRefreshKey((value) => value + 1)} />}
      {loading && !result && <LoadingState label="正在检索链路" />}

      <Paper variant="outlined" sx={{ borderColor: "divider", overflow: "hidden" }}>
        <Stack
          direction="row"
          justifyContent="space-between"
          alignItems="center"
          sx={{ px: 2, py: 1.25, borderBottom: "1px solid", borderColor: "divider" }}
        >
          <Stack direction="row" spacing={1} alignItems="baseline">
            <Typography variant="h3">Trace Table</Typography>
            <Typography variant="caption" color="text.secondary">
              {result?.rows.length ?? 0} 条
            </Typography>
          </Stack>
          <Typography variant="caption" color="text.secondary">
            点击行进入自研瀑布图
          </Typography>
        </Stack>
        {result && result.rows.length === 0 ? (
          <Box sx={{ p: 2 }}>
            <EmptyState title="当前时间窗没有链路" />
          </Box>
        ) : (
          <TableContainer>
            <Table size="small" sx={{ minWidth: 900 }}>
              <TableHead>
                <TableRow>
                  <TableCell>时间</TableCell>
                  <TableCell>匹配 Span</TableCell>
                  <TableCell>服务</TableCell>
                  <TableCell>状态</TableCell>
                  <TableCell align="right">耗时</TableCell>
                  <TableCell>Trace ID</TableCell>
                </TableRow>
              </TableHead>
              <TableBody>
                {result?.rows.map((row, index) => {
                  const traceId = String(row.trace_id ?? "");
                  const isError = String(row.status_code ?? "").toUpperCase() === "ERROR";
                  return (
                    <TableRow
                      key={`${traceId}-${index}`}
                      hover
                      onClick={() => traceId && navigate(`/traces/${encodeURIComponent(traceId)}`)}
                      sx={{ cursor: "pointer" }}
                    >
                      <TableCell sx={{ whiteSpace: "nowrap", fontFamily: "monospace", fontSize: 12 }}>
                        {formatTimestamp(row.timestamp)}
                      </TableCell>
                      <TableCell>
                        <Stack direction="row" spacing={0.75} alignItems="center">
                          <Waypoints size={15} color={isError ? "#b75242" : "#46748b"} />
                          <Typography variant="body2" fontWeight={650}>
                            {String(row.span_name ?? "—")}
                          </Typography>
                        </Stack>
                      </TableCell>
                      <TableCell>{String(row.service_name ?? "—")}</TableCell>
                      <TableCell>
                        <Chip
                          size="small"
                          variant="outlined"
                          color={isError ? "error" : "success"}
                          label={String(row.status_code ?? "UNSET")}
                        />
                      </TableCell>
                      <TableCell align="right" sx={{ fontWeight: 700 }}>
                        {formatDuration(Number(row.duration_nano ?? 0) / 1_000_000)}
                      </TableCell>
                      <TableCell sx={{ fontFamily: "monospace", fontSize: 12 }}>
                        {traceId.slice(0, 16)}
                      </TableCell>
                    </TableRow>
                  );
                })}
              </TableBody>
            </Table>
          </TableContainer>
        )}
      </Paper>
    </>
  );
}

