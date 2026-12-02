import { Alert, Box, Button, CircularProgress, Stack, Typography } from "@mui/material";
import { RefreshCw } from "lucide-react";
import type { ReactNode } from "react";

export function LoadingState({ label = "正在加载" }: { label?: string }) {
  return (
    <Stack
      direction="row"
      spacing={1.25}
      sx={{
        alignItems: "center",
        py: 6,
        color: "text.secondary",
      }}
    >
      <CircularProgress size={18} thickness={5} />
      <Typography variant="body2">{label}</Typography>
    </Stack>
  );
}

export function ErrorState({ message, onRetry }: { message: string; onRetry?: () => void }) {
  return (
    <Alert
      severity="error"
      variant="outlined"
      action={
        onRetry ? (
          <Button
            color="inherit"
            size="small"
            startIcon={<RefreshCw size={14} />}
            onClick={onRetry}
          >
            重试
          </Button>
        ) : undefined
      }
    >
      {message}
    </Alert>
  );
}

export function EmptyState({
  title,
  description,
  action,
}: {
  title: string;
  description?: string;
  action?: ReactNode;
}) {
  return (
    <Box
      sx={{
        py: 7,
        px: 3,
        textAlign: "center",
        border: "1px dashed #cfc8ba",
        borderRadius: 1,
      }}
    >
      <Typography
        sx={{
          fontWeight: 700,
        }}
      >
        {title}
      </Typography>
      {description && (
        <Typography variant="body2" color="text.secondary" sx={{ mt: 0.75 }}>
          {description}
        </Typography>
      )}
      {action && <Box sx={{ mt: 2 }}>{action}</Box>}
    </Box>
  );
}
