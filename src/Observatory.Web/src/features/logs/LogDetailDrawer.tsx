import { useState } from "react";
import {
  Box,
  Button,
  Chip,
  Drawer,
  IconButton,
  MenuItem,
  Select,
  Stack,
  Tooltip,
  Typography,
} from "@mui/material";
import { Copy, Filter, Plus, Waypoints, X } from "lucide-react";
import type { LogAttributeFilter, TelemetryQueryResult, TelemetryRow } from "../../shared/types";
import { JsonBlock } from "../../shared/components/JsonView";
import { parseTelemetryTime } from "../../shared/telemetryTime";
import {
  attributeFilterFor,
  formatLogDateTime,
  normalizeSeverity,
  parseAttributeEntries,
  severityTone,
} from "./logFormatting";

const contextWindowOptions = [30, 60, 300];

export function LogDetailDrawer({
  row,
  contextResult,
  contextLoading,
  contextWindowSeconds,
  tenantName,
  onClose,
  onLoadContext,
  onWindowChange,
  onTrace,
  onFilterTrace,
  onAddAttributeFilter,
  onSelectRow,
}: {
  row: TelemetryRow | null;
  contextResult: TelemetryQueryResult | null;
  contextLoading: boolean;
  contextWindowSeconds: number;
  tenantName: string;
  onClose: () => void;
  onLoadContext: (row: TelemetryRow, windowSeconds: number) => void;
  onWindowChange: (seconds: number) => void;
  onTrace: (traceId: string) => void;
  onFilterTrace: (traceId: string) => void;
  onAddAttributeFilter: (filter: LogAttributeFilter) => void;
  onSelectRow: (row: TelemetryRow) => void;
}) {
  const rowKey = `${String(row?.ts ?? "")}-${String(row?.span_id ?? "")}`;
  const [copied, setCopied] = useState<{ key: string; value: string } | null>(null);
  const copiedValue = copied?.key === rowKey ? copied.value : "";

  if (!row) {
    return null;
  }

  const severity = normalizeSeverity(row.severity) || "info";
  const traceId = String(row.trace_id ?? "");
  const spanId = String(row.span_id ?? "");
  const attributeEntries = parseAttributeEntries(row.attributes);
  const rawJson = JSON.stringify(row, null, 2) ?? "{}";
  const message = String(row.message ?? "—");

  const copy = async (key: string, value: string) => {
    await navigator.clipboard.writeText(value);
    setCopied({ key: rowKey, value: key });
  };

  return (
    <Drawer
      anchor="right"
      open
      onClose={onClose}
      slotProps={{
        paper: {
          sx: {
            width: { xs: "100%", sm: 640 },
            maxWidth: "100%",
          },
        },
      }}
    >
      <Stack
        direction="row"
        spacing={1}
        sx={{
          alignItems: "center",
          p: 2,
          borderBottom: "1px solid",
          borderColor: "divider",
        }}
      >
        <Box sx={{ minWidth: 0, flex: 1 }}>
          <Typography variant="h3">日志详情</Typography>
          <Typography variant="caption" color="text.secondary">
            {tenantName} · {String(row.service_name ?? "未知服务")} · {formatLogDateTime(row.ts)}
          </Typography>
        </Box>
        <Button
          size="small"
          variant="outlined"
          startIcon={<Copy size={15} />}
          onClick={() => void copy("message", message)}
        >
          {copiedValue === "message" ? "已复制" : "复制正文"}
        </Button>
        <Button
          size="small"
          variant="outlined"
          startIcon={<Copy size={15} />}
          onClick={() => void copy("json", rawJson)}
        >
          {copiedValue === "json" ? "已复制" : "复制 JSON"}
        </Button>
        <Tooltip title="关闭">
          <IconButton aria-label="关闭日志详情" onClick={onClose}>
            <X size={18} />
          </IconButton>
        </Tooltip>
      </Stack>

      <Box sx={{ p: 2, overflowY: "auto", flex: 1 }}>
        <Stack spacing={2}>
          <Stack direction="row" spacing={1} useFlexGap sx={{ flexWrap: "wrap" }}>
            <Chip
              size="small"
              variant="outlined"
              color={severityTone(severity)}
              label={severity.toUpperCase()}
            />
            <Chip size="small" variant="outlined" label={String(row.service_name ?? "—")} />
            <Chip size="small" variant="outlined" label={`trace ${traceId || "—"}`} />
          </Stack>

          {traceId && (
            <Stack direction="row" spacing={1} useFlexGap sx={{ flexWrap: "wrap" }}>
              <Button
                variant="outlined"
                startIcon={<Filter size={15} />}
                onClick={() => onFilterTrace(traceId)}
              >
                仅看此 Trace
              </Button>
              <Button
                variant="outlined"
                startIcon={<Waypoints size={15} />}
                onClick={() => onTrace(traceId)}
              >
                打开链路
              </Button>
            </Stack>
          )}

          <Box>
            <Typography variant="caption" color="text.secondary">
              日志正文
            </Typography>
            <Box
              component="pre"
              sx={{
                mt: 0.75,
                mb: 0,
                p: 1.5,
                bgcolor: "action.hover",
                border: "1px solid",
                borderColor: "divider",
                borderRadius: 1,
                fontFamily: '"Cascadia Code", "SFMono-Regular", Consolas, monospace',
                fontSize: 12.5,
                lineHeight: 1.65,
                whiteSpace: "pre-wrap",
                overflowWrap: "anywhere",
              }}
            >
              {message}
            </Box>
          </Box>

          <Box>
            <Typography
              variant="caption"
              color="text.secondary"
              sx={{ display: "block", mb: 0.75 }}
            >
              日志属性（点击 + 直接加入筛选）
            </Typography>
            {attributeEntries.length > 0 ? (
              <Stack
                spacing={0.5}
                sx={{
                  border: "1px solid",
                  borderColor: "divider",
                  borderRadius: 1,
                  overflow: "hidden",
                }}
              >
                {attributeEntries.map((entry) => (
                  <Stack
                    key={entry.key}
                    direction="row"
                    spacing={1}
                    sx={{
                      alignItems: "center",
                      px: 1,
                      py: 0.5,
                      borderBottom: "1px solid",
                      borderColor: "divider",
                      "&:last-of-type": { borderBottom: 0 },
                      "&:hover": { bgcolor: "action.hover" },
                    }}
                  >
                    <Typography
                      variant="caption"
                      sx={{
                        fontFamily: "monospace",
                        color: "text.secondary",
                        minWidth: 150,
                        flexShrink: 0,
                        overflowWrap: "anywhere",
                      }}
                    >
                      {entry.key}
                    </Typography>
                    <Typography
                      variant="body2"
                      sx={{
                        fontFamily: "monospace",
                        flex: 1,
                        minWidth: 0,
                        overflowWrap: "anywhere",
                      }}
                    >
                      {entry.value || "—"}
                    </Typography>
                    {entry.value && (
                      <Tooltip title={`按 ${entry.key} = ${entry.value} 筛选`}>
                        <IconButton
                          size="small"
                          aria-label={`按 ${entry.key} 筛选`}
                          onClick={() =>
                            onAddAttributeFilter(attributeFilterFor(entry.key, entry.value))
                          }
                        >
                          <Plus size={15} />
                        </IconButton>
                      </Tooltip>
                    )}
                  </Stack>
                ))}
              </Stack>
            ) : (
              <JsonBlock value={row.attributes} maxHeight={240} dense sx={{ mt: 0.75 }} />
            )}
          </Box>

          <Box>
            <Stack
              direction="row"
              sx={{ alignItems: "center", justifyContent: "space-between", mb: 0.75 }}
            >
              <Typography variant="caption" color="text.secondary">
                前后日志上下文
              </Typography>
              <Stack direction="row" spacing={0.75} sx={{ alignItems: "center" }}>
                <Select
                  size="small"
                  value={contextWindowSeconds}
                  onChange={(event) => onWindowChange(Number(event.target.value))}
                  inputProps={{ "aria-label": "上下文窗口" }}
                  sx={{ minWidth: 96, height: 32 }}
                >
                  {contextWindowOptions.map((seconds) => (
                    <MenuItem key={seconds} value={seconds}>
                      前后 {seconds} 秒
                    </MenuItem>
                  ))}
                </Select>
                <Button
                  size="small"
                  variant="outlined"
                  disabled={contextLoading}
                  onClick={() => onLoadContext(row, contextWindowSeconds)}
                >
                  {contextLoading ? "加载中" : "加载上下文"}
                </Button>
              </Stack>
            </Stack>
            {contextResult ? (
              <Stack spacing={0.75} sx={{ mt: 0.75 }}>
                {contextResult.rows.map((item, index) => {
                  const current =
                    String(item.span_id ?? "") === spanId &&
                    parseTelemetryTime(item.ts) === parseTelemetryTime(row.ts);
                  return (
                    <Box
                      key={`${String(item.ts)}-${index}`}
                      component="button"
                      type="button"
                      onClick={() => onSelectRow(item)}
                      sx={{
                        p: 1,
                        textAlign: "left",
                        font: "inherit",
                        color: "inherit",
                        cursor: "pointer",
                        border: "1px solid",
                        borderColor: current ? "primary.main" : "divider",
                        borderRadius: 1,
                        bgcolor: current ? "action.selected" : "background.paper",
                        "&:hover": { bgcolor: current ? "action.selected" : "action.hover" },
                      }}
                    >
                      <Stack direction="row" spacing={1} sx={{ alignItems: "center" }}>
                        <Typography variant="caption" sx={{ fontFamily: "monospace" }}>
                          {formatLogDateTime(item.ts)}
                        </Typography>
                        <Chip
                          size="small"
                          variant="outlined"
                          color={severityTone(item.severity)}
                          label={normalizeSeverity(item.severity).toUpperCase()}
                        />
                        <Typography variant="caption" color="text.secondary">
                          {String(item.service_name ?? "")}
                        </Typography>
                        {current && (
                          <Typography variant="caption" color="primary.main">
                            当前
                          </Typography>
                        )}
                      </Stack>
                      <Typography
                        variant="body2"
                        sx={{ mt: 0.5, whiteSpace: "pre-wrap", wordBreak: "break-word" }}
                      >
                        {String(item.message ?? "")}
                      </Typography>
                    </Box>
                  );
                })}
              </Stack>
            ) : (
              <Typography variant="caption" color="text.secondary">
                点击"加载上下文"查看同服务、同 Trace 在时间窗口内的相邻日志。
              </Typography>
            )}
          </Box>

          <Box component="details">
            <Typography
              component="summary"
              variant="body2"
              sx={{ cursor: "pointer", fontWeight: 650 }}
            >
              原始字段
            </Typography>
            <JsonBlock value={row} maxHeight={420} dense sx={{ mt: 1 }} />
          </Box>
        </Stack>
      </Box>
    </Drawer>
  );
}
