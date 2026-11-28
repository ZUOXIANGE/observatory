import type { ApiEnvelope } from "../types";

export class ApiBusinessError extends Error {
  readonly code: string;

  constructor(code: string, message: string) {
    super(message);
    this.name = "ApiBusinessError";
    this.code = code;
  }
}

export async function envelopeRequest<T>(
  path: string,
  init: RequestInit = {},
  accessToken?: string | null
): Promise<ApiEnvelope<T>> {
  const headers = new Headers(init.headers);
  if (init.body && !headers.has("Content-Type")) {
    headers.set("Content-Type", "application/json");
  }
  if (accessToken) {
    headers.set("Authorization", `Bearer ${accessToken}`);
  }

  const response = await fetch(path, { ...init, headers });
  const text = await response.text();
  if (!text) {
    throw new ApiBusinessError(
      `HTTP_${response.status}`,
      `服务返回空响应（HTTP ${response.status}）。`
    );
  }

  let body: ApiEnvelope<T>;
  try {
    body = JSON.parse(text) as ApiEnvelope<T>;
  } catch {
    throw new ApiBusinessError(
      `HTTP_${response.status}`,
      "服务响应格式不正确。"
    );
  }

  if (!body || typeof body.code !== "string") {
    throw new ApiBusinessError("INVALID_ENVELOPE", "服务响应缺少业务码。");
  }

  return body;
}

export function requireData<T>(body: ApiEnvelope<T>): T {
  if (body.code !== "OK" || body.data === null) {
    throw new ApiBusinessError(body.code, body.msg);
  }
  return body.data;
}

export function toQueryString(values: Record<string, string | number | undefined | null>) {
  const params = new URLSearchParams();
  for (const [key, value] of Object.entries(values)) {
    if (value !== undefined && value !== null && value !== "") {
      params.set(key, String(value));
    }
  }
  const query = params.toString();
  return query ? `?${query}` : "";
}

