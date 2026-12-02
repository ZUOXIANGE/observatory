# Project Structure

## Root

| Path | Purpose |
| --- | --- |
| `Observatory.slnx` | .NET solution entry point |
| `global.json` | Pinned .NET SDK |
| `Directory.Build.props` | Shared MSBuild policy |
| `Directory.Packages.props` | Central NuGet package versions |
| `Dockerfile` | Multi-stage production image |
| `Dockerfile.local` | Local Compose image using prebuilt artifacts |
| `.env.example` | Safe local configuration template |

## Application

| Path | Purpose |
| --- | --- |
| `src/Observatory.Api` | ASP.NET Core control plane and query gateway |
| `src/Observatory.Api/Modules` | Feature endpoints and services |
| `src/Observatory.Api/Infrastructure/Persistence` | EF Core context, entities, migrations |
| `src/Observatory.Web` | React 19 + TypeScript + MUI 9 SPA（Vite 8 + oxlint） |
| `src/Observatory.Web/src/pages` | Feature pages |
| `src/Observatory.Web/src/components` | Shared UI and chart components |
| `src/Observatory.Web/src/*.test.ts` | Frontend unit tests |

## Supporting Projects

| Path | Purpose |
| --- | --- |
| `deploy/local` | Docker Compose, GreptimeDB bootstrap and Collector config |
| `deploy/testing/opentelemetry-demo` | Reproducible OpenTelemetry Demo validation |
| `scripts` | Local start, Collector rendering and telemetry seeding |
| `tools/Observatory.ConfigTool` | Collector config generator |
| `tools/Observatory.TelemetrySeeder` | OTLP demo telemetry sender |
| `tests/Observatory.UnitTests` | Backend unit tests |
| `tests/Observatory.IntegrationTests` | API integration tests |
| `docs` | Product, architecture, runbooks and validation |

## Generated And Local Files

The following are intentionally excluded from version control:

- `bin/`, `obj/`, `dist/`, `node_modules/`
- `.artifacts/`, `TestResults/`, coverage and Playwright output
- `.workbuddy/`, `.screenshots/`, `.tmp-*`
- local `.env` files and private key material
