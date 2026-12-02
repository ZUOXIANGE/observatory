import { useCallback, useEffect, useMemo, useRef, useState } from "react";
import type { KeyboardEvent, PointerEvent as ReactPointerEvent } from "react";
import { useVirtualizer } from "@tanstack/react-virtual";
import {
  Box,
  Button,
  Checkbox,
  Chip,
  Divider,
  Drawer,
  FormControlLabel,
  IconButton,
  InputAdornment,
  Paper,
  Stack,
  TextField,
  Tooltip,
  Typography,
} from "@mui/material";
import {
  AlertTriangle,
  Braces,
  ChevronDown,
  ChevronRight,
  Clock3,
  Copy,
  Database,
  GitBranch,
  RotateCcw,
  Search,
  Server,
  X,
  ZoomIn,
  ZoomOut,
} from "lucide-react";
import type { TraceResponse, TraceSpan } from "../../shared/types";
import { formatDuration, formatTimestamp, parseJson } from "../../shared/utils";

const ROW_HEIGHT = 40;
const MIN_ZOOM = 1;
const MAX_ZOOM = 64;
const VIRTUALIZE_THRESHOLD = 120;
const MIN_LABEL_WIDTH = 220;
const MAX_LABEL_WIDTH = 640;
const DEFAULT_LABEL_WIDTH = 360;
const LABEL_WIDTH_STORAGE_KEY = "observatory.trace-waterfall.label-width";

type SpanNode = {
  span: TraceSpan;
  children: SpanNode[];
};

type SpanRow = {
  kind: "span";
  key: string;
  span: TraceSpan;
  depth: number;
  hasChildren: boolean;
  collapsed: boolean;
};

type GroupRow = {
  kind: "group";
  key: string;
  label: string;
  count: number;
};

type Row = SpanRow | GroupRow;

type Viewport = {
  zoom: number;
  pan: number;
};

export function TraceWaterfall({ trace }: { trace: TraceResponse }) {
  const [collapsed, setCollapsed] = useState<Set<string>>(() => new Set());
  const [query, setQuery] = useState("");
  const [errorsOnly, setErrorsOnly] = useState(false);
  const [viewport, setViewport] = useState<Viewport>({ zoom: 1, pan: 0 });
  const [selected, setSelected] = useState<TraceSpan | null>(null);
  const [focusedSpanId, setFocusedSpanId] = useState<string | null>(null);
  const [dragging, setDragging] = useState(false);
  const [labelWidth, setLabelWidth] = useState(readStoredLabelWidth);
  const [resizingColumn, setResizingColumn] = useState(false);
  const columnDragRef = useRef<{ startX: number; startWidth: number } | null>(null);

  const scrollRef = useRef<HTMLDivElement>(null);
  const panelRef = useRef<HTMLDivElement>(null);
  const dragRef = useRef<{
    startX: number;
    startPan: number;
    width: number;
    moved: boolean;
  } | null>(null);
  const suppressClickRef = useRef(false);

  const timeline = useMemo(() => buildTimeline(trace.spans), [trace.spans]);
  const tree = useMemo(() => buildTree(trace.spans), [trace.spans]);

  const terms = useMemo(() => query.trim().toLowerCase().split(/\s+/).filter(Boolean), [query]);
  const filter = useMemo(() => {
    if (!terms.length && !errorsOnly) {
      return null;
    }
    const matched = new Set<string>();
    for (const span of trace.spans) {
      if (errorsOnly && !isError(span)) {
        continue;
      }
      const haystack =
        `${span.spanName} ${span.serviceName} ${span.spanKind} ${span.spanId} ` +
        `${span.statusMessage ?? ""}`.toLowerCase();
      if (terms.every((term) => haystack.includes(term))) {
        matched.add(span.spanId);
      }
    }
    const included = new Set(matched);
    for (const spanId of matched) {
      let parentId = tree.spanById.get(spanId)?.parentSpanId ?? null;
      while (parentId && tree.spanById.has(parentId) && !included.has(parentId)) {
        included.add(parentId);
        parentId = tree.spanById.get(parentId)?.parentSpanId ?? null;
      }
    }
    return { matched, included };
  }, [errorsOnly, terms, trace.spans, tree.spanById]);

  const rows = useMemo(() => flattenRows(tree, collapsed, filter), [collapsed, filter, tree]);

  const virtualize = rows.length > VIRTUALIZE_THRESHOLD;
  const virtualizer = useVirtualizer({
    count: rows.length,
    getScrollElement: () => scrollRef.current,
    estimateSize: () => ROW_HEIGHT,
    overscan: 12,
    enabled: virtualize,
  });

  const totalMs = timeline.totalMs;
  const zoom = viewport.zoom;
  const viewMs = totalMs / zoom;
  const pan = clampPan(viewport.pan, totalMs, zoom);
  const viewStart = pan;
  const viewMsRef = useRef(viewMs);
  viewMsRef.current = viewMs;

  useEffect(() => {
    setCollapsed(new Set());
    setQuery("");
    setErrorsOnly(false);
    setViewport({ zoom: 1, pan: 0 });
    setSelected(null);
    setFocusedSpanId(null);
  }, [trace.traceId]);

  const applyZoom = useCallback(
    (nextZoom: number, anchorRatio = 0.5) => {
      const target = Math.min(MAX_ZOOM, Math.max(MIN_ZOOM, nextZoom));
      const currentViewMs = totalMs / zoom;
      const anchorTime = pan + anchorRatio * currentViewMs;
      const nextViewMs = totalMs / target;
      setViewport({
        zoom: target,
        pan: clampPan(anchorTime - anchorRatio * nextViewMs, totalMs, target),
      });
    },
    [pan, totalMs, zoom],
  );

  useEffect(() => {
    const element = panelRef.current;
    if (!element) {
      return;
    }
    const handleWheel = (event: WheelEvent) => {
      if (!event.ctrlKey && !event.metaKey) {
        return;
      }
      event.preventDefault();
      const rect = element.getBoundingClientRect();
      const ratio = clamp((event.clientX - rect.left) / Math.max(rect.width, 1), 0, 1);
      applyZoom(event.deltaY < 0 ? zoom * 1.25 : zoom / 1.25, ratio);
    };
    element.addEventListener("wheel", handleWheel, { passive: false });
    return () => element.removeEventListener("wheel", handleWheel);
  }, [applyZoom, zoom]);

  useEffect(() => {
    if (!dragging) {
      return;
    }
    const handleMove = (event: PointerEvent) => {
      const drag = dragRef.current;
      if (!drag) {
        return;
      }
      const deltaMs = ((event.clientX - drag.startX) / Math.max(drag.width, 1)) * viewMsRef.current;
      if (Math.abs(event.clientX - drag.startX) > 4) {
        drag.moved = true;
      }
      setViewport((current) => ({
        ...current,
        pan: clampPan(drag.startPan - deltaMs, totalMs, current.zoom),
      }));
    };
    const handleUp = () => {
      suppressClickRef.current = dragRef.current?.moved ?? false;
      dragRef.current = null;
      setDragging(false);
    };
    window.addEventListener("pointermove", handleMove);
    window.addEventListener("pointerup", handleUp);
    return () => {
      window.removeEventListener("pointermove", handleMove);
      window.removeEventListener("pointerup", handleUp);
    };
  }, [dragging, totalMs]);

  useEffect(() => {
    if (!resizingColumn) {
      return;
    }
    const handleMove = (event: PointerEvent) => {
      const drag = columnDragRef.current;
      if (!drag) {
        return;
      }
      const next = drag.startWidth + event.clientX - drag.startX;
      setLabelWidth(Math.min(MAX_LABEL_WIDTH, Math.max(MIN_LABEL_WIDTH, next)));
    };
    const handleUp = () => {
      columnDragRef.current = null;
      setResizingColumn(false);
    };
    window.addEventListener("pointermove", handleMove);
    window.addEventListener("pointerup", handleUp);
    return () => {
      window.removeEventListener("pointermove", handleMove);
      window.removeEventListener("pointerup", handleUp);
    };
  }, [resizingColumn]);

  useEffect(() => {
    try {
      localStorage.setItem(LABEL_WIDTH_STORAGE_KEY, String(labelWidth));
    } catch {
      // localStorage 不可用时只保留当前会话内的列宽
    }
  }, [labelWidth]);

  const gridColumns = `${labelWidth}px minmax(320px, 1fr)`;

  const toggleCollapsed = useCallback((spanId: string) => {
    setCollapsed((current) => {
      const next = new Set(current);
      if (next.has(spanId)) {
        next.delete(spanId);
      } else {
        next.add(spanId);
      }
      return next;
    });
  }, []);

  const focusRow = useCallback(
    (row: SpanRow) => {
      setFocusedSpanId(row.span.spanId);
      if (virtualize) {
        const index = rows.findIndex((item) => item.key === row.key);
        if (index >= 0) {
          virtualizer.scrollToIndex(index, { align: "auto" });
        }
      }
    },
    [rows, virtualize, virtualizer],
  );

  const handleKeyDown = (event: KeyboardEvent<HTMLDivElement>) => {
    const spanRows = rows.filter((row): row is SpanRow => row.kind === "span");
    if (!spanRows.length) {
      return;
    }
    const currentIndex = spanRows.findIndex((row) => row.span.spanId === focusedSpanId);
    const current = currentIndex >= 0 ? spanRows[currentIndex] : null;

    if (event.key === "ArrowDown" || event.key === "ArrowUp") {
      event.preventDefault();
      const delta = event.key === "ArrowDown" ? 1 : -1;
      const nextIndex =
        currentIndex < 0
          ? delta > 0
            ? 0
            : spanRows.length - 1
          : Math.min(Math.max(currentIndex + delta, 0), spanRows.length - 1);
      focusRow(spanRows[nextIndex]);
      return;
    }

    if (event.key === "Home" || event.key === "End") {
      event.preventDefault();
      focusRow(event.key === "Home" ? spanRows[0] : spanRows[spanRows.length - 1]);
      return;
    }

    if (!current) {
      return;
    }

    if (event.key === "Enter") {
      event.preventDefault();
      setSelected(current.span);
      return;
    }

    if (event.key === "ArrowRight") {
      event.preventDefault();
      if (current.hasChildren && current.collapsed) {
        toggleCollapsed(current.span.spanId);
        return;
      }
      const nextIndex = currentIndex + 1;
      const next = spanRows[nextIndex];
      if (next && next.depth > current.depth) {
        focusRow(next);
      }
      return;
    }

    if (event.key === "ArrowLeft") {
      event.preventDefault();
      if (current.hasChildren && !current.collapsed) {
        toggleCollapsed(current.span.spanId);
        return;
      }
      if (current.span.parentSpanId) {
        const parent = spanRows.find((row) => row.span.spanId === current.span.parentSpanId);
        if (parent) {
          focusRow(parent);
        }
      }
    }
  };

  const startPan = (event: ReactPointerEvent<HTMLDivElement>) => {
    if (zoom <= MIN_ZOOM) {
      return;
    }
    event.preventDefault();
    dragRef.current = {
      startX: event.clientX,
      startPan: pan,
      width: event.currentTarget.clientWidth,
      moved: false,
    };
    setDragging(true);
  };

  const renderRow = (row: Row) => {
    if (row.kind === "group") {
      return (
        <Stack
          key={row.key}
          role="treeitem"
          aria-level={1}
          sx={{
            alignItems: "center",
            flexDirection: "row",
            gap: 1,
            height: ROW_HEIGHT,
            px: 2,
            bgcolor: "#f1eee6",
            borderBottom: "1px solid #e3ded3",
          }}
        >
          <AlertTriangle size={15} color="#9a6a21" />
          <Typography
            variant="overline"
            color="warning.dark"
            sx={{
              fontWeight: 750,
            }}
          >
            {row.label}
          </Typography>
          <Typography variant="caption" color="text.secondary">
            {row.count} 条
          </Typography>
        </Stack>
      );
    }

    const { span, depth } = row;
    const error = isError(span);
    const startMs = new Date(span.timestamp).getTime() - timeline.start;
    const durationMs = Math.max(span.durationNano / 1_000_000, 0.001);
    const viewEnd = viewStart + viewMs;
    const visibleStart = Math.max(startMs, viewStart);
    const visibleEnd = Math.min(startMs + durationMs, viewEnd);
    const visible = visibleEnd > visibleStart;
    const leftPercent = ((visibleStart - viewStart) / viewMs) * 100;
    const widthPercent = visible
      ? Math.min(Math.max(((visibleEnd - visibleStart) / viewMs) * 100, 0.4), 100 - leftPercent)
      : 0;
    const isFocused = focusedSpanId === span.spanId;

    return (
      <Box
        key={row.key}
        role="treeitem"
        aria-level={depth + 1}
        aria-selected={selected?.spanId === span.spanId}
        aria-expanded={row.hasChildren ? !row.collapsed : undefined}
        onClick={() => {
          if (suppressClickRef.current) {
            suppressClickRef.current = false;
            return;
          }
          setSelected(span);
          setFocusedSpanId(span.spanId);
        }}
        sx={{
          height: ROW_HEIGHT,
          display: "grid",
          gridTemplateColumns: gridColumns,
          alignItems: "center",
          cursor: "pointer",
          bgcolor: selected?.spanId === span.spanId ? "#e8f0eb" : "transparent",
          borderBottom: "1px solid #ebe7de",
          outline: isFocused ? "2px solid #2f7565" : "none",
          outlineOffset: -2,
          "&:hover": { bgcolor: selected?.spanId === span.spanId ? "#e8f0eb" : "#f6f3eb" },
        }}
      >
        <Stack
          direction="row"
          spacing={0.5}
          sx={{
            alignItems: "center",
            minWidth: 0,
            pl: 1.5 + Math.min(depth, 16) * 1.5,
            pr: 1.5,
          }}
        >
          {row.hasChildren ? (
            <IconButton
              size="small"
              aria-label={row.collapsed ? "展开子 Span" : "折叠子 Span"}
              onClick={(event) => {
                event.stopPropagation();
                toggleCollapsed(span.spanId);
              }}
              sx={{ p: 0.25 }}
            >
              {row.collapsed ? <ChevronRight size={15} /> : <ChevronDown size={15} />}
            </IconButton>
          ) : (
            <Box sx={{ width: 24, flexShrink: 0 }} />
          )}
          <SpanKindIcon kind={span.spanKind} error={error} />
          <Box sx={{ minWidth: 0 }}>
            <Typography
              variant="body2"
              noWrap
              color={span.isOrphan ? "text.secondary" : "text.primary"}
              sx={{
                fontWeight: 650,
              }}
            >
              {span.spanName}
            </Typography>
            <Typography variant="caption" color="text.secondary" noWrap>
              {span.serviceName}
            </Typography>
          </Box>
        </Stack>
        <Box
          sx={{
            position: "relative",
            height: ROW_HEIGHT,
            pr: 3,
            borderLeft: "1px solid #ebe7de",
            cursor: zoom > MIN_ZOOM ? (dragging ? "grabbing" : "grab") : "default",
          }}
          onPointerDown={startPan}
        >
          {visible && (
            <Box
              title={`${span.spanName} · ${formatDuration(durationMs)}`}
              sx={{
                position: "absolute",
                top: 12,
                left: `${leftPercent}%`,
                width: `${widthPercent}%`,
                minWidth: 3,
                height: 16,
                bgcolor: error ? "#c45f4b" : span.isOrphan ? "#909892" : kindColor(span.spanKind),
                borderRadius: "2px",
                opacity: span.isOrphan ? 0.72 : 1,
              }}
            />
          )}
          <Typography
            variant="caption"
            sx={{
              position: "absolute",
              top: 12,
              right: 8,
              bgcolor: "rgba(255,253,248,.84)",
              px: 0.5,
              color: error ? "error.dark" : "text.secondary",
              fontVariantNumeric: "tabular-nums",
            }}
          >
            {formatDuration(durationMs)}
          </Typography>
        </Box>
      </Box>
    );
  };

  return (
    <Paper
      ref={panelRef}
      variant="outlined"
      sx={{
        mt: 2,
        borderColor: "divider",
        overflow: "hidden",
      }}
    >
      <Stack
        direction={{ xs: "column", md: "row" }}
        spacing={1}
        sx={{
          alignItems: { md: "center" },
          px: 2,
          py: 1,
          borderBottom: "1px solid",
          borderColor: "divider",
        }}
      >
        <Stack direction="row" spacing={0.5} sx={{ alignItems: "center" }}>
          <Tooltip title="缩小">
            <span>
              <IconButton
                size="small"
                aria-label="缩小"
                disabled={zoom <= MIN_ZOOM}
                onClick={() => applyZoom(zoom / 1.6)}
              >
                <ZoomOut size={16} />
              </IconButton>
            </span>
          </Tooltip>
          <Typography
            variant="caption"
            sx={{ minWidth: 42, textAlign: "center", fontVariantNumeric: "tabular-nums" }}
          >
            {zoom.toFixed(1)}×
          </Typography>
          <Tooltip title="放大">
            <span>
              <IconButton
                size="small"
                aria-label="放大"
                disabled={zoom >= MAX_ZOOM}
                onClick={() => applyZoom(zoom * 1.6)}
              >
                <ZoomIn size={16} />
              </IconButton>
            </span>
          </Tooltip>
          <Tooltip title="重置缩放">
            <span>
              <IconButton
                size="small"
                aria-label="重置缩放"
                disabled={zoom === MIN_ZOOM && pan === 0}
                onClick={() => setViewport({ zoom: 1, pan: 0 })}
              >
                <RotateCcw size={16} />
              </IconButton>
            </span>
          </Tooltip>
        </Stack>

        <TextField
          size="small"
          value={query}
          onChange={(event) => setQuery(event.target.value)}
          placeholder="搜索 Span 名称 / 服务 / 类型 / ID"
          sx={{ minWidth: { xs: "100%", md: 220 }, flex: { md: 1 } }}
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

        <FormControlLabel
          control={
            <Checkbox
              size="small"
              checked={errorsOnly}
              onChange={(event) => setErrorsOnly(event.target.checked)}
            />
          }
          label={<Typography variant="body2">仅错误</Typography>}
          sx={{ mr: 0 }}
        />

        {filter ? (
          <Stack direction="row" spacing={1} sx={{ alignItems: "center" }}>
            <Typography variant="caption" color="text.secondary">
              {filter.matched.size} / {trace.spans.length} 匹配，显示 {filter.included.size}{" "}
              条（含祖先）
            </Typography>
            <Button
              size="small"
              onClick={() => {
                setQuery("");
                setErrorsOnly(false);
              }}
            >
              清除
            </Button>
          </Stack>
        ) : (
          <Tooltip title="↑↓ 移动焦点；←→ 折叠/展开；Enter 查看详情；放大后可拖动时间轴平移">
            <Typography variant="caption" color="text.secondary" sx={{ whiteSpace: "nowrap" }}>
              共 {trace.spans.length} 条 Span · Ctrl+滚轮缩放
            </Typography>
          </Tooltip>
        )}
      </Stack>

      <Box sx={{ overflowX: "auto" }}>
        <Box sx={{ minWidth: 720 }}>
          <Box
            sx={{
              position: "relative",
              px: 2,
              py: 1,
              display: "grid",
              gridTemplateColumns: gridColumns,
              bgcolor: "#faf8f2",
              borderBottom: "1px solid #ddd9ce",
            }}
          >
            <Typography
              variant="caption"
              color="text.secondary"
              sx={{
                fontWeight: 750,
              }}
            >
              SPAN / SERVICE
            </Typography>
            <Box sx={{ position: "relative", height: 22 }}>
              {[0, 0.25, 0.5, 0.75, 1].map((ratio) => (
                <Typography
                  key={ratio}
                  variant="caption"
                  color="text.secondary"
                  sx={{
                    position: "absolute",
                    left: `${ratio * 100}%`,
                    transform:
                      ratio === 0 ? "none" : ratio === 1 ? "translateX(-100%)" : "translateX(-50%)",
                    whiteSpace: "nowrap",
                    fontWeight: 750,
                    fontVariantNumeric: "tabular-nums",
                  }}
                >
                  {formatOffset(viewStart + ratio * viewMs)}
                </Typography>
              ))}
            </Box>
            <Box
              role="separator"
              aria-orientation="vertical"
              aria-label="调整 Span 列宽"
              aria-valuenow={labelWidth}
              aria-valuemin={MIN_LABEL_WIDTH}
              aria-valuemax={MAX_LABEL_WIDTH}
              tabIndex={0}
              onPointerDown={(event) => {
                event.preventDefault();
                columnDragRef.current = { startX: event.clientX, startWidth: labelWidth };
                setResizingColumn(true);
              }}
              onKeyDown={(event) => {
                if (event.key !== "ArrowLeft" && event.key !== "ArrowRight") {
                  return;
                }
                event.preventDefault();
                const delta = event.key === "ArrowLeft" ? -24 : 24;
                setLabelWidth((current) =>
                  Math.min(MAX_LABEL_WIDTH, Math.max(MIN_LABEL_WIDTH, current + delta)),
                );
              }}
              sx={{
                position: "absolute",
                top: 0,
                bottom: 0,
                left: `calc(${labelWidth}px + 12px)`,
                width: 8,
                display: "flex",
                alignItems: "center",
                justifyContent: "center",
                cursor: "col-resize",
                "&:focus-visible": { outline: "none" },
                "& .col-divider": { width: "1px", height: "100%", bgcolor: "divider" },
                "&:hover .col-divider, &:focus-visible .col-divider": {
                  width: "2px",
                  bgcolor: "primary.main",
                },
              }}
            >
              <Box className="col-divider" />
            </Box>
          </Box>

          {rows.length === 0 ? (
            <Box sx={{ py: 6, textAlign: "center" }}>
              <Typography variant="body2" color="text.secondary">
                当前筛选没有匹配的 Span。
              </Typography>
            </Box>
          ) : virtualize ? (
            <Box
              ref={scrollRef}
              tabIndex={0}
              role="tree"
              aria-label="Span 瀑布图"
              onKeyDown={handleKeyDown}
              sx={{ height: 560, overflowY: "auto", "&:focus-visible": { outline: "none" } }}
            >
              <Box
                sx={{
                  height: virtualizer.getTotalSize(),
                  position: "relative",
                }}
              >
                {virtualizer.getVirtualItems().map((virtualRow) => {
                  const row = rows[virtualRow.index];
                  if (!row) {
                    return null;
                  }
                  return (
                    <Box
                      key={row.key}
                      sx={{
                        position: "absolute",
                        insetInline: 0,
                        top: 0,
                        transform: `translateY(${virtualRow.start}px)`,
                      }}
                    >
                      {renderRow(row)}
                    </Box>
                  );
                })}
              </Box>
            </Box>
          ) : (
            <Box
              tabIndex={0}
              role="tree"
              aria-label="Span 瀑布图"
              onKeyDown={handleKeyDown}
              sx={{ "&:focus-visible": { outline: "none" } }}
            >
              {rows.map(renderRow)}
            </Box>
          )}
        </Box>
      </Box>

      {selected && <SpanDetail span={selected} onClose={() => setSelected(null)} />}
    </Paper>
  );
}

export function SpanDetail({ span, onClose }: { span: TraceSpan; onClose: () => void }) {
  const attributes = parseJson(span.spanAttributes);
  const events = parseJson(span.spanEvents);

  return (
    <Drawer
      anchor="right"
      open
      onClose={onClose}
      sx={{
        "& .MuiDrawer-paper": {
          width: { xs: "100vw", sm: 520 },
          maxWidth: "100%",
          bgcolor: "#f8f5ee",
        },
      }}
    >
      <Box sx={{ height: "100%", display: "flex", flexDirection: "column" }}>
        <Stack
          direction="row"
          spacing={1}
          sx={{
            justifyContent: "space-between",
            alignItems: "center",
            px: 2,
            py: 1.5,
            borderBottom: "1px solid #e1dcd1",
            bgcolor: "background.paper",
          }}
        >
          <Stack
            direction="row"
            spacing={1}
            sx={{
              alignItems: "center",
              minWidth: 0,
            }}
          >
            <Braces size={17} color="#2f7565" />
            <Typography
              noWrap
              sx={{
                fontWeight: 700,
              }}
            >
              {span.spanName}
            </Typography>
            <Chip
              size="small"
              label={span.statusCode}
              color={span.statusCode === "ERROR" ? "error" : "success"}
              variant="outlined"
            />
          </Stack>
          <Tooltip title="关闭详情">
            <IconButton size="small" onClick={onClose} aria-label="关闭详情">
              <X size={17} />
            </IconButton>
          </Tooltip>
        </Stack>

        <Box sx={{ flex: 1, minHeight: 0, overflowY: "auto" }}>
          <Box
            sx={{
              display: "grid",
              gridTemplateColumns: { xs: "1fr", sm: "repeat(2, minmax(0, 1fr))" },
              gap: 1.5,
              px: 2,
              py: 1.5,
            }}
          >
            <DetailItem label="服务" value={span.serviceName} />
            <DetailItem label="类型" value={span.spanKind} />
            <DetailItem label="开始时间" value={formatTimestamp(span.timestamp)} />
            <DetailItem label="耗时" value={formatDuration(span.durationNano / 1_000_000)} />
            <DetailItem label="Span ID" value={span.spanId} copyable />
            <DetailItem label="父级 Span" value={span.parentSpanId ?? "root"} />
          </Box>

          {span.statusMessage && (
            <Box sx={{ px: 2, pb: 1.5 }}>
              <Typography
                variant="caption"
                color="error.main"
                sx={{
                  fontWeight: 700,
                }}
              >
                {span.statusMessage}
              </Typography>
            </Box>
          )}

          <Divider />
          <Stack direction="column" spacing={2} sx={{ p: 2 }}>
            <JsonBlock title="属性 Attributes" value={attributes} />
            <JsonBlock title="事件 Events" value={events} />
          </Stack>
        </Box>
      </Box>
    </Drawer>
  );
}

function DetailItem({
  label,
  value,
  copyable = false,
}: {
  label: string;
  value: string;
  copyable?: boolean;
}) {
  return (
    <Box>
      <Typography variant="caption" color="text.secondary">
        {label}
      </Typography>
      <Stack
        direction="row"
        spacing={0.5}
        sx={{
          alignItems: "center",
        }}
      >
        <Typography variant="body2" sx={{ fontFamily: "monospace", wordBreak: "break-all" }}>
          {value}
        </Typography>
        {copyable && (
          <Tooltip title="复制">
            <IconButton
              size="small"
              onClick={() => void navigator.clipboard?.writeText(value)}
              aria-label={`复制 ${label}`}
            >
              <Copy size={14} />
            </IconButton>
          </Tooltip>
        )}
      </Stack>
    </Box>
  );
}

function JsonBlock({ title, value }: { title: string; value: unknown }) {
  return (
    <Box sx={{ flex: 1, minWidth: 0 }}>
      <Typography
        variant="caption"
        color="text.secondary"
        sx={{
          fontWeight: 700,
        }}
      >
        {title}
      </Typography>
      <Box
        component="pre"
        sx={{
          m: 0,
          mt: 0.5,
          p: 1.25,
          maxHeight: 180,
          overflow: "auto",
          bgcolor: "#162622",
          color: "#dfe9e4",
          fontSize: 12,
          borderRadius: 1,
        }}
      >
        {JSON.stringify(value ?? {}, null, 2)}
      </Box>
    </Box>
  );
}

function SpanKindIcon({ kind, error }: { kind: string; error: boolean }) {
  const color = error ? "#b44737" : kindColor(kind);
  const normalized = kind.toLowerCase();
  if (normalized === "client" || normalized === "producer") {
    return <Database size={16} color={color} aria-label={kind} />;
  }
  if (normalized === "consumer") {
    return <GitBranch size={16} color={color} aria-label={kind} />;
  }
  if (normalized === "server") {
    return <Server size={16} color={color} aria-label={kind} />;
  }
  return <Clock3 size={16} color={color} aria-label={kind} />;
}

function kindColor(kind: string) {
  switch (kind.toLowerCase()) {
    case "server":
      return "#3f6f88";
    case "client":
      return "#4b8b78";
    case "producer":
      return "#8b5f78";
    case "consumer":
      return "#b47b24";
    case "internal":
      return "#5d6f9c";
    default:
      return "#4c6b61";
  }
}

function isError(span: TraceSpan) {
  return span.statusCode.toUpperCase() === "ERROR";
}

function byStart(left: TraceSpan, right: TraceSpan) {
  const delta = new Date(left.timestamp).getTime() - new Date(right.timestamp).getTime();
  return delta !== 0 ? delta : left.spanId.localeCompare(right.spanId);
}

function buildTree(spans: TraceSpan[]) {
  const spanById = new Map(spans.map((span) => [span.spanId, span]));
  const childrenByParent = new Map<string, TraceSpan[]>();
  const roots: TraceSpan[] = [];
  const orphanRoots: TraceSpan[] = [];

  for (const span of spans) {
    if (!span.parentSpanId) {
      roots.push(span);
      continue;
    }
    if (!spanById.has(span.parentSpanId)) {
      orphanRoots.push(span);
      continue;
    }
    const siblings = childrenByParent.get(span.parentSpanId) ?? [];
    siblings.push(span);
    childrenByParent.set(span.parentSpanId, siblings);
  }

  const seen = new Set<string>();
  const toNode = (span: TraceSpan): SpanNode | null => {
    if (seen.has(span.spanId)) {
      return null;
    }
    seen.add(span.spanId);
    const children = (childrenByParent.get(span.spanId) ?? [])
      .slice()
      .sort(byStart)
      .map(toNode)
      .filter((node): node is SpanNode => node !== null);
    return { span, children };
  };

  roots.sort(byStart);
  orphanRoots.sort(byStart);
  return {
    spanById,
    roots: roots.map(toNode).filter((node): node is SpanNode => node !== null),
    orphanRoots: orphanRoots.map(toNode).filter((node): node is SpanNode => node !== null),
  };
}

function flattenRows(
  tree: ReturnType<typeof buildTree>,
  collapsed: Set<string>,
  filter: { included: Set<string> } | null,
): Row[] {
  const rows: Row[] = [];

  const walk = (node: SpanNode, depth: number) => {
    if (filter && !filter.included.has(node.span.spanId)) {
      return;
    }
    const isCollapsed = !filter && collapsed.has(node.span.spanId);
    rows.push({
      kind: "span",
      key: `span-${node.span.spanId}`,
      span: node.span,
      depth,
      hasChildren: node.children.length > 0,
      collapsed: isCollapsed,
    });
    if (!isCollapsed) {
      node.children.forEach((child) => walk(child, depth + 1));
    }
  };

  tree.roots.forEach((node) => walk(node, 0));

  const orphans = tree.orphanRoots.filter(
    (node) => !filter || filter.included.has(node.span.spanId),
  );
  if (orphans.length > 0) {
    rows.push({
      kind: "group",
      key: "orphan-group",
      label: "孤儿 Span",
      count: countNodes(orphans),
    });
    orphans.forEach((node) => walk(node, 0));
  }

  return rows;
}

function countNodes(nodes: SpanNode[]): number {
  return nodes.reduce((total, node) => total + 1 + countNodes(node.children), 0);
}

function buildTimeline(spans: TraceSpan[]) {
  if (spans.length === 0) {
    return { start: 0, totalMs: 1 };
  }
  const starts = spans.map((span) => new Date(span.timestamp).getTime());
  const ends = spans.map((span) => new Date(span.timestampEnd).getTime());
  const start = Math.min(...starts);
  const end = Math.max(...ends);
  return { start, totalMs: Math.max(end - start, 1) };
}

function readStoredLabelWidth() {
  try {
    const stored = Number(localStorage.getItem(LABEL_WIDTH_STORAGE_KEY));
    if (Number.isFinite(stored) && stored > 0) {
      return Math.min(MAX_LABEL_WIDTH, Math.max(MIN_LABEL_WIDTH, stored));
    }
  } catch {
    // localStorage 不可用时使用默认列宽
  }
  return DEFAULT_LABEL_WIDTH;
}

function clampPan(value: number, totalMs: number, zoom: number) {
  const maximum = Math.max(0, totalMs - totalMs / zoom);
  return Math.min(Math.max(0, value), maximum);
}

function clamp(value: number, minimum: number, maximum: number) {
  return Math.min(Math.max(value, minimum), maximum);
}

function formatOffset(offsetMs: number) {
  if (offsetMs < 1) {
    return "0";
  }
  if (offsetMs < 1000) {
    return `${offsetMs.toFixed(0)} ms`;
  }
  return `${(offsetMs / 1000).toFixed(2)} s`;
}
