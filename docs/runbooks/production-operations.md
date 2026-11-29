# Production operations

## Readiness and monitoring

- Control plane liveness: `/health/live`
- Control plane readiness: `/health/ready`
- Control plane Prometheus metrics: `/metrics`
- Collector liveness: port `13133`
- Collector Prometheus metrics: port `8888`

Scrape the control plane metrics with job `observatory-control-plane`, scrape
the Collector with job `observatory-collector`, and run a black-box probe
against `/health/ready`. The alert rules shipped in the Helm chart cover
control-plane loss, readiness failure, query failure rate, concurrency
rejections, audit flush failures, Collector loss, delivery queue pressure, and
export failures.

## Tenant onboarding

1. Create the tenant through Access Control.
2. Wait for provisioning status `READY`.
3. Run ingest check and require every step to pass.
4. Confirm the dedicated read-only query account is different from the
   administrative account used for provisioning.
5. Deploy the tenant-agent chart in the tenant namespace.
6. Send a test log and error trace through the agent.
7. Confirm the records are visible only in that tenant.

If provisioning fails, the error remains on the organization row. Use
`POST /api/v1/tenants/{tenantId}/provision` after correcting the data-plane
failure.

GreptimeDB's static user provider is capability based (`rw` / `ro` / `wo`) and
does not provide database-level authorization. The control plane still fixes
the database per tenant, and production rejects startup if the query account
and administrative account are the same. A dedicated `ro` account is therefore
credential and capability separation, not a replacement for the query proxy's
tenant boundary.

## Tenant quotas

Each tenant has independent limits for:

- query requests per second and concurrent queries;
- average ingestion rows per second over the last five minutes;
- rows ingested in the last 24 hours;
- physical storage bytes;
- metric series count.

The control plane samples GreptimeDB every 60 minutes and can refresh one
tenant through `POST /api/v1/tenants/{tenantId}/usage/refresh`. Platform
administrators update limits through `PATCH /api/v1/tenants/{tenantId}/quota`.
Warnings start at 80 percent. When an enforced limit is exceeded, the next
Collector configuration routes that tenant's logs, metrics, and traces to the
persistent quarantine pipeline instead of the tenant database. The Collector
pull interval is the maximum delay before the new route is active.

Query QPS and concurrency are enforced synchronously by the control plane.
Ingestion rate, 24-hour rows, storage, and series are service-level quotas
sampled from the data plane; they are not per-request hard limits. A failed
sample marks the quota state as `UNKNOWN` and does not silently re-enable an
already isolated tenant.

## Collector configuration

Configuration publication is transactional from the control plane's point of
view:

1. Render the active tenant list.
2. Save a new immutable `collector_configs` row.
3. Mark the previous row `superseded`.
4. Atomically rewrite the active configuration file.

Rollback creates a new active version with the selected historical content; it
never rewrites history. Collector pods pull the active version and restart
after a checksum change.

## PostgreSQL backup

The Kubernetes chart runs `pg_dump --format=custom` daily and retains 14 days.
Store backup PVC snapshots in a separate failure domain.

Restore validation:

```bash
createdb -h RESTORE_HOST -U RESTORE_USER observatory_restore
pg_restore -h RESTORE_HOST -U RESTORE_USER -d observatory_restore backup.dump
```

Start an isolated control plane against the restored database. Verify users,
tenant bindings, dashboards, alert rules, collector versions, and audit event
IDs before switching traffic.

## Telemetry backup

GreptimeDB data is stored in object storage. Enable bucket versioning or
provider snapshots. The disposable Kubernetes drill uses RustFS as the
S3-compatible backend; production may use any S3-compatible service that
provides equivalent durability and snapshot semantics. Data objects are not
sufficient by themselves:

- A clustered deployment must snapshot the configured metadata service
  (`metasrv` or external etcd) according to the pinned Operator and GreptimeDB
  release.
- A standalone deployment with the file KV backend keeps catalog and table
  metadata under its persistent data directory, outside the data bucket. Back
  up that metadata as a separate object and keep it paired with the data-bucket
  snapshot.

Freeze application writes or use a storage snapshot that makes the data,
metadata, and WAL boundary consistent. Flush active tables before taking the
copy. A data-bucket copy without the matching metadata snapshot can start a new
GreptimeDB instance but will not expose the original databases.

For the verified RustFS topology, the recovery set is the data bucket
`observatory-greptime`, the copied bucket
`observatory-greptime-restored`, and the metadata archive in
`observatory-greptime-backups`. Copy the bucket through the S3 API rather than
reading RustFS's local volume, so the procedure remains portable across
object-store implementations. The archive and data copy must be taken at the
same write-freeze boundary.

Restore drill:

1. Restore the data objects into a separate bucket.
2. Restore the matching metadata snapshot into a fresh persistent volume.
3. Start a non-production GreptimeDB cluster against that bucket and metadata.
4. Query `SHOW DATABASES` before querying tenant tables.
5. Query one recent log, one error trace, and one metric series per signal.
6. Compare row counts in a bounded time window.
7. Record achieved RPO, RTO, and any metadata or data mismatch.

The production target is RTO within 2 hours. A drill is not complete until a
tenant can query all three signal types and alert evaluation succeeds against
the restored data.

The repository includes a repeatable local drill in
`deploy/testing/kubernetes`. The RustFS kind result copied `7` objects per data
bucket with a `7,859` byte metadata archive, brought the restored Pod to Ready
in `10.999 s`, and passed the probe query after `31.681 s`; the latter interval
includes manual polling. This validates the procedure and its metadata
dependency, but it does not replace a target-environment restore. Record the
measured RPO, RTO, restored tenant IDs, and query evidence. Do not treat a
successful `helm lint`, `helm template`, or bucket-only startup as a
disaster-recovery drill.

## Failure drills

- Stop PostgreSQL and confirm readiness fails without restarting control-plane
  pods into a crash loop.
- Stop GreptimeDB and confirm query rate limiting and error metrics rise while
  Collector persistent queues retain accepted data.
- Restart Collector and confirm queued telemetry drains without a schema or
  tenant-routing change.
- Terminate one control-plane pod and confirm audit spool replay plus service
  continuity through the remaining replica.
- Terminate one tenant agent and confirm application retry behavior.

## Capacity validation

Create a tenant-scoped read-only API token, then run:

```bash
k6 run deploy/testing/load/query-load.js
```

Set `OBSERVATORY_URL`, `OBSERVATORY_TOKEN`, `VUS`, and `DURATION`. The default
threshold requires HTTP failure below 1 percent and P95 below 3 seconds.
