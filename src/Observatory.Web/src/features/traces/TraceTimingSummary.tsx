import { useMemo, useState } from "react";
import {
  Box,
  Collapse,
  IconButton,
  LinearProgress,
  Paper,
  Stack,
  Tooltip,
  Typography,
} from "@mui/material";
import { ChevronDown, ChevronRight, Timer } from "lucide-react";
import type { TraceSpan } from "../../shared/types";
import { computeTraceTiming } from "./traceTiming";
import { formatDuration } from "../../shared/utils";

export function TraceTimingSummary({ spans }: { spans: TraceSpan[] }) {
  const timing = useMemo(() => computeTraceTiming(spans), [spans]);
  const [expanded, setExpanded] = useState(false);

  if (timing.spanCount === 0) {
    return null;
  }

  return (
    <Paper
      variant="outlined"
      sx={{
        mt: 1.5,
        borderColor: "divider",
        px: 2,
        py: 1.5,
      }}
    >
      <Stack
        direction="row"
        spacing={1}
        sx={{ justifyContent: "space-between", alignItems: "center" }}
      >
        <Stack direction="row" spacing={1} sx={{ alignItems: "center", minWidth: 0 }}>
          <Timer size={17} color="#2f7565" />
          <Typography variant="h3">耗时分解</Typography>
          {!expanded && (
            <Typography variant="caption" color="text.secondary" noWrap>
              总耗时 {formatDuration(timing.elapsedMs)} · 重叠{" "}
              {formatDuration(timing.overlapExcessMs)}· 未覆盖 {formatDuration(timing.uncoveredMs)}
            </Typography>
          )}
        </Stack>
        <Stack direction="row" spacing={1} sx={{ alignItems: "center", flexShrink: 0 }}>
          {expanded && (
            <Typography variant="caption" color="text.secondary">
              按时间戳记账：父子不重复计算，并行兄弟会重复计入自耗时
            </Typography>
          )}
          <Tooltip title={expanded ? "收起耗时分解" : "展开耗时分解"}>
            <IconButton
              size="small"
              aria-label={expanded ? "收起耗时分解" : "展开耗时分解"}
              aria-expanded={expanded}
              onClick={() => setExpanded((current) => !current)}
            >
              {expanded ? <ChevronDown size={17} /> : <ChevronRight size={17} />}
            </IconButton>
          </Tooltip>
        </Stack>
      </Stack>

      <Collapse in={expanded} unmountOnExit>
        <Box sx={{ mt: 1.5 }}>
          <Box
            sx={{
              display: "grid",
              gridTemplateColumns: {
                xs: "repeat(2, minmax(0, 1fr))",
                md: "repeat(5, minmax(0, 1fr))",
              },
              gap: 2,
            }}
          >
            <TimingMetric label="总耗时" value={formatDuration(timing.elapsedMs)} />
            <TimingMetric
              label="自身耗时合计"
              value={formatDuration(timing.summedSelfMs)}
              hint="各 Span 时长减去子 Span 覆盖时长后的总和"
            />
            <TimingMetric
              label="重叠工作"
              value={formatDuration(timing.overlapExcessMs)}
              hint="并行 Span 造成的自耗时重复量"
            />
            <TimingMetric
              label="未覆盖"
              value={formatDuration(timing.uncoveredMs)}
              hint={`时间窗内没有任何 Span 覆盖的部分，占 ${timing.coveragePercent.toFixed(1)}% 已覆盖`}
            />
            <TimingMetric label="峰值并发" value={`${timing.peakConcurrency} 层`} />
          </Box>

          <Box sx={{ mt: 1.5 }}>
            <Stack direction="row" sx={{ justifyContent: "space-between", mb: 0.5 }}>
              <Typography variant="caption" color="text.secondary">
                时间窗覆盖
              </Typography>
              <Typography variant="caption" color="text.secondary">
                {timing.coveragePercent.toFixed(1)}%
              </Typography>
            </Stack>
            <LinearProgress
              variant="determinate"
              value={Math.min(Math.max(timing.coveragePercent, 0), 100)}
              sx={{ height: 8, borderRadius: 1, bgcolor: "#e8e3d8" }}
            />
          </Box>

          {timing.hotspots.length > 0 && (
            <Box sx={{ mt: 1.75 }}>
              <Typography variant="caption" color="text.secondary" sx={{ fontWeight: 700 }}>
                自身耗时 Top {timing.hotspots.length}
              </Typography>
              <Stack spacing={0.75} sx={{ mt: 0.75 }}>
                {timing.hotspots.map((hotspot) => (
                  <Box key={hotspot.span.spanId}>
                    <Stack
                      direction="row"
                      spacing={1}
                      sx={{ justifyContent: "space-between", alignItems: "baseline" }}
                    >
                      <Typography variant="body2" noWrap sx={{ minWidth: 0, fontWeight: 600 }}>
                        {hotspot.span.spanName}
                        <Typography
                          component="span"
                          variant="caption"
                          color="text.secondary"
                          sx={{ ml: 0.75 }}
                        >
                          {hotspot.span.serviceName}
                        </Typography>
                      </Typography>
                      <Typography
                        variant="caption"
                        color="text.secondary"
                        sx={{ flexShrink: 0, fontVariantNumeric: "tabular-nums" }}
                      >
                        {formatDuration(hotspot.selfMs)} · {(hotspot.share * 100).toFixed(0)}%
                      </Typography>
                    </Stack>
                    <LinearProgress
                      variant="determinate"
                      value={Math.min(Math.max(hotspot.share * 100, 0), 100)}
                      sx={{ mt: 0.5, height: 4, borderRadius: 1, bgcolor: "#e8e3d8" }}
                    />
                  </Box>
                ))}
              </Stack>
            </Box>
          )}
        </Box>
      </Collapse>
    </Paper>
  );
}

function TimingMetric({ label, value, hint }: { label: string; value: string; hint?: string }) {
  return (
    <Box>
      {hint ? (
        <Tooltip title={hint}>
          <Typography
            variant="caption"
            color="text.secondary"
            sx={{ textDecoration: "underline dotted", cursor: "help" }}
          >
            {label}
          </Typography>
        </Tooltip>
      ) : (
        <Typography variant="caption" color="text.secondary">
          {label}
        </Typography>
      )}
      <Typography variant="body1" sx={{ fontWeight: 700, fontVariantNumeric: "tabular-nums" }}>
        {value}
      </Typography>
    </Box>
  );
}
