import { useState } from "react";
import {
  AppBar,
  Box,
  Button,
  Divider,
  Drawer,
  IconButton,
  MenuItem,
  Select,
  Stack,
  Toolbar,
  Tooltip,
  Typography,
  useMediaQuery,
  useTheme,
} from "@mui/material";
import {
  Bell,
  ChartNoAxesCombined,
  ChevronDown,
  Database,
  Gauge,
  KeyRound,
  LogOut,
  Menu,
  Network,
  PanelTop,
  ScrollText,
  Siren,
  SquareTerminal,
  UserRound,
  Waypoints,
} from "lucide-react";
import { NavLink, Outlet, useLocation, useNavigate } from "react-router-dom";
import { useAuth } from "../auth/AuthProvider";

const navigation = [
  { to: "/", label: "总览", icon: Gauge, end: true },
  { to: "/logs", label: "日志检索", icon: ScrollText },
  { to: "/metrics-explorer", label: "指标", icon: ChartNoAxesCombined },
  { to: "/traces", label: "链路", icon: Waypoints },
  { to: "/service-graph", label: "服务图", icon: Network },
  { to: "/streams", label: "数据流", icon: Database },
  { to: "/explore", label: "SQL 查询", icon: SquareTerminal },
  { to: "/alerts", label: "告警", icon: Bell },
  { to: "/incidents", label: "事件", icon: Siren },
  { to: "/dashboards", label: "仪表盘", icon: PanelTop },
  { to: "/access", label: "访问控制", icon: KeyRound },
];

const drawerWidth = 224;

export function getTenantSwitchRedirect(pathname: string) {
  if (/^\/dashboards\/[^/]+\/?$/.test(pathname)) {
    return "/dashboards";
  }
  if (/^\/traces\/[^/]+\/?$/.test(pathname)) {
    return "/traces";
  }
  return null;
}

export function AppShell() {
  const theme = useTheme();
  const desktop = useMediaQuery(theme.breakpoints.up("lg"));
  const [mobileOpen, setMobileOpen] = useState(false);
  const location = useLocation();
  const navigate = useNavigate();
  const { user, tenants, activeTenantId, setActiveTenantId, logout } = useAuth();

  const switchTenant = (tenantId: string) => {
    if (tenantId === activeTenantId) {
      return;
    }
    const redirect = getTenantSwitchRedirect(location.pathname);
    setActiveTenantId(tenantId);
    if (redirect) {
      navigate(redirect, { replace: true });
    }
  };

  const navigationContent = (
    <Box
      sx={{
        height: "100%",
        bgcolor: "#132522",
        color: "#ecf1ed",
        display: "flex",
        flexDirection: "column",
      }}
    >
      <Stack
        direction="row"
        spacing={1.25}
        sx={{
          alignItems: "center",
          px: 2.5,
          pt: 2.4,
          pb: 2.1,
        }}
      >
        <BrandMark />
        <Box>
          <Typography
            sx={{
              fontSize: 18,
              lineHeight: 1.15,
              fontWeight: 750,
            }}
          >
            观星台
          </Typography>
          <Typography variant="caption" sx={{ color: "#8fa9a0", letterSpacing: "0.1em" }}>
            OBSERVATORY
          </Typography>
        </Box>
      </Stack>

      <Box sx={{ px: 1.25, pt: 1 }}>
        <Typography variant="caption" sx={{ px: 1.5, color: "#829b92", letterSpacing: "0.1em" }}>
          工作区
        </Typography>
        <Stack spacing={0.4} sx={{ mt: 0.6 }}>
          {navigation.map((item) => {
            const Icon = item.icon;
            return (
              <Box
                key={item.to}
                component={NavLink}
                to={item.to}
                end={item.end}
                onClick={() => setMobileOpen(false)}
                sx={{
                  display: "flex",
                  alignItems: "center",
                  gap: 1.3,
                  minHeight: 42,
                  px: 1.4,
                  color: "#b9c9c2",
                  textDecoration: "none",
                  borderRadius: 1,
                  fontSize: 14,
                  "&.active": {
                    color: "#ffffff",
                    bgcolor: "#29453d",
                  },
                  "&:hover": { bgcolor: "#203a33" },
                }}
              >
                <Icon size={18} strokeWidth={1.8} />
                <span>{item.label}</span>
              </Box>
            );
          })}
        </Stack>
      </Box>

      <Box sx={{ flex: 1 }} />
      <Box sx={{ p: 1.5 }}>
        <Box sx={{ p: 1.25, border: "1px solid #2d4941", borderRadius: 1 }}>
          <Stack
            direction="row"
            sx={{
              justifyContent: "space-between",
              alignItems: "center",
            }}
          >
            <Box
              component={NavLink}
              to="/profile"
              onClick={() => setMobileOpen(false)}
              aria-label="个人资料"
              sx={{
                minWidth: 0,
                flex: 1,
                color: "inherit",
                textDecoration: "none",
                "&:hover": { color: "#ffffff" },
              }}
            >
              <Stack
                direction="row"
                spacing={1}
                sx={{
                  alignItems: "center",
                }}
              >
                <UserRound size={17} />
                <Box sx={{ minWidth: 0 }}>
                  <Typography
                    variant="body2"
                    noWrap
                    sx={{
                      fontWeight: 650,
                    }}
                  >
                    {user?.displayName || user?.userName}
                  </Typography>
                  <Typography variant="caption" sx={{ color: "#90a79f" }} noWrap>
                    {user?.userName} · {user?.isPlatformAdmin ? "平台管理员" : "租户用户"}
                  </Typography>
                </Box>
              </Stack>
            </Box>
            <Tooltip title="退出登录">
              <IconButton
                size="small"
                onClick={() => void logout()}
                sx={{ color: "#b8c8c1" }}
                aria-label="退出登录"
              >
                <LogOut size={17} />
              </IconButton>
            </Tooltip>
          </Stack>
        </Box>
      </Box>
    </Box>
  );

  return (
    <Box sx={{ display: "flex", minHeight: "100vh", bgcolor: "background.default" }}>
      {desktop ? (
        <Box
          component="nav"
          sx={{
            width: drawerWidth,
            flexShrink: 0,
            position: "sticky",
            top: 0,
            height: "100vh",
          }}
        >
          {navigationContent}
        </Box>
      ) : (
        <Drawer
          open={mobileOpen}
          onClose={() => setMobileOpen(false)}
          ModalProps={{ keepMounted: true }}
          slotProps={{
            paper: { sx: { width: drawerWidth, border: 0 } },
          }}
        >
          {navigationContent}
        </Drawer>
      )}

      <Box sx={{ flex: 1, minWidth: 0 }}>
        <AppBar
          position="sticky"
          elevation={0}
          color="inherit"
          sx={{
            bgcolor: "rgba(255,253,248,.96)",
            backdropFilter: "blur(10px)",
            borderBottom: "1px solid",
            borderColor: "divider",
            color: "text.primary",
          }}
        >
          <Toolbar sx={{ minHeight: 60, gap: 1.25 }}>
            {!desktop && (
              <IconButton edge="start" onClick={() => setMobileOpen(true)} aria-label="打开导航">
                <Menu size={20} />
              </IconButton>
            )}
            <Stack
              direction="row"
              spacing={1}
              sx={{
                alignItems: "center",
                flex: 1,
              }}
            >
              <Typography
                variant="body2"
                sx={{
                  fontWeight: 650,
                }}
              >
                {location.pathname === "/"
                  ? "运行总览"
                  : location.pathname === "/profile"
                    ? "个人资料"
                    : (navigation.find(
                        (item) => location.pathname.startsWith(item.to) && item.to !== "/",
                      )?.label ?? "控制台")}
              </Typography>
            </Stack>

            <Select
              size="small"
              value={activeTenantId ?? ""}
              onChange={(event) => switchTenant(event.target.value)}
              displayEmpty
              IconComponent={ChevronDown}
              sx={{
                minWidth: { xs: 145, sm: 200 },
                bgcolor: "#f7f4ec",
                fontSize: 13,
                "& fieldset": { borderColor: "#d9d3c7" },
              }}
              inputProps={{ "aria-label": "选择租户" }}
            >
              {tenants.map((tenant) => (
                <MenuItem key={tenant.id} value={tenant.id}>
                  <Stack
                    direction="row"
                    spacing={1}
                    sx={{
                      alignItems: "center",
                    }}
                  >
                    <Box
                      sx={{
                        width: 7,
                        height: 7,
                        borderRadius: "50%",
                        bgcolor: "success.main",
                      }}
                    />
                    <span>{tenant.name}</span>
                  </Stack>
                </MenuItem>
              ))}
            </Select>
            {!desktop && (
              <Button
                size="small"
                onClick={() => void logout()}
                sx={{ minWidth: 36, px: 1 }}
                aria-label="退出登录"
              >
                <LogOut size={17} />
              </Button>
            )}
          </Toolbar>
        </AppBar>

        <Box
          component="main"
          sx={{
            px: { xs: 2, sm: 2.5, lg: 4 },
            py: { xs: 2.25, lg: 3.25 },
            maxWidth: 1640,
            mx: "auto",
          }}
        >
          <Box key={activeTenantId ?? "no-tenant"}>
            <Outlet />
          </Box>
          <Divider sx={{ mt: 5 }} />
          <Stack
            direction={{ xs: "column", sm: "row" }}
            spacing={0.5}
            sx={{
              justifyContent: "space-between",
              py: 1.5,
              color: "text.secondary",
            }}
          >
            <Typography variant="caption">观星台 Observatory · Control Plane v0.1</Typography>
            <Typography variant="caption">遥测数据经 Collector 统一写入</Typography>
          </Stack>
        </Box>
      </Box>
    </Box>
  );
}

function BrandMark() {
  return (
    <Box
      component="img"
      src="/observatory-mark.svg"
      alt=""
      aria-hidden="true"
      sx={{
        width: 32,
        height: 32,
        display: "block",
        borderRadius: 1,
        boxShadow: "0 0 0 1px #4e7469",
      }}
    />
  );
}
