import { useMemo, useRef, useState, type ReactNode } from "react";
import { Box, Button, Chip, IconButton, Stack, Tooltip, Typography } from "@mui/material";
import { useVirtualizer } from "@tanstack/react-virtual";
import { ChevronDown, ChevronUp, Copy, Eye, Waypoints } from "lucide-react";
import type { TelemetryRow } from "../../shared/types";
import { JsonBlock } from "../../shared/components/JsonView";
import { parseTelemetryTime } from "../../shared/telemetryTime";
import {
  formatGap,
  formatLogClock,
  formatLogDateTime,
  highlightSegments,
  normalizeSeverity,
  parseAttributeEntries,
  severityTone,
} from "./logFormatting";

const gapThresholdMs = 5 * 60 * 1000;

const rowGrid = {
  display: "grid",
  columnGap: 1.5,
  alignItems: "start",
  px: 2,
  gridTemplateColumns: {
    xs: "104px 72px minmax(0, 1fr) 84px",
    md: "150px 86px 136px minmax(0, 1fr) 84px",
  },
} as const;

export function LogStream({
  rows,
  searchText,
  sortBy,
  sortDirection,
  includeDate,
  selectedRow,
  headerExtra,
  hasMore,
  loadingMore,
  totalCount,
  onSort,
  onOpen,
  onTrace,
  onCopy,
  onLoadMore,
  emptyState,
}: {
  rows: TelemetryRow[];
  searchText: string;
  sortBy: string;
  sortDirection: "asc" | "desc";
  includeDate: boolean;
  selectedRow: TelemetryRow | null;
  headerExtra?: ReactNode;
  hasMore: boolean;
  loadingMore: boolean;
  totalCount: number;
  onSort: (field: string) => void;
  onOpen: (row: TelemetryRow) => void;
  onTrace: (traceId: string) => void;
  onCopy: (row: TelemetryRow) => void;
  onLoadMore: () => void;
  emptyState: ReactNode;
}) {
  const scrollRef = useRef<HTMLDivElement | null>(null);
  const [expanded, setExpanded] = useState<Set<string>>(() => new Set());
  const virtualizer = useVirtualizer({
    count: rows.length,
    getScrollElement: () => scrollRef.current,
    estimateSize: () => 46,
    overscan: 12,
  });

  const timestamps = useMemo(() => rows.map((row) => parseTelemetryTime(row.ts)), [rows]);

  const toggle = (key: string) => {
    setExpanded((current) => {
      const next = new Set(current);
      if (next.has(key)) {
        next.delete(key);
      } else {
        next.add(key);
      }
      return next;
    });
  };

  return (
    <Box sx={{ display: "flex", flexDirection: "column", minHeight: 0, height: "100%" }}>
      <Stack
        direction="row"
        spacing={1}
        sx={{
          alignItems: "center",
          justifyContent: "space-between",
          px: 2,
          py: 1,
          borderBottom: "1px solid",
          borderColor: "divider",
          flexWrap: "wrap",
        }}
      >
        <Stack direction="row" spacing={1} sx={{ alignItems: "baseline" }}>
          <Typography variant="h3">查询结果</Typography>
          <Typography variant="caption" color="text.secondary">
            已加载 {rows.length} 条{totalCount > rows.length ? ` / 共 ${totalCount} 条` : ""}
          </Typography>
        </Stack>
        {headerExtra}
      </Stack>

      <Box
        sx={{
          ...rowGrid,
          py: 0.75,
          borderBottom: "1px solid",
          borderColor: "divider",
          borderLeft: "3px solid transparent",
        }}
      >
        <SortHeader
          label="时间"
          field="timestamp"
          active={sortBy === "timestamp"}
          direction={sortDirection}
          onSort={onSort}
        />
        <SortHeader
          label="级别"
          field="severity"
          active={sortBy === "severity"}
          direction={sortDirection}
          onSort={onSort}
        />
        <Box sx={{ display: { xs: "none", md: "block" } }}>
          <SortHeader
            label="服务"
            field="service_name"
            active={sortBy === "service_name"}
            direction={sortDirection}
            onSort={onSort}
          />
        </Box>
        <Typography variant="caption" sx={{ fontWeight: 700, color: "text.secondary" }}>
          消息
        </Typography>
        <Typography
          variant="caption"
          sx={{ fontWeight: 700, color: "text.secondary", textAlign: "right" }}
        >
          操作
        </Typography>
      </Box>

      <Box ref={scrollRef} sx={{ flex: 1, minHeight: 0, overflowY: "auto" }}>
        {rows.length === 0 ? (
          <Box sx={{ p: 2 }}>{emptyState}</Box>
        ) : (
          <Box sx={{ height: virtualizer.getTotalSize(), position: "relative" }}>
            {virtualizer.getVirtualItems().map((virtualItem) => {
              const row = rows[virtualItem.index];
              const key = `${String(row.ts)}-${String(row.span_id)}-${virtualItem.index}`;
              const previous = virtualItem.index > 0 ? rows[virtualItem.index - 1] : null;
              const gap =
                sortBy === "timestamp" && previous
                  ? Math.abs(timestamps[virtualItem.index] - timestamps[virtualItem.index - 1])
                  : null;
              const showGap = Boolean(gap !== null && Number.isFinite(gap) && gap > gapThresholdMs);
              return (
                <Box
                  key={key}
                  data-index={virtualItem.index}
                  ref={virtualizer.measureElement}
                  sx={{
                    position: "absolute",
                    top: 0,
                    left: 0,
                    width: "100%",
                    transform: `translateY(${virtualItem.start}px)`,
                  }}
                >
                  {showGap && (
                    <Stack
                      direction="row"
                      spacing={1}
                      sx={{
                        alignItems: "center",
                        px: 2,
                        py: 0.5,
                        color: "text.secondary",
                      }}
                    >
                      <Box sx={{ height: 1, flex: 1, bgcolor: "divider" }} />
                      <Typography variant="caption">间隔 {formatGap(gap ?? 0)}</Typography>
                      <Box sx={{ height: 1, flex: 1, bgcolor: "divider" }} />
                    </Stack>
                  )}
                  <LogRow
                    row={row}
                    expanded={expanded.has(key)}
                    selected={selectedRow === row}
                    searchText={searchText}
                    includeDate={includeDate}
                    onToggle={() => toggle(key)}
                    onOpen={() => onOpen(row)}
                    onTrace={onTrace}
                    onCopy={() => onCopy(row)}
                  />
                </Box>
              );
            })}
          </Box>
        )}
      </Box>

      <Stack
        direction="row"
        spacing={1}
        sx={{
          alignItems: "center",
          justifyContent: "center",
          py: 0.75,
          borderTop: "1px solid",
          borderColor: "divider",
        }}
      >
        {hasMore ? (
          <Button size="small" variant="outlined" disabled={loadingMore} onClick={onLoadMore}>
            {loadingMore ? "加载中" : "加载更多"}
          </Button>
        ) : (
          <Typography variant="caption" color="text.secondary">
            {rows.length ? "已到达结果末尾" : "没有匹配日志"}
          </Typography>
        )}
      </Stack>
    </Box>
  );
}

function LogRow({
  row,
  expanded,
  selected,
  searchText,
  includeDate,
  onToggle,
  onOpen,
  onTrace,
  onCopy,
}: {
  row: TelemetryRow;
  expanded: boolean;
  selected: boolean;
  searchText: string;
  includeDate: boolean;
  onToggle: () => void;
  onOpen: () => void;
  onTrace: (traceId: string) => void;
  onCopy: () => void;
}) {
  const severity = normalizeSeverity(row.severity) || "info";
  const tone = severityTone(severity);
  const traceId = typeof row.trace_id === "string" ? row.trace_id : "";
  const message = String(row.message ?? "—");
  const segments = highlightSegments(message, searchText);
  const attributeEntries = parseAttributeEntries(row.attributes);

  return (
    <Box
      sx={{
        borderLeft: "3px solid",
        borderLeftColor:
          tone === "error"
            ? "error.main"
            : tone === "warning"
              ? "warning.main"
              : tone === "success"
                ? "success.main"
                : "divider",
        bgcolor: selected
          ? "action.selected"
          : tone === "error"
            ? "rgba(183,82,66,.035)"
            : "transparent",
        "&:hover": { bgcolor: selected ? "action.selected" : "action.hover" },
      }}
    >
      <Box
        sx={{
          ...rowGrid,
          py: 1,
          cursor: "pointer",
        }}
        onClick={onToggle}
      >
        <Tooltip title={formatLogDateTime(row.ts)} placement="right">
          <Typography
            variant="caption"
            sx={{
              fontFamily: "monospace",
              fontSize: 12,
              whiteSpace: "nowrap",
              color: "text.secondary",
              lineHeight: 1.9,
            }}
          >
            {formatLogClock(row.ts, includeDate)}
          </Typography>
        </Tooltip>
        <Chip
          size="small"
          variant="outlined"
          color={tone}
          label={severity.toUpperCase()}
          sx={{ height: 21, fontSize: 10.5, fontWeight: 700 }}
        />
        <Typography
          variant="body2"
          noWrap
          sx={{ display: { xs: "none", md: "block" }, fontWeight: 600, lineHeight: 1.9 }}
        >
          {String(row.service_name ?? "—")}
        </Typography>
        <Box sx={{ minWidth: 0 }}>
          <Typography
            component="div"
            variant="body2"
            sx={{
              fontFamily: '"Cascadia Code", "SFMono-Regular", Consolas, monospace',
              fontSize: 12.5,
              lineHeight: 1.55,
              wordBreak: "break-word",
              ...(expanded
                ? { whiteSpace: "pre-wrap" }
                : {
                    display: "-webkit-box",
                    WebkitLineClamp: 2,
                    WebkitBoxOrient: "vertical",
                    overflow: "hidden",
                  }),
            }}
          >
            {segments.map((segment, index) =>
              segment.match ? (
                <Box
                  key={index}
                  component="mark"
                  sx={{
                    bgcolor: "rgba(180,123,36,.28)",
                    color: "inherit",
                    borderRadius: 0.5,
                    px: 0.15,
                  }}
                >
                  {segment.text}
                </Box>
              ) : (
                <Box key={index} component="span">
                  {segment.text}
                </Box>
              ),
            )}
          </Typography>
        </Box>
        <Stack
          direction="row"
          spacing={0.25}
          sx={{ justifyContent: "flex-end", alignItems: "center" }}
          onClick={(event) => event.stopPropagation()}
        >
          <Tooltip title="复制日志正文">
            <IconButton size="small" aria-label="复制日志正文" onClick={onCopy}>
              <Copy size={15} />
            </IconButton>
          </Tooltip>
          <Tooltip title="查看日志详情">
            <IconButton size="small" aria-label="查看日志详情" onClick={onOpen}>
              <Eye size={16} />
            </IconButton>
          </Tooltip>
          {traceId ? (
            <Tooltip title={`打开链路 ${traceId}`}>
              <IconButton size="small" aria-label="打开链路" onClick={() => onTrace(traceId)}>
                <Waypoints size={16} />
              </IconButton>
            </Tooltip>
          ) : (
            <Box sx={{ width: 28 }} />
          )}
        </Stack>
      </Box>

      {expanded && (
        <Box sx={{ px: 2, pb: 1.25, pl: { xs: 2, md: 2.4 } }}>
          <Stack
            direction="row"
            spacing={2}
            useFlexGap
            sx={{ flexWrap: "wrap", mb: 0.75, color: "text.secondary" }}
          >
            <Typography variant="caption" sx={{ fontFamily: "monospace" }}>
              trace {traceId || "—"}
            </Typography>
            <Typography variant="caption" sx={{ fontFamily: "monospace" }}>
              span {String(row.span_id ?? "—")}
            </Typography>
            <Typography variant="caption">{formatLogDateTime(row.ts)}</Typography>
            <Typography variant="caption">服务 {String(row.service_name ?? "—")}</Typography>
          </Stack>
          {attributeEntries.length > 0 ? (
            <Stack direction="row" spacing={0.75} useFlexGap sx={{ flexWrap: "wrap", mb: 0.75 }}>
              {attributeEntries.slice(0, 24).map((entry) => (
                <Chip
                  key={entry.key}
                  size="small"
                  variant="outlined"
                  label={`${entry.key}=${entry.value}`}
                  sx={{ maxWidth: 360, fontFamily: "monospace", fontSize: 11 }}
                />
              ))}
              {attributeEntries.length > 24 && (
                <Typography variant="caption" color="text.secondary">
                  还有 {attributeEntries.length - 24} 个属性，详见详情
                </Typography>
              )}
            </Stack>
          ) : (
            <JsonBlock value={row.attributes} dense maxHeight={180} sx={{ mb: 0.75 }} />
          )}
          <Button size="small" variant="text" onClick={onOpen}>
            查看完整详情
          </Button>
        </Box>
      )}
    </Box>
  );
}

function SortHeader({
  label,
  field,
  active,
  direction,
  onSort,
}: {
  label: string;
  field: string;
  active: boolean;
  direction: "asc" | "desc";
  onSort: (field: string) => void;
}) {
  return (
    <Button
      size="small"
      color="inherit"
      onClick={() => onSort(field)}
      endIcon={
        active ? (
          direction === "desc" ? (
            <ChevronDown size={13} />
          ) : (
            <ChevronUp size={13} />
          )
        ) : undefined
      }
      sx={{
        minWidth: 0,
        p: 0,
        justifyContent: "flex-start",
        textTransform: "none",
        fontWeight: 700,
        fontSize: 12,
        color: active ? "text.primary" : "text.secondary",
      }}
    >
      {label}
    </Button>
  );
}
