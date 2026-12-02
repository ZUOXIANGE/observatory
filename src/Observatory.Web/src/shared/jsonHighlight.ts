export type JsonTokenType =
  "key" | "string" | "number" | "boolean" | "null" | "punctuation" | "plain";

export type JsonToken = {
  text: string;
  type: JsonTokenType;
};

const tokenPattern =
  /("(?:\\.|[^"\\])*")(\s*:)?|(-?\d+(?:\.\d+)?(?:[eE][+-]?\d+)?)|\b(true|false)\b|\b(null)\b|([{}[\],:])/g;

export function tokenizeJson(text: string): JsonToken[] {
  const tokens: JsonToken[] = [];
  let cursor = 0;
  tokenPattern.lastIndex = 0;
  let match: RegExpExecArray | null;
  while ((match = tokenPattern.exec(text)) !== null) {
    if (match.index > cursor) {
      tokens.push({ text: text.slice(cursor, match.index), type: "plain" });
    }
    if (match[1] !== undefined) {
      if (match[2]) {
        tokens.push({ text: match[1], type: "key" });
        tokens.push({ text: match[2], type: "punctuation" });
      } else {
        tokens.push({ text: match[1], type: "string" });
      }
    } else if (match[3] !== undefined) {
      tokens.push({ text: match[3], type: "number" });
    } else if (match[4] !== undefined) {
      tokens.push({ text: match[4], type: "boolean" });
    } else if (match[5] !== undefined) {
      tokens.push({ text: match[5], type: "null" });
    } else if (match[6] !== undefined) {
      tokens.push({ text: match[6], type: "punctuation" });
    }
    cursor = tokenPattern.lastIndex;
  }
  if (cursor < text.length) {
    tokens.push({ text: text.slice(cursor), type: "plain" });
  }
  return tokens;
}

function parseJsonValue(value: unknown): { ok: true; value: unknown } | { ok: false } {
  if (typeof value === "string") {
    const trimmed = value.trim();
    if (!trimmed || !(trimmed.startsWith("{") || trimmed.startsWith("["))) {
      return { ok: false };
    }
    try {
      return { ok: true, value: JSON.parse(trimmed) };
    } catch {
      return { ok: false };
    }
  }
  if (value !== null && typeof value === "object") {
    return { ok: true, value };
  }
  return { ok: false };
}

export function isJsonLike(value: unknown) {
  return parseJsonValue(value).ok;
}

export function resolveJson(
  value: unknown,
  text: string | undefined,
  pretty: boolean,
): { text: string; json: boolean } {
  const parsed = text !== undefined ? parseJsonValue(text) : parseJsonValue(value);
  if (parsed.ok) {
    try {
      return { text: JSON.stringify(parsed.value, null, pretty ? 2 : 0), json: true };
    } catch {
      // Fall through to plain rendering for values that cannot be serialized.
    }
  }
  if (text !== undefined) {
    return { text, json: false };
  }
  if (value === null || value === undefined || value === "") {
    return { text: "—", json: false };
  }
  return { text: String(value), json: false };
}

export function prettyJsonText(value: unknown, text?: string) {
  const resolved = resolveJson(value, text, true);
  return resolved.json ? resolved.text : null;
}
