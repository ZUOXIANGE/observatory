import { useState, type FormEvent } from "react";
import {
  Alert,
  Box,
  Button,
  CircularProgress,
  Paper,
  Stack,
  TextField,
  Typography,
} from "@mui/material";
import { Activity, ArrowRight, ShieldCheck, Waypoints } from "lucide-react";
import { Navigate } from "react-router-dom";
import { useAuth } from "../../shared/auth/AuthProvider";

export function LoginPage() {
  const { user, loading, login } = useAuth();
  const [userName, setUserName] = useState("");
  const [password, setPassword] = useState("");
  const [error, setError] = useState("");
  const [submitting, setSubmitting] = useState(false);

  if (loading) {
    return (
      <Stack
        sx={{
          alignItems: "center",
          justifyContent: "center",
          minHeight: "100vh",
          bgcolor: "#102622",
        }}
      >
        <CircularProgress size={28} sx={{ color: "#7fc2ad" }} />
      </Stack>
    );
  }

  if (user) {
    return <Navigate to="/" replace />;
  }

  const handleSubmit = async (event: FormEvent) => {
    event.preventDefault();
    if (!userName.trim() || !password) {
      setError("请输入用户名和密码。");
      return;
    }

    setSubmitting(true);
    setError("");
    try {
      await login(userName.trim(), password);
    } catch (exception) {
      setError(exception instanceof Error ? exception.message : "登录失败。");
    } finally {
      setSubmitting(false);
    }
  };

  return (
    <Box
      sx={{
        minHeight: "100vh",
        display: "grid",
        gridTemplateColumns: { xs: "1fr", lg: "minmax(420px, 1.15fr) 1fr" },
        bgcolor: "#f3f1eb",
      }}
    >
      <Box
        sx={{
          display: { xs: "none", lg: "flex" },
          flexDirection: "column",
          justifyContent: "space-between",
          p: { lg: 6, xl: 8 },
          bgcolor: "#102622",
          color: "#edf4ef",
          position: "relative",
          overflow: "hidden",
        }}
      >
        <Box
          aria-hidden="true"
          sx={{
            position: "absolute",
            inset: 0,
            opacity: 0.18,
            backgroundImage:
              "linear-gradient(#52746a 1px, transparent 1px), linear-gradient(90deg, #52746a 1px, transparent 1px)",
            backgroundSize: "64px 64px",
            maskImage: "linear-gradient(to bottom right, rgba(0,0,0,.9), transparent 76%)",
          }}
        />
        <Stack
          direction="row"
          spacing={1.5}
          sx={{
            alignItems: "center",
            zIndex: 1,
          }}
        >
          <Box
            component="img"
            src="/observatory-mark.svg"
            alt=""
            aria-hidden="true"
            sx={{
              width: 40,
              height: 40,
              display: "block",
              borderRadius: 1,
              boxShadow: "0 0 0 1px #65877c",
            }}
          />
          <Box>
            <Typography
              sx={{
                fontSize: 21,
                fontWeight: 750,
              }}
            >
              观星台
            </Typography>
            <Typography variant="caption" sx={{ color: "#8ea79f", letterSpacing: "0.12em" }}>
              OBSERVATORY
            </Typography>
          </Box>
        </Stack>

        <Box sx={{ zIndex: 1, maxWidth: 620 }}>
          <Typography
            variant="overline"
            sx={{ color: "#8fc6b3", letterSpacing: "0.14em", fontWeight: 700 }}
          >
            METRICS · LOGS · TRACES
          </Typography>
          <Typography
            component="h1"
            sx={{
              mt: 1.4,
              fontSize: "clamp(2.6rem, 4.6vw, 5rem)",
              lineHeight: 1.02,
              fontWeight: 650,
              letterSpacing: 0,
            }}
          >
            从信号到结论，
            <br />
            少一次切换。
          </Typography>
          <Typography sx={{ mt: 2.5, color: "#a9beb7", fontSize: 17, maxWidth: 520 }}>
            指标、日志与链路共享同一租户边界和查询出口，保留原始上下文，缩短定位时间。
          </Typography>
        </Box>

        <Stack direction="row" spacing={4} sx={{ zIndex: 1, color: "#a5bbb3" }}>
          <SignalNote icon={<Activity size={18} />} label="实时指标" value="只读查询" />
          <SignalNote icon={<Waypoints size={18} />} label="完整链路" value="单租户视图" />
          <SignalNote icon={<ShieldCheck size={18} />} label="访问边界" value="服务端固定" />
        </Stack>
      </Box>

      <Box
        sx={{
          display: "flex",
          alignItems: "center",
          justifyContent: "center",
          p: { xs: 2, sm: 4, lg: 6 },
        }}
      >
        <Paper
          component="form"
          onSubmit={handleSubmit}
          variant="outlined"
          sx={{
            width: "100%",
            maxWidth: 440,
            p: { xs: 3, sm: 4 },
            borderColor: "#d8d2c6",
            boxShadow: "0 24px 70px rgba(35, 54, 47, .08)",
          }}
        >
          <Box sx={{ display: { xs: "block", lg: "none" }, mb: 3 }}>
            <Stack
              direction="row"
              spacing={1.25}
              sx={{
                alignItems: "center",
              }}
            >
              <Box
                component="img"
                src="/observatory-mark.svg"
                alt=""
                aria-hidden="true"
                sx={{ width: 38, height: 38, borderRadius: 1 }}
              />
              <Box>
                <Typography variant="h2">观星台</Typography>
                <Typography variant="caption" color="text.secondary">
                  OBSERVATORY
                </Typography>
              </Box>
            </Stack>
          </Box>
          <Typography variant="h2" sx={{ fontSize: "1.65rem" }}>
            登录控制台
          </Typography>
          <Typography color="text.secondary" sx={{ mt: 0.75, mb: 3 }}>
            使用平台账号进入当前工作区。
          </Typography>

          {error && (
            <Alert severity="error" sx={{ mb: 2 }}>
              {error}
            </Alert>
          )}

          <Stack spacing={2}>
            <TextField
              label="用户名"
              value={userName}
              onChange={(event) => setUserName(event.target.value)}
              autoComplete="username"
              autoFocus
              fullWidth
            />
            <TextField
              label="密码"
              type="password"
              value={password}
              onChange={(event) => setPassword(event.target.value)}
              autoComplete="current-password"
              fullWidth
            />
            <Button
              type="submit"
              variant="contained"
              size="large"
              disabled={submitting}
              endIcon={
                submitting ? (
                  <CircularProgress size={16} color="inherit" />
                ) : (
                  <ArrowRight size={18} />
                )
              }
              sx={{ mt: 0.5, height: 46 }}
            >
              {submitting ? "正在登录" : "进入控制台"}
            </Button>
          </Stack>

          <Typography
            variant="caption"
            color="text.secondary"
            sx={{ display: "block", mt: 3, lineHeight: 1.6 }}
          >
            登录会话使用短期访问令牌，并通过轮换式刷新令牌续期。
          </Typography>
        </Paper>
      </Box>
    </Box>
  );
}

function SignalNote({
  icon,
  label,
  value,
}: {
  icon: React.ReactNode;
  label: string;
  value: string;
}) {
  return (
    <Box>
      <Stack
        direction="row"
        spacing={0.75}
        sx={{
          alignItems: "center",
          color: "#dbe8e2",
        }}
      >
        {icon}
        <Typography
          variant="body2"
          sx={{
            fontWeight: 650,
          }}
        >
          {label}
        </Typography>
      </Stack>
      <Typography variant="caption" sx={{ color: "#79968c" }}>
        {value}
      </Typography>
    </Box>
  );
}
