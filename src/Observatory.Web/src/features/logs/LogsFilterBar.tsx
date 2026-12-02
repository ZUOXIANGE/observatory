import { useState } from "react";
import {
  Autocomplete,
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
  TextField,
  Tooltip,
  Typography,
} from "@mui/material";
import { Filter, RefreshCw, RotateCcw, Search, SlidersHorizontal, X } from "lucide-react";
import type { LogAttributeFilter } from "../../shared/types";
import { logAttributeFilterLabel } from "./logAttributes";
import {
  formatLogDateTime,
  logSeverityOptions,
  logTimePresets,
  logTimeRangeLabel,
  resolveLogTimeRange,
  type LogTimeRange,
} from "./logFormatting";

const autoRefreshOptions = [5, 10, 30, 60, 300, 900];

export function LogsFilterBar({
  searchText,
  onSearchTextChange,
  service,
  serviceOptions,
  onServiceChange,
  severity,
  onSeverityChange,
  timeRange,
  onTimeRangeChange,
  traceId,
  onTraceIdChange,
  attributeFilters,
  onOpenAttributeExplorer,
  onRemoveAttributeFilter,
  autoRefresh,
  autoRefreshSeconds,
  onToggleAutoRefresh,
  onAutoRefreshSecondsChange,
  loading,
  onSearch,
  onReset,
  onOpenFacets,
  showFacetButton,
}: {
  searchText: string;
  onSearchTextChange: (value: string) => void;
  service: string;
  serviceOptions: string[];
  onServiceChange: (value: string) => void;
  severity: string;
  onSeverityChange: (value: string) => void;
  timeRange: LogTimeRange;
  onTimeRangeChange: (range: LogTimeRange) => void;
  traceId: string;
  onTraceIdChange: (value: string) => void;
  attributeFilters: LogAttributeFilter[];
  onOpenAttributeExplorer: () => void;
  onRemoveAttributeFilter: (key: string) => void;
  autoRefresh: boolean;
  autoRefreshSeconds: number;
  onToggleAutoRefresh: () => void;
  onAutoRefreshSecondsChange: (seconds: number) => void;
  loading: boolean;
  onSearch: () => void;
  onReset: () => void;
  onOpenFacets: () => void;
  showFacetButton: boolean;
}) {
  const [customRangeOpen, setCustomRangeOpen] = useState(false);
  const [customFrom, setCustomFrom] = useState("");
  const [customTo, setCustomTo] = useState("");

  const openCustomRange = () => {
    const resolved = resolveLogTimeRange(timeRange);
    setCustomFrom(toLocalInputValue(resolved.from));
    setCustomTo(toLocalInputValue(resolved.to));
    setCustomRangeOpen(true);
  };

  const applyCustomRange = () => {
    const from = new Date(customFrom);
    const to = new Date(customTo);
    if (Number.isNaN(from.getTime()) || Number.isNaN(to.getTime()) || to <= from) {
      return;
    }
    onTimeRangeChange({ kind: "custom", from: from.toISOString(), to: to.toISOString() });
    setCustomRangeOpen(false);
  };

  const customFromValue = Date.parse(customFrom);
  const customToValue = Date.parse(customTo);
  const customRangeInvalid =
    !Number.isFinite(customFromValue) ||
    !Number.isFinite(customToValue) ||
    customToValue <= customFromValue;

  const customRange = timeRange.kind === "custom";
  const timeValue = timeRange.kind === "custom" ? "custom" : String(timeRange.hours);

  return (
    <Paper variant="outlined" sx={{ p: 1.5, borderColor: "divider", mb: 1.5 }}>
      <Stack spacing={1.25}>
        <Stack
          direction={{ xs: "column", md: "row" }}
          spacing={1}
          useFlexGap
          sx={{ alignItems: { xs: "stretch", md: "center" }, flexWrap: "wrap" }}
        >
          <TextField
            size="small"
            value={searchText}
            onChange={(event) => onSearchTextChange(event.target.value)}
            onKeyDown={(event) => {
              if (event.key === "Enter") {
                event.preventDefault();
                onSearch();
              }
            }}
            placeholder="全文搜索日志正文，回车立即查询"
            sx={{ flex: { md: "1 1 320px" }, minWidth: { md: 240 } }}
            slotProps={{
              input: {
                startAdornment: <Search size={16} style={{ marginRight: 8, opacity: 0.6 }} />,
              },
              htmlInput: { "aria-label": "全文搜索" },
            }}
          />
          <Select
            size="small"
            value={severity}
            onChange={(event) => onSeverityChange(event.target.value)}
            displayEmpty
            sx={{ minWidth: 140 }}
            inputProps={{ "aria-label": "日志级别" }}
          >
            <MenuItem value="">全部级别</MenuItem>
            {logSeverityOptions.map((option) => (
              <MenuItem key={option.value} value={option.value}>
                {option.label}
              </MenuItem>
            ))}
          </Select>
          <Select
            size="small"
            value={timeValue}
            onChange={(event) => {
              if (event.target.value === "custom") {
                openCustomRange();
                return;
              }
              onTimeRangeChange({ kind: "preset", hours: Number(event.target.value) });
            }}
            sx={{ minWidth: 160 }}
            inputProps={{ "aria-label": "时间范围" }}
          >
            {logTimePresets.map((preset) => (
              <MenuItem key={preset.hours} value={String(preset.hours)}>
                {preset.label}
              </MenuItem>
            ))}
            <MenuItem value="custom">自定义时间范围…</MenuItem>
          </Select>
          <Button
            variant="contained"
            startIcon={<Search size={17} />}
            onClick={onSearch}
            disabled={loading}
            sx={{ minWidth: 104 }}
          >
            查询
          </Button>
        </Stack>

        <Stack
          direction={{ xs: "column", md: "row" }}
          spacing={1}
          useFlexGap
          sx={{ alignItems: { xs: "stretch", md: "center" }, flexWrap: "wrap" }}
        >
          <Autocomplete
            freeSolo
            size="small"
            options={serviceOptions}
            value={service || null}
            inputValue={service}
            onChange={(_, value) => onServiceChange(value ?? "")}
            onInputChange={(_, value) => onServiceChange(value)}
            sx={{ minWidth: { md: 220 }, flex: { md: "0 1 240px" } }}
            renderInput={(params) => (
              <TextField
                {...params}
                label="服务名"
                placeholder="全部服务"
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
            label="Trace ID"
            size="small"
            value={traceId}
            onChange={(event) => onTraceIdChange(event.target.value)}
            placeholder="精确匹配"
            sx={{ minWidth: { md: 220 } }}
            slotProps={{
              htmlInput: {
                style: { fontFamily: "monospace" },
                "aria-label": "Trace ID",
              },
            }}
          />
        </Stack>

        <Stack
          direction="row"
          spacing={1}
          useFlexGap
          sx={{ alignItems: "center", flexWrap: "wrap" }}
        >
          <Button
            variant="outlined"
            size="small"
            startIcon={<Filter size={15} />}
            onClick={onOpenAttributeExplorer}
          >
            属性条件
          </Button>
          {attributeFilters.map((filter) => (
            <Chip
              key={filter.key}
              size="small"
              color="primary"
              variant="outlined"
              label={logAttributeFilterLabel(filter)}
              onDelete={() => onRemoveAttributeFilter(filter.key)}
              sx={{ maxWidth: 260 }}
            />
          ))}
          {customRange && (
            <Chip
              size="small"
              label={`时间 ${logTimeRangeLabel(timeRange)}`}
              onDelete={() => onTimeRangeChange({ kind: "preset", hours: 1 })}
              sx={{ maxWidth: 320 }}
            />
          )}
          <Box sx={{ flex: 1, minWidth: 8 }} />
          {showFacetButton && (
            <Button
              variant="outlined"
              size="small"
              startIcon={<SlidersHorizontal size={15} />}
              onClick={onOpenFacets}
            >
              筛选
            </Button>
          )}
          <Tooltip title="按当前条件自动刷新">
            <Button
              variant={autoRefresh ? "contained" : "outlined"}
              color={autoRefresh ? "success" : "primary"}
              size="small"
              startIcon={autoRefresh ? <X size={15} /> : <RefreshCw size={15} />}
              onClick={onToggleAutoRefresh}
            >
              {autoRefresh ? "停止刷新" : "自动刷新"}
            </Button>
          </Tooltip>
          <Select
            size="small"
            value={autoRefreshSeconds}
            onChange={(event) => onAutoRefreshSecondsChange(Number(event.target.value))}
            inputProps={{ "aria-label": "自动刷新间隔" }}
            disabled={!autoRefresh}
            sx={{ minWidth: 90, bgcolor: "background.paper" }}
          >
            {autoRefreshOptions.map((seconds) => (
              <MenuItem key={seconds} value={seconds}>
                {seconds < 60 ? `${seconds} 秒` : `${seconds / 60} 分钟`}
              </MenuItem>
            ))}
          </Select>
          <Button variant="text" startIcon={<RotateCcw size={16} />} onClick={onReset}>
            清空
          </Button>
        </Stack>
      </Stack>

      <Dialog
        open={customRangeOpen}
        onClose={() => setCustomRangeOpen(false)}
        fullWidth
        maxWidth="xs"
      >
        <DialogTitle>自定义时间范围</DialogTitle>
        <DialogContent>
          <Stack spacing={2} sx={{ pt: 1 }}>
            <TextField
              type="datetime-local"
              label="开始时间"
              value={customFrom}
              onChange={(event) => setCustomFrom(event.target.value)}
              slotProps={{ inputLabel: { shrink: true } }}
            />
            <TextField
              type="datetime-local"
              label="结束时间"
              value={customTo}
              onChange={(event) => setCustomTo(event.target.value)}
              slotProps={{ inputLabel: { shrink: true } }}
            />
            {customRangeInvalid ? (
              <Typography variant="caption" color="error.main">
                结束时间必须晚于开始时间。
              </Typography>
            ) : (
              <Typography variant="caption" color="text.secondary">
                当前：{formatLogDateTime(new Date(customFrom))} –{" "}
                {formatLogDateTime(new Date(customTo))}
              </Typography>
            )}
          </Stack>
        </DialogContent>
        <DialogActions>
          <Button onClick={() => setCustomRangeOpen(false)}>取消</Button>
          <Button variant="contained" onClick={applyCustomRange} disabled={customRangeInvalid}>
            应用
          </Button>
        </DialogActions>
      </Dialog>
    </Paper>
  );
}

function toLocalInputValue(iso: string) {
  const date = new Date(iso);
  if (Number.isNaN(date.getTime())) {
    return "";
  }
  const pad = (value: number) => String(value).padStart(2, "0");
  return `${date.getFullYear()}-${pad(date.getMonth() + 1)}-${pad(date.getDate())}T${pad(
    date.getHours(),
  )}:${pad(date.getMinutes())}`;
}
