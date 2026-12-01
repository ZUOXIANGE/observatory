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
  provisioningStatus: "provisioning" | "ready" | "failed";
  provisioningError: string | null;
  queryRequestsPerSecond: number;
  maxConcurrentQueries: number;
  ingestRowsPerSecondLimit: number;
  dailyIngestRowsLimit: number;
  storageBytesLimit: number;
  metricSeriesLimit: number;
  quotaEnforcementEnabled: boolean;
  quotaStatus: "normal" | "warning" | "exceeded" | "disabled" | "unknown";
  quotaMessage: string | null;
  usageUpdatedAt: string | null;
  observedIngestRowsPerSecond: number;
  observedDailyIngestRows: number;
  observedStorageBytes: number;
  observedMetricSeries: number;
};

export type TelemetryRow = Record<string, unknown>;

export type TelemetryQueryResult = {
  templateId: string;
  columns: string[];
  rows: TelemetryRow[];
  truncated: boolean;
  notice?: string | null;
  nextCursor?: string | null;
};

export type SavedSearch = {
  id: string;
  tenantId: string;
  name: string;
  signal: "logs" | "traces" | "metrics";
  definition: Record<string, unknown>;
  visibility: "private" | "shared";
  canEdit: boolean;
  createdByUserId: string;
  createdAt: string;
  updatedAt: string;
};

export type LogAttributeValue = {
  value: string;
  count: number;
};

export type LogAttributeOperator =
  | "eq"
  | "ne"
  | "contains"
  | "gt"
  | "gte"
  | "lt"
  | "lte";

export type LogAttributeFacet = {
  key: string;
  count: number;
  distinctValueCount: number;
  type: "string" | "number" | "boolean" | "json" | "mixed";
  values: LogAttributeValue[];
};

export type LogAttributeFilter = {
  key: string;
  operator: LogAttributeOperator;
  values: string[];
};

export type MetricCatalogItem = {
  table: string;
  name: string;
  group: string;
  type: "counter" | "histogram" | "gauge";
  unit: string;
  promqlHint: string;
};

export type MetricMetadata = {
  metric: MetricCatalogItem;
  columns: string[];
  tagKeys: string[];
  suggestedQueries: string[];
};

export type MetricTagValue = {
  value: string;
  count: number;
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

