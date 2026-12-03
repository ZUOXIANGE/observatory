import { useMemo, useState } from "react";
import { Box, Button, Paper, Stack, Typography } from "@mui/material";
import { ZoomIn, ZoomOut } from "lucide-react";
import type { TraceResponse, TraceSpan } from "../../shared/types";
import { formatDuration, formatTimestamp } from "../../shared/utils";
import { SpanDetail } from "./TraceWaterfall";

const serviceColors = [
  "#2f7565",
  "#46748b",
  "#b47b24",
  "#8b5f78",
  "#587a3f",
  "#a75d4d",
  "#5d6f9c",
  "#7c6a4f",
];

export function TraceFlameGraph({
  trace,
  variant,
}: {
  trace: TraceResponse;
  variant: "flame" | "gantt";
}) {
  const [selected, setSelected] = useState<TraceSpan | null>(null);
  const [zoom, setZoom] = useState({ start: 0, end: 100 });
  const timeline = useMemo(() => buildTimeline(trace.spans), [trace.spans]);
  const rows = useMemo(
    () => (variant === "flame" ? buildFlameRows(trace.spans) : buildServiceRows(trace.spans)),
    [trace.spans, variant],
  );
  const zoomSpan = Math.max(zoom.end - zoom.start, 1);

  const zoomIn = () => {
    const inset = zoomSpan * 0.2;
    setZoom({
      start: Math.min(95, zoom.start + inset),
      end: Math.max(5, zoom.end - inset),
    });
  };

  const position = (span: TraceSpan) => {
    const startMs = Math.max(0, new Date(span.timestamp).getTime() - timeline.start);
    const left = timeline.totalMs <= 0 ? 0 : (startMs / timeline.totalMs) * 100;
    const width =
      timeline.totalMs <= 0
        ? 100
        : Math.max((span.durationNano / 1_000_000 / timeline.totalMs) * 100, 0.35);
    return {
      left: Math.max(0, Math.min(100, ((left - zoom.start) / zoomSpan) * 100)),
      width: Math.max(0.2, Math.min(100, (width / zoomSpan) * 100)),
    };
  };

  return (
    <Paper variant="outlined" sx={{ mt: 2, overflow: "hidden" }}>
      <Stack
        direction="row"
        sx={{
          justifyContent: "space-between",
          alignItems: "center",
          px: 2,
          minHeight: 50,
          borderBottom: "1px solid",
          borderColor: "divider",
        }}
      >
        <Box>
          <Typography variant="h3">{variant === "flame" ? "火焰图" : "甘特图"}</Typography>
          <Typography variant="caption" color="text.secondary">
            {rows.length} 行 · {formatDuration(trace.summary.durationMs)}
          </Typography>
        </Box>
        <Stack direction="row" spacing={1}>
          <Button
            size="small"
            startIcon={<ZoomIn size={15} />}
            onClick={zoomIn}
            disabled={zoomSpan <= 10}
          >
            放大
          </Button>
          <Button
            size="small"
            startIcon={<ZoomOut size={15} />}
            onClick={() => setZoom({ start: 0, end: 100 })}
            disabled={zoom.start === 0 && zoom.end === 100}
          >
            重置
          </Button>
        </Stack>
      </Stack>

      <Box sx={{ overflowX: "auto" }}>
        <Box sx={{ minWidth: 760 }}>
          {rows.map((row) => (
            <Box
              key={row.key}
              sx={{
                display: "grid",
                gridTemplateColumns: { xs: "170px minmax(540px, 1fr)", md: "210px 1fr" },
                minHeight: variant === "flame" ? 38 : 42,
                borderBottom: "1px solid",
                borderColor: "divider",
              }}
            >
              <Stack
                sx={{
                  justifyContent: "center",
                  px: 1.5,
                  pl: variant === "flame" ? 1.5 + Math.min(row.depth, 12) * 1.2 : 1.5,
                  minWidth: 0,
                }}
              >
                <Typography
                  variant="caption"
                  noWrap
                  sx={{
                    fontWeight: 700,
                  }}
                >
                  {row.label}
                </Typography>
                <Typography variant="caption" color="text.secondary" noWrap>
                  {row.detail}
                </Typography>
              </Stack>
              <Box sx={{ position: "relative", minHeight: 38, my: 0.5 }}>
                {row.spans.map((span) => {
                  const geometry = position(span);
                  const isError = span.statusCode.toUpperCase() === "ERROR";
                  const color = isError ? "#bc5c4b" : colorForService(span.serviceName, span);
                  return (
                    <Box
                      key={span.spanId}
                      component="button"
                      type="button"
                      title={`${span.spanName} · ${formatDuration(span.durationNano / 1_000_000)} · ${formatTimestamp(span.timestamp)}`}
                      onClick={() => setSelected(span)}
                      sx={{
                        position: "absolute",
                        top: variant === "flame" ? 7 : 10,
                        left: `${geometry.left}%`,
                        width: `${geometry.width}%`,
                        minWidth: 3,
                        height: variant === "flame" ? 24 : 20,
                        border: 0,
                        px: 0.5,
                        overflow: "hidden",
                        whiteSpace: "nowrap",
                        textOverflow: "ellipsis",
                        textAlign: "left",
                        color: "#fff",
                        bgcolor: color,
                        opacity: selected?.spanId === span.spanId ? 1 : 0.88,
                        outline: selected?.spanId === span.spanId ? "2px solid #172420" : "none",
                        cursor: "pointer",
                        fontSize: 10.5,
                      }}
                    >
                      {geometry.width > 8 ? span.spanName : ""}
                    </Box>
                  );
                })}
              </Box>
            </Box>
          ))}
        </Box>
      </Box>
      {selected && (
        <SpanDetail
          span={selected}
          trace={trace}
          onSelect={setSelected}
          onClose={() => setSelected(null)}
        />
      )}
    </Paper>
  );
}

type VisualRow = {
  key: string;
  label: string;
  detail: string;
  depth: number;
  spans: TraceSpan[];
};

function buildFlameRows(spans: TraceSpan[]): VisualRow[] {
  const byId = new Map(spans.map((span) => [span.spanId, span]));
  const depth = (span: TraceSpan) => {
    let current = span;
    let value = 0;
    const seen = new Set<string>();
    while (
      current.parentSpanId &&
      byId.has(current.parentSpanId) &&
      !seen.has(current.parentSpanId)
    ) {
      seen.add(current.parentSpanId);
      current = byId.get(current.parentSpanId)!;
      value++;
    }
    return value;
  };

  return [...spans]
    .sort((left, right) => {
      const time = new Date(left.timestamp).getTime() - new Date(right.timestamp).getTime();
      return time || right.durationNano - left.durationNano;
    })
    .map((span) => ({
      key: span.spanId,
      label: span.spanName,
      detail: span.serviceName,
      depth: depth(span),
      spans: [span],
    }));
}

function buildServiceRows(spans: TraceSpan[]): VisualRow[] {
  const groups = new Map<string, TraceSpan[]>();
  for (const span of spans) {
    const list = groups.get(span.serviceName) ?? [];
    list.push(span);
    groups.set(span.serviceName, list);
  }
  return [...groups.entries()]
    .sort(([left], [right]) => left.localeCompare(right))
    .map(([service, serviceSpans]) => ({
      key: service,
      label: service,
      detail: `${serviceSpans.length} spans · ${formatDuration(
        Math.max(...serviceSpans.map((span) => span.durationNano / 1_000_000)),
      )}`,
      depth: 0,
      spans: serviceSpans.sort(
        (left, right) => new Date(left.timestamp).getTime() - new Date(right.timestamp).getTime(),
      ),
    }));
}

function colorForService(service: string, span: TraceSpan) {
  const seed = [...service].reduce((sum, character) => sum + character.charCodeAt(0), 0);
  if (span.isOrphan) {
    return "#8d9691";
  }
  return serviceColors[seed % serviceColors.length];
}

function buildTimeline(spans: TraceSpan[]) {
  const starts = spans.map((span) => new Date(span.timestamp).getTime());
  const ends = spans.map(
    (span) => new Date(span.timestamp).getTime() + span.durationNano / 1_000_000,
  );
  const start = Math.min(...starts);
  const end = Math.max(...ends);
  return { start, totalMs: Math.max(end - start, 1) };
}
