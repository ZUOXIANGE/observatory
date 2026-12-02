/// <reference types="vite/client" />

interface ImportMetaEnv {
  readonly VITE_OTEL_ENABLED?: string;
  readonly VITE_OTEL_ENDPOINT?: string;
  readonly VITE_OTEL_TENANT_ID?: string;
  readonly VITE_DEPLOYMENT_ENVIRONMENT?: string;
}

interface ImportMeta {
  readonly env: ImportMetaEnv;
}
