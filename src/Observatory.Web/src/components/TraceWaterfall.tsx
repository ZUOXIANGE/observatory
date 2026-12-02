import { useMemo, useRef, useState } from "react";
import { useVirtualizer } from "@tanstack/react-virtual";
import {
  Box,
  Chip,
  Divider,
  Drawer,
  IconButton,
  Paper,
  Stack,
  Tooltip,
  Typography,
} from "@mui/material";
import { AlertTriangle, Braces, Clock3, Copy, Database, GitBranch, Server, X } from "lucide-react";
import type { TraceResponse, TraceSpan } from "../types";
import { formatDuration, formatTimestamp, parseJson } from "../utils";

type FlatSpan = {
  span: TraceSpan;
  depth: number;
};

type WaterfallRow =
  | { kind: "span"; key: string; value: FlatSpan }
  | { kind: "group"; key: string; label: string; count: number };

const ROW_HEIGHT = 44;

export function TraceWaterfall({ trace }: { trace: TraceResponse }) {
  const [selected, setSelected] = useState<TraceSpan | null>(null);
  const parentRef = useRef<HTMLDivElement>(null);
  const rows = useMemo(() => flattenSpans(trace), [trace]);
  const timeline = useMemo(() => buildTimeline(trace.spans), [trace.spans]);
  const virtualize = rows.length > 120;
  const virtualizer = useVirtualizer({
    count: rows.length,
    getScrollElement: () => parentRef.current,
    estimateSize: () => ROW_HEIGHT,
    overscan: 12,
  });

  const renderRow = (row: WaterfallRow) => {
    if (row.kind === "group") {
      return (
        <Stack
          key={row.key}
          direction="row"
          spacing={1}
          sx={{
            alignItems: "center",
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

    const { span, depth } = row.value;
    const startMs = Math.max(0, new Date(span.timestamp).getTime() - timeline.start);
    const durationMs = span.durationNano / 1_000_000;
    const leftPercent = timeline.totalMs <= 0 ? 0 : (startMs / timeline.totalMs) * 100;
    const widthPercent =
      timeline.totalMs <= 0 ? 100 : Math.max((durationMs / timeline.totalMs) * 100, 0.5);
    const isError = span.statusCode.toUpperCase() === "ERROR";

    return (
      <Box
        key={row.key}
        role="button"
        tabIndex={0}
        onClick={() => setSelected(span)}
        onKeyDown={(event) => {
          if (event.key === "Enter" || event.key === " ") {
            setSelected(span);
          }
        }}
        sx={{
          height: ROW_HEIGHT,
          display: "grid",
          gridTemplateColumns: { xs: "300px minmax(420px, 1fr)", lg: "380px 1fr" },
          alignItems: "center",
          cursor: "pointer",
          bgcolor: selected?.spanId === span.spanId ? "#e8f0eb" : "transparent",
          borderBottom: "1px solid #ebe7de",
          "&:hover": { bgcolor: "#f6f3eb" },
          "&:focus-visible": {
            outline: "2px solid #2f7565",
            outlineOffset: -2,
          },
        }}
      >
        <Stack
          direction="row"
          spacing={1}
          sx={{
            alignItems: "center",
            minWidth: 0,
            pl: 2 + Math.min(depth, 16) * 1.5,
            pr: 1.5,

            backgroundImage:
              depth > 0
                ? "linear-gradient(to right, transparent 9px, #d7d2c8 9px, #d7d2c8 10px, transparent 10px)"
                : "none",

            backgroundRepeat: "no-repeat",
          }}
        >
          <SpanKindIcon kind={span.spanKind} error={isError} />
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
        <Box sx={{ position: "relative", height: ROW_HEIGHT, pr: 3 }}>
          <Box
            sx={{
              position: "absolute",
              top: 14,
              left: `${leftPercent}%`,
              width: `${Math.min(widthPercent, 100 - leftPercent)}%`,
              minWidth: 3,
              height: 16,
              bgcolor: isError ? "#c45f4b" : span.isOrphan ? "#909892" : "#4b8b78",
              borderRadius: "2px",
              opacity: span.isOrphan ? 0.72 : 1,
            }}
          />
          <Typography
            variant="caption"
            sx={{
              position: "absolute",
              top: 14,
              right: 8,
              bgcolor: "rgba(255,253,248,.84)",
              px: 0.5,
              color: isError ? "error.dark" : "text.secondary",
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
      variant="outlined"
      sx={{
        mt: 2,
        borderColor: "divider",
        overflow: "hidden",
      }}
    >
      <Box
        sx={{
          px: 2,
          py: 1.25,
          display: "grid",
          gridTemplateColumns: { xs: "300px minmax(420px, 1fr)", lg: "380px 1fr" },
          bgcolor: "#faf8f2",
          borderBottom: "1px solid #ddd9ce",
          minWidth: 720,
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
        <Typography
          variant="caption"
          color="text.secondary"
          sx={{
            fontWeight: 750,
          }}
        >
          TIMELINE · 0 → {formatDuration(trace.summary.durationMs)}
        </Typography>
      </Box>

      <Box sx={{ overflowX: "auto" }}>
        <Box sx={{ minWidth: 760 }}>
          {virtualize ? (
            <Box ref={parentRef} sx={{ height: 560, overflowY: "auto" }}>
              <Box
                sx={{
                  height: virtualizer.getTotalSize(),
                  position: "relative",
                }}
              >
                {virtualizer.getVirtualItems().map((virtualRow) => {
                  const row = rows[virtualRow.index];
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
            rows.map(renderRow)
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
  const color = error ? "#b44737" : kind === "client" ? "#3f6f88" : "#4c6b61";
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

function flattenSpans(trace: TraceResponse): WaterfallRow[] {
  const spanById = new Map(trace.spans.map((span) => [span.spanId, span]));
  const children = new Map<string, TraceSpan[]>();
  const roots: TraceSpan[] = [];

  for (const span of trace.spans) {
    if (!span.parentSpanId || !spanById.has(span.parentSpanId)) {
      if (!span.isOrphan) {
        roots.push(span);
      }
      continue;
    }
    const current = children.get(span.parentSpanId) ?? [];
    current.push(span);
    children.set(span.parentSpanId, current);
  }

  const rows: WaterfallRow[] = [];
  const seen = new Set<string>();
  const append = (span: TraceSpan, depth: number) => {
    if (seen.has(span.spanId)) {
      return;
    }
    seen.add(span.spanId);
    rows.push({
      kind: "span",
      key: `span-${span.spanId}`,
      value: { span, depth },
    });
    for (const child of children.get(span.spanId) ?? []) {
      append(child, depth + 1);
    }
  };

  roots
    .sort((left, right) => left.timestamp.localeCompare(right.timestamp))
    .forEach((span) => append(span, 0));

  const orphans = trace.spans
    .filter((span) => span.isOrphan)
    .sort((left, right) => left.timestamp.localeCompare(right.timestamp));
  if (orphans.length > 0) {
    rows.push({
      kind: "group",
      key: "orphan-group",
      label: "孤儿 Span",
      count: orphans.length,
    });
    orphans.forEach((span) => append(span, 0));
  }

  return rows;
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
