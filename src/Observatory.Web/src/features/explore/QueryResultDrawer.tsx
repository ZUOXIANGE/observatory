import { Box, Button, Drawer, IconButton, Stack, Tooltip, Typography } from "@mui/material";
import { Copy, X } from "lucide-react";
import { JsonBlock } from "../../shared/components/JsonView";
import type { TelemetryRow } from "../../shared/types";
import { cellText } from "./queryResultTable";

export function QueryResultDrawer({
  row,
  columns,
  onClose,
  onCopy,
}: {
  row: TelemetryRow | null;
  columns: string[];
  onClose: () => void;
  onCopy: (text: string, message: string) => void;
}) {
  if (!row) {
    return null;
  }

  const rawJson = JSON.stringify(row, null, 2) ?? "{}";
  const fields = columns.length ? columns : Object.keys(row);

  return (
    <Drawer
      anchor="right"
      open
      onClose={onClose}
      slotProps={{
        paper: {
          sx: {
            width: { xs: "100%", sm: 560 },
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
          <Typography variant="h3">行详情</Typography>
          <Typography variant="caption" color="text.secondary">
            {fields.length} 个字段 · 查询结果行
          </Typography>
        </Box>
        <Button
          size="small"
          variant="outlined"
          startIcon={<Copy size={15} />}
          onClick={() => onCopy(rawJson, "已复制整行 JSON")}
        >
          复制 JSON
        </Button>
        <Tooltip title="关闭">
          <IconButton aria-label="关闭行详情" onClick={onClose}>
            <X size={18} />
          </IconButton>
        </Tooltip>
      </Stack>

      <Box sx={{ p: 2, overflowY: "auto", flex: 1 }}>
        <Stack spacing={1.5}>
          <Stack
            spacing={0}
            sx={{
              border: "1px solid",
              borderColor: "divider",
              borderRadius: 1,
              overflow: "hidden",
            }}
          >
            {fields.map((field) => {
              const value = row[field];
              const text = cellText(value);
              return (
                <Stack
                  key={field}
                  direction="row"
                  spacing={1}
                  sx={{
                    alignItems: "flex-start",
                    px: 1.25,
                    py: 0.75,
                    borderBottom: "1px solid",
                    borderColor: "divider",
                    "&:last-of-type": { borderBottom: 0 },
                    "&:hover": { bgcolor: "action.hover" },
                  }}
                >
                  <Typography
                    variant="caption"
                    sx={{
                      fontFamily: '"Cascadia Code", "SFMono-Regular", Consolas, monospace',
                      color: "text.secondary",
                      minWidth: 150,
                      flexShrink: 0,
                      overflowWrap: "anywhere",
                      pt: 0.25,
                    }}
                  >
                    {field}
                  </Typography>
                  <Box sx={{ flex: 1, minWidth: 0 }}>
                    {value !== null && typeof value === "object" ? (
                      <JsonBlock value={value} maxHeight={220} dense />
                    ) : (
                      <Typography
                        variant="body2"
                        sx={{
                          fontFamily: '"Cascadia Code", "SFMono-Regular", Consolas, monospace',
                          overflowWrap: "anywhere",
                          color: text ? "text.primary" : "text.secondary",
                        }}
                      >
                        {text || "—"}
                      </Typography>
                    )}
                  </Box>
                  <Tooltip title={`复制 ${field}`}>
                    <span>
                      <IconButton
                        size="small"
                        aria-label={`复制字段 ${field}`}
                        disabled={!text}
                        onClick={() => onCopy(text, `已复制 ${field}`)}
                      >
                        <Copy size={14} />
                      </IconButton>
                    </span>
                  </Tooltip>
                </Stack>
              );
            })}
          </Stack>

          <Box>
            <Typography variant="caption" color="text.secondary">
              原始 JSON
            </Typography>
            <JsonBlock text={rawJson} maxHeight={360} dense sx={{ mt: 0.75 }} />
          </Box>
        </Stack>
      </Box>
    </Drawer>
  );
}
