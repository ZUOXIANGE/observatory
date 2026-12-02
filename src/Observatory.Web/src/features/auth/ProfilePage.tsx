import { useCallback, useEffect, useState, type FormEvent } from "react";
import {
  Alert,
  Box,
  Button,
  Chip,
  CircularProgress,
  IconButton,
  Paper,
  Stack,
  Table,
  TableBody,
  TableCell,
  TableContainer,
  TableHead,
  TableRow,
  TextField,
  Tooltip,
  Typography,
} from "@mui/material";
import { Building2, KeyRound, RefreshCw, Save, ShieldCheck, UserRound } from "lucide-react";
import { useAuth } from "../../shared/auth/AuthProvider";
import { PageHeader } from "../../shared/components/PageHeader";
import { ErrorState, LoadingState } from "../../shared/components/PageState";
import { formatTimestamp } from "../../shared/utils";

type TenantMembership = {
  tenantId: string;
  tenantName: string;
  role: string;
  accessSource: string;
};

type UserProfile = {
  userId: string;
  userName: string;
  displayName: string | null;
  email: string | null;
  isPlatformAdmin: boolean;
  isActive: boolean;
  createdAt: string;
  tenantMemberships: TenantMembership[];
};

type ChangePasswordResult = {
  revokedSessions: number;
};

export function ProfilePage() {
  const { request, refreshIdentity } = useAuth();
  const [profile, setProfile] = useState<UserProfile | null>(null);
  const [displayName, setDisplayName] = useState("");
  const [email, setEmail] = useState("");
  const [currentPassword, setCurrentPassword] = useState("");
  const [newPassword, setNewPassword] = useState("");
  const [confirmPassword, setConfirmPassword] = useState("");
  const [loading, setLoading] = useState(true);
  const [savingProfile, setSavingProfile] = useState(false);
  const [savingPassword, setSavingPassword] = useState(false);
  const [error, setError] = useState("");
  const [profileMessage, setProfileMessage] = useState("");
  const [passwordMessage, setPasswordMessage] = useState("");

  const load = useCallback(async () => {
    setLoading(true);
    setError("");
    try {
      const data = await request<UserProfile>("/api/v1/profile");
      setProfile(data);
      setDisplayName(data.displayName ?? "");
      setEmail(data.email ?? "");
    } catch (exception) {
      setError(exception instanceof Error ? exception.message : "个人资料加载失败。");
    } finally {
      setLoading(false);
    }
  }, [request]);

  useEffect(() => {
    void load();
  }, [load]);

  const saveProfile = async (event: FormEvent) => {
    event.preventDefault();
    setSavingProfile(true);
    setError("");
    setProfileMessage("");
    try {
      const updated = await request<UserProfile>("/api/v1/profile", {
        method: "PATCH",
        body: JSON.stringify({
          displayName: displayName.trim() || null,
          email: email.trim() || null,
        }),
      });
      setProfile(updated);
      setDisplayName(updated.displayName ?? "");
      setEmail(updated.email ?? "");
      setProfileMessage("个人资料已保存。");
      await refreshIdentity();
    } catch (exception) {
      setError(exception instanceof Error ? exception.message : "个人资料保存失败。");
    } finally {
      setSavingProfile(false);
    }
  };

  const changePassword = async (event: FormEvent) => {
    event.preventDefault();
    if (newPassword !== confirmPassword) {
      setError("两次输入的新密码不一致。");
      return;
    }
    setSavingPassword(true);
    setError("");
    setPasswordMessage("");
    try {
      const result = await request<ChangePasswordResult>("/api/v1/profile/password", {
        method: "POST",
        body: JSON.stringify({ currentPassword, newPassword }),
      });
      setCurrentPassword("");
      setNewPassword("");
      setConfirmPassword("");
      setPasswordMessage(
        result.revokedSessions > 0
          ? `密码已修改，已退出其他 ${result.revokedSessions} 个会话。`
          : "密码已修改。",
      );
    } catch (exception) {
      setError(exception instanceof Error ? exception.message : "密码修改失败。");
    } finally {
      setSavingPassword(false);
    }
  };

  const initial = (profile?.displayName || profile?.userName || "U").slice(0, 1).toUpperCase();

  return (
    <>
      <PageHeader
        eyebrow="ACCOUNT"
        title="个人资料"
        description="账户信息、租户角色与登录安全"
        actions={
          <Tooltip title="刷新个人资料">
            <IconButton
              aria-label="刷新个人资料"
              onClick={() => void load()}
              sx={{ border: "1px solid", borderColor: "divider", bgcolor: "background.paper" }}
            >
              <RefreshCw size={18} />
            </IconButton>
          </Tooltip>
        }
      />

      {error && <ErrorState message={error} onRetry={() => void load()} />}
      {loading && !profile && <LoadingState label="正在加载个人资料" />}

      {profile && (
        <Stack spacing={2}>
          <Paper variant="outlined" sx={{ p: 2.5 }}>
            <Stack
              direction={{ xs: "column", sm: "row" }}
              spacing={2}
              sx={{
                alignItems: { xs: "flex-start", sm: "center" },
              }}
            >
              <Box
                sx={{
                  width: 54,
                  height: 54,
                  borderRadius: "50%",
                  display: "grid",
                  placeItems: "center",
                  bgcolor: "#dcebe5",
                  color: "#1f5f50",
                  fontSize: 21,
                  fontWeight: 750,
                }}
              >
                {initial}
              </Box>
              <Box sx={{ flex: 1, minWidth: 0 }}>
                <Typography variant="h3">{profile.displayName || profile.userName}</Typography>
                <Stack
                  direction="row"
                  spacing={0.75}
                  sx={{
                    flexWrap: "wrap",
                    mt: 0.5,
                  }}
                  useFlexGap
                >
                  <Chip size="small" variant="outlined" label={`@${profile.userName}`} />
                  <Chip
                    size="small"
                    color={profile.isPlatformAdmin ? "info" : "default"}
                    label={profile.isPlatformAdmin ? "平台管理员" : "租户用户"}
                  />
                  <Chip
                    size="small"
                    color={profile.isActive ? "success" : "default"}
                    variant="outlined"
                    label={profile.isActive ? "账户正常" : "账户停用"}
                  />
                </Stack>
              </Box>
              <Box>
                <Typography variant="caption" color="text.secondary">
                  创建时间
                </Typography>
                <Typography
                  variant="body2"
                  sx={{
                    fontWeight: 650,
                  }}
                >
                  {formatTimestamp(profile.createdAt)}
                </Typography>
              </Box>
            </Stack>
          </Paper>

          <Box
            sx={{
              display: "grid",
              gridTemplateColumns: { xs: "1fr", lg: "minmax(0, 1.2fr) minmax(340px, .8fr)" },
              gap: 2,
              alignItems: "start",
            }}
          >
            <Paper
              component="form"
              variant="outlined"
              onSubmit={(event) => void saveProfile(event)}
              sx={{ p: 2.5 }}
            >
              <Stack
                direction="row"
                spacing={1}
                sx={{
                  alignItems: "center",
                  mb: 2,
                }}
              >
                <UserRound size={19} color="#2f7565" />
                <Typography variant="h3">基本资料</Typography>
              </Stack>
              <Stack spacing={1.75}>
                <TextField
                  label="用户名"
                  value={profile.userName}
                  disabled
                  fullWidth
                  helperText="用户名用于登录，暂不支持自助修改。"
                />
                <TextField
                  label="显示名称"
                  value={displayName}
                  onChange={(event) => setDisplayName(event.target.value)}
                  placeholder={profile.userName}
                  fullWidth
                  slotProps={{
                    htmlInput: { maxLength: 100 },
                  }}
                />
                <TextField
                  label="邮箱"
                  type="email"
                  value={email}
                  onChange={(event) => setEmail(event.target.value)}
                  fullWidth
                  slotProps={{
                    htmlInput: { maxLength: 254 },
                  }}
                />
                {profileMessage && <Alert severity="success">{profileMessage}</Alert>}
                <Stack
                  direction="row"
                  sx={{
                    justifyContent: "flex-end",
                  }}
                >
                  <Button
                    type="submit"
                    variant="contained"
                    startIcon={
                      savingProfile ? (
                        <CircularProgress size={15} color="inherit" />
                      ) : (
                        <Save size={16} />
                      )
                    }
                    disabled={savingProfile}
                  >
                    保存资料
                  </Button>
                </Stack>
              </Stack>
            </Paper>

            <Paper
              component="form"
              variant="outlined"
              onSubmit={(event) => void changePassword(event)}
              sx={{ p: 2.5 }}
            >
              <Stack
                direction="row"
                spacing={1}
                sx={{
                  alignItems: "center",
                  mb: 2,
                }}
              >
                <KeyRound size={19} color="#b47b24" />
                <Typography variant="h3">修改密码</Typography>
              </Stack>
              <Stack spacing={1.75}>
                <TextField
                  label="当前密码"
                  type="password"
                  value={currentPassword}
                  onChange={(event) => setCurrentPassword(event.target.value)}
                  autoComplete="current-password"
                  fullWidth
                />
                <TextField
                  label="新密码"
                  type="password"
                  value={newPassword}
                  onChange={(event) => setNewPassword(event.target.value)}
                  autoComplete="new-password"
                  helperText="至少 12 个字符。"
                  fullWidth
                />
                <TextField
                  label="确认新密码"
                  type="password"
                  value={confirmPassword}
                  onChange={(event) => setConfirmPassword(event.target.value)}
                  autoComplete="new-password"
                  fullWidth
                />
                {passwordMessage && <Alert severity="success">{passwordMessage}</Alert>}
                <Stack
                  direction="row"
                  sx={{
                    justifyContent: "flex-end",
                  }}
                >
                  <Button
                    type="submit"
                    variant="outlined"
                    startIcon={
                      savingPassword ? <CircularProgress size={15} /> : <ShieldCheck size={16} />
                    }
                    disabled={
                      savingPassword ||
                      !currentPassword ||
                      newPassword.length < 12 ||
                      newPassword !== confirmPassword
                    }
                  >
                    更新密码
                  </Button>
                </Stack>
              </Stack>
            </Paper>
          </Box>

          <Paper variant="outlined" sx={{ overflow: "hidden" }}>
            <Stack
              direction="row"
              spacing={1}
              sx={{
                alignItems: "center",
                px: 2.5,
                py: 1.75,
              }}
            >
              <Building2 size={19} color="#46748b" />
              <Box>
                <Typography variant="h3">租户与角色</Typography>
                <Typography variant="caption" color="text.secondary">
                  {profile.tenantMemberships.length} 个租户授权
                </Typography>
              </Box>
            </Stack>
            {profile.tenantMemberships.length === 0 ? (
              <Box sx={{ px: 2.5, py: 2, borderTop: "1px solid", borderColor: "divider" }}>
                <Stack
                  direction="row"
                  spacing={1}
                  sx={{
                    alignItems: "center",
                  }}
                >
                  <ShieldCheck size={17} />
                  <Typography variant="body2" color="text.secondary">
                    当前账号通过平台管理员权限访问全部租户。
                  </Typography>
                </Stack>
              </Box>
            ) : (
              <TableContainer>
                <Table size="small">
                  <TableHead>
                    <TableRow>
                      <TableCell>租户</TableCell>
                      <TableCell>角色</TableCell>
                      <TableCell>授权来源</TableCell>
                    </TableRow>
                  </TableHead>
                  <TableBody>
                    {profile.tenantMemberships.map((membership) => (
                      <TableRow key={membership.tenantId}>
                        <TableCell>{membership.tenantName}</TableCell>
                        <TableCell>
                          <Chip
                            size="small"
                            variant="outlined"
                            label={tenantRoleLabel(membership.role)}
                          />
                        </TableCell>
                        <TableCell>{membership.accessSource}</TableCell>
                      </TableRow>
                    ))}
                  </TableBody>
                </Table>
              </TableContainer>
            )}
          </Paper>
        </Stack>
      )}
    </>
  );
}

function tenantRoleLabel(role: string) {
  return role === "TenantAdmin"
    ? "租户管理员"
    : role === "TenantEditor"
      ? "租户编辑者"
      : role === "TenantViewer"
        ? "租户查看者"
        : role;
}
