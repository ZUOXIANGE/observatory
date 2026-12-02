import { lazy, Suspense } from "react";
import { Box, CircularProgress, Stack, Typography } from "@mui/material";
import { Navigate, Route, Routes } from "react-router-dom";
import { useAuth } from "./auth/AuthProvider";
import { AppShell } from "./components/AppShell";

const AlertsPage = lazy(() =>
  import("./pages/AlertsPage").then((module) => ({ default: module.AlertsPage })),
);
const DashboardsPage = lazy(() =>
  import("./pages/DashboardsPage").then((module) => ({ default: module.DashboardsPage })),
);
const DashboardEditorPage = lazy(() =>
  import("./pages/DashboardEditorPage").then((module) => ({
    default: module.DashboardEditorPage,
  })),
);
const LoginPage = lazy(() =>
  import("./pages/LoginPage").then((module) => ({ default: module.LoginPage })),
);
const LogsPage = lazy(() =>
  import("./pages/LogsPage").then((module) => ({ default: module.LogsPage })),
);
const ExplorePage = lazy(() =>
  import("./pages/ExplorePage").then((module) => ({ default: module.ExplorePage })),
);
const OverviewPage = lazy(() =>
  import("./pages/OverviewPage").then((module) => ({ default: module.OverviewPage })),
);
const MetricsPage = lazy(() =>
  import("./pages/MetricsPage").then((module) => ({ default: module.MetricsPage })),
);
const ProfilePage = lazy(() =>
  import("./pages/ProfilePage").then((module) => ({ default: module.ProfilePage })),
);
const StreamsPage = lazy(() =>
  import("./pages/StreamsPage").then((module) => ({ default: module.StreamsPage })),
);
const ServiceGraphPage = lazy(() =>
  import("./pages/ServiceGraphPage").then((module) => ({
    default: module.ServiceGraphPage,
  })),
);
const IncidentsPage = lazy(() =>
  import("./pages/IncidentsPage").then((module) => ({ default: module.IncidentsPage })),
);
const AccessPage = lazy(() =>
  import("./pages/AccessPage").then((module) => ({ default: module.AccessPage })),
);
const TraceDetailPage = lazy(() =>
  import("./features/traces/TraceDetailPage").then((module) => ({
    default: module.TraceDetailPage,
  })),
);
const TraceListPage = lazy(() =>
  import("./features/traces/TraceListPage").then((module) => ({ default: module.TraceListPage })),
);

export function App() {
  return (
    <Suspense fallback={<RouteLoading />}>
      <Routes>
        <Route path="/login" element={<LoginPage />} />
        <Route element={<ProtectedShell />}>
          <Route path="/" element={<OverviewPage />} />
          <Route path="/logs" element={<LogsPage />} />
          <Route path="/explore" element={<ExplorePage />} />
          <Route path="/metrics-explorer" element={<MetricsPage />} />
          <Route path="/streams" element={<StreamsPage />} />
          <Route path="/traces" element={<TraceListPage />} />
          <Route path="/service-graph" element={<ServiceGraphPage />} />
          <Route path="/incidents" element={<IncidentsPage />} />
          <Route path="/access" element={<AccessPage />} />
          <Route path="/profile" element={<ProfilePage />} />
          <Route path="/traces/:traceId" element={<TraceDetailPage />} />
          <Route path="/alerts" element={<AlertsPage />} />
          <Route path="/dashboards" element={<DashboardsPage />} />
          <Route path="/dashboards/:dashboardId" element={<DashboardEditorPage />} />
        </Route>
        <Route path="*" element={<Navigate to="/" replace />} />
      </Routes>
    </Suspense>
  );
}

function ProtectedShell() {
  const { user, loading } = useAuth();
  if (loading) {
    return <SessionLoading />;
  }
  if (!user) {
    return <Navigate to="/login" replace />;
  }
  return <AppShell />;
}

function SessionLoading() {
  return (
    <Stack
      spacing={2}
      sx={{
        alignItems: "center",
        justifyContent: "center",
        minHeight: "100vh",
        bgcolor: "#102622",
      }}
    >
      <Box
        component="img"
        src="/observatory-mark.svg"
        alt=""
        aria-hidden="true"
        sx={{ width: 44, height: 44, borderRadius: 1.25 }}
      />
      <CircularProgress size={24} sx={{ color: "#7fc2ad" }} />
      <Box
        sx={{
          textAlign: "center",
        }}
      >
        <Typography
          color="#ecf1ed"
          sx={{
            fontWeight: 700,
          }}
        >
          观星台 · Observatory
        </Typography>
        <Typography variant="caption" sx={{ color: "#8fa9a0" }}>
          正在恢复会话
        </Typography>
      </Box>
    </Stack>
  );
}

function RouteLoading() {
  return (
    <Stack
      direction="row"
      spacing={1.25}
      sx={{
        alignItems: "center",
        p: 4,
      }}
    >
      <CircularProgress size={18} />
      <Typography variant="body2" color="text.secondary">
        正在加载页面
      </Typography>
    </Stack>
  );
}
