import { createTheme } from "@mui/material/styles";

export const theme = createTheme({
  palette: {
    mode: "light",
    primary: {
      main: "#2f7565",
      dark: "#1d5549",
      contrastText: "#f8faf7",
    },
    secondary: {
      main: "#c05c43",
    },
    background: {
      default: "#f3f1eb",
      paper: "#fffdf8",
    },
    text: {
      primary: "#172420",
      secondary: "#63706b",
    },
    error: {
      main: "#ba4b3c",
    },
    warning: {
      main: "#b47b24",
    },
    success: {
      main: "#367b5d",
    },
    divider: "#ddd9ce",
  },
  shape: {
    borderRadius: 8,
  },
  typography: {
    fontFamily: '"Segoe UI Variable", "Noto Sans SC", "Microsoft YaHei UI", sans-serif',
    h1: {
      fontSize: "2.25rem",
      fontWeight: 650,
      letterSpacing: 0,
      lineHeight: 1.16,
    },
    h2: {
      fontSize: "1.55rem",
      fontWeight: 650,
      letterSpacing: 0,
      lineHeight: 1.25,
    },
    h3: {
      fontSize: "1.05rem",
      fontWeight: 650,
      letterSpacing: 0,
    },
    button: {
      textTransform: "none",
      fontWeight: 600,
      letterSpacing: 0,
    },
  },
  components: {
    MuiButton: {
      defaultProps: {
        disableElevation: true,
      },
      styleOverrides: {
        root: {
          minHeight: 36,
        },
      },
    },
    MuiPaper: {
      defaultProps: {
        elevation: 0,
      },
    },
    MuiTableCell: {
      styleOverrides: {
        root: {
          borderBottom: "1px solid #e5e0d6",
          paddingTop: 10,
          paddingBottom: 10,
        },
        head: {
          color: "#65716c",
          fontSize: "0.75rem",
          fontWeight: 700,
          letterSpacing: "0.04em",
          textTransform: "uppercase",
        },
      },
    },
    MuiChip: {
      styleOverrides: {
        root: {
          borderRadius: 4,
          fontWeight: 650,
        },
      },
    },
  },
});
