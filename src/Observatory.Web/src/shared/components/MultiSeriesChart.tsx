import { useMemo, useState } from "react";
import { Box, Stack, Typography } from "@mui/material";
import {
  CartesianGrid,
  Line,
  LineChart,
  ResponsiveContainer,
  Tooltip,
  XAxis,
  YAxis,
} from "recharts";

export type MultiChartPoint = {
  timestamp: number;
  label: string;
  value: number;
};

export type MultiChartSeries = {
  name: string;
  points: MultiChartPoint[];
};

const colors = [
  "#2f7565",
  "#46748b",
  "#b47b24",
  "#8b5f78",
  "#587a3f",
  "#a75d4d",
  "#5d6f9c",
  "#7c6a4f",
];

export function MultiSeriesChart({
  title,
  series,
  unit,
  height = 300,
}: {
  title: string;
  series: MultiChartSeries[];
  unit?: string;
  height?: number;
}) {
  const [hidden, setHidden] = useState<Set<string>>(() => new Set());
  const visible = useMemo(() => series.filter((item) => item.points.length).slice(0, 8), [series]);
  const shownSeries = visible.filter((item) => !hidden.has(item.name));

  const chart = useMemo(() => {
    const rows = new Map<number, Record<string, number>>();
    for (const item of shownSeries) {
      for (const point of item.points) {
        const row = rows.get(point.timestamp) ?? { timestamp: point.timestamp };
        row[seriesKey(item.name)] = point.value;
        rows.set(point.timestamp, row);
      }
    }
    return [...rows.values()].sort((left, right) => left.timestamp - right.timestamp);
  }, [shownSeries]);

  if (!visible.length) {
    return (
      <Box sx={{ py: 8, textAlign: "center" }}>
        <Typography variant="body2" color="text.secondary">
          当前结果没有可绘制的时序数据。
        </Typography>
      </Box>
    );
  }

  const toggle = (name: string) => {
    setHidden((current) => {
      const next = new Set(current);
      if (next.has(name)) {
        next.delete(name);
      } else {
        next.add(name);
      }
      return next;
    });
  };

  return (
    <Box>
      <Stack
        direction={{ xs: "column", sm: "row" }}
        spacing={1}
        sx={{
          justifyContent: "space-between",
          alignItems: { xs: "flex-start", sm: "center" },
          px: 2,
          pt: 1.5,
          pb: 0.5,
        }}
      >
        <Typography variant="body2" sx={{ fontWeight: 700 }}>
          {title}
        </Typography>
        <Stack direction="row" spacing={0.75} useFlexGap sx={{ flexWrap: "wrap" }}>
          {visible.map((item, index) => {
            const isHidden = hidden.has(item.name);
            return (
              <Box
                key={item.name}
                component="button"
                type="button"
                aria-pressed={!isHidden}
                onClick={() => toggle(item.name)}
                sx={{
                  display: "inline-flex",
                  alignItems: "center",
                  gap: 0.625,
                  border: "1px solid",
                  borderColor: isHidden ? "divider" : "transparent",
                  borderRadius: 1,
                  bgcolor: isHidden ? "transparent" : "rgba(47, 117, 101, 0.06)",
                  color: isHidden ? "text.disabled" : "text.secondary",
                  px: 0.75,
                  py: 0.375,
                  cursor: "pointer",
                }}
              >
                <Box
                  sx={{
                    width: 8,
                    height: 8,
                    borderRadius: "50%",
                    bgcolor: colors[index % colors.length],
                    opacity: isHidden ? 0.35 : 1,
                  }}
                />
                <Typography variant="caption" noWrap>
                  {shortName(item.name)}
                </Typography>
              </Box>
            );
          })}
        </Stack>
      </Stack>
      {!shownSeries.length ? (
        <Box sx={{ py: 6, textAlign: "center" }}>
          <Typography variant="body2" color="text.secondary">
            所有序列已隐藏，点击图例重新显示。
          </Typography>
        </Box>
      ) : (
        <Box sx={{ width: "100%", height, px: 0.5, pb: 0.5 }}>
          <ResponsiveContainer width="100%" height="100%">
            <LineChart data={chart} margin={{ top: 12, right: 18, bottom: 4, left: 4 }}>
              <CartesianGrid stroke="#e2ddd2" strokeDasharray="3 3" vertical={false} />
              <XAxis
                dataKey="timestamp"
                type="number"
                domain={["dataMin", "dataMax"]}
                tick={{ fill: "#73807a", fontSize: 11 }}
                tickLine={false}
                axisLine={{ stroke: "#d8d3c8" }}
                tickFormatter={(value: number) => formatTime(value)}
                minTickGap={32}
              />
              <YAxis
                tick={{ fill: "#73807a", fontSize: 11 }}
                tickLine={false}
                axisLine={false}
                width={54}
                tickFormatter={(value: number) => formatNumber(value)}
              />
              <Tooltip
                cursor={{ stroke: "#9aa7a1", strokeDasharray: "3 3" }}
                content={<ChartTooltip unit={unit} />}
              />
              {shownSeries.map((item) => {
                const index = visible.findIndex((entry) => entry.name === item.name);
                return (
                  <Line
                    key={item.name}
                    type="monotone"
                    dataKey={seriesKey(item.name)}
                    name={item.name}
                    stroke={colors[index % colors.length]}
                    strokeWidth={2.2}
                    dot={{ r: chart.length > 80 ? 1.6 : 2.6, strokeWidth: 1.4 }}
                    activeDot={{ r: 4 }}
                    isAnimationActive={false}
                    connectNulls
                  />
                );
              })}
            </LineChart>
          </ResponsiveContainer>
        </Box>
      )}
    </Box>
  );
}

type ChartTooltipPayload = {
  name?: string;
  value?: number;
  color?: string;
  dataKey?: string;
};

function ChartTooltip({
  active,
  payload,
  label,
  unit,
}: {
  active?: boolean;
  payload?: ChartTooltipPayload[];
  label?: number;
  unit?: string;
}) {
  if (!active || !payload?.length || typeof label !== "number") {
    return null;
  }
  return (
    <Box
      sx={{
        bgcolor: "background.paper",
        border: "1px solid",
        borderColor: "divider",
        borderRadius: 1,
        boxShadow: 2,
        px: 1.25,
        py: 1,
        maxWidth: 320,
      }}
    >
      <Typography variant="caption" color="text.secondary" sx={{ display: "block", mb: 0.5 }}>
        {new Date(label).toLocaleString()}
      </Typography>
      <Stack spacing={0.25}>
        {payload.map((entry) => (
          <Stack
            key={entry.dataKey ?? entry.name}
            direction="row"
            spacing={0.75}
            sx={{ alignItems: "center" }}
          >
            <Box
              sx={{
                width: 8,
                height: 8,
                borderRadius: "50%",
                bgcolor: entry.color,
                flexShrink: 0,
              }}
            />
            <Typography variant="caption" color="text.secondary" noWrap sx={{ flex: 1 }}>
              {shortName(entry.name ?? "")}
            </Typography>
            <Typography
              variant="caption"
              sx={{ fontWeight: 700, fontVariantNumeric: "tabular-nums" }}
            >
              {formatNumber(entry.value ?? 0)}
              {unit ? ` ${unit}` : ""}
            </Typography>
          </Stack>
        ))}
      </Stack>
    </Box>
  );
}

function seriesKey(name: string) {
  return `series:${name}`;
}

function formatNumber(value: number) {
  if (Math.abs(value) >= 1_000_000) {
    return `${(value / 1_000_000).toFixed(1)}M`;
  }
  if (Math.abs(value) >= 1_000) {
    return `${(value / 1_000).toFixed(1)}k`;
  }
  return Number.isInteger(value) ? String(value) : value.toFixed(2);
}

function formatTime(timestamp: number) {
  const date = new Date(timestamp);
  return date.toLocaleTimeString([], { hour: "2-digit", minute: "2-digit" });
}

function shortName(value: string) {
  return value.length > 34 ? `${value.slice(0, 31)}...` : value;
}
