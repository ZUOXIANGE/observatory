# Project Structure

## Root

| Path | Purpose |
| --- | --- |
| `ObservePlatform.slnx` | .NET solution entry point |
| `global.json` | Pinned .NET SDK |
| `Directory.Build.props` | Shared MSBuild policy |
| `Directory.Packages.props` | Central NuGet package versions |
| `Dockerfile` | Multi-stage production image |
| `Dockerfile.local` | Local Compose image using prebuilt artifacts |
| `.env.example` | Safe local configuration template |

## Application

| Path | Purpose |
| --- | --- |
| `src/ObservePlatform.Api` | ASP.NET Core control plane and query gateway |
| `src/ObservePlatform.Api/Modules` | Feature endpoints and services |
| `src/ObservePlatform.Api/Infrastructure/Persistence` | EF Core context, entities, migrations |
| `src/ObservePlatform.Web` | React, TypeScript and MUI SPA |
| `src/ObservePlatform.Web/src/pages` | Feature pages |
| `src/ObservePlatform.Web/src/components` | Shared UI and chart components |
| `src/ObservePlatform.Web/src/*.test.ts` | Frontend unit tests |

## Supporting Projects

| Path | Purpose |
| --- | --- |
| `deploy/local` | Docker Compose, GreptimeDB bootstrap and Collector config |
| `scripts` | Local start, Collector rendering and telemetry seeding |
| `tools/ObservePlatform.ConfigTool` | Collector config generator |
| `tools/ObservePlatform.TelemetrySeeder` | OTLP demo telemetry sender |
| `tests/ObservePlatform.UnitTests` | Backend unit tests |
| `tests/ObservePlatform.IntegrationTests` | API integration tests |
| `docs` | Product, architecture, planning and runbooks |

## Generated And Local Files

The following are intentionally excluded from version control:

- `bin/`, `obj/`, `dist/`, `node_modules/`
- `.artifacts/`, `TestResults/`, coverage and Playwright output
- `.workbuddy/`, `.screenshots/`, `.tmp-*`
- local `.env` files and private key material
