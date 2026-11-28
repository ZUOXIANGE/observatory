import { Box, Typography } from "@mui/material";

export type ChartPoint = {
  label: string;
  value: number;
};

export function TimeSeriesChart({
  title,
  points,
  color = "#2f7565"
}: {
  title: string;
  points: ChartPoint[];
  color?: string;
}) {
  if (points.length === 0) {
    return (
      <Box sx={{ py: 8, textAlign: "center" }}>
        <Typography variant="body2" color="text.secondary">
          当前结果没有可绘制的数值列。
        </Typography>
      </Box>
    );
  }

  const width = 1000;
  const height = 260;
  const left = 52;
  const right = 20;
  const top = 24;
  const bottom = 38;
  const plotWidth = width - left - right;
  const plotHeight = height - top - bottom;
  const maximum = Math.max(...points.map((point) => point.value), 1);
  const minimum = Math.min(...points.map((point) => point.value), 0);
  const span = Math.max(maximum - minimum, 1);
  const x = (index: number) =>
    left + (points.length === 1 ? plotWidth / 2 : (index / (points.length - 1)) * plotWidth);
  const y = (value: number) => top + (1 - (value - minimum) / span) * plotHeight;
  const line = points.map((point, index) => `${x(index)},${y(point.value)}`).join(" ");
  const area = `${left},${top + plotHeight} ${line} ${left + plotWidth},${top + plotHeight}`;

  return (
    <Box sx={{ width: "100%", overflow: "hidden" }}>
      <Typography variant="body2" fontWeight={700} sx={{ px: 2, pt: 1.5 }}>
        {title}
      </Typography>
      <Box
        component="svg"
        viewBox={`0 0 ${width} ${height}`}
        role="img"
        aria-label={title}
        sx={{ display: "block", width: "100%", height: "auto", minHeight: 220 }}
      >
        {[0, 0.25, 0.5, 0.75, 1].map((fraction) => {
          const gridY = top + fraction * plotHeight;
          const label = maximum - fraction * span;
          return (
            <g key={fraction}>
              <line
                x1={left}
                x2={left + plotWidth}
                y1={gridY}
                y2={gridY}
                stroke="#e2ddd2"
                strokeWidth="1"
              />
              <text
                x={left - 9}
                y={gridY + 4}
                textAnchor="end"
                fill="#73807a"
                fontSize="11"
              >
                {formatAxisNumber(label)}
              </text>
            </g>
          );
        })}
        <polygon points={area} fill={color} opacity="0.1" />
        <polyline
          points={line}
          fill="none"
          stroke={color}
          strokeWidth="2.5"
          strokeLinejoin="round"
          strokeLinecap="round"
        />
        {points.map((point, index) => (
          <circle
            key={`${point.label}-${index}`}
            cx={x(index)}
            cy={y(point.value)}
            r={points.length > 80 ? 1.7 : 2.6}
            fill="#fffdf8"
            stroke={color}
            strokeWidth="1.6"
          >
            <title>{`${point.label}: ${formatAxisNumber(point.value)}`}</title>
          </circle>
        ))}
        {points.length > 0 && (
          <>
            <text x={left} y={height - 12} fill="#73807a" fontSize="11" textAnchor="start">
              {shorten(points[0].label)}
            </text>
            {points.length > 1 && (
              <text
                x={left + plotWidth}
                y={height - 12}
                fill="#73807a"
                fontSize="11"
                textAnchor="end"
              >
                {shorten(points.at(-1)!.label)}
              </text>
            )}
          </>
        )}
      </Box>
    </Box>
  );
}

function formatAxisNumber(value: number) {
  const absolute = Math.abs(value);
  if (absolute >= 1_000_000_000) {
    return `${(value / 1_000_000_000).toFixed(1)}B`;
  }
  if (absolute >= 1_000_000) {
    return `${(value / 1_000_000).toFixed(1)}M`;
  }
  if (absolute >= 1_000) {
    return `${(value / 1_000).toFixed(1)}k`;
  }
  return Number.isInteger(value) ? String(value) : value.toFixed(2);
}

function shorten(value: string) {
  return value.length > 28 ? `${value.slice(0, 25)}...` : value;
}
