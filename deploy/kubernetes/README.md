# Observatory Kubernetes deployment

The Helm charts deploy the control plane, Collector gateway, self-monitoring,
backup job, and per-tenant OTLP agents. GreptimeDB remains a single
Operator-managed cluster. Do not replace it with hand-written StatefulSets.

## Prerequisites

- Kubernetes 1.30 or newer.
- A highly available PostgreSQL service.
- GreptimeDB Operator and a `GreptimeDBCluster` with frontend, datanode, and
  metasrv replicas. Pin the GreptimeDB image to `v1.3.1` or the exact version
  validated by the deployment.
- Object storage with bucket versioning or provider snapshots enabled.
- Optional: Prometheus and a black-box exporter only if you want an additional
  liveness path independent of GreptimeDB. The built-in self-monitoring path
  does not require either component.
- An ingress controller if the SPA is exposed outside the cluster.

## Required secrets

Create the following secrets in the Observatory namespace:

```text
observatory-platform-db          connectionString
observatory-auth                signingKey
observatory-telemetry           endpoint, adminEndpoint, username,
                                password, adminUsername, adminPassword
observatory-ingestion           pullToken
observatory-backup-postgres     PGHOST, PGPORT, PGDATABASE, PGUSER, PGPASSWORD
```

For the first installation, create `observatory-seed` with an `adminPassword`
and set `controlPlane.seed.enabled=true`. The seed creates the initial platform
administrator. Turn seeding off after bootstrap and rotate the password.

The query account should be read-only. `adminUsername` and `adminPassword` are
used only for database/table provisioning, usage sampling, and TTL management.
The Helm chart starts with `Telemetry__RequireDedicatedQueryAccount=true`, so
the two usernames must be different. GreptimeDB does not provide database-level
authorization; the control plane fixes the database on every query and remains
the tenant boundary.

## Install the platform

```bash
helm upgrade --install observatory deploy/kubernetes/observatory \
  --namespace observability \
  --create-namespace \
  --set ingress.enabled=true \
  --set ingress.host=observatory.example.internal
```

The Collector checks PostgreSQL and GreptimeDB through the control plane
readiness endpoint. Collector configuration is pulled from the active version
stored in PostgreSQL and atomically replaces the on-disk configuration. The
Collector wrapper restarts the process on checksum changes.

The control plane exports OTLP traces, logs, and metrics to the Collector with
`tenant_id=10000000-0000-0000-0000-000000000002`. The Collector also scrapes
its own `/metrics` through the internal `prometheus/self` receiver. Both paths
write to `t_platform`; no external Prometheus is required. Set
`monitoring.enabled=true` only when adding the optional external liveness path.

## Tenant agent identity

The gateway accepts OTLP only from pods in namespaces labelled
`observatory.io/ingestion-client=true` and carrying
`app.kubernetes.io/component=tenant-agent`.

Create one namespace per tenant and install the agent:

```bash
kubectl create namespace tenant-a
kubectl label namespace tenant-a observatory.io/ingestion-client=true

helm upgrade --install tenant-a-agent \
  deploy/kubernetes/observatory-tenant-agent \
  --namespace tenant-a \
  --set tenantId=00000000-0000-0000-0000-000000000000 \
  --set collectorNamespace=observability \
  --set collectorService=observatory-observatory-collector
```

Applications in `tenant-a` send OTLP to
`observatory-tenant-agent.tenant-a.svc:4317` or port `4318`. The agent forces
the configured tenant ID into the resource and ignores any client-supplied
value. The chart uses the Collector `0.166.0` exporter names `otlp_grpc` and
`load_balancing`; older names are deprecated.

## Build images

Build and publish the control plane image from `Dockerfile`.

Build the Collector image from `deploy/local/Dockerfile.collector`. It adds a
small shell supervisor to the pinned official Collector binary so configuration
changes can trigger a process restart:

```bash
docker build -f deploy/local/Dockerfile.collector -t observatory-collector:0.1.0 deploy/local
```

Set `controlPlane.image.repository` and `collector.image.repository` to the
registry paths used by the deployment.

## Backup and restore

The chart creates a daily PostgreSQL custom-format backup. Telemetry durability
depends on GreptimeDB object storage versioning plus its Operator recovery
procedures. Test both paths at least quarterly.

See `docs/runbooks/production-operations.md` for restore checks, failure
drills, quota behavior, and capacity validation. The kind install and
object-store recovery procedure are in
`deploy/testing/kubernetes/README.md`.
