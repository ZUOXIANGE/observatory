# Production hardening validation

This record covers the first ten production gaps agreed for the current scope.
It separates repository implementation from validation that requires a real
Kubernetes and object-storage environment.

| Item | Implemented | Local evidence | External evidence still required |
| --- | --- | --- | --- |
| 1. Tenant provision and query identity | Tenant database/table provisioning, retry state, dedicated query-account startup validation | Provisioning API tests; GreptimeDB table/index validation; API/unit test suite | Configure the production static `ro` account and verify it with the target GreptimeDB release |
| 2. Collector configuration lifecycle | Immutable versions, publish, rollback, active pull, collector reload | Integration flow tests; Collector validation; local active version | Rolling reload on the production Collector image |
| 3. Collector delivery reliability | Persistent sending queue, retry, tail sampling, quarantine | GreptimeDB outage drill; accepted log recovered and all three spans exported after restart | Queue-disk failure and node-loss drill |
| 4. Write-side tenant identity | Per-tenant agent forces `tenant_id`; gateway NetworkPolicy | Helm lint/render; local Agent review | Install agent in a real namespace and verify forged attributes are overwritten |
| 5. Full-text search | Log body and severity indexes; `@@` search query | Real GreptimeDB `error` search returned rows | Production-scale latency and false-positive acceptance |
| 6. SQL security | AST guard, dynamic table catalog, mandatory time range, no wildcard schema bypass | Unit and integration security tests | Production penetration review |
| 7. Resource governance | Per-tenant query QPS/concurrency; ingestion rate, 24-hour rows, storage and series budgets; quarantine routing | Unit tests and API quota update flow; usage-probe parser tests | Production sampling duration and quota alarm tuning |
| 8. Self monitoring | Readiness, Prometheus metrics, Collector metrics, alert rules | Readiness and metrics endpoint tests | Prometheus scrape and alert delivery in the target cluster |
| 9. Kubernetes and disaster recovery | Helm charts, PDB, NetworkPolicy, backups, restore runbook, load script | Helm lint/render; PostgreSQL custom backup/restore drill; Collector outage recovery | Real cluster install plus GreptimeDB object-store restore with measured RTO/RPO |
| 10. Durable audit | Disk spool before PostgreSQL, unique event IDs, replay | Audit spool tests; local audit count and zero remaining spool | Kill/restart drill in the production storage class |

## Quota semantics

Query QPS and concurrency are synchronous decisions in the control plane.
Ingestion rate, 24-hour rows, storage, and metric series are sampled from the
data plane. A sample over budget changes the tenant route to the persistent
quarantine pipeline at the next Collector configuration activation. The five
minute ingestion rate is an average, not a per-request token bucket.

## Disaster recovery gate

The production gate remains open until the target environment records:

1. A PostgreSQL restore from the deployed backup job.
2. A GreptimeDB metadata and object-store restore into an isolated cluster.
3. Tenant-scoped queries for one log, one trace, and one metric after restore.
4. Successful alert evaluation against restored data.
5. Measured RPO and RTO compared with the production targets.

`helm lint` and `helm template` validate packaging, not recoverability.

## Local verification run

Validated on 2026-11-29 against the local PostgreSQL and GreptimeDB stack:

- PostgreSQL migration `20261129050413_AddTenantQuotaGovernance` applied.
- Backend build: 0 warnings, 0 errors.
- Backend tests: 66 unit and 38 integration tests passed.
- Frontend tests: 19 passed.
- TypeScript and Vite production build passed.
- Readiness returned PostgreSQL and GreptimeDB ready.
- `demo-commerce` usage sample: 7,962,249 rows in 24 hours, 482,727,869
  storage bytes, 20,395 metric series, 70.15 rows per second; quota state
  `NORMAL`.
- Empty `platform` tenant usage sample: zero rows, bytes, series, and rate;
  quota state `NORMAL`.
- Prometheus `/metrics` exposed `observatory_tenant_quota_evaluation_total`.
- Collector outage drill: GreptimeDB was stopped, an OTLP payload was accepted
  while queries were unavailable, then GreptimeDB was restarted. The durable
  queue drained to zero, the test log count increased by one, and all three
  spans from the test trace appeared after the 30 second tail-sampling window.
- PostgreSQL restore drill: `pg_dump` produced a custom-format backup and
  `pg_restore` recreated an isolated database with two tenants and the latest
  `20261129050413_AddTenantQuotaGovernance` migration. The temporary database
  was then removed.

### Browser evidence

The organization workspace shows per-tenant query, ingestion, storage, series
and provisioning status.

![Tenant quota overview](production-hardening-quota.png)

Platform administrators can update QPS, concurrency, ingestion, storage and
series limits without changing the underlying architecture.

![Tenant quota editor](production-hardening-quota-dialog.png)
