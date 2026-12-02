import { useRef, useState, type PointerEvent } from "react";
import { Box, Button, IconButton, Stack, Tooltip, Typography } from "@mui/material";
import { ChevronUp, RotateCcw } from "lucide-react";
import type { LogHistogramBucket } from "./logHistogram";
import { formatAxisTime, formatCompactCount } from "./logFormatting";

const chartHeight = 88;

export function LogsHistogram({
  buckets,
  spanMs,
  intervalMinutes,
  maximumCount,
  total,
  loading,
  customRangeActive,
  onSelectRange,
  onResetRange,
  onHide,
}: {
  buckets: LogHistogramBucket[];
  spanMs: number;
  intervalMinutes: number;
  maximumCount: number;
  total: number;
  loading: boolean;
  customRangeActive: boolean;
  onSelectRange: (from: number, to: number) => void;
  onResetRange: () => void;
  onHide: () => void;
}) {
  const containerRef = useRef<HTMLDivElement | null>(null);
  const [dragAnchor, setDragAnchor] = useState<number | null>(null);
  const [dragCurrent, setDragCurrent] = useState<number | null>(null);

  if (!buckets.length) {
    return null;
  }

  const bucketCount = buckets.length;

  const indexAt = (clientX: number) => {
    const rect = containerRef.current?.getBoundingClientRect();
    if (!rect || rect.width <= 0) {
      return 0;
    }
    const ratio = Math.min(0.9999, Math.max(0, (clientX - rect.left) / rect.width));
    return Math.floor(ratio * bucketCount);
  };

  const startDrag = (event: PointerEvent<HTMLDivElement>) => {
    const index = indexAt(event.clientX);
    setDragAnchor(index);
    setDragCurrent(index);
    event.currentTarget.setPointerCapture(event.pointerId);
  };

  const moveDrag = (event: PointerEvent<HTMLDivElement>) => {
    if (dragAnchor === null) {
      return;
    }
    setDragCurrent(indexAt(event.clientX));
  };

  const finishDrag = (event: PointerEvent<HTMLDivElement>) => {
    if (dragAnchor === null) {
      return;
    }
    const current = indexAt(event.clientX);
    const first = Math.min(dragAnchor, current);
    const last = Math.max(dragAnchor, current);
    setDragAnchor(null);
    setDragCurrent(null);
    if (event.currentTarget.hasPointerCapture(event.pointerId)) {
      event.currentTarget.releasePointerCapture(event.pointerId);
    }
    const from = buckets[first]?.start;
    const to = buckets[last]?.end;
    if (Number.isFinite(from) && Number.isFinite(to) && to > from) {
      onSelectRange(from, to);
    }
  };

  const selection =
    dragAnchor !== null && dragCurrent !== null
      ? {
          first: Math.min(dragAnchor, dragCurrent),
          last: Math.max(dragAnchor, dragCurrent),
        }
      : null;

  const from = buckets[0].start;

  return (
    <Box
      sx={{
        border: "1px solid",
        borderColor: "divider",
        bgcolor: "background.paper",
        borderRadius: 1,
        px: 1.75,
        pt: 1.25,
        pb: 1,
        mb: 1.5,
        opacity: loading ? 0.72 : 1,
        transition: "opacity .2s ease",
      }}
    >
      <Stack
        direction={{ xs: "column", sm: "row" }}
        spacing={1}
        sx={{
          justifyContent: "space-between",
          alignItems: { xs: "flex-start", sm: "center" },
          mb: 0.75,
        }}
      >
        <Stack direction="row" spacing={1.25} sx={{ alignItems: "center", flexWrap: "wrap" }}>
          <Typography variant="h3">日志量趋势</Typography>
          <Typography variant="caption" color="text.secondary">
            {intervalMinutes} 分钟 / 桶 · 峰值 {formatCompactCount(maximumCount)} · 拖动选择时间范围
          </Typography>
        </Stack>
        <Stack direction="row" spacing={1.25} sx={{ alignItems: "center", flexWrap: "wrap" }}>
          <LegendLabel color="primary.main" label="正常" />
          <LegendLabel color="warning.main" label="警告" />
          <LegendLabel color="error.main" label="错误" />
          {customRangeActive && (
            <Button
              size="small"
              variant="text"
              startIcon={<RotateCcw size={14} />}
              onClick={onResetRange}
            >
              重置时间
            </Button>
          )}
          <Tooltip title="隐藏趋势图">
            <IconButton size="small" aria-label="隐藏趋势图" onClick={onHide}>
              <ChevronUp size={16} />
            </IconButton>
          </Tooltip>
        </Stack>
      </Stack>

      <Box sx={{ position: "relative" }}>
        <Box
          ref={containerRef}
          role="img"
          aria-label={`日志量趋势，共 ${total} 条日志，可拖动选择时间范围`}
          onPointerDown={startDrag}
          onPointerMove={moveDrag}
          onPointerUp={finishDrag}
          onPointerCancel={finishDrag}
          sx={{
            display: "flex",
            alignItems: "flex-end",
            gap: "2px",
            height: chartHeight,
            mt: 0.5,
            borderBottom: "1px solid",
            borderColor: "divider",
            cursor: "crosshair",
            touchAction: "none",
            userSelect: "none",
          }}
        >
          {buckets.map((bucket, index) => {
            const errors = Math.max(0, bucket.errors);
            const warnings = Math.max(0, bucket.warnings);
            const normal = Math.max(0, bucket.count - errors - warnings);
            const barHeight = bucket.count
              ? Math.max(3, (bucket.count / Math.max(maximumCount, 1)) * chartHeight)
              : 2;
            return (
              <Tooltip
                key={index}
                placement="top"
                title={`${formatAxisTime(bucket.start, spanMs)} – ${formatAxisTime(
                  bucket.end,
                  spanMs,
                )} · ${bucket.count} 条（错误 ${errors} / 警告 ${warnings}）`}
              >
                <Box
                  sx={{
                    flex: 1,
                    minWidth: 2,
                    height: "100%",
                    display: "flex",
                    flexDirection: "column",
                    justifyContent: "flex-end",
                  }}
                >
                  <Box
                    sx={{
                      height: `${barHeight}px`,
                      display: "flex",
                      flexDirection: "column",
                      opacity: bucket.count ? 0.92 : 0.25,
                      "&:hover": { opacity: 1 },
                    }}
                  >
                    {errors > 0 && (
                      <Box
                        sx={{ height: `${(errors / bucket.count) * 100}%`, bgcolor: "error.main" }}
                      />
                    )}
                    {warnings > 0 && (
                      <Box
                        sx={{
                          height: `${(warnings / bucket.count) * 100}%`,
                          bgcolor: "warning.main",
                        }}
                      />
                    )}
                    <Box
                      sx={{
                        flex: bucket.count && normal > 0 ? 1 : 0,
                        minHeight: bucket.count ? (normal > 0 ? 1 : 0) : 2,
                        bgcolor: bucket.count ? "primary.main" : "action.disabledBackground",
                      }}
                    />
                  </Box>
                </Box>
              </Tooltip>
            );
          })}
          {selection && (
            <Box
              sx={{
                position: "absolute",
                top: 0,
                bottom: 0,
                left: `${(selection.first / bucketCount) * 100}%`,
                width: `${((selection.last - selection.first + 1) / bucketCount) * 100}%`,
                border: "1px solid",
                borderColor: "primary.main",
                bgcolor: "rgba(47,117,101,.12)",
                pointerEvents: "none",
              }}
            />
          )}
        </Box>
        <Stack
          direction="row"
          sx={{
            justifyContent: "space-between",
            mt: 0.5,
          }}
        >
          {[0, 0.25, 0.5, 0.75, 1].map((ratio) => (
            <Typography key={ratio} variant="caption" color="text.secondary">
              {formatAxisTime(from + spanMs * ratio, spanMs)}
            </Typography>
          ))}
        </Stack>
      </Box>
    </Box>
  );
}

function LegendLabel({ color, label }: { color: string; label: string }) {
  return (
    <Stack direction="row" spacing={0.5} sx={{ alignItems: "center" }}>
      <Box sx={{ width: 8, height: 8, borderRadius: 0.5, bgcolor: color }} />
      <Typography variant="caption" color="text.secondary">
        {label}
      </Typography>
    </Stack>
  );
}
