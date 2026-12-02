import { useState } from "react";
import {
  Button,
  Dialog,
  DialogActions,
  DialogContent,
  DialogTitle,
  MenuItem,
  Select,
  Stack,
  TextField,
  Typography,
} from "@mui/material";
import {
  formatTimeRangeDateTime,
  resolveTimeRange,
  timeRangeLabel,
  timeRangePresets,
  type TimeRange,
} from "../timeRange";

export type TimeRangePickerProps = {
  value: TimeRange;
  onChange: (range: TimeRange) => void;
  size?: "small" | "medium";
  minWidth?: number;
  maxWidth?: number;
  allowCustom?: boolean;
  disabled?: boolean;
  ariaLabel?: string;
};

export function TimeRangePicker({
  value,
  onChange,
  size = "small",
  minWidth = 180,
  maxWidth = 260,
  allowCustom = true,
  disabled = false,
  ariaLabel = "时间范围",
}: TimeRangePickerProps) {
  const [dialogOpen, setDialogOpen] = useState(false);
  const [draftFrom, setDraftFrom] = useState("");
  const [draftTo, setDraftTo] = useState("");

  const openCustomRange = () => {
    const resolved = resolveTimeRange(value);
    setDraftFrom(toLocalInputValue(resolved.from));
    setDraftTo(toLocalInputValue(resolved.to));
    setDialogOpen(true);
  };

  const applyCustomRange = () => {
    const from = new Date(draftFrom);
    const to = new Date(draftTo);
    if (
      Number.isNaN(from.getTime()) ||
      Number.isNaN(to.getTime()) ||
      to <= from ||
      to.getTime() - from.getTime() > 7 * 24 * 60 * 60 * 1000
    ) {
      return;
    }
    onChange({ kind: "custom", from: from.toISOString(), to: to.toISOString() });
    setDialogOpen(false);
  };

  const fromValue = Date.parse(draftFrom);
  const toValue = Date.parse(draftTo);
  const outOfOrder =
    !Number.isFinite(fromValue) || !Number.isFinite(toValue) || toValue <= fromValue;
  const tooLong = !outOfOrder && toValue - fromValue > 7 * 24 * 60 * 60 * 1000;
  const invalid = outOfOrder || tooLong;
  const selectedValue = value.kind === "custom" ? "custom" : String(value.hours);

  return (
    <>
      <Select
        size={size}
        value={selectedValue}
        onChange={(event) => {
          if (event.target.value === "custom") {
            if (allowCustom) {
              openCustomRange();
            }
            return;
          }
          onChange({ kind: "preset", hours: Number(event.target.value) });
        }}
        renderValue={() => {
          const label =
            value.kind === "custom" ? `自定义 · ${timeRangeLabel(value)}` : timeRangeLabel(value);
          return (
            <span
              title={label}
              style={{
                display: "inline-block",
                maxWidth: maxWidth - 36,
                overflow: "hidden",
                textOverflow: "ellipsis",
                whiteSpace: "nowrap",
                verticalAlign: "bottom",
              }}
            >
              {label}
            </span>
          );
        }}
        disabled={disabled}
        inputProps={{ "aria-label": ariaLabel }}
        sx={{ minWidth, maxWidth }}
      >
        {timeRangePresets.map((preset) => (
          <MenuItem key={preset.hours} value={String(preset.hours)}>
            {preset.label}
          </MenuItem>
        ))}
        {value.kind === "preset" &&
          !timeRangePresets.some((preset) => preset.hours === value.hours) && (
            <MenuItem value={String(value.hours)}>{timeRangeLabel(value)}</MenuItem>
          )}
        {allowCustom && <MenuItem value="custom">自定义时间范围…</MenuItem>}
      </Select>

      {allowCustom && (
        <Dialog open={dialogOpen} onClose={() => setDialogOpen(false)} fullWidth maxWidth="xs">
          <DialogTitle>自定义时间范围</DialogTitle>
          <DialogContent>
            <Stack spacing={2} sx={{ pt: 1 }}>
              <TextField
                type="datetime-local"
                label="开始时间"
                value={draftFrom}
                onChange={(event) => setDraftFrom(event.target.value)}
                slotProps={{ inputLabel: { shrink: true } }}
              />
              <TextField
                type="datetime-local"
                label="结束时间"
                value={draftTo}
                onChange={(event) => setDraftTo(event.target.value)}
                slotProps={{ inputLabel: { shrink: true } }}
              />
              {invalid ? (
                <Typography variant="caption" color="error.main">
                  {tooLong ? "时间范围不能超过 7 天。" : "结束时间必须晚于开始时间。"}
                </Typography>
              ) : (
                <Typography variant="caption" color="text.secondary">
                  当前：{formatTimeRangeDateTime(draftFrom)} – {formatTimeRangeDateTime(draftTo)}
                </Typography>
              )}
            </Stack>
          </DialogContent>
          <DialogActions>
            <Button onClick={() => setDialogOpen(false)}>取消</Button>
            <Button variant="contained" onClick={applyCustomRange} disabled={invalid}>
              应用
            </Button>
          </DialogActions>
        </Dialog>
      )}
    </>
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
