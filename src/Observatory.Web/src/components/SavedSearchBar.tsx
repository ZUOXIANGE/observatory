import { useCallback, useEffect, useState } from "react";
import {
  Button,
  Dialog,
  DialogActions,
  DialogContent,
  DialogTitle,
  IconButton,
  MenuItem,
  Select,
  Stack,
  TextField,
  Tooltip
} from "@mui/material";
import { Save, Trash2 } from "lucide-react";
import { toQueryString } from "../api/client";
import { useAuth } from "../auth/AuthProvider";
import type { SavedSearch } from "../types";

type SavedSearchBarProps = {
  signal: SavedSearch["signal"];
  buildDefinition: () => Record<string, unknown>;
  onApply: (definition: Record<string, unknown>) => void;
  disabled?: boolean;
};

export function SavedSearchBar({
  signal,
  buildDefinition,
  onApply,
  disabled = false
}: SavedSearchBarProps) {
  const { activeTenant, request } = useAuth();
  const [items, setItems] = useState<SavedSearch[]>([]);
  const [selectedId, setSelectedId] = useState("");
  const [dialogOpen, setDialogOpen] = useState(false);
  const [name, setName] = useState("");
  const [visibility, setVisibility] = useState<"private" | "shared">("private");
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState("");

  const load = useCallback(async () => {
    if (!activeTenant) {
      setItems([]);
      return;
    }
    try {
      const rows = await request<SavedSearch[]>(
        `/api/v1/saved-searches${toQueryString({
          tenantId: activeTenant.id,
          signal
        })}`
      );
      setItems(rows);
      setSelectedId((current) =>
        rows.some((item) => item.id === current) ? current : ""
      );
    } catch {
      setItems([]);
    }
  }, [activeTenant, request, signal]);

  useEffect(() => {
    void load();
  }, [load]);

  const selected = items.find((item) => item.id === selectedId);

  const save = async () => {
    if (!activeTenant || !name.trim()) {
      return;
    }
    setSaving(true);
    setError("");
    try {
      const created = await request<SavedSearch>("/api/v1/saved-searches", {
        method: "POST",
        body: JSON.stringify({
          tenantId: activeTenant.id,
          name: name.trim(),
          signal,
          definition: buildDefinition(),
          visibility
        })
      });
      setItems((current) =>
        [...current.filter((item) => item.id !== created.id), created].sort(
          (left, right) => left.name.localeCompare(right.name)
        )
      );
      setSelectedId(created.id);
      setDialogOpen(false);
      setName("");
    } catch (exception) {
      setError(
        exception instanceof Error ? exception.message : "查询保存失败。"
      );
    } finally {
      setSaving(false);
    }
  };

  const remove = async () => {
    if (!activeTenant || !selected?.canEdit) {
      return;
    }
    try {
      await request<{ savedSearchId: string }>(
        `/api/v1/saved-searches/${encodeURIComponent(selected.id)}${toQueryString({
          tenantId: activeTenant.id
        })}`,
        { method: "DELETE" }
      );
      setItems((current) => current.filter((item) => item.id !== selected.id));
      setSelectedId("");
    } catch {
      // The bar remains usable if a stale shared query was removed elsewhere.
    }
  };

  return (
    <>
      <Stack direction="row" spacing={0.75} alignItems="center">
        <Select
          size="small"
          value={selectedId}
          displayEmpty
          onChange={(event) => {
            const next = items.find((item) => item.id === event.target.value);
            setSelectedId(event.target.value);
            if (next) {
              onApply(next.definition);
            }
          }}
          sx={{ minWidth: { xs: 150, sm: 210 } }}
          inputProps={{ "aria-label": "保存的查询" }}
        >
          <MenuItem value="">保存的查询</MenuItem>
          {items.map((item) => (
            <MenuItem key={item.id} value={item.id}>
              {item.name}
              {item.visibility === "shared" ? " · 共享" : ""}
            </MenuItem>
          ))}
        </Select>
        <Tooltip title="保存当前查询">
          <span>
            <IconButton
              aria-label="保存当前查询"
              disabled={disabled}
              onClick={() => setDialogOpen(true)}
            >
              <Save size={17} />
            </IconButton>
          </span>
        </Tooltip>
        <Tooltip title="删除选中的保存查询">
          <span>
            <IconButton
              aria-label="删除保存查询"
              disabled={!selected?.canEdit}
              onClick={() => void remove()}
            >
              <Trash2 size={17} />
            </IconButton>
          </span>
        </Tooltip>
      </Stack>

      <Dialog
        open={dialogOpen}
        onClose={() => setDialogOpen(false)}
        fullWidth
        maxWidth="xs"
      >
        <DialogTitle>保存查询</DialogTitle>
        <DialogContent>
          <Stack spacing={2} sx={{ pt: 1 }}>
            <TextField
              autoFocus
              label="名称"
              value={name}
              onChange={(event) => setName(event.target.value)}
              error={Boolean(error)}
              helperText={error}
            />
            <Select
              value={visibility}
              onChange={(event) =>
                setVisibility(event.target.value as "private" | "shared")
              }
              inputProps={{ "aria-label": "查询可见范围" }}
            >
              <MenuItem value="private">仅自己</MenuItem>
              <MenuItem value="shared">租户共享</MenuItem>
            </Select>
          </Stack>
        </DialogContent>
        <DialogActions>
          <Button onClick={() => setDialogOpen(false)}>取消</Button>
          <Button
            variant="contained"
            disabled={saving || name.trim().length < 2}
            onClick={() => void save()}
          >
            保存
          </Button>
        </DialogActions>
      </Dialog>
    </>
  );
}
