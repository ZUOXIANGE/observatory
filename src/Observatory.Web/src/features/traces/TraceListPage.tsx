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
  Typography,
} from "@mui/material";
import { RefreshCw, RotateCcw, Search, Waypoints } from "lucide-react";
import { useNavigate, useSearchParams } from "react-router-dom";
import { toQueryString } from "../../shared/api/client";
import { useAuth } from "../../shared/auth/AuthProvider";
import { PageHeader } from "../../shared/components/PageHeader";
import { EmptyState, ErrorState, LoadingState } from "../../shared/components/PageState";
import { SavedSearchBar } from "../../shared/components/SavedSearchBar";
import { TimeRangePicker } from "../../shared/components/TimeRangePicker";
import {
  defaultTimeRange,
  readTimeRangeFromDefinition,
  readTimeRangeFromParams,
  resolveTimeRange,
  timeRangeToHours,
  type TimeRange,
} from "../../shared/timeRange";
import type { TelemetryQueryResult } from "../../shared/types";
import { formatDuration, formatTimestamp } from "../../shared/utils";

export function TraceListPage() {
  const { activeTenant, request } = useAuth();
  const navigate = useNavigate();
  const [searchParams] = useSearchParams();
  const [service, setService] = useState(() => searchParams.get("service") ?? "");
  const [traceId, setTraceId] = useState(() => searchParams.get("traceId") ?? "");
  const [tagSearch, setTagSearch] = useState("");
  const [attributeKey, setAttributeKey] = useState("");
  const [attributeValue, setAttributeValue] = useState("");
  const [resourceKey, setResourceKey] = useState("");
  const [resourceValue, setResourceValue] = useState("");
  const [spanName, setSpanName] = useState("");
  const [spanKind, setSpanKind] = useState("");
  const [errorOnly, setErrorOnly] = useState(() => searchParams.get("errorOnly") === "true");
  const [timeRange, setTimeRange] = useState<TimeRange>(() =>
    readTimeRangeFromParams(searchParams),
  );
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
    traceId.trim(),
    tagSearch.trim(),
    attributeKey.trim(),
    attributeValue.trim(),
    resourceKey.trim(),
    resourceValue.trim(),
    spanName.trim(),
    spanKind,
    errorOnly,
    minDurationMs,
    timeRange,
  ]);

  const search = useCallback(async () => {
    if (!activeTenant) {
      return;
    }
    const normalizedService = service.trim();
    setLoading(true);
    setError("");
    const range = resolveTimeRange(timeRange);
    try {
      const data = await request<TelemetryQueryResult>(
        `/api/v1/traces${toQueryString({
          tenantId: activeTenant.id,
          service: normalizedService,
          traceId: traceId.trim() || undefined,
          search: tagSearch.trim() || undefined,
          attributeKey: attributeKey.trim() || undefined,
          attributeValue: attributeValue.trim() || undefined,
          resourceKey: resourceKey.trim() || undefined,
          resourceValue: resourceValue.trim() || undefined,
          spanName: spanName.trim(),
          spanKind,
          errorOnly: errorOnly ? "true" : undefined,
          minDurationMs: Number(minDurationMs) || 0,
          ...range,
          limit: 200,
        })}`,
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
    minDurationMs,
    attributeKey,
    attributeValue,
    queryKey,
    request,
    resourceKey,
    resourceValue,
    tagSearch,
    service,
    spanKind,
    spanName,
    timeRange,
    traceId,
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
        const range = resolveTimeRange(timeRange);
        const data = await request<TelemetryQueryResult>(
          `/api/v1/traces/facets${toQueryString({
            tenantId: activeTenant.id,
            ...range,
          })}`,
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
  }, [activeTenant, timeRange, request, refreshKey]);

  const serviceOptions = useMemo(
    () =>
      [
        ...new Set(
          (facets?.rows ?? []).map((row) => String(row.service_name ?? "").trim()).filter(Boolean),
        ),
      ].sort((left, right) => left.localeCompare(right)),
    [facets],
  );
  const hasPendingFilterChanges = Boolean(appliedQueryKey && appliedQueryKey !== queryKey);

  return (
    <>
      <PageHeader
        eyebrow="DISTRIBUTED TRACES"
        title="链路"
        description={`${activeTenant?.name ?? "未选择租户"} · 按 Root Span 聚合的 Trace 列表`}
        actions={
          <>
            <SavedSearchBar
              signal="traces"
              buildDefinition={() => ({
                service,
                traceId,
                search: tagSearch,
                attributeKey,
                attributeValue,
                resourceKey,
                resourceValue,
                spanName,
                spanKind,
                errorOnly,
                minDurationMs: Number(minDurationMs) || 0,
                hours: timeRangeToHours(timeRange),
                timeRange,
              })}
              onApply={(definition) => {
                setService(String(definition.service ?? ""));
                setTraceId(String(definition.traceId ?? ""));
                setTagSearch(String(definition.search ?? ""));
                setAttributeKey(String(definition.attributeKey ?? ""));
                setAttributeValue(String(definition.attributeValue ?? ""));
                setResourceKey(String(definition.resourceKey ?? ""));
                setResourceValue(String(definition.resourceValue ?? ""));
                setSpanName(String(definition.spanName ?? ""));
                setSpanKind(String(definition.spanKind ?? ""));
                setErrorOnly(Boolean(definition.errorOnly));
                setMinDurationMs(String(definition.minDurationMs ?? 0));
                setTimeRange(readTimeRangeFromDefinition(definition));
                setRefreshKey((value) => value + 1);
              }}
            />
            <Tooltip title="重新查询">
              <IconButton
                aria-label="重新查询"
                onClick={() => setRefreshKey((value) => value + 1)}
                sx={{ border: "1px solid", borderColor: "divider", bgcolor: "background.paper" }}
              >
                <RefreshCw size={18} />
              </IconButton>
            </Tooltip>
          </>
        }
      />

      <Paper
        component="form"
        variant="outlined"
        onSubmit={(event: FormEvent) => {
          event.preventDefault();
          setRefreshKey((value) => value + 1);
        }}
        sx={{ p: 1.5, borderColor: "divider", mb: 2 }}
      >
        <Stack
          direction={{ xs: "column", md: "row" }}
          spacing={1.25}
          useFlexGap
          sx={{
            alignItems: { xs: "stretch", md: "center" },
            flexWrap: "wrap",
          }}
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
                slotProps={{
                  ...params.slotProps,

                  htmlInput: {
                    ...params.slotProps.htmlInput,
                    "aria-label": "服务名",
                  },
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
          <TextField
            label="Trace ID"
            size="small"
            value={traceId}
            onChange={(event) => setTraceId(event.target.value)}
            sx={{ minWidth: { md: 220 } }}
            slotProps={{
              htmlInput: { style: { fontFamily: "monospace" } },
            }}
          />
          <TextField
            label="标签或 Span 文本"
            size="small"
            value={tagSearch}
            onChange={(event) => setTagSearch(event.target.value)}
            sx={{ minWidth: { md: 190 } }}
          />
          <TimeRangePicker
            value={timeRange}
            onChange={setTimeRange}
            minWidth={180}
            ariaLabel="链路时间范围"
          />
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
          <TextField
            label="属性字段"
            size="small"
            value={attributeKey}
            onChange={(event) => setAttributeKey(event.target.value)}
            sx={{ minWidth: 150 }}
          />
          <TextField
            label="属性值"
            size="small"
            value={attributeValue}
            onChange={(event) => setAttributeValue(event.target.value)}
            sx={{ minWidth: 140 }}
          />
          <TextField
            label="资源字段"
            size="small"
            value={resourceKey}
            onChange={(event) => setResourceKey(event.target.value)}
            sx={{ minWidth: 150 }}
          />
          <TextField
            label="资源值"
            size="small"
            value={resourceValue}
            onChange={(event) => setResourceValue(event.target.value)}
            sx={{ minWidth: 140 }}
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
            {serviceOptions.length ? `${serviceOptions.length} 个服务可选` : "服务名支持直接输入"}
          </Typography>
          <Box sx={{ flex: 1 }} />
          {hasPendingFilterChanges && (
            <Chip size="small" color="info" variant="outlined" label="条件已修改，点击查询生效" />
          )}
          <Button
            variant="text"
            startIcon={<RotateCcw size={16} />}
            onClick={() => {
              setService("");
              setTraceId("");
              setTagSearch("");
              setAttributeKey("");
              setAttributeValue("");
              setResourceKey("");
              setResourceValue("");
              setSpanName("");
              setSpanKind("");
              setErrorOnly(false);
              setMinDurationMs("0");
              setTimeRange(defaultTimeRange);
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
            disabled={loading}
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
          sx={{
            justifyContent: "space-between",
            alignItems: "center",
            px: 2,
            py: 1.25,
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
                  <TableCell>Root Span</TableCell>
                  <TableCell>入口服务</TableCell>
                  <TableCell>Trace 状态</TableCell>
                  <TableCell align="right">Span / 服务</TableCell>
                  <TableCell align="right">Trace 耗时</TableCell>
                  <TableCell>Trace ID</TableCell>
                </TableRow>
              </TableHead>
              <TableBody>
                {result?.rows.map((row, index) => {
                  const traceId = String(row.trace_id ?? "");
                  const isError =
                    Number(row.error_count ?? 0) > 0 ||
                    String(row.status_code ?? "").toUpperCase() === "ERROR";
                  return (
                    <TableRow
                      key={`${traceId}-${index}`}
                      hover
                      onClick={() => traceId && navigate(`/traces/${encodeURIComponent(traceId)}`)}
                      sx={{ cursor: "pointer" }}
                    >
                      <TableCell
                        sx={{ whiteSpace: "nowrap", fontFamily: "monospace", fontSize: 12 }}
                      >
                        {formatTimestamp(row.timestamp)}
                      </TableCell>
                      <TableCell>
                        <Stack
                          direction="row"
                          spacing={0.75}
                          sx={{
                            alignItems: "center",
                          }}
                        >
                          <Waypoints size={15} color={isError ? "#b75242" : "#46748b"} />
                          <Typography
                            variant="body2"
                            sx={{
                              fontWeight: 650,
                            }}
                          >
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
                      <TableCell align="right">
                        {Number(row.span_count ?? 0)} / {Number(row.service_count ?? 0)}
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
