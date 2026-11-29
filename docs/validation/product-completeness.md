# Product completeness 12-19 validation

Validation date: 2026-11-29

This record covers items 12 through 19 from the product-completeness review. It
uses the real OpenTelemetry Demo traffic already stored in the local
GreptimeDB instance, not the in-memory demo query driver.

## Environment

- Control plane and web app: `http://localhost:5080`.
- Tenant: `Demo Commerce`
  (`10000000-0000-0000-0000-000000000001`).
- Backend: `.NET 10`, PostgreSQL, GreptimeDB over the HTTP SQL API.
- Telemetry source: OpenTelemetry Demo, with logs, traces, metrics, and
  trace-derived metric tables routed through the Observatory Collector.
- Schema migration:
  `20261129064017_Phase2ProductCompleteness`.

## Completed items

| Item | Implemented behavior | Validation evidence |
| --- | --- | --- |
| 12. Remove demo defaults | Log, trace, metric, incident, alert, and dashboard exploratory screens no longer inject demo-only values as query defaults. The explicit demo driver remains available only when selected at startup. | Empty log/trace queries returned live tenant data; demo copy and demo signal labels are absent from the normal flow. |
| 13. Advanced logs | Searchable and dot-grouped attribute field browser with field type, hit count, distinct value count, frequent/recent fields, multi-value and cross-field operators (`eq/ne/contains/gt/gte/lt/lte`), JSON/text filtering, server-side sort, cursor paging, aggregate statistics, 12-bucket histogram, auto-refresh intervals up to 30 minutes, immediate clear-and-requery, saved queries for all signals, legacy saved-filter compatibility, and a single-log detail drawer with a 60-second context query. | Live query returned `159,211` rows, `21` errors, `3` warnings, `18` services, and `144` log attribute fields. Selecting `http.request.method = GET/POST` reduced the result to `11,019` rows, and selecting only `GET` returned `10,087`. Clearing all filters restored the latest `200` rows without another manual query. The detail drawer loaded a timestamp-ordered context block around the selected log. |
| 14. Root-span traces | Trace listing is grouped by the root span instead of showing every span as a separate result. Trace ID, span text, attributes, resource attributes, service, error, duration, and time filters are supported. The service graph no longer truncates at 16 nodes. | Live trace query returned `200` root-span rows with span/service/error counts. The page shows `19` available services and root spans such as `documentLoad`, `user_checkout_multi`, and `GET`. |
| 15. Metric exploration | Server-backed metric catalog, table metadata, tag keys, tag values, grouping, and PromQL/SQL suggestions. The SPA route is `/metrics-explorer`, leaving `/metrics` exclusively for Prometheus scraping. | Live catalog returned `488` metric tables; metadata exposed `12` tag keys and real tag values. |
| 16. Alert delivery | Rules are evaluated without the former 500-row cutoff. Evaluation produces durable PostgreSQL outbox deliveries with retry attempts, exponential backoff, dead-letter state, channel rate limiting, and grouping of repeated notifications. Alert instances are merged by labels and append to the existing timeline. | Backend unit and integration suites cover evaluation, delivery persistence, retry state, grouping signatures, and alert/incident transitions. No external production webhook or SMTP destination was contacted. |
| 17. Alert operations | Existing rules can be edited, a rule can be dry-run against its query, and `ignore`, `notify`, or `resolve` NoData policies are configurable. | The alert editor dry run returned query value `1` and reported that the current condition would fire. |
| 18. Incident collaboration | Priority, assignee, watchers, member lookup, merge, close reason, and postmortem fields are available in addition to the existing acknowledge, comment, resolve, reopen, and timeline flow. | A live incident detail showed the collaboration and postmortem controls and persisted the selected tenant member data. |
| 19. Dashboard experience | New dashboards can start blank or from nine built-in templates: tenant overview, service RED, logs analysis, trace performance, runtime/dependencies, QPS analysis, endpoint performance, database/messaging, and Collector self-monitoring. The editor supports time series, stat, horizontal bar, gauge, and table panels, service and interface variables, reusable panel presets, units, scalar formulas, and a bounded query queue that respects tenant concurrency limits. Dashboard saves still create immutable versions with history, diff, rollback, and Perses JSON import. | The runtime template rendered all nine real-data panels without tenant concurrency errors, and the error-rate panel computed `0.15%` from two real trace queries. The QPS template reported `10.34 QPS` overall; filtering service `frontend` and route `/api/cart` produced `0.49 QPS` for both service and interface panels with no query errors. |

## Automated regression

Run on 2026-11-29:

- Backend build: `0` warnings, `0` errors.
- Backend unit tests: `74/74` passed.
- Backend integration tests: `42/42` passed.
- Frontend tests: `36/36` passed across 11 test files.
- TypeScript project check and Vite production build: passed.
- EF Core model snapshot includes the version, notification, incident
  collaboration, and saved-query visibility changes.

The test commands use Microsoft Testing Platform syntax:

```powershell
dotnet build Observatory.slnx --no-restore
dotnet test tests\Observatory.UnitTests\Observatory.UnitTests.csproj `
  --no-build --no-restore --output Normal
dotnet test tests\Observatory.IntegrationTests\Observatory.IntegrationTests.csproj `
  --no-build --no-restore --output Normal
npm test -- --run
npm run build
```

The frontend commands run from `src/Observatory.Web`.

## Browser evidence

| Scenario | Screenshot |
| --- | --- |
| Log statistics, attribute tree, saved query, paging, and histogram | ![Advanced log search](product-completeness/logs-advanced.png) |
| Searchable attribute browser with field metadata, recent fields, and multi-value editing | ![Log attribute explorer](product-completeness/log-attribute-explorer.png) |
| Mobile attribute browser using a full-width responsive drawer without horizontal overflow | ![Mobile log attribute explorer](product-completeness/log-attribute-explorer-mobile.png) |
| Built-in dashboard template gallery | ![Dashboard template gallery](product-completeness/dashboard-template-gallery.png) |
| Mobile built-in dashboard template gallery without horizontal overflow | ![Mobile dashboard template gallery](product-completeness/dashboard-template-gallery-mobile.png) |
| Reusable panel presets and five panel visualization types | ![Dashboard panel presets](product-completeness/dashboard-panel-presets.png) |
| Service and interface QPS analysis with route filtering | ![QPS analysis dashboard](product-completeness/dashboard-qps-analysis.png) |
| Runtime template with gauges, stats, trends, and a horizontal bar chart | ![Runtime dashboard template](product-completeness/dashboard-runtime-template.png) |
| Single-log detail and 60-second context | ![Log context](product-completeness/logs-context.png) |
| Trace aggregation by root span | ![Root spans](product-completeness/trace-root-spans.png) |
| Metric catalog, metadata, and real tag values | ![Metric catalog](product-completeness/metrics-catalog.png) |
| Alert rule dry run | ![Alert dry run](product-completeness/alert-dry-run.png) |
| Incident collaboration, merge, and postmortem | ![Incident collaboration](product-completeness/incident-collaboration.png) |
| Dashboard version history and rollback | ![Dashboard versions](product-completeness/dashboard-versions.png) |

## Remaining boundary

This validation proves the product workflows against real OpenTelemetry Demo
telemetry and a local PostgreSQL/GreptimeDB stack. It does not replace a target
production capacity test, external notification-channel certification, or a
cloud object-store failure-domain exercise.

The Kubernetes isolation and restore drill was rerun with RustFS. Its object
counts, metadata size, Pod-ready interval, and query result are recorded in
[Production hardening validation](production-hardening.md).
