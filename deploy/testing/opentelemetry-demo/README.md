# OpenTelemetry Demo verification

This environment connects the official
[`open-telemetry/opentelemetry-demo`](https://github.com/open-telemetry/opentelemetry-demo)
to Observatory without changing Observatory's production data path:

```text
Demo applications
  -> Demo OpenTelemetry Collector
  -> Observatory OpenTelemetry Collector
  -> GreptimeDB database t_demo_commerce
```

The overlay injects the seeded `Demo Commerce` tenant ID into all logs,
metrics, and traces, removes the Demo Collector's host port bindings to avoid
the Observatory Collector on `4317/4318`, and exports OTLP/HTTP to the host.

## Start

Keep the Observatory local stack running, then execute:

```powershell
.\deploy\testing\opentelemetry-demo\run-demo.ps1
```

The official Demo repository is cloned into the Git-ignored
`.artifacts/opentelemetry-demo` directory. The demo uses the upstream
`compose.yaml` plus `compose.full.yaml`, including Kafka and the full service
set.

## Verify telemetry

```powershell
.\deploy\testing\opentelemetry-demo\verify-demo.ps1 -WaitMinutes 15
```

Open:

- Demo storefront: `http://localhost:8080`
- Observatory: `http://localhost:5080`

Use the seeded administrator `admin / ChangeMe!12345`, then select
`Demo Commerce`.

## Stop

```powershell
& 'C:\Users\zuoxi\AppData\Local\Programs\DockerDesktop\resources\bin\docker.exe' `
  compose --project-name observatory-otel-demo `
  --env-file .artifacts/opentelemetry-demo/.env `
  -f .artifacts/opentelemetry-demo/compose.yaml `
  -f .artifacts/opentelemetry-demo/compose.full.yaml `
  -f deploy/testing/opentelemetry-demo/compose.observatory.yaml `
  down --remove-orphans
```
