# Kubernetes validation assets

These manifests are for disposable kind clusters. They contain fixed
development credentials and are not production deployment templates.

## Components

- `local-dependencies.yaml` creates the Observatory namespace, development
  secrets, PostgreSQL, GreptimeDB, and the GreptimeDB seed job.
- `object-store-dr.yaml` creates a local RustFS `1.0.7` deployment, an
  S3-backed GreptimeDB source, an empty S3-backed restore instance, and three
  buckets used by the recovery drill.
- `object-store-dr-copy.yaml` copies the source bucket with the AWS CLI, archives
  the standalone metadata directory, and uploads the paired recovery inputs.
- `object-store-dr-restore-meta.yaml` downloads the metadata archive and injects
  it into the restored GreptimeDB volume.

The object-store manifests require RustFS and GreptimeDB Operator `v1.3.0`.
Install the Operator from its official `v1.3.0` release, then wait for the
Operator deployment to become available.

## Platform install

```powershell
kind create cluster --name observatory-dr
kubectl config use-context kind-observatory-dr
kubectl apply -f deploy/testing/kubernetes/local-dependencies.yaml
```

Build the Observatory images and make them available to the kind node. Then
install the charts with reduced replicas for the disposable cluster:

```powershell
helm upgrade --install observatory deploy/kubernetes/observatory `
  --namespace observability `
  --set controlPlane.replicaCount=1 `
  --set collector.replicaCount=1 `
  --set monitoring.enabled=false `
  --set backup.enabled=false `
  --set controlPlane.seed.enabled=true `
  --wait
```

Create the tenant namespace, deploy the agent, and send telemetry through the
agent rather than directly to the Collector:

```powershell
kubectl create namespace tenant-a
kubectl label namespace tenant-a observatory.io/ingestion-client=true
helm upgrade --install tenant-a-agent deploy/kubernetes/observatory-tenant-agent `
  --namespace tenant-a `
  --set tenantId=10000000-0000-0000-0000-000000000001 `
  --wait
```

## Tenant identity check

Send an OTLP resource containing a forged `tenant_id`. Query the configured
tenant database and confirm the stored resource attribute is the agent tenant
ID. The validation record uses:

- configured tenant: `10000000-0000-0000-0000-000000000001`;
- forged tenant: `10000000-0000-0000-0000-000000000002`;
- result: the forged value was overwritten and no Platform row was created.

To check the gateway policy, run a pod in the labelled tenant namespace without
the `app.kubernetes.io/component=tenant-agent` label. A direct request to the
Collector must time out. A successful connection is a policy failure.

## Object-store recovery drill

Apply the object-store assets and wait for the source instance:

```powershell
kubectl apply -f deploy/testing/kubernetes/object-store-dr.yaml
kubectl -n observability wait --for=condition=Ready `
  greptimedbstandalone/greptime-s3 --timeout=10m
```

Forward the source GreptimeDB HTTP API, create `dr_rustfs.dr_probe`, insert a
small known data set, and flush the table:

```sql
CREATE DATABASE IF NOT EXISTS dr_rustfs;
CREATE TABLE IF NOT EXISTS dr_rustfs.dr_probe (
  ts TIMESTAMP(3) NOT NULL,
  metric_value INT,
  TIME INDEX (ts)
);
INSERT INTO dr_rustfs.dr_probe VALUES
  ('2026-11-29 06:20:00', 10),
  ('2026-11-29 06:21:00', 20),
  ('2026-11-29 06:22:00', 99);
ADMIN FLUSH_TABLE('dr_rustfs.dr_probe');
```

Freeze writes before taking the recovery pair. The drill requires both inputs:

1. a metadata snapshot from the standalone instance's local KV backend;
2. a copy of the data bucket into a separate restore bucket.

The source instance writes metadata to `/data/greptimedb/metadata`; copying data
objects alone produces a running instance that reports
`Database not found`. Archive the metadata, mirror
`observatory-greptime` to `observatory-greptime-restored` with the S3 API, and
upload the metadata archive to `observatory-greptime-backups`.

Stop the restore instance, remove its local data, WAL, cache, and empty
metadata, extract the metadata archive into the fresh volume, and restart it.
The committed validation used `greptime-metadata-rustfs.tar.gz` and verified:

```sql
SELECT COUNT(*) AS c, SUM(metric_value) AS s FROM dr_rustfs.dr_probe;
-- 3, 129
```

Record pod-ready time, query-success time, object counts, metadata size, and
the exact source and restore bucket names. A bucket-only startup is not a
successful restore.

The validated kind drill used:

- RustFS image `rustfs/rustfs:1.0.7`;
- source bucket `observatory-greptime`;
- restore bucket `observatory-greptime-restored`;
- metadata bucket `observatory-greptime-backups`;
- `7` objects in each data bucket and a `7,859` byte metadata archive;
- copy/upload time `5.673 s`, restore Pod Ready in `10.999 s`, and a successful
  query `31.681 s` after restore injection.

The query-success interval includes manual polling and does not represent a
fully automated RTO measurement.

See `docs/validation/production-hardening.md` for the measured kind result and
`docs/runbooks/production-operations.md` for production requirements.
