import { registerInstrumentations } from "@opentelemetry/instrumentation";
import { DocumentLoadInstrumentation } from "@opentelemetry/instrumentation-document-load";
import { FetchInstrumentation } from "@opentelemetry/instrumentation-fetch";
import { OTLPTraceExporter } from "@opentelemetry/exporter-trace-otlp-http";
import { resourceFromAttributes } from "@opentelemetry/resources";
import { BatchSpanProcessor, WebTracerProvider } from "@opentelemetry/sdk-trace-web";
import {
  ATTR_DEPLOYMENT_ENVIRONMENT_NAME,
  ATTR_SERVICE_NAME,
  ATTR_SERVICE_NAMESPACE,
  ATTR_SERVICE_VERSION,
} from "@opentelemetry/semantic-conventions";

let initialized = false;

export function initTelemetry(): void {
  if (initialized) {
    return;
  }

  const enabled = import.meta.env.VITE_OTEL_ENABLED === "true";
  const endpoint = import.meta.env.VITE_OTEL_ENDPOINT;
  if (!enabled || !endpoint) {
    return;
  }

  initialized = true;
  try {
    const provider = new WebTracerProvider({
      resource: resourceFromAttributes({
        [ATTR_SERVICE_NAME]: "observatory-web",
        [ATTR_SERVICE_NAMESPACE]: "observatory",
        [ATTR_SERVICE_VERSION]: "0.1.0",
        [ATTR_DEPLOYMENT_ENVIRONMENT_NAME]:
          import.meta.env.VITE_DEPLOYMENT_ENVIRONMENT ?? "development",
        tenant_id: import.meta.env.VITE_OTEL_TENANT_ID ?? "10000000-0000-0000-0000-000000000002",
        "observatory.telemetry_scope": "platform",
      }),
      spanProcessors: [new BatchSpanProcessor(new OTLPTraceExporter({ url: endpoint }))],
    });
    provider.register();
    registerInstrumentations({
      instrumentations: [
        new DocumentLoadInstrumentation(),
        new FetchInstrumentation({
          propagateTraceHeaderCorsUrls: [
            window.location.origin,
            /^https?:\/\/localhost:/,
            /^https?:\/\/127\.0\.0\.1:/,
          ],
        }),
      ],
    });
  } catch (error) {
    console.warn("OpenTelemetry browser tracing initialization failed.", error);
  }
}
