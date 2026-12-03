# OpenTelemetry Demo validation

Validation date: 2026-11-29

## Environment

| Component | Revision / image |
| --- | --- |
| Observatory | `1dea29dc7ae3fe2a42ac70ef051f9dc8546d4c6d` plus the fixes in this change |
| OpenTelemetry Demo | `10b10b78725e2a7634b425573b1ffc06ae0d3bd2` |
| Demo profile | `compose.yaml` + `compose.full.yaml` |
| Tenant | `Demo Commerce` / `2` |
| GreptimeDB database | `t_demo_commerce` |

The Demo applications send telemetry to the official Demo Collector. The
Collector adds the Observatory tenant resource attribute and exports OTLP/HTTP
to the Observatory Collector, which routes it into GreptimeDB.

```text
OpenTelemetry Demo
  -> Demo Collector
  -> Observatory Collector
  -> GreptimeDB / t_demo_commerce
```

## Reproduce

Keep the Observatory local stack running, then execute:

```powershell
.\deploy\testing\opentelemetry-demo\run-demo.ps1
.\deploy\testing\opentelemetry-demo\verify-demo.ps1 -WaitMinutes 15
```

The full Demo starts 23 services, including Kafka, accounting, and fraud
detection. The Demo Collector has no host port bindings, so it cannot conflict
with Observatory's `4317/4318` receivers.

## Final evidence

Measured at `2026-11-28T15:44:42Z`:

- `30,310` log records in `opentelemetry_logs`.
- `65,788` spans in `opentelemetry_traces`.
- `1,375` trace-derived metric rows in
  `traces_span_metrics_calls_total`.
- 19 log-emitting services and 19 trace-emitting services observed in the last
  hour.
- The “Demo load generator errors” alert evaluated to `6 > 0`, created a firing
  alert instance, and automatically created an open incident.
- Full backend suite: `110/110` passing (`68` unit and `42` integration tests).
- Frontend suite: `20/20` passing.
- TypeScript and Vite production build: successful.

The structured evidence is in [data-summary.json](data-summary.json).

## Fixes found during validation

1. Added a reproducible full-Demo Compose overlay and Collector configuration
   under `deploy/testing/opentelemetry-demo`.
2. Injected `tenant_id` into every Demo log, metric, and trace resource.
3. Replaced the nonexistent `opentelemetry_metrics` SQL preset with the actual
   GreptimeDB flattened metric table.
4. Allowed tenant-scoped read-only SQL to query the tenant database's flattened
   metric tables, including `traces_*`, `demo_*`, and runtime metrics, while
   continuing to reject schema-qualified and `greptime_*` internal tables.
5. Applied the same metric-table policy to API tokens and custom alert SQL.
6. Corrected the service graph's upstream/downstream span direction.
7. Changed the log search defaults to a healthy, populated Demo service so the
   first view is useful with the official workload.
8. Aggregated the log histogram in GreptimeDB over the complete query window,
   normalized nanosecond timestamp strings, and exposed each bar's count
   through an accessible label. The row table can remain capped without
   distorting the histogram totals.
9. Stopped log and trace filters from querying on every keystroke; both now
   load initially and execute again only on an explicit query or refresh.
10. Selected the populated `traces_span_metrics_calls_total` metric table by
    default instead of alphabetically earlier empty runtime tables.
11. Included implicit platform administrators in tenant access listings while
    disabling role and removal controls that do not represent their global
    permission.
12. Remounted tenant-scoped pages when switching tenants so stale data from the
    previous tenant cannot remain visible.
13. Treated missing telemetry tables as an empty state for a newly created
    tenant while preserving table-missing errors for explicit SQL.
14. Removed the misleading “Demo 数据” badge from Logs. It was inferred from
    any query notice, so ordinary truncation notices could incorrectly mark
    production telemetry as demo data. The explicit demo query driver still
    reports its own notice when that driver is actually selected.
15. Reworked log filtering with tenant-scoped service suggestions, exact Trace
    ID search, all common severities and time ranges, removable active-filter
    chips, clear-all, saved Trace ID filters, and an explicit indicator when
    edited conditions have not yet been queried. The mobile layout keeps the
    query action visible without horizontal overflow.
16. Added the same service suggestions, pending-filter feedback, and reset
    behavior to trace search. Fixed the service input so clearing the filter
    also clears the visible autocomplete text.
17. Added active incident filter chips and reset controls, and prevented stale
    concurrent incident-list responses from overwriting a newer filter result.
18. Added a single-log detail drawer. Clicking a log row or its detail action
    shows the complete message, tenant, service, severity, timestamp, Trace and
    Span IDs, parsed log attributes, collapsible raw fields, JSON copy, and a
    direct link to the associated trace. It also offers one-click filtering to
    all logs sharing the selected Trace ID.
19. Added a self-service profile page from the account card in the sidebar.
    Users can view their role, status, creation time and tenant memberships,
    update display name and email, and change their password. Password changes
    retain the current session and revoke other refresh sessions.

## Screenshots

| Scenario | Screenshot |
| --- | --- |
| Overview with real Demo traffic | [01-overview.png](images/01-overview.png) |
| Logs with real service/severity data | [02-logs-demo.png](images/02-logs-demo.png) |
| Full-text log search | [03-logs-fulltext.png](images/03-logs-fulltext.png) |
| Multi-query metrics and formula | [04-metrics-multiquery-formula.png](images/04-metrics-multiquery-formula.png) |
| Trace list | [05-traces-list.png](images/05-traces-list.png) |
| Trace waterfall | [06-trace-waterfall.png](images/06-trace-waterfall.png) |
| Trace flame graph | [07-trace-flame.png](images/07-trace-flame.png) |
| Trace Gantt view | [08-trace-gantt.png](images/08-trace-gantt.png) |
| Service graph | [09-service-graph.png](images/09-service-graph.png) |
| Stream schema, statistics, and retention | [10-streams-schema-retention.png](images/10-streams-schema-retention.png) |
| SQL query and execution history | [11-sql-query-history.png](images/11-sql-query-history.png) |
| Alert rule evaluation | [12-alert-rules.png](images/12-alert-rules.png) |
| Alert history | [13-alert-history.png](images/13-alert-history.png) |
| Incidents created by alerts | [14-incidents-from-alerts.png](images/14-incidents-from-alerts.png) |
| Incident timeline and response state | [15-incident-detail.png](images/15-incident-detail.png) |
| Multi-query formula dashboard | [16-dashboard-multiquery-formula.png](images/16-dashboard-multiquery-formula.png) |
| Access control and audit trail | [17-access-audit.png](images/17-access-audit.png) |
| Mobile-width overview | [18-mobile-overview.png](images/18-mobile-overview.png) |
| Official Demo storefront | [19-opentelemetry-demo-storefront.png](images/19-opentelemetry-demo-storefront.png) |
| Server-aggregated log histogram | [20-logs-histogram-fixed.png](images/20-logs-histogram-fixed.png) |
| Metrics opens on a populated trace metric table | [21-metrics-default.png](images/21-metrics-default.png) |
| Platform administrator in access control | [22-access-platform-admin.png](images/22-access-platform-admin.png) |
| Mobile-width logs and histogram | [23-mobile-logs.png](images/23-mobile-logs.png) |
| Rich log filters and pending-query feedback | [24-logs-rich-filters.png](images/24-logs-rich-filters.png) |
| Filtered service/severity logs with histogram | [25-logs-filtered-results.png](images/25-logs-filtered-results.png) |
| Mobile log filters without horizontal overflow | [26-mobile-logs-filters.png](images/26-mobile-logs-filters.png) |
| Trace service autocomplete | [27-traces-service-suggestions.png](images/27-traces-service-suggestions.png) |
| Incident active filters and reset action | [28-incidents-filter-reset.png](images/28-incidents-filter-reset.png) |
| Single-log detail drawer | [29-log-detail-drawer.png](images/29-log-detail-drawer.png) |
| Mobile single-log detail | [30-mobile-log-detail.png](images/30-mobile-log-detail.png) |
| Personal profile and account settings | [31-profile.png](images/31-profile.png) |
| Mobile personal profile | [32-profile-mobile.png](images/32-profile-mobile.png) |
| Collector config with numeric tenant routing | [33-collector-config-tenant-ids.png](images/33-collector-config-tenant-ids.png) |

Screenshots 01, 10, and 33 were refreshed on 2026-12-03 after the numeric
tenant-ID rollout (Platform `1`, Demo Commerce `2`).

## Notes

- The Demo produces some expected startup errors from short-lived dependency
  races and PostgreSQL monitoring permission limits. These are useful real
  telemetry and are retained for search, alert, and incident testing.
- No external notification channel was configured during validation, so alert
  evaluation did not send any data outside the local environment.
- RUM and LLM observability remain outside the agreed product scope.
