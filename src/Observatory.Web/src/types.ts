export type ApiEnvelope<T> = {
  code: string;
  msg: string;
  data: T | null;
};

export type SessionUser = {
  userId: string;
  userName: string;
  displayName?: string | null;
  email?: string | null;
  isPlatformAdmin: boolean;
  createdAt: string;
  tenantIds: string[];
};

export type AuthSession = {
  accessToken: string;
  refreshToken: string;
  accessTokenExpiresAt: string;
  refreshTokenExpiresAt: string;
};

export type Tenant = {
  id: string;
  name: string;
  slug: string;
  isActive: boolean;
  traceSamplePercent: number;
};

export type TelemetryRow = Record<string, unknown>;

export type TelemetryQueryResult = {
  templateId: string;
  columns: string[];
  rows: TelemetryRow[];
  truncated: boolean;
  notice?: string | null;
};

export type TraceSpan = {
  traceId: string;
  spanId: string;
  parentSpanId: string | null;
  spanName: string;
  serviceName: string;
  spanKind: string;
  timestamp: string;
  durationNano: number;
  timestampEnd: string;
  statusCode: string;
  statusMessage: string | null;
  spanAttributes: string | null;
  spanEvents: string | null;
  spanLinks: string | null;
  resourceAttributes: string | null;
  isOrphan: boolean;
};

export type TraceSummary = {
  spanCount: number;
  serviceCount: number;
  errorCount: number;
  startTime: string | null;
  durationMs: number;
};

export type TraceResponse = {
  traceId: string;
  spans: TraceSpan[];
  summary: TraceSummary;
  truncated: boolean;
  warnings: string[];
};

