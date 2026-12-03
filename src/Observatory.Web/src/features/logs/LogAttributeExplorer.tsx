import { useEffect, useMemo, useRef, useState, type ReactNode } from "react";
import {
  Box,
  Button,
  Checkbox,
  Chip,
  CircularProgress,
  Divider,
  Drawer,
  IconButton,
  MenuItem,
  Select,
  Stack,
  TextField,
  Tooltip,
  Typography,
} from "@mui/material";
import { ChevronDown, ChevronRight, History, Plus, RefreshCw, Search, X } from "lucide-react";
import { toQueryString } from "../../shared/api/client";
import { useAuth } from "../../shared/auth/AuthProvider";
import { buildAttributeTree, type AttributeTreeNode } from "./logAttributes";
import type {
  LogAttributeFacet,
  LogAttributeFilter,
  LogAttributeOperator,
  LogAttributeValue,
  TelemetryQueryResult,
} from "../../shared/types";
import { timeRange } from "../../shared/utils";

const recentStorageKey = "observatory.log-attribute-recent";

export type LogAttributeQueryContext = {
  tenantId: number;
  service: string;
  severity: string;
  traceId: string;
  search: string;
  hours: number;
  filters: LogAttributeFilter[];
};

type LogAttributeExplorerProps = {
  open: boolean;
  onClose: () => void;
  facets: LogAttributeFacet[];
  facetsLoading: boolean;
  context: LogAttributeQueryContext;
  seedFilter: LogAttributeFilter | null;
  onApply: (filter: LogAttributeFilter) => void;
  onReloadFacets: () => void;
};

const typeLabels: Record<LogAttributeFacet["type"], string> = {
  string: "文本",
  number: "数值",
  boolean: "布尔",
  json: "JSON",
  mixed: "混合",
};

export function LogAttributeExplorer({
  open,
  onClose,
  facets,
  facetsLoading,
  context,
  seedFilter,
  onApply,
  onReloadFacets,
}: LogAttributeExplorerProps) {
  const { request } = useAuth();
  const [fieldSearch, setFieldSearch] = useState("");
  const [valueSearch, setValueSearch] = useState("");
  const [selectedKey, setSelectedKey] = useState("");
  const [operator, setOperator] = useState<LogAttributeOperator>("eq");
  const [selectedValues, setSelectedValues] = useState<string[]>([]);
  const [customValue, setCustomValue] = useState("");
  const [valueRows, setValueRows] = useState<LogAttributeValue[]>([]);
  const [valuesTruncated, setValuesTruncated] = useState(false);
  const [valuesLoading, setValuesLoading] = useState(false);
  const [expandedGroups, setExpandedGroups] = useState<Set<string>>(new Set());
  const [recentKeys, setRecentKeys] = useState<string[]>([]);
  const valueRequestSequence = useRef(0);

  const tree = useMemo(() => buildAttributeTree(facets), [facets]);
  const selectedFacet = useMemo(
    () => facets.find((facet) => facet.key === selectedKey),
    [facets, selectedKey],
  );
  const availableOperators = useMemo(
    () => operatorsForType(selectedFacet?.type ?? "string"),
    [selectedFacet?.type],
  );
  const supportsValueFilter = selectedFacet?.type !== "json";
  const singleValueOperator = isSingleValueOperator(operator);
  const visibleValues = valueRows;
  const filteredFields = useMemo(() => {
    const normalized = fieldSearch.trim().toLowerCase();
    return facets
      .filter((facet) => !normalized || facet.key.toLowerCase().includes(normalized))
      .sort((left, right) => right.count - left.count || left.key.localeCompare(right.key));
  }, [facets, fieldSearch]);
  const frequentFields = useMemo(
    () =>
      [...facets]
        .sort((left, right) => right.count - left.count || left.key.localeCompare(right.key))
        .slice(0, 8),
    [facets],
  );
  const recentFields = useMemo(
    () =>
      recentKeys
        .map((key) => facets.find((facet) => facet.key === key))
        .filter((facet): facet is LogAttributeFacet => Boolean(facet)),
    [facets, recentKeys],
  );
  const filterSignature = JSON.stringify(context.filters);

  useEffect(() => {
    if (!open) {
      return;
    }
    setFieldSearch("");
    setValueSearch("");
    setExpandedGroups(new Set());
    setRecentKeys(loadRecentKeys());
    setSelectedKey(seedFilter?.key ?? "");
    setOperator(seedFilter?.operator ?? "eq");
    setSelectedValues(seedFilter?.values ?? []);
    setCustomValue(
      seedFilter && isSingleValueOperator(seedFilter.operator) ? (seedFilter.values[0] ?? "") : "",
    );
    setValueRows([]);
  }, [open, seedFilter]);

  useEffect(() => {
    const requestId = valueRequestSequence.current + 1;
    valueRequestSequence.current = requestId;
    if (!open || !selectedKey || !supportsValueFilter) {
      setValueRows([]);
      setValuesTruncated(false);
      return;
    }

    const timer = window.setTimeout(
      () => {
        void (async () => {
          setValuesLoading(true);
          try {
            const range = timeRange(context.hours);
            const otherFilters = context.filters.filter((filter) => filter.key !== selectedKey);
            const result = await request<TelemetryQueryResult>(
              `/api/v1/logs/attributes/values${toQueryString({
                tenantId: context.tenantId,
                service: context.service || undefined,
                severity: context.severity || undefined,
                traceId: context.traceId || undefined,
                search: context.search || undefined,
                attributeKey: selectedKey,
                attributeFilters: otherFilters.length ? JSON.stringify(otherFilters) : undefined,
                valueSearch: valueSearch.trim() || undefined,
                ...range,
                limit: 200,
              })}`,
            );
            if (requestId !== valueRequestSequence.current) {
              return;
            }
            setValueRows(
              result.rows
                .map((row) => ({
                  value: String(row.value ?? ""),
                  count: Number(row.total ?? 0),
                }))
                .filter((item) => item.value),
            );
            setValuesTruncated(result.truncated);
          } catch {
            if (requestId === valueRequestSequence.current) {
              setValueRows([]);
              setValuesTruncated(false);
            }
          } finally {
            if (requestId === valueRequestSequence.current) {
              setValuesLoading(false);
            }
          }
        })();
      },
      valueSearch.trim() ? 250 : 0,
    );
    return () => {
      window.clearTimeout(timer);
      if (valueRequestSequence.current === requestId) {
        valueRequestSequence.current += 1;
      }
    };
  }, [
    context.filters,
    context.hours,
    context.search,
    context.service,
    context.severity,
    context.tenantId,
    context.traceId,
    filterSignature,
    open,
    request,
    selectedFacet?.values,
    selectedKey,
    supportsValueFilter,
    valueSearch,
  ]);

  const selectField = (facet: LogAttributeFacet) => {
    const existing = context.filters.find((filter) => filter.key === facet.key);
    setSelectedKey(facet.key);
    setOperator(existing?.operator ?? "eq");
    setSelectedValues(existing?.values ?? []);
    setCustomValue(
      existing && isSingleValueOperator(existing.operator) ? (existing.values[0] ?? "") : "",
    );
    setValueSearch("");
    setValueRows(facet.values);
    const next = [facet.key, ...recentKeys.filter((key) => key !== facet.key)].slice(0, 8);
    setRecentKeys(next);
    saveRecentKeys(next);
  };

  const changeOperator = (next: LogAttributeOperator) => {
    setOperator(next);
    if (isSingleValueOperator(next)) {
      setCustomValue(selectedValues[0] ?? "");
      setSelectedValues([]);
    } else {
      setCustomValue("");
    }
  };

  const toggleValue = (value: string) => {
    if (singleValueOperator) {
      setCustomValue(value);
      return;
    }
    setSelectedValues((current) =>
      current.includes(value) ? current.filter((item) => item !== value) : [...current, value],
    );
  };

  const apply = () => {
    const values = singleValueOperator ? [customValue.trim()].filter(Boolean) : selectedValues;
    if (!selectedKey || !values.length) {
      return;
    }
    onApply({ key: selectedKey, operator, values });
  };

  return (
    <Drawer
      anchor="right"
      open={open}
      onClose={onClose}
      slotProps={{
        paper: {
          sx: {
            width: { xs: "100%", md: 920 },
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
          px: 2,
          py: 1.5,
          borderBottom: "1px solid",
          borderColor: "divider",
        }}
      >
        <Box sx={{ flex: 1, minWidth: 0 }}>
          <Typography variant="h3">属性条件</Typography>
          <Typography variant="caption" color="text.secondary">
            搜索字段，选择一个或多个值后直接查询
          </Typography>
        </Box>
        <Tooltip title="重新加载字段">
          <span>
            <IconButton
              aria-label="重新加载属性字段"
              disabled={facetsLoading}
              onClick={onReloadFacets}
            >
              <RefreshCw size={17} />
            </IconButton>
          </span>
        </Tooltip>
        <Tooltip title="关闭">
          <IconButton aria-label="关闭属性条件" onClick={onClose}>
            <X size={18} />
          </IconButton>
        </Tooltip>
      </Stack>

      <Box
        sx={{
          flex: 1,
          minHeight: 0,
          overflow: "hidden",
          display: "grid",
          gridTemplateColumns: { xs: "1fr", md: "330px minmax(0, 1fr)" },
          gridTemplateRows: {
            xs: "minmax(220px, 42vh) minmax(0, 1fr)",
            md: "minmax(0, 1fr)",
          },
        }}
      >
        <Box
          sx={{
            minHeight: 0,
            maxHeight: { xs: "42vh", md: "none" },
            borderRight: { md: "1px solid" },
            borderBottom: { xs: "1px solid", md: 0 },
            borderColor: "divider",
            display: "flex",
            flexDirection: "column",
          }}
        >
          <Box sx={{ p: 1.5, pb: 1 }}>
            <TextField
              fullWidth
              size="small"
              value={fieldSearch}
              onChange={(event) => setFieldSearch(event.target.value)}
              placeholder="搜索属性字段"
              slotProps={{
                input: {
                  startAdornment: <Search size={15} style={{ marginRight: 8 }} />,
                },

                htmlInput: { "aria-label": "搜索属性字段" },
              }}
            />
            <Stack
              direction="row"
              sx={{
                alignItems: "center",
                justifyContent: "space-between",
                mt: 1,
              }}
            >
              <Typography variant="caption" color="text.secondary">
                {filteredFields.length} 个字段
              </Typography>
              {facetsLoading && <CircularProgress size={14} />}
            </Stack>
            <Typography variant="caption" color="text.secondary" sx={{ display: "block", mt: 0.5 }}>
              字段目录基于当前范围内最近最多 1,000 条匹配日志
            </Typography>
          </Box>
          <Divider />
          <Box sx={{ flex: 1, minHeight: 0, overflowY: "auto", p: 1 }}>
            {fieldSearch.trim() ? (
              <Stack spacing={0.25}>
                {filteredFields.length === 0 ? (
                  <Typography variant="body2" color="text.secondary" sx={{ p: 2 }}>
                    没有匹配的属性字段
                  </Typography>
                ) : (
                  filteredFields.map((facet) => (
                    <FieldButton
                      key={facet.key}
                      label={facet.key}
                      facet={facet}
                      selected={facet.key === selectedKey}
                      onClick={() => selectField(facet)}
                    />
                  ))
                )}
              </Stack>
            ) : (
              <>
                {recentFields.length > 0 && (
                  <FieldSection
                    icon={<History size={14} />}
                    title="最近使用"
                    fields={recentFields}
                    selectedKey={selectedKey}
                    onSelect={selectField}
                  />
                )}
                <FieldSection
                  title="高频字段"
                  fields={frequentFields}
                  selectedKey={selectedKey}
                  onSelect={selectField}
                />
                <Typography
                  variant="caption"
                  color="text.secondary"
                  sx={{ display: "block", px: 1, mt: 1.5, mb: 0.5 }}
                >
                  全部字段
                </Typography>
                {tree.map((node) => (
                  <AttributeTreeBranch
                    key={node.path}
                    node={node}
                    depth={0}
                    selectedKey={selectedKey}
                    expandedGroups={expandedGroups}
                    onToggle={(path) =>
                      setExpandedGroups((current) => {
                        const next = new Set(current);
                        if (next.has(path)) {
                          next.delete(path);
                        } else {
                          next.add(path);
                        }
                        return next;
                      })
                    }
                    onSelect={selectField}
                  />
                ))}
              </>
            )}
          </Box>
        </Box>

        <Box sx={{ minWidth: 0, minHeight: 0, overflowY: "auto", p: 2 }}>
          {!selectedKey ? (
            <Box
              sx={{
                height: "100%",
                minHeight: 260,
                display: "grid",
                placeItems: "center",
                color: "text.secondary",
              }}
            >
              <Stack
                spacing={1}
                sx={{
                  alignItems: "center",
                }}
              >
                <Search size={26} strokeWidth={1.5} />
                <Typography variant="body2">从左侧选择属性字段</Typography>
              </Stack>
            </Box>
          ) : (
            <Stack spacing={1.5}>
              <Box sx={{ minWidth: 0 }}>
                <Typography
                  sx={{
                    fontFamily: "monospace",
                    fontWeight: 700,
                    overflowWrap: "anywhere",
                  }}
                >
                  {selectedKey}
                </Typography>
                <Stack
                  direction="row"
                  spacing={0.75}
                  useFlexGap
                  sx={{
                    flexWrap: "wrap",
                    mt: 0.75,
                  }}
                >
                  <Chip
                    size="small"
                    variant="outlined"
                    label={typeLabels[selectedFacet?.type ?? "string"]}
                  />
                  <Chip
                    size="small"
                    variant="outlined"
                    label={`${formatCount(selectedFacet?.count ?? 0)} 条命中`}
                  />
                  <Chip
                    size="small"
                    variant="outlined"
                    label={`${formatCount(selectedFacet?.distinctValueCount ?? 0)} 个值`}
                  />
                </Stack>
              </Box>

              {!supportsValueFilter ? (
                <Typography
                  variant="body2"
                  color="text.secondary"
                  sx={{
                    p: 1.5,
                    border: "1px dashed",
                    borderColor: "divider",
                    borderRadius: 1,
                  }}
                >
                  JSON 对象字段仅用于字段发现，暂不支持属性值条件。
                </Typography>
              ) : (
                <>
                  <Select
                    size="small"
                    value={operator}
                    onChange={(event) => changeOperator(event.target.value as LogAttributeOperator)}
                    inputProps={{ "aria-label": "属性筛选操作符" }}
                  >
                    {availableOperators.map((item) => (
                      <MenuItem key={item.value} value={item.value}>
                        {item.label}
                      </MenuItem>
                    ))}
                  </Select>

                  {singleValueOperator ? (
                    <TextField
                      type="number"
                      size="small"
                      label="比较值"
                      value={customValue}
                      onChange={(event) => setCustomValue(event.target.value)}
                      slotProps={{
                        htmlInput: { inputMode: "decimal", maxLength: 240 },
                      }}
                    />
                  ) : (
                    <>
                      <TextField
                        size="small"
                        label="搜索属性值"
                        value={valueSearch}
                        onChange={(event) => setValueSearch(event.target.value)}
                        slotProps={{
                          input: {
                            startAdornment: <Search size={15} style={{ marginRight: 8 }} />,
                            endAdornment: valuesLoading ? (
                              <CircularProgress size={16} />
                            ) : undefined,
                          },
                        }}
                      />
                      <Stack
                        direction="row"
                        spacing={0.75}
                        useFlexGap
                        sx={{
                          flexWrap: "wrap",
                        }}
                      >
                        {selectedValues.map((value) => (
                          <Chip
                            key={value}
                            size="small"
                            color="primary"
                            label={value}
                            onDelete={() =>
                              setSelectedValues((current) =>
                                current.filter((item) => item !== value),
                              )
                            }
                          />
                        ))}
                      </Stack>
                      <Box
                        sx={{
                          maxHeight: 300,
                          overflowY: "auto",
                          border: "1px solid",
                          borderColor: "divider",
                          borderRadius: 1,
                        }}
                      >
                        {visibleValues.length === 0 ? (
                          <Typography variant="body2" color="text.secondary" sx={{ p: 2 }}>
                            没有匹配的属性值
                          </Typography>
                        ) : (
                          visibleValues.map((item) => (
                            <ValueRow
                              key={item.value}
                              item={item}
                              checked={selectedValues.includes(item.value)}
                              onClick={() => toggleValue(item.value)}
                            />
                          ))
                        )}
                      </Box>
                      {valuesTruncated && (
                        <Typography variant="caption" color="text.secondary">
                          仅显示前 200 个值，请继续输入内容缩小范围。
                        </Typography>
                      )}
                      <Stack direction="row" spacing={1}>
                        <TextField
                          fullWidth
                          size="small"
                          label="自定义值"
                          value={customValue}
                          onChange={(event) => setCustomValue(event.target.value)}
                          onKeyDown={(event) => {
                            if (event.key === "Enter" && customValue.trim()) {
                              event.preventDefault();
                              toggleValue(customValue.trim());
                              setCustomValue("");
                            }
                          }}
                          slotProps={{
                            htmlInput: { maxLength: 240 },
                          }}
                        />
                        <Button
                          variant="outlined"
                          startIcon={<Plus size={15} />}
                          disabled={!customValue.trim()}
                          onClick={() => {
                            toggleValue(customValue.trim());
                            setCustomValue("");
                          }}
                        >
                          添加
                        </Button>
                      </Stack>
                    </>
                  )}
                </>
              )}

              <Divider />
              <Stack
                direction="row"
                spacing={1}
                sx={{
                  justifyContent: "flex-end",
                }}
              >
                <Button onClick={onClose}>取消</Button>
                <Button
                  variant="contained"
                  disabled={
                    !supportsValueFilter ||
                    (singleValueOperator ? !customValue.trim() : selectedValues.length === 0)
                  }
                  onClick={apply}
                >
                  应用条件
                </Button>
              </Stack>
            </Stack>
          )}
        </Box>
      </Box>
    </Drawer>
  );
}

function AttributeTreeBranch({
  node,
  depth,
  selectedKey,
  expandedGroups,
  onToggle,
  onSelect,
}: {
  node: AttributeTreeNode;
  depth: number;
  selectedKey: string;
  expandedGroups: Set<string>;
  onToggle: (path: string) => void;
  onSelect: (facet: LogAttributeFacet) => void;
}) {
  const expanded = expandedGroups.has(node.path);
  const hasChildren = node.children.length > 0;
  return (
    <Box>
      <Box
        sx={{
          display: "flex",
          alignItems: "center",
          minHeight: 34,
          pl: 0.75 + depth * 1.6,
          pr: 0.75,
          borderRadius: 1,
          bgcolor: node.field?.key === selectedKey ? "action.selected" : "transparent",
          "&:hover": { bgcolor: "action.hover" },
        }}
      >
        {hasChildren ? (
          <IconButton
            size="small"
            aria-label={expanded ? `折叠 ${node.path}` : `展开 ${node.path}`}
            onClick={() => onToggle(node.path)}
            sx={{ p: 0.25 }}
          >
            {expanded ? <ChevronDown size={15} /> : <ChevronRight size={15} />}
          </IconButton>
        ) : (
          <Box sx={{ width: 25 }} />
        )}
        <Box
          component="button"
          type="button"
          disabled={!node.field}
          onClick={() => node.field && onSelect(node.field)}
          sx={{
            flex: 1,
            minWidth: 0,
            p: 0.5,
            border: 0,
            bgcolor: "transparent",
            textAlign: "left",
            cursor: node.field ? "pointer" : "default",
            color: "inherit",
            font: "inherit",
          }}
        >
          <Tooltip title={node.field?.key ?? node.path} placement="right">
            <Typography
              variant="body2"
              noWrap
              sx={{
                fontFamily: node.field ? "monospace" : "inherit",
                fontWeight: node.field ? 500 : 650,
              }}
            >
              {node.segment}
            </Typography>
          </Tooltip>
        </Box>
        {node.field && (
          <Typography variant="caption" color="text.secondary">
            {formatCount(node.field.count)}
          </Typography>
        )}
      </Box>
      {expanded &&
        node.children.map((child) => (
          <AttributeTreeBranch
            key={child.path}
            node={child}
            depth={depth + 1}
            selectedKey={selectedKey}
            expandedGroups={expandedGroups}
            onToggle={onToggle}
            onSelect={onSelect}
          />
        ))}
    </Box>
  );
}

function FieldSection({
  icon,
  title,
  fields,
  selectedKey,
  onSelect,
}: {
  icon?: ReactNode;
  title: string;
  fields: LogAttributeFacet[];
  selectedKey: string;
  onSelect: (facet: LogAttributeFacet) => void;
}) {
  return (
    <Box sx={{ mb: 1.5 }}>
      <Stack
        direction="row"
        spacing={0.75}
        sx={{
          alignItems: "center",
          px: 1,
          py: 0.5,
          color: "text.secondary",
        }}
      >
        {icon}
        <Typography
          variant="caption"
          sx={{
            fontWeight: 650,
          }}
        >
          {title}
        </Typography>
      </Stack>
      <Stack spacing={0.25}>
        {fields.map((facet) => (
          <FieldButton
            key={facet.key}
            label={facet.key}
            facet={facet}
            selected={facet.key === selectedKey}
            onClick={() => onSelect(facet)}
          />
        ))}
      </Stack>
    </Box>
  );
}

function FieldButton({
  label,
  facet,
  selected,
  onClick,
}: {
  label: string;
  facet: LogAttributeFacet;
  selected: boolean;
  onClick: () => void;
}) {
  return (
    <Box
      component="button"
      type="button"
      onClick={onClick}
      sx={{
        width: "100%",
        display: "flex",
        alignItems: "center",
        gap: 1,
        p: 0.75,
        border: 0,
        borderRadius: 1,
        bgcolor: selected ? "action.selected" : "transparent",
        color: "inherit",
        textAlign: "left",
        cursor: "pointer",
        "&:hover": { bgcolor: "action.hover" },
      }}
    >
      <Tooltip title={label} placement="right">
        <Typography variant="body2" noWrap sx={{ flex: 1, minWidth: 0, fontFamily: "monospace" }}>
          {label}
        </Typography>
      </Tooltip>
      <Chip
        size="small"
        variant="outlined"
        label={typeLabels[facet.type]}
        sx={{ height: 21, fontSize: 10.5 }}
      />
      <Typography variant="caption" color="text.secondary">
        {formatCount(facet.count)}
      </Typography>
    </Box>
  );
}

function ValueRow({
  item,
  checked,
  onClick,
}: {
  item: LogAttributeValue;
  checked: boolean;
  onClick: () => void;
}) {
  return (
    <Box
      component="button"
      type="button"
      onClick={onClick}
      sx={{
        width: "100%",
        display: "flex",
        alignItems: "center",
        gap: 0.75,
        p: 0.75,
        border: 0,
        borderBottom: "1px solid",
        borderColor: "divider",
        bgcolor: checked ? "action.selected" : "background.paper",
        color: "inherit",
        textAlign: "left",
        cursor: "pointer",
        "&:last-of-type": { borderBottom: 0 },
        "&:hover": { bgcolor: "action.hover" },
      }}
    >
      <Checkbox size="small" checked={checked} tabIndex={-1} disableRipple sx={{ p: 0.25 }} />
      <Typography
        variant="body2"
        sx={{
          flex: 1,
          minWidth: 0,
          fontFamily: "monospace",
          overflowWrap: "anywhere",
        }}
      >
        {item.value}
      </Typography>
      <Typography variant="caption" color="text.secondary">
        {formatCount(item.count)}
      </Typography>
    </Box>
  );
}

function operatorsForType(type: LogAttributeFacet["type"]) {
  const common: Array<{ value: LogAttributeOperator; label: string }> = [
    { value: "eq", label: "等于" },
    { value: "ne", label: "不等于" },
    { value: "contains", label: "包含文本" },
  ];
  if (type !== "number") {
    return common;
  }
  return [
    { value: "eq", label: "等于" },
    { value: "ne", label: "不等于" },
    { value: "gt", label: "大于" },
    { value: "gte", label: "大于等于" },
    { value: "lt", label: "小于" },
    { value: "lte", label: "小于等于" },
  ];
}

function isSingleValueOperator(operator: LogAttributeOperator) {
  return ["gt", "gte", "lt", "lte"].includes(operator);
}

function formatCount(value: number) {
  return new Intl.NumberFormat("zh-CN", { notation: "compact" }).format(value);
}

function loadRecentKeys(): string[] {
  try {
    const parsed = JSON.parse(localStorage.getItem(recentStorageKey) ?? "[]");
    return Array.isArray(parsed)
      ? parsed.filter((item): item is string => typeof item === "string")
      : [];
  } catch {
    return [];
  }
}

function saveRecentKeys(keys: string[]) {
  try {
    localStorage.setItem(recentStorageKey, JSON.stringify(keys));
  } catch {
    // Recent fields are optional when browser storage is unavailable.
  }
}
