import { Box, Chip, Stack, Typography } from "@mui/material";
import {
  Activity,
  Cpu,
  Database,
  FilePlus2,
  Gauge,
  LayoutDashboard,
  ScrollText,
  Waypoints,
} from "lucide-react";
import type { DashboardTemplate, DashboardTemplateId } from "../dashboardTemplates";
import { dashboardTemplates } from "../dashboardTemplates";

const accents: Record<DashboardTemplate["accent"], string> = {
  green: "#2f7565",
  blue: "#46748b",
  amber: "#a96f18",
  rose: "#9a5b62",
  slate: "#5d6f9c",
  neutral: "#68756f",
};

const templateIcons = {
  blank: FilePlus2,
  "tenant-overview": LayoutDashboard,
  "service-red": Activity,
  "logs-analysis": ScrollText,
  "trace-performance": Waypoints,
  "runtime-dependencies": Cpu,
  "qps-analysis": Gauge,
  "endpoint-performance": Waypoints,
  "database-messaging": Database,
  "collector-health": Cpu,
} satisfies Record<DashboardTemplateId, typeof Gauge>;

export function DashboardTemplateGallery({
  selectedId,
  onSelect,
}: {
  selectedId: DashboardTemplateId;
  onSelect: (template: DashboardTemplate) => void;
}) {
  return (
    <Box
      sx={{
        display: "grid",
        gridTemplateColumns: {
          xs: "1fr",
          sm: "repeat(2, minmax(0, 1fr))",
          lg: "repeat(3, minmax(0, 1fr))",
        },
        gap: 1.25,
      }}
    >
      {dashboardTemplates.map((template) => {
        const Icon = templateIcons[template.id];
        const selected = template.id === selectedId;
        const accent = accents[template.accent];
        return (
          <Box
            key={template.id}
            component="button"
            type="button"
            aria-pressed={selected}
            aria-label={`选择${template.name}模板`}
            onClick={() => onSelect(template)}
            sx={{
              minWidth: 0,
              minHeight: 142,
              p: 1.5,
              display: "flex",
              flexDirection: "column",
              gap: 1,
              textAlign: "left",
              color: "inherit",
              bgcolor: selected ? `${accent}12` : "background.paper",
              border: "1px solid",
              borderColor: selected ? accent : "divider",
              borderRadius: 1,
              boxShadow: selected ? `inset 0 0 0 1px ${accent}` : "none",
              cursor: "pointer",
              transition: "border-color 120ms ease, background-color 120ms ease",
              "&:hover": {
                borderColor: accent,
                bgcolor: `${accent}0d`,
              },
            }}
          >
            <Stack
              direction="row"
              spacing={1.25}
              sx={{
                alignItems: "flex-start",
              }}
            >
              <Box
                sx={{
                  width: 34,
                  height: 34,
                  display: "grid",
                  placeItems: "center",
                  flex: "0 0 auto",
                  border: "1px solid",
                  borderColor: `${accent}55`,
                  borderRadius: 1,
                  color: accent,
                  bgcolor: `${accent}12`,
                }}
              >
                <Icon size={18} />
              </Box>
              <Box sx={{ flex: 1, minWidth: 0 }}>
                <Stack
                  direction="row"
                  spacing={1}
                  sx={{
                    alignItems: "center",
                    justifyContent: "space-between",
                  }}
                >
                  <Typography
                    variant="body2"
                    noWrap
                    sx={{
                      fontWeight: 750,
                    }}
                  >
                    {template.name}
                  </Typography>
                  <Chip
                    size="small"
                    variant="outlined"
                    label={template.category}
                    sx={{ height: 21, flex: "0 0 auto" }}
                  />
                </Stack>
                <Typography
                  variant="caption"
                  color="text.secondary"
                  sx={{ display: "block", mt: 0.5, lineHeight: 1.45 }}
                >
                  {template.description}
                </Typography>
              </Box>
            </Stack>
            <Box sx={{ flex: 1 }} />
            <Stack
              direction="row"
              spacing={1}
              sx={{
                alignItems: "center",
                justifyContent: "space-between",
              }}
            >
              <Typography variant="caption" color="text.secondary">
                {template.panels.length ? `${template.panels.length} 个面板` : "无预置面板"}
              </Typography>
              <Stack direction="row" spacing={0.5}>
                {template.tags.slice(0, 2).map((tag) => (
                  <Chip
                    key={tag}
                    size="small"
                    variant="outlined"
                    label={tag}
                    sx={{ height: 20, fontSize: 10.5 }}
                  />
                ))}
              </Stack>
            </Stack>
          </Box>
        );
      })}
    </Box>
  );
}
