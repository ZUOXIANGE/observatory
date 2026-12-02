import { useMemo, type CSSProperties } from "react";
import { Box, type SxProps, type Theme } from "@mui/material";
import { prettyJsonText, resolveJson, tokenizeJson, type JsonTokenType } from "../jsonHighlight";

const monoFont = '"Cascadia Code", "SFMono-Regular", Consolas, monospace';

const lightColors: Record<JsonTokenType, CSSProperties> = {
  key: { color: "#2f7565", fontWeight: 600 },
  string: { color: "#a75d4d" },
  number: { color: "#b47b24" },
  boolean: { color: "#46748b" },
  null: { color: "#8b5f78", fontStyle: "italic" },
  punctuation: { color: "#8a8f89" },
  plain: {},
};

const darkColors: Record<JsonTokenType, CSSProperties> = {
  key: { color: "#8fd3bd", fontWeight: 600 },
  string: { color: "#e0a88f" },
  number: { color: "#e8c37a" },
  boolean: { color: "#9ec7dd" },
  null: { color: "#c2a8c0", fontStyle: "italic" },
  punctuation: { color: "#7f948c" },
  plain: { color: "#dfe9e4" },
};

export function JsonBlock({
  value,
  text,
  dark = false,
  dense = false,
  maxHeight = 360,
  sx,
}: {
  value?: unknown;
  text?: string;
  dark?: boolean;
  dense?: boolean;
  maxHeight?: number | string;
  sx?: SxProps<Theme>;
}) {
  const resolved = useMemo(() => resolveJson(value, text, true), [text, value]);
  const tokens = useMemo(
    () => (resolved.json ? tokenizeJson(resolved.text) : []),
    [resolved.json, resolved.text],
  );
  const colors = dark ? darkColors : lightColors;

  return (
    <Box
      component="pre"
      sx={{
        m: 0,
        p: dense ? 1.25 : 1.5,
        maxHeight,
        overflow: "auto",
        bgcolor: dark ? "#162622" : "action.hover",
        color: dark ? "#dfe9e4" : "text.primary",
        border: dark ? 0 : "1px solid",
        borderColor: "divider",
        borderRadius: 1,
        fontFamily: monoFont,
        fontSize: dense ? 12 : 12.5,
        lineHeight: 1.65,
        whiteSpace: "pre",
        ...sx,
      }}
    >
      {resolved.json
        ? tokens.map((token, index) => (
            <span key={index} style={colors[token.type]}>
              {token.text}
            </span>
          ))
        : resolved.text}
    </Box>
  );
}

export function JsonInline({
  value,
  text,
  dark = false,
  sx,
}: {
  value?: unknown;
  text?: string;
  dark?: boolean;
  sx?: SxProps<Theme>;
}) {
  const resolved = useMemo(() => resolveJson(value, text, false), [text, value]);
  const tokens = useMemo(
    () => (resolved.json ? tokenizeJson(resolved.text) : []),
    [resolved.json, resolved.text],
  );
  const colors = dark ? darkColors : lightColors;
  const title = useMemo(() => {
    const pretty = prettyJsonText(value, text);
    return pretty && pretty.length <= 4000 ? pretty : undefined;
  }, [text, value]);

  if (!resolved.json) {
    return <>{resolved.text}</>;
  }

  return (
    <Box component="span" title={title} sx={{ fontFamily: monoFont, ...sx }}>
      {tokens.map((token, index) => (
        <span key={index} style={colors[token.type]}>
          {token.text}
        </span>
      ))}
    </Box>
  );
}

export function JsonTokens({ text, dark = false }: { text: string; dark?: boolean }) {
  const tokens = useMemo(() => tokenizeJson(text), [text]);
  const colors = dark ? darkColors : lightColors;
  return (
    <>
      {tokens.map((token, index) => (
        <span key={index} style={colors[token.type]}>
          {token.text}
        </span>
      ))}
    </>
  );
}
