import { useMemo, useState, type ReactNode } from "react";
import { Box, Button, LinearProgress, Paper, Stack, Typography } from "@mui/material";
import { RotateCcw } from "lucide-react";
import type { LogAttributeFacet, LogAttributeFilter } from "../../shared/types";
import {
  formatCompactCount,
  severityCountValue,
  severityLabel,
  severityTone,
  type LogSeverityCounts,
} from "./logFormatting";

export type FacetService = {
  name: string;
  count: number;
};

export function LogsFacetPanel({
  loading,
  services,
  severityCounts,
  attributeFacets,
  service,
  severity,
  attributeFilters,
  onSelectService,
  onSelectSeverity,
  onOpenAttributeField,
  onClearAll,
  onReload,
}: {
  loading: boolean;
  services: FacetService[];
  severityCounts: LogSeverityCounts;
  attributeFacets: LogAttributeFacet[];
  service: string;
  severity: string;
  attributeFilters: LogAttributeFilter[];
  onSelectService: (name: string) => void;
  onSelectSeverity: (value: string) => void;
  onOpenAttributeField: (key: string) => void;
  onClearAll: () => void;
  onReload: () => void;
}) {
  const [showAllServices, setShowAllServices] = useState(false);
  const hasFilters = Boolean(service || severity || attributeFilters.length);
  const visibleServices = useMemo(
    () => (showAllServices ? services : services.slice(0, 10)),
    [services, showAllServices],
  );
  const topAttributes = useMemo(
    () =>
      [...attributeFacets]
        .sort((left, right) => right.count - left.count || left.key.localeCompare(right.key))
        .slice(0, 10),
    [attributeFacets],
  );

  return (
    <Paper
      variant="outlined"
      sx={{
        borderColor: "divider",
        overflow: "hidden",
        display: "flex",
        flexDirection: "column",
        position: { lg: "sticky" },
        top: { lg: 76 },
        maxHeight: { lg: "calc(100vh - 96px)" },
      }}
    >
      <Stack
        direction="row"
        sx={{
          alignItems: "center",
          justifyContent: "space-between",
          px: 1.5,
          py: 1,
          borderBottom: "1px solid",
          borderColor: "divider",
        }}
      >
        <Typography variant="h3">筛选</Typography>
        <Stack direction="row" spacing={0.5} sx={{ alignItems: "center" }}>
          <Button size="small" variant="text" onClick={onReload} disabled={loading}>
            刷新
          </Button>
          <Button
            size="small"
            variant="text"
            startIcon={<RotateCcw size={14} />}
            onClick={onClearAll}
            disabled={!hasFilters}
          >
            清空
          </Button>
        </Stack>
      </Stack>
      {loading && <LinearProgress sx={{ height: 2 }} />}

      <Box sx={{ overflowY: "auto", p: 1.25 }}>
        <FacetSection title="服务" caption={`${services.length} 个`}>
          {visibleServices.length === 0 ? (
            <FacetEmpty text="当前时间窗没有服务" />
          ) : (
            visibleServices.map((item) => (
              <FacetRow
                key={item.name}
                label={item.name}
                count={item.count}
                active={service === item.name}
                onClick={() => onSelectService(item.name)}
              />
            ))
          )}
          {services.length > 10 && (
            <Button
              size="small"
              variant="text"
              onClick={() => setShowAllServices((current) => !current)}
              sx={{ mt: 0.25 }}
            >
              {showAllServices ? "收起" : `显示全部 ${services.length} 个`}
            </Button>
          )}
        </FacetSection>

        <FacetSection title="级别">
          {(["error", "fatal", "warn", "info", "debug", "trace"] as const).map((level) => (
            <FacetRow
              key={level}
              label={severityLabel(level)}
              count={severityCountValue(severityCounts, level)}
              active={severity === level}
              tone={severityTone(level)}
              onClick={() => onSelectSeverity(level)}
            />
          ))}
        </FacetSection>

        <FacetSection title="属性字段" caption="点击选择值">
          {topAttributes.length === 0 ? (
            <FacetEmpty text="当前结果没有属性字段" />
          ) : (
            topAttributes.map((facet) => (
              <FacetRow
                key={facet.key}
                label={facet.key}
                count={facet.count}
                onClick={() => onOpenAttributeField(facet.key)}
                monospace
              />
            ))
          )}
        </FacetSection>
      </Box>
    </Paper>
  );
}

function FacetSection({
  title,
  caption,
  children,
}: {
  title: string;
  caption?: string;
  children: ReactNode;
}) {
  return (
    <Box component="section" sx={{ mb: 1.5 }}>
      <Stack
        direction="row"
        sx={{
          alignItems: "baseline",
          justifyContent: "space-between",
          px: 0.5,
          mb: 0.5,
        }}
      >
        <Typography variant="caption" sx={{ fontWeight: 700, color: "text.secondary" }}>
          {title}
        </Typography>
        {caption && (
          <Typography variant="caption" color="text.secondary">
            {caption}
          </Typography>
        )}
      </Stack>
      <Stack spacing={0.25}>{children}</Stack>
    </Box>
  );
}

function FacetRow({
  label,
  count,
  active = false,
  tone = "default",
  monospace = false,
  onClick,
}: {
  label: string;
  count: number;
  active?: boolean;
  tone?: "error" | "warning" | "info" | "success" | "default";
  monospace?: boolean;
  onClick: () => void;
}) {
  const dotColor =
    tone === "error"
      ? "error.main"
      : tone === "warning"
        ? "warning.main"
        : tone === "success"
          ? "success.main"
          : tone === "info"
            ? "info.main"
            : "text.disabled";
  return (
    <Box
      component="button"
      type="button"
      onClick={onClick}
      aria-pressed={active}
      sx={{
        width: "100%",
        display: "flex",
        alignItems: "center",
        gap: 0.75,
        px: 0.75,
        py: 0.5,
        border: 0,
        borderRadius: 1,
        bgcolor: active ? "action.selected" : "transparent",
        color: "inherit",
        textAlign: "left",
        cursor: "pointer",
        font: "inherit",
        "&:hover": { bgcolor: "action.hover" },
      }}
    >
      <Box
        sx={{
          width: 6,
          height: 6,
          borderRadius: "50%",
          flexShrink: 0,
          bgcolor: active ? "primary.main" : dotColor,
          opacity: active ? 1 : 0.7,
        }}
      />
      <Typography
        variant="body2"
        noWrap
        sx={{
          flex: 1,
          minWidth: 0,
          fontFamily: monospace ? "monospace" : undefined,
          fontWeight: active ? 650 : 400,
        }}
      >
        {label}
      </Typography>
      <Typography variant="caption" color="text.secondary">
        {formatCompactCount(count)}
      </Typography>
    </Box>
  );
}

function FacetEmpty({ text }: { text: string }) {
  return (
    <Typography variant="caption" color="text.secondary" sx={{ px: 0.75, py: 0.75 }}>
      {text}
    </Typography>
  );
}
