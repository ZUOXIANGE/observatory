# Production hardening validation

This record covers the first ten production gaps agreed for the current scope.
It separates repository implementation, real-environment evidence recorded in
the isolated kind cluster, and checks that still require the target production
platform.

| Item | Implemented | Evidence recorded | Remaining production gate |
| --- | --- | --- | --- |
| 1. Tenant provision and query identity | Tenant database/table provisioning, retry state, dedicated query-account startup validation | Provisioning API tests; GreptimeDB table/index validation; API/unit test suite | Configure the production static `ro` account and verify it with the target GreptimeDB release |
| 2. Collector configuration lifecycle | Immutable versions, publish, rollback, active pull, collector reload | Integration flow tests; Collector validation; local active version | Rolling reload on the production Collector image |
| 3. Collector delivery reliability | Persistent sending queue, retry, tail sampling, quarantine | GreptimeDB outage drill; accepted log recovered and all three spans exported after restart | Queue-disk failure and node-loss drill |
| 4. Write-side tenant identity | Per-tenant agent forces `tenant_id`; gateway NetworkPolicy | kind agent accepted a forged Platform ID, stored the Demo ID, and wrote no Platform table row; an unlabelled tenant pod timed out against the gateway | Recheck on the target CNI and with the production policy ownership model |
| 5. Full-text search | Log body and severity indexes; `@@` search query | Real GreptimeDB `error` search returned rows | Production-scale latency and false-positive acceptance |
| 6. SQL security | AST guard, dynamic table catalog, mandatory time range, no wildcard schema bypass | Unit and integration security tests | Production penetration review |
| 7. Resource governance | Per-tenant query QPS/concurrency; ingestion rate, 24-hour rows, storage and series budgets; quarantine routing | Unit tests and API quota update flow; usage-probe parser tests | Production sampling duration and quota alarm tuning |
| 8. Self monitoring | Readiness, Prometheus metrics, Collector metrics, alert rules | Readiness and metrics endpoint tests | Prometheus scrape and alert delivery in the target cluster |
| 9. Kubernetes and disaster recovery | Helm charts, PDB, NetworkPolicy, backups, restore runbook, load script | kind install passed readiness, PVC, PDB and agent checks; RustFS data-bucket copy plus metadata snapshot restored `3` rows and `SUM=129`; the restore Pod became Ready in `10.999 s` | Cloud bucket snapshots, isolated-cluster restore, all three signals, and alert evaluation |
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

## Real Kubernetes install

The Helm charts were installed on 2026-11-29 in an isolated kind cluster named
`observatory-dr` running Kubernetes `v1.37.0`. The validation intentionally used
one control-plane replica and one Collector replica to fit the local cluster;
the chart defaults remain two replicas with a PodDisruptionBudget of one.

- Helm release `observatory` in `observability` deployed chart `0.1.0`.
- Control plane `1/1`, Collector `1/1` with both `config-sync` and `collector`
  ready, PostgreSQL ready, and GreptimeDB ready.
- `/health/ready` returned PostgreSQL and GreptimeDB as ready.
- Audit PVC `5Gi` and Collector queue PVC `50Gi` were both `Bound`.
- Both PodDisruptionBudgets were created. With one replica, allowed
  disruptions correctly evaluated to zero.
- Tenant agent release `tenant-a-agent` revision `5` was `1/1` and reported all
  components ready without configuration warnings.

The install exposed four defects that lint and template rendering did not catch:

1. The DNS resolver port had to be rendered as a string.
2. OTTL resource mutation used the explicit
   `resource.attributes["tenant_id"]` form.
3. A ConfigMap change did not restart the agent until the chart added a
   `checksum/config` pod annotation.
4. Collector `0.166.0` required `otlp_grpc` and `load_balancing` exporter names
   instead of the deprecated `otlp` and `loadbalancing` names.

These fixes are part of the chart changes recorded with this validation.

## Tenant identity and gateway policy

The tenant agent was configured for Demo tenant
`10000000-0000-0000-0000-000000000001`. A log sent through the agent declared
the Platform tenant `10000000-0000-0000-0000-000000000002` in its resource.

- Marker: `tenant-override-20261129T0632Z`.
- Demo query count changed from `0` to `1`.
- Stored `resource_attributes.tenant_id` was
  `10000000-0000-0000-0000-000000000001`, not the client value.
- The Platform tenant had no telemetry tables, so the forged value created no
  Platform row.

A one-shot pod in the labelled tenant namespace, but without the
`app.kubernetes.io/component=tenant-agent` pod label, tried to connect directly
to the Collector HTTP port. `curl` timed out with exit code `28`. This confirms
the NetworkPolicy path on kind; the same policy must be rechecked with the
production CNI.

## Object-store restore drill

GreptimeDB Operator `v1.3.0` managed GreptimeDB `v1.3.1` against RustFS
`rustfs/rustfs:1.0.7` in the same kind cluster. RustFS replaced the earlier
MinIO validation deployment; the MinIO Deployment, Service, PVC, and Jobs were
removed after the switch. This is a local object-store drill, not a production
cloud failure-domain exercise.

The first bucket-only restore started successfully but could not query
`dr_test`: GreptimeDB reported `Database not found`. Its log showed metadata in
`/data/greptimedb/metadata`, backed by the local file KV backend, outside the
data bucket. Copying data objects alone was therefore insufficient.

The completed drill combined both required recovery inputs:

1. Flush `dr_test.dr_probe` so the probe data reached object storage.
2. Archive the isolated metadata directory to
   `observatory-greptime-backups/greptime-metadata-rustfs.tar.gz`.
3. Mirror `observatory-greptime` to `observatory-greptime-restored`.
4. Start a second `GreptimeDBStandalone` against the restored bucket.
5. Stop the restore instance, remove its local data, WAL, cache, and empty
   metadata, inject the metadata archive, and restart it.
6. Query the restored table through the GreptimeDB HTTP SQL API.

Both the source and restored buckets contained `7` objects. The metadata
archive was `7,859` bytes. Copying the source bucket and uploading the metadata
archive took `5.673 s`. The restore Pod became Ready in `10.999 s`. The SQL
query succeeded `31.681 s` after restore injection; that elapsed value includes
the operator's manual polling interval and is not the Pod startup time. The
query `SELECT COUNT(*), SUM(metric_value) FROM dr_rustfs.dr_probe` returned
`3, 129`, matching the source probe exactly.

The controlled RPO for this probe was zero because no application writes were
allowed between flush, metadata snapshot, and bucket mirror. This number does
not establish the production RPO. The production gate still needs the real
PostgreSQL backup target, the target cluster's metadata mechanism, cloud bucket
versioning or snapshots, an isolated-cluster restore, three-signal queries, and
alert evaluation.

## Local verification run

Validated on 2026-11-29 against the local PostgreSQL and GreptimeDB stack:

- PostgreSQL migration `20261129064017_Phase2ProductCompleteness` applied.
- Backend build: 0 warnings, 0 errors.
- Backend tests: 68 unit and 42 integration tests passed.
- Frontend tests: 20 passed.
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
  `20261129064017_Phase2ProductCompleteness` migration. The temporary database
  was then removed.

### Browser evidence

The organization workspace shows per-tenant query, ingestion, storage, series
and provisioning status.

![Tenant quota overview](production-hardening-quota.png)

Platform administrators can update QPS, concurrency, ingestion, storage and
series limits without changing the underlying architecture.

![Tenant quota editor](production-hardening-quota-dialog.png)
