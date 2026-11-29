import { Box, Stack, Typography } from "@mui/material";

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
  "#7c6a4f"
];

export function MultiSeriesChart({
  title,
  series
}: {
  title: string;
  series: MultiChartSeries[];
}) {
  const visible = series.filter((item) => item.points.length).slice(0, 8);
  if (!visible.length) {
    return (
      <Box sx={{ py: 8, textAlign: "center" }}>
        <Typography variant="body2" color="text.secondary">
          当前结果没有可绘制的时序数据。
        </Typography>
      </Box>
    );
  }

  const allPoints = visible.flatMap((item) => item.points);
  const minimumTime = Math.min(...allPoints.map((point) => point.timestamp));
  const maximumTime = Math.max(...allPoints.map((point) => point.timestamp));
  const maximumValue = Math.max(...allPoints.map((point) => point.value), 1);
  const minimumValue = Math.min(...allPoints.map((point) => point.value), 0);
  const timeSpan = Math.max(maximumTime - minimumTime, 1);
  const valueSpan = Math.max(maximumValue - minimumValue, 1);
  const width = 1000;
  const height = 270;
  const left = 52;
  const right = 20;
  const top = 24;
  const bottom = 38;
  const plotWidth = width - left - right;
  const plotHeight = height - top - bottom;
  const x = (timestamp: number) =>
    minimumTime === maximumTime
      ? left + plotWidth / 2
      : left + ((timestamp - minimumTime) / timeSpan) * plotWidth;
  const y = (value: number) =>
    top + (1 - (value - minimumValue) / valueSpan) * plotHeight;

  return (
    <Box>
      <Stack
        direction="row"
        justifyContent="space-between"
        alignItems="center"
        sx={{ px: 2, pt: 1.5 }}
      >
        <Typography variant="body2" fontWeight={700}>
          {title}
        </Typography>
        <Stack direction="row" spacing={1.5} flexWrap="wrap" useFlexGap>
          {visible.map((item, index) => (
            <Stack key={item.name} direction="row" spacing={0.5} alignItems="center">
              <Box
                sx={{
                  width: 8,
                  height: 8,
                  borderRadius: "50%",
                  bgcolor: colors[index % colors.length]
                }}
              />
              <Typography variant="caption" color="text.secondary" noWrap>
                {shortName(item.name)}
              </Typography>
            </Stack>
          ))}
        </Stack>
      </Stack>
      <Box
        component="svg"
        viewBox={`0 0 ${width} ${height}`}
        role="img"
        aria-label={title}
        sx={{ display: "block", width: "100%", height: "auto", minHeight: 230 }}
      >
        {[0, 0.25, 0.5, 0.75, 1].map((fraction) => {
          const gridY = top + fraction * plotHeight;
          return (
            <g key={fraction}>
              <line
                x1={left}
                x2={left + plotWidth}
                y1={gridY}
                y2={gridY}
                stroke="#e2ddd2"
              />
              <text
                x={left - 9}
                y={gridY + 4}
                textAnchor="end"
                fill="#73807a"
                fontSize="11"
              >
                {formatNumber(maximumValue - fraction * valueSpan)}
              </text>
            </g>
          );
        })}
        {visible.map((item, index) => {
          const color = colors[index % colors.length];
          const points = item.points
            .slice()
            .sort((a, b) => a.timestamp - b.timestamp)
          return (
            <g key={item.name}>
              <polyline
                points={points
                  .map((point) => `${x(point.timestamp)},${y(point.value)}`)
                  .join(" ")}
                fill="none"
                stroke={color}
                strokeWidth="2.2"
                strokeLinejoin="round"
                strokeLinecap="round"
              />
              {points.map((point, pointIndex) => (
                <circle
                  key={`${item.name}-${point.timestamp}-${pointIndex}`}
                  cx={x(point.timestamp)}
                  cy={y(point.value)}
                  r={allPoints.length > 80 ? 1.7 : 2.6}
                  fill="#fffdf8"
                  stroke={color}
                  strokeWidth="1.6"
                >
                  <title>{`${item.name} · ${point.label}: ${formatNumber(point.value)}`}</title>
                </circle>
              ))}
            </g>
          );
        })}
        <text x={left} y={height - 12} fill="#73807a" fontSize="11" textAnchor="start">
          {new Date(minimumTime).toLocaleTimeString()}
        </text>
        <text
          x={left + plotWidth}
          y={height - 12}
          fill="#73807a"
          fontSize="11"
          textAnchor="end"
        >
          {new Date(maximumTime).toLocaleTimeString()}
        </text>
      </Box>
    </Box>
  );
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

function shortName(value: string) {
  return value.length > 34 ? `${value.slice(0, 31)}...` : value;
}
