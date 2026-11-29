import { useCallback, useEffect, useState } from "react";
import {
  Alert,
  Box,
  Button,
  Chip,
  Dialog,
  DialogActions,
  DialogContent,
  DialogTitle,
  IconButton,
  MenuItem,
  Paper,
  Select,
  Stack,
  Tab,
  Table,
  TableBody,
  TableCell,
  TableContainer,
  TableHead,
  TableRow,
  Tabs,
  TextField,
  Tooltip,
  Typography
} from "@mui/material";
import {
  FileClock,
  KeyRound,
  Plus,
  Building2,
  RefreshCw,
  Shield,
  Trash2,
  UserMinus,
  UserPlus,
  Users
} from "lucide-react";
import { useAuth } from "../auth/AuthProvider";
import { PageHeader } from "../components/PageHeader";
import { EmptyState, ErrorState, LoadingState } from "../components/PageState";
import type { Tenant } from "../types";
import { formatTimestamp } from "../utils";

type AccessUser = {
  id: string;
  userName: string;
  isActive: boolean;
  isPlatformAdmin: boolean;
  role: string;
  groups: string[];
  createdAt: string;
};

type GroupMember = {
  userId: string;
  userName: string;
  joinedAt: string;
};

type AccessGroup = {
  id: string;
  tenantId: string;
  name: string;
  description: string | null;
  role: string;
  memberCount: number;
  members: GroupMember[];
  createdAt: string;
};

type AuditLog = {
  id: number;
  userId: string | null;
  userName: string | null;
  action: string;
  resourceType: string;
  resourceId: string | null;
  outcome: string;
  detailJson: string | null;
  createdAt: string;
};

type ApiToken = {
  id: string;
  name: string;
  prefix: string;
  createdAt: string;
  expiresAt: string | null;
  lastUsedAt: string | null;
  revokedAt: string | null;
};

type CreatedApiToken = {
  id: string;
  name: string;
  prefix: string;
  token: string;
  createdAt: string;
  expiresAt: string | null;
};

const roles = [
  { value: "TenantAdmin", label: "Tenant Admin" },
  { value: "TenantEditor", label: "Tenant Editor" },
  { value: "TenantViewer", label: "Tenant Viewer" }
];

export function AccessPage() {
  const { user, tenants, activeTenant, setActiveTenantId, request } = useAuth();
  const [tab, setTab] = useState(0);
  const [users, setUsers] = useState<AccessUser[]>([]);
  const [groups, setGroups] = useState<AccessGroup[]>([]);
  const [audit, setAudit] = useState<AuditLog[]>([]);
  const [tokens, setTokens] = useState<ApiToken[]>([]);
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState("");
  const [userDialog, setUserDialog] = useState(false);
  const [groupDialog, setGroupDialog] = useState(false);
  const [memberGroup, setMemberGroup] = useState<AccessGroup | null>(null);
  const [tokenDialog, setTokenDialog] = useState(false);
  const [organizationDialog, setOrganizationDialog] = useState(false);
  const [refreshKey, setRefreshKey] = useState(0);

  const load = useCallback(async () => {
    if (!activeTenant) {
      return;
    }
    setLoading(true);
    setError("");
    try {
      const tenantQuery = `tenantId=${activeTenant.id}`;
      const [nextUsers, nextGroups, nextAudit, nextTokens] = await Promise.all([
        request<AccessUser[]>(`/api/v1/access/users?${tenantQuery}`),
        request<AccessGroup[]>(`/api/v1/access/groups?${tenantQuery}`),
        request<AuditLog[]>(`/api/v1/access/audit?${tenantQuery}&limit=200`),
        request<ApiToken[]>(`/api/v1/access/tokens?${tenantQuery}`)
      ]);
      setUsers(nextUsers);
      setGroups(nextGroups);
      setAudit(nextAudit);
      setTokens(nextTokens);
    } catch (exception) {
      setError(exception instanceof Error ? exception.message : "访问控制数据加载失败。");
    } finally {
      setLoading(false);
    }
  }, [activeTenant, request]);

  useEffect(() => {
    void load();
  }, [load, refreshKey]);

  const changeUserRole = async (userId: string, role: string) => {
    if (!activeTenant) {
      return;
    }
    try {
      await request<unknown>(`/api/v1/access/users/${userId}/role`, {
        method: "PATCH",
        body: JSON.stringify({ tenantId: activeTenant.id, role })
      });
      setRefreshKey((value) => value + 1);
    } catch (exception) {
      setError(exception instanceof Error ? exception.message : "角色更新失败。");
    }
  };

  const removeUser = async (user: AccessUser) => {
    if (!activeTenant || !window.confirm(`从当前租户移除 ${user.userName}？`)) {
      return;
    }
    try {
      await request<unknown>(
        `/api/v1/access/users/${user.id}?tenantId=${activeTenant.id}`,
        { method: "DELETE" }
      );
      setRefreshKey((value) => value + 1);
    } catch (exception) {
      setError(exception instanceof Error ? exception.message : "用户移除失败。");
    }
  };

  const changeGroupRole = async (groupId: string, role: string) => {
    if (!activeTenant) {
      return;
    }
    try {
      await request<unknown>(`/api/v1/access/groups/${groupId}`, {
        method: "PATCH",
        body: JSON.stringify({ tenantId: activeTenant.id, role })
      });
      setRefreshKey((value) => value + 1);
    } catch (exception) {
      setError(exception instanceof Error ? exception.message : "组角色更新失败。");
    }
  };

  const deleteGroup = async (group: AccessGroup) => {
    if (!activeTenant || !window.confirm(`删除用户组 ${group.name}？`)) {
      return;
    }
    try {
      await request<unknown>(
        `/api/v1/access/groups/${group.id}?tenantId=${activeTenant.id}`,
        { method: "DELETE" }
      );
      setRefreshKey((value) => value + 1);
    } catch (exception) {
      setError(exception instanceof Error ? exception.message : "用户组删除失败。");
    }
  };

  const revokeToken = async (token: ApiToken) => {
    if (!activeTenant || !window.confirm(`撤销 Token ${token.name}？`)) {
      return;
    }
    try {
      await request<unknown>(
        `/api/v1/access/tokens/${token.id}?tenantId=${activeTenant.id}`,
        { method: "DELETE" }
      );
      setRefreshKey((value) => value + 1);
    } catch (exception) {
      setError(exception instanceof Error ? exception.message : "Token 撤销失败。");
    }
  };

  if (!activeTenant) {
    return <EmptyState title="当前账号没有可管理的租户" />;
  }

  return (
    <>
      <PageHeader
        eyebrow="ACCESS CONTROL"
        title="访问控制"
        description={`${activeTenant.name} · 用户、用户组、角色与审计`}
        actions={
          <>
            <Button
              variant="contained"
              startIcon={<UserPlus size={17} />}
              onClick={() => setUserDialog(true)}
            >
              新建用户
            </Button>
            <Button
              variant="outlined"
              startIcon={<Plus size={17} />}
              onClick={() => setGroupDialog(true)}
            >
              新建用户组
            </Button>
            <Button
              variant="outlined"
              startIcon={<RefreshCw size={17} />}
              onClick={() => setRefreshKey((value) => value + 1)}
            >
              刷新
            </Button>
          </>
        }
      />

      {error && <ErrorState message={error} onRetry={() => setRefreshKey((value) => value + 1)} />}
      {loading && users.length === 0 && <LoadingState label="正在加载访问控制数据" />}

      <Paper variant="outlined" sx={{ overflow: "hidden" }}>
        <Tabs
          value={tab}
          onChange={(_, value: number) => setTab(value)}
          sx={{ px: 1.5, borderBottom: "1px solid", borderColor: "divider" }}
        >
          <Tab icon={<Users size={16} />} iconPosition="start" label={`用户 ${users.length}`} />
          <Tab icon={<Shield size={16} />} iconPosition="start" label={`用户组 ${groups.length}`} />
          <Tab icon={<FileClock size={16} />} iconPosition="start" label="审计" />
          <Tab
            icon={<KeyRound size={16} />}
            iconPosition="start"
            label={`API Token ${tokens.length}`}
          />
          <Tab icon={<Building2 size={16} />} iconPosition="start" label="组织" />
        </Tabs>

        {tab === 0 && (
          <UserTable
            users={users}
            onRoleChange={(userId, role) => void changeUserRole(userId, role)}
            onRemove={(user) => void removeUser(user)}
          />
        )}
        {tab === 1 && (
          <GroupTable
            groups={groups}
            onRoleChange={(groupId, role) => void changeGroupRole(groupId, role)}
            onAddMember={setMemberGroup}
            onDelete={(group) => void deleteGroup(group)}
          />
        )}
        {tab === 2 && <AuditTable rows={audit} />}
        {tab === 3 && (
          <TokensWorkspace
            tokens={tokens}
            onCreate={() => setTokenDialog(true)}
            onRevoke={(token) => void revokeToken(token)}
          />
        )}
        {tab === 4 && (
          <OrganizationsWorkspace
            organizations={tenants}
            activeTenantId={activeTenant.id}
            canCreate={Boolean(user?.isPlatformAdmin)}
            onCreate={() => setOrganizationDialog(true)}
            onSelect={(tenantId) => {
              setActiveTenantId(tenantId);
              window.location.reload();
            }}
          />
        )}
      </Paper>

      <CreateUserDialog
        open={userDialog}
        tenantId={activeTenant.id}
        onClose={() => setUserDialog(false)}
        onCreated={() => {
          setUserDialog(false);
          setRefreshKey((value) => value + 1);
        }}
      />
      <CreateGroupDialog
        open={groupDialog}
        tenantId={activeTenant.id}
        onClose={() => setGroupDialog(false)}
        onCreated={() => {
          setGroupDialog(false);
          setRefreshKey((value) => value + 1);
        }}
      />
      <AddMemberDialog
        group={memberGroup}
        users={users}
        onClose={() => setMemberGroup(null)}
        onAdded={() => {
          setMemberGroup(null);
          setRefreshKey((value) => value + 1);
        }}
      />
      <CreateTokenDialog
        open={tokenDialog}
        onClose={() => setTokenDialog(false)}
        onCreated={() => {
          setTokenDialog(false);
          setRefreshKey((value) => value + 1);
        }}
      />
      <CreateOrganizationDialog
        open={organizationDialog}
        onClose={() => setOrganizationDialog(false)}
        onCreated={() => {
          setOrganizationDialog(false);
          window.location.reload();
        }}
      />
    </>
  );
}

function UserTable({
  users,
  onRoleChange,
  onRemove
}: {
  users: AccessUser[];
  onRoleChange: (userId: string, role: string) => void;
  onRemove: (user: AccessUser) => void;
}) {
  return (
    <TableContainer>
      <Table size="small" sx={{ minWidth: 900 }}>
        <TableHead>
          <TableRow>
            <TableCell>用户</TableCell>
            <TableCell>直接角色</TableCell>
            <TableCell>继承组</TableCell>
            <TableCell>状态</TableCell>
            <TableCell>创建时间</TableCell>
            <TableCell align="right">操作</TableCell>
          </TableRow>
        </TableHead>
        <TableBody>
          {users.map((user) => (
            <TableRow key={user.id} hover>
              <TableCell>
                <Typography variant="body2" fontWeight={650}>
                  {user.userName}
                </Typography>
              </TableCell>
              <TableCell>
                <Tooltip
                  title={
                    user.isPlatformAdmin
                      ? "平台管理员拥有全部租户的管理权限"
                      : ""
                  }
                >
                  <span>
                    <Select
                      size="small"
                      value={user.role}
                      disabled={user.isPlatformAdmin}
                      onChange={(event) => onRoleChange(user.id, event.target.value)}
                      sx={{ minWidth: 150 }}
                      inputProps={{ "aria-label": `角色 ${user.userName}` }}
                    >
                      {roles.map((role) => (
                        <MenuItem key={role.value} value={role.value}>
                          {role.label}
                        </MenuItem>
                      ))}
                    </Select>
                  </span>
                </Tooltip>
              </TableCell>
              <TableCell>
                <Stack direction="row" gap={0.5} flexWrap="wrap" useFlexGap>
                  {user.groups.length ? (
                    user.groups.map((group) => (
                      <Chip key={group} size="small" variant="outlined" label={group} />
                    ))
                  ) : (
                    <Typography variant="caption" color="text.secondary">
                      —
                    </Typography>
                  )}
                </Stack>
              </TableCell>
              <TableCell>
                <Stack direction="row" spacing={0.75}>
                  <Chip
                    size="small"
                    color={user.isActive ? "success" : "default"}
                    label={user.isActive ? "ACTIVE" : "DISABLED"}
                  />
                  {user.isPlatformAdmin && <Chip size="small" label="PLATFORM" />}
                </Stack>
              </TableCell>
              <TableCell>{formatTimestamp(user.createdAt)}</TableCell>
              <TableCell align="right">
                <Tooltip
                  title={
                    user.isPlatformAdmin
                      ? "平台管理员不能从单个租户中移除"
                      : "从租户移除"
                  }
                >
                  <span>
                    <IconButton
                      size="small"
                      color="error"
                      aria-label={
                        user.isPlatformAdmin
                          ? "平台管理员不可移除"
                          : "从租户移除"
                      }
                      disabled={user.isPlatformAdmin}
                      onClick={() => onRemove(user)}
                    >
                      <UserMinus size={16} />
                    </IconButton>
                  </span>
                </Tooltip>
              </TableCell>
            </TableRow>
          ))}
        </TableBody>
      </Table>
    </TableContainer>
  );
}

function GroupTable({
  groups,
  onRoleChange,
  onAddMember,
  onDelete
}: {
  groups: AccessGroup[];
  onRoleChange: (groupId: string, role: string) => void;
  onAddMember: (group: AccessGroup) => void;
  onDelete: (group: AccessGroup) => void;
}) {
  if (!groups.length) {
    return (
      <Box sx={{ p: 2 }}>
        <EmptyState title="当前租户还没有用户组" />
      </Box>
    );
  }

  return (
    <TableContainer>
      <Table size="small" sx={{ minWidth: 900 }}>
        <TableHead>
          <TableRow>
            <TableCell>用户组</TableCell>
            <TableCell>角色</TableCell>
            <TableCell>成员</TableCell>
            <TableCell>创建时间</TableCell>
            <TableCell align="right">操作</TableCell>
          </TableRow>
        </TableHead>
        <TableBody>
          {groups.map((group) => (
            <TableRow key={group.id} hover>
              <TableCell>
                <Typography variant="body2" fontWeight={650}>
                  {group.name}
                </Typography>
                <Typography variant="caption" color="text.secondary">
                  {group.description || "—"}
                </Typography>
              </TableCell>
              <TableCell>
                <Select
                  size="small"
                  value={group.role}
                  onChange={(event) => onRoleChange(group.id, event.target.value)}
                  sx={{ minWidth: 150 }}
                  inputProps={{ "aria-label": `组角色 ${group.name}` }}
                >
                  {roles.map((role) => (
                    <MenuItem key={role.value} value={role.value}>
                      {role.label}
                    </MenuItem>
                  ))}
                </Select>
              </TableCell>
              <TableCell>
                <Stack direction="row" gap={0.5} flexWrap="wrap" useFlexGap>
                  {group.members.map((member) => (
                    <Chip key={member.userId} size="small" label={member.userName} />
                  ))}
                  {!group.members.length && (
                    <Typography variant="caption" color="text.secondary">
                      {group.memberCount} 位成员
                    </Typography>
                  )}
                </Stack>
              </TableCell>
              <TableCell>{formatTimestamp(group.createdAt)}</TableCell>
              <TableCell align="right">
                <Tooltip title="添加成员">
                  <IconButton size="small" onClick={() => onAddMember(group)} aria-label="添加成员">
                    <UserPlus size={16} />
                  </IconButton>
                </Tooltip>
                <Tooltip title="删除用户组">
                  <IconButton
                    size="small"
                    color="error"
                    onClick={() => onDelete(group)}
                    aria-label="删除用户组"
                  >
                    <Trash2 size={16} />
                  </IconButton>
                </Tooltip>
              </TableCell>
            </TableRow>
          ))}
        </TableBody>
      </Table>
    </TableContainer>
  );
}

function AuditTable({ rows }: { rows: AuditLog[] }) {
  if (!rows.length) {
    return (
      <Box sx={{ p: 2 }}>
        <EmptyState title="当前租户还没有审计记录" />
      </Box>
    );
  }

  return (
    <TableContainer sx={{ maxHeight: 620 }}>
      <Table stickyHeader size="small" sx={{ minWidth: 900 }}>
        <TableHead>
          <TableRow>
            <TableCell>时间</TableCell>
            <TableCell>用户</TableCell>
            <TableCell>动作</TableCell>
            <TableCell>资源</TableCell>
            <TableCell>结果</TableCell>
          </TableRow>
        </TableHead>
        <TableBody>
          {rows.map((row) => (
            <TableRow key={row.id} hover>
              <TableCell sx={{ whiteSpace: "nowrap" }}>{formatTimestamp(row.createdAt)}</TableCell>
              <TableCell>{row.userName ?? row.userId ?? "—"}</TableCell>
              <TableCell sx={{ fontFamily: "monospace", fontSize: 12.5 }}>{row.action}</TableCell>
              <TableCell>
                <Typography variant="body2">{row.resourceType}</Typography>
                <Typography
                  variant="caption"
                  color="text.secondary"
                  sx={{ fontFamily: "monospace" }}
                >
                  {row.resourceId ?? "—"}
                </Typography>
              </TableCell>
              <TableCell>
                <Chip
                  size="small"
                  variant="outlined"
                  color={row.outcome === "allowed" ? "success" : "warning"}
                  label={row.outcome}
                />
              </TableCell>
            </TableRow>
          ))}
        </TableBody>
      </Table>
    </TableContainer>
  );
}

function TokensWorkspace({
  tokens,
  onCreate,
  onRevoke
}: {
  tokens: ApiToken[];
  onCreate: () => void;
  onRevoke: (token: ApiToken) => void;
}) {
  return (
    <>
      <Stack direction="row" justifyContent="space-between" alignItems="center" sx={{ p: 1.5 }}>
        <Typography variant="body2" color="text.secondary">
          只读查询 Token 使用 `X-Observatory-Token`，仅允许受控 SQL 查询。
        </Typography>
        <Button variant="outlined" startIcon={<Plus size={16} />} onClick={onCreate}>
          新建 Token
        </Button>
      </Stack>
      {!tokens.length ? (
        <Box sx={{ p: 2 }}>
          <EmptyState title="当前租户还没有 API Token" />
        </Box>
      ) : (
        <TableContainer>
          <Table size="small" sx={{ minWidth: 820 }}>
            <TableHead>
              <TableRow>
                <TableCell>名称</TableCell>
                <TableCell>前缀</TableCell>
                <TableCell>创建时间</TableCell>
                <TableCell>有效期</TableCell>
                <TableCell>最近使用</TableCell>
                <TableCell>状态</TableCell>
                <TableCell align="right">操作</TableCell>
              </TableRow>
            </TableHead>
            <TableBody>
              {tokens.map((token) => {
                const expired =
                  token.expiresAt !== null && new Date(token.expiresAt).getTime() <= Date.now();
                const revoked = Boolean(token.revokedAt);
                return (
                  <TableRow key={token.id} hover>
                    <TableCell>{token.name}</TableCell>
                    <TableCell sx={{ fontFamily: "monospace" }}>{token.prefix}…</TableCell>
                    <TableCell>{formatTimestamp(token.createdAt)}</TableCell>
                    <TableCell>
                      {token.expiresAt ? formatTimestamp(token.expiresAt) : "永不过期"}
                    </TableCell>
                    <TableCell>
                      {token.lastUsedAt ? formatTimestamp(token.lastUsedAt) : "—"}
                    </TableCell>
                    <TableCell>
                      <Chip
                        size="small"
                        color={revoked || expired ? "default" : "success"}
                        label={revoked ? "REVOKED" : expired ? "EXPIRED" : "ACTIVE"}
                      />
                    </TableCell>
                    <TableCell align="right">
                      <Tooltip title="撤销 Token">
                        <span>
                          <IconButton
                            size="small"
                            color="error"
                            disabled={revoked}
                            onClick={() => onRevoke(token)}
                            aria-label="撤销 Token"
                          >
                            <Trash2 size={16} />
                          </IconButton>
                        </span>
                      </Tooltip>
                    </TableCell>
                  </TableRow>
                );
              })}
            </TableBody>
          </Table>
        </TableContainer>
      )}
    </>
  );
}

function OrganizationsWorkspace({
  organizations,
  activeTenantId,
  canCreate,
  onCreate,
  onSelect
}: {
  organizations: Tenant[];
  activeTenantId: string;
  canCreate: boolean;
  onCreate: () => void;
  onSelect: (tenantId: string) => void;
}) {
  return (
    <>
      <Stack direction="row" justifyContent="space-between" alignItems="center" sx={{ p: 1.5 }}>
        <Typography variant="body2" color="text.secondary">
          组织对应独立租户库与角色边界。
        </Typography>
        {canCreate && (
          <Button variant="outlined" startIcon={<Plus size={16} />} onClick={onCreate}>
            新建组织
          </Button>
        )}
      </Stack>
      <TableContainer>
        <Table size="small" sx={{ minWidth: 760 }}>
          <TableHead>
            <TableRow>
              <TableCell>组织</TableCell>
              <TableCell>标识</TableCell>
              <TableCell>Trace 采样</TableCell>
              <TableCell>状态</TableCell>
              <TableCell align="right">操作</TableCell>
            </TableRow>
          </TableHead>
          <TableBody>
            {organizations.map((organization) => (
              <TableRow key={organization.id} hover>
                <TableCell>
                  <Typography variant="body2" fontWeight={650}>
                    {organization.name}
                  </Typography>
                  <Typography variant="caption" color="text.secondary" sx={{ fontFamily: "monospace" }}>
                    {organization.id}
                  </Typography>
                </TableCell>
                <TableCell>{organization.slug}</TableCell>
                <TableCell>{organization.traceSamplePercent}%</TableCell>
                <TableCell>
                  <Chip
                    size="small"
                    color={organization.isActive ? "success" : "default"}
                    label={organization.isActive ? "ACTIVE" : "INACTIVE"}
                  />
                </TableCell>
                <TableCell align="right">
                  {organization.id === activeTenantId ? (
                    <Chip size="small" variant="outlined" label="当前组织" />
                  ) : (
                    <Button size="small" onClick={() => onSelect(organization.id)}>
                      切换
                    </Button>
                  )}
                </TableCell>
              </TableRow>
            ))}
          </TableBody>
        </Table>
      </TableContainer>
    </>
  );
}

function CreateOrganizationDialog({
  open,
  onClose,
  onCreated
}: {
  open: boolean;
  onClose: () => void;
  onCreated: () => void;
}) {
  const { request } = useAuth();
  const [name, setName] = useState("");
  const [slug, setSlug] = useState("");
  const [error, setError] = useState("");
  const [saving, setSaving] = useState(false);

  const submit = async () => {
    setSaving(true);
    setError("");
    try {
      await request<unknown>("/api/v1/tenants", {
        method: "POST",
        body: JSON.stringify({ name, slug })
      });
      onCreated();
    } catch (exception) {
      setError(exception instanceof Error ? exception.message : "组织创建失败。");
    } finally {
      setSaving(false);
    }
  };

  return (
    <Dialog open={open} onClose={onClose} fullWidth maxWidth="sm">
      <DialogTitle>新建组织</DialogTitle>
      <DialogContent>
        <Stack spacing={2} sx={{ pt: 1 }}>
          {error && <Alert severity="error">{error}</Alert>}
          <TextField
            label="组织名称"
            value={name}
            onChange={(event) => {
              setName(event.target.value);
              if (!slug) {
                setSlug(
                  event.target.value
                    .toLowerCase()
                    .trim()
                    .replace(/[^a-z0-9]+/g, "-")
                    .replace(/^-+|-+$/g, "")
                );
              }
            }}
            autoFocus
            fullWidth
          />
          <TextField
            label="组织标识"
            value={slug}
            onChange={(event) => setSlug(event.target.value)}
            helperText="小写字母、数字和连字符"
            fullWidth
          />
        </Stack>
      </DialogContent>
      <DialogActions sx={{ px: 3, pb: 2 }}>
        <Button onClick={onClose}>取消</Button>
        <Button
          variant="contained"
          disabled={saving || name.trim().length < 2 || !/^[a-z][a-z0-9-]{1,39}$/.test(slug)}
          onClick={() => void submit()}
        >
          {saving ? "正在创建" : "创建组织"}
        </Button>
      </DialogActions>
    </Dialog>
  );
}

function CreateTokenDialog({
  open,
  onClose,
  onCreated
}: {
  open: boolean;
  onClose: () => void;
  onCreated: () => void;
}) {
  const { activeTenant, request } = useAuth();
  const [name, setName] = useState("");
  const [days, setDays] = useState("30");
  const [created, setCreated] = useState<CreatedApiToken | null>(null);
  const [error, setError] = useState("");
  const [saving, setSaving] = useState(false);

  const submit = async () => {
    if (!activeTenant) {
      return;
    }
    setSaving(true);
    setError("");
    try {
      setCreated(
        await request<CreatedApiToken>("/api/v1/access/tokens", {
          method: "POST",
          body: JSON.stringify({
            tenantId: activeTenant.id,
            name,
            expiresInDays: days ? Number(days) : null
          })
        })
      );
    } catch (exception) {
      setError(exception instanceof Error ? exception.message : "Token 创建失败。");
    } finally {
      setSaving(false);
    }
  };

  return (
    <Dialog open={open} onClose={onClose} fullWidth maxWidth="sm">
      <DialogTitle>新建查询 Token</DialogTitle>
      <DialogContent>
        <Stack spacing={2} sx={{ pt: 1 }}>
          {error && <Alert severity="error">{error}</Alert>}
          {created ? (
            <>
              <Alert severity="warning">Token 仅显示一次。</Alert>
              <TextField
                label="Token"
                value={created.token}
                fullWidth
                multiline
                InputProps={{ readOnly: true }}
                inputProps={{ style: { fontFamily: "monospace", fontSize: 12.5 } }}
              />
              <Button
                variant="outlined"
                onClick={() => void navigator.clipboard?.writeText(created.token)}
              >
                复制 Token
              </Button>
            </>
          ) : (
            <>
              <TextField
                label="名称"
                value={name}
                onChange={(event) => setName(event.target.value)}
                autoFocus
                fullWidth
              />
              <TextField
                label="有效期（天）"
                type="number"
                value={days}
                onChange={(event) => setDays(event.target.value)}
                helperText="留空表示永不过期"
                fullWidth
              />
            </>
          )}
        </Stack>
      </DialogContent>
      <DialogActions sx={{ px: 3, pb: 2 }}>
        <Button
          onClick={() => {
            if (created) {
              onCreated();
              setCreated(null);
              setName("");
            } else {
              onClose();
            }
          }}
        >
          {created ? "完成" : "取消"}
        </Button>
        {!created && (
          <Button
            variant="contained"
            disabled={saving || name.trim().length < 2}
            onClick={() => void submit()}
          >
            {saving ? "正在创建" : "创建 Token"}
          </Button>
        )}
      </DialogActions>
    </Dialog>
  );
}

function CreateUserDialog({
  open,
  tenantId,
  onClose,
  onCreated
}: {
  open: boolean;
  tenantId: string;
  onClose: () => void;
  onCreated: () => void;
}) {
  const { request } = useAuth();
  const [userName, setUserName] = useState("");
  const [password, setPassword] = useState("");
  const [role, setRole] = useState("TenantViewer");
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState("");

  const submit = async () => {
    setSaving(true);
    setError("");
    try {
      await request<unknown>("/api/v1/access/users", {
        method: "POST",
        body: JSON.stringify({ tenantId, userName, password, role })
      });
      setUserName("");
      setPassword("");
      onCreated();
    } catch (exception) {
      setError(exception instanceof Error ? exception.message : "用户创建失败。");
    } finally {
      setSaving(false);
    }
  };

  return (
    <Dialog open={open} onClose={onClose} fullWidth maxWidth="sm">
      <DialogTitle>新建用户</DialogTitle>
      <DialogContent>
        <Stack spacing={2} sx={{ pt: 1 }}>
          {error && <Alert severity="error">{error}</Alert>}
          <TextField
            label="用户名"
            value={userName}
            onChange={(event) => setUserName(event.target.value)}
            autoFocus
            fullWidth
          />
          <TextField
            label="初始密码"
            type="password"
            value={password}
            onChange={(event) => setPassword(event.target.value)}
            helperText="至少 12 个字符"
            fullWidth
          />
          <Select
            value={role}
            onChange={(event) => setRole(event.target.value)}
            inputProps={{ "aria-label": "租户角色" }}
          >
            {roles.map((item) => (
              <MenuItem key={item.value} value={item.value}>
                {item.label}
              </MenuItem>
            ))}
          </Select>
        </Stack>
      </DialogContent>
      <DialogActions sx={{ px: 3, pb: 2 }}>
        <Button onClick={onClose}>取消</Button>
        <Button
          variant="contained"
          disabled={saving || userName.trim().length < 3 || password.length < 12}
          onClick={() => void submit()}
        >
          {saving ? "正在创建" : "创建用户"}
        </Button>
      </DialogActions>
    </Dialog>
  );
}

function CreateGroupDialog({
  open,
  tenantId,
  onClose,
  onCreated
}: {
  open: boolean;
  tenantId: string;
  onClose: () => void;
  onCreated: () => void;
}) {
  const { request } = useAuth();
  const [name, setName] = useState("");
  const [description, setDescription] = useState("");
  const [role, setRole] = useState("TenantViewer");
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState("");

  const submit = async () => {
    setSaving(true);
    setError("");
    try {
      await request<unknown>("/api/v1/access/groups", {
        method: "POST",
        body: JSON.stringify({ tenantId, name, description, role })
      });
      setName("");
      setDescription("");
      onCreated();
    } catch (exception) {
      setError(exception instanceof Error ? exception.message : "用户组创建失败。");
    } finally {
      setSaving(false);
    }
  };

  return (
    <Dialog open={open} onClose={onClose} fullWidth maxWidth="sm">
      <DialogTitle>新建用户组</DialogTitle>
      <DialogContent>
        <Stack spacing={2} sx={{ pt: 1 }}>
          {error && <Alert severity="error">{error}</Alert>}
          <TextField
            label="用户组名称"
            value={name}
            onChange={(event) => setName(event.target.value)}
            autoFocus
            fullWidth
          />
          <TextField
            label="描述"
            value={description}
            onChange={(event) => setDescription(event.target.value)}
            multiline
            minRows={2}
            fullWidth
          />
          <Select
            value={role}
            onChange={(event) => setRole(event.target.value)}
            inputProps={{ "aria-label": "组角色" }}
          >
            {roles.map((item) => (
              <MenuItem key={item.value} value={item.value}>
                {item.label}
              </MenuItem>
            ))}
          </Select>
        </Stack>
      </DialogContent>
      <DialogActions sx={{ px: 3, pb: 2 }}>
        <Button onClick={onClose}>取消</Button>
        <Button
          variant="contained"
          disabled={saving || name.trim().length < 2}
          onClick={() => void submit()}
        >
          {saving ? "正在创建" : "创建用户组"}
        </Button>
      </DialogActions>
    </Dialog>
  );
}

function AddMemberDialog({
  group,
  users,
  onClose,
  onAdded
}: {
  group: AccessGroup | null;
  users: AccessUser[];
  onClose: () => void;
  onAdded: () => void;
}) {
  const { activeTenant, request } = useAuth();
  const [userId, setUserId] = useState("");
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState("");
  const available = users.filter(
    (user) => !group?.members.some((member) => member.userId === user.id)
  );

  const submit = async () => {
    if (!group || !activeTenant || !userId) {
      return;
    }
    setSaving(true);
    setError("");
    try {
      await request<unknown>(`/api/v1/access/groups/${group.id}/members`, {
        method: "POST",
        body: JSON.stringify({ tenantId: activeTenant.id, userId })
      });
      setUserId("");
      onAdded();
    } catch (exception) {
      setError(exception instanceof Error ? exception.message : "成员添加失败。");
    } finally {
      setSaving(false);
    }
  };

  return (
    <Dialog open={Boolean(group)} onClose={onClose} fullWidth maxWidth="sm">
      <DialogTitle>添加成员到 {group?.name}</DialogTitle>
      <DialogContent>
        <Stack spacing={2} sx={{ pt: 1 }}>
          {error && <Alert severity="error">{error}</Alert>}
          <Select
            value={userId}
            onChange={(event) => setUserId(event.target.value)}
            displayEmpty
            inputProps={{ "aria-label": "选择用户" }}
          >
            <MenuItem value="">选择用户</MenuItem>
            {available.map((user) => (
              <MenuItem key={user.id} value={user.id}>
                {user.userName}
              </MenuItem>
            ))}
          </Select>
        </Stack>
      </DialogContent>
      <DialogActions sx={{ px: 3, pb: 2 }}>
        <Button onClick={onClose}>取消</Button>
        <Button variant="contained" disabled={saving || !userId} onClick={() => void submit()}>
          {saving ? "正在添加" : "添加成员"}
        </Button>
      </DialogActions>
    </Dialog>
  );
}
