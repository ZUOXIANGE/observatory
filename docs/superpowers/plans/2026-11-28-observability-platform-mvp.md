# Observability Platform MVP Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Build a locally runnable vertical slice that authenticates users, enforces tenant isolation, queries telemetry through a guarded backend, renders logs and trace waterfalls in a React SPA, and includes a deterministic Collector configuration renderer.

**Architecture:** A .NET 10 modular monolith exposes one versioned Minimal API host. PostgreSQL stores platform metadata; a server-owned tenant database mapping selects the telemetry data source. Tenant-facing queries use registered templates and bound parameters, while free SQL is restricted to platform administrators and validated in `QueryGateway`. The React SPA talks only to the API.

**Tech Stack:** .NET 10, ASP.NET Core Minimal API, EF Core 10, Npgsql 10, Dapper, SqlParserCS, Argon2id, xUnit v3, React 18, TypeScript, MUI, Vite, Vitest, Playwright, Docker Compose, OTel Collector, GreptimeDB.

**Spec:** `docs/planning/自建可观测平台方案.md`

## Global Constraints

- Target framework is `net10.0`; do not use .NET 11.
- Use HTTP 200 plus `{code,msg,data}` for business responses; probes are exempt.
- Tenant-facing telemetry APIs never accept SQL text.
- A tenant database name comes only from server-side metadata and can never be overridden by a request.
- Reject multi-statement SQL, DDL, DML, cross-database references, system tables, and unregistered tables.
- Access tokens expire after 15 minutes; refresh tokens rotate and only their hashes are stored.
- The SPA uses React 18, TypeScript, MUI, and must not connect directly to GreptimeDB.
- Collector configuration is rendered from code and covered by snapshot tests; no hand-edited production YAML.
- The first milestone does not claim K8s HA, Perses embedding, or the full Quartz alert engine.
- All source files are ASCII except user-facing Chinese copy.

---

### Task 1: Solution Baseline and Test Harness

**Files:**
- Create: `.gitignore`
- Create: `global.json`
- Create: `Directory.Build.props`
- Create: `Directory.Packages.props`
- Create: `ObservePlatform.slnx`
- Create: `src/ObservePlatform.Api/ObservePlatform.Api.csproj`
- Create: `tests/ObservePlatform.UnitTests/ObservePlatform.UnitTests.csproj`
- Create: `tests/ObservePlatform.IntegrationTests/ObservePlatform.IntegrationTests.csproj`
- Test: `tests/ObservePlatform.UnitTests/SmokeTests.cs`

**Interfaces:**
- Consumes: none.
- Produces: solution-level build/test commands and centrally pinned package versions.

- [ ] **Step 1: Write the failing smoke test**

```csharp
namespace ObservePlatform.UnitTests;

public sealed class SmokeTests
{
    [Fact]
    public void TestHarness_runs() => Assert.True(true);
}
```

- [ ] **Step 2: Run the test project to verify the missing project fails**

Run: `dotnet test tests/ObservePlatform.UnitTests/ObservePlatform.UnitTests.csproj`
Expected: failure because the project does not exist yet.

- [ ] **Step 3: Add the solution and project files**

Pin SDK `10.0.404`, set nullable and warnings-as-errors, enable CPM, and use xUnit v3 4.0.3. Do not add production endpoints yet.

- [ ] **Step 4: Run the smoke test**

Run: `dotnet test tests/ObservePlatform.UnitTests/ObservePlatform.UnitTests.csproj`
Expected: 1 passed, 0 failed.

- [ ] **Step 5: Commit**

```powershell
git add .
git commit -m "chore: establish solution and test harness"
```

### Task 2: Authentication and Tenant Authorization

**Files:**
- Test: `tests/ObservePlatform.UnitTests/Identity/Argon2PasswordHasherTests.cs`
- Test: `tests/ObservePlatform.UnitTests/Identity/TenantAccessServiceTests.cs`
- Create: `src/ObservePlatform.Api/Modules/Identity/Argon2PasswordHasher.cs`
- Create: `src/ObservePlatform.Api/Modules/Identity/AuthService.cs`
- Create: `src/ObservePlatform.Api/Modules/Identity/IdentityEndpoints.cs`
- Create: `src/ObservePlatform.Api/Modules/Tenancy/TenantAccessService.cs`

**Interfaces:**
- Consumes: test harness from Task 1.
- Produces: `IPasswordHasher.Hash(string)`, `IPasswordHasher.Verify(string,string)`, `AuthService.LoginAsync`, `AuthService.RefreshAsync`, and `TenantAccessService.GetAccessibleTenantAsync`.

- [ ] **Step 1: Write the failing password-hash test**

```csharp
[Fact]
public void Verifies_only_the_original_password()
{
    var hasher = new Argon2PasswordHasher();
    var hash = hasher.Hash("CorrectHorseBatteryStaple!");

    Assert.True(hasher.Verify(hash, "CorrectHorseBatteryStaple!"));
    Assert.False(hasher.Verify(hash, "wrong"));
}
```

- [ ] **Step 2: Run it and verify RED**

Run: `dotnet test --filter FullyQualifiedName~Argon2PasswordHasherTests`
Expected: compilation failure because `Argon2PasswordHasher` is absent.

- [ ] **Step 3: Implement Argon2id hashing**

Use `Konscious.Security.Cryptography.Argon2`, 64 MiB memory, 3 iterations, parallelism 2, a 16-byte salt, and a versioned encoded format containing algorithm, salt, and hash.

- [ ] **Step 4: Write a failing cross-tenant authorization test**

```csharp
[Fact]
public async Task Tenant_user_cannot_select_another_tenant()
{
    var user = new AuthenticatedUser(Guid.NewGuid(), IsPlatformAdmin: false, [TenantA]);
    var result = await service.GetAccessibleTenantAsync(user, TenantB, default);

    Assert.False(result.IsSuccess);
    Assert.Equal(BusinessCodes.TenantForbidden, result.Code);
}
```

- [ ] **Step 5: Implement tenant resolution and JWT/refresh rotation**

Return access and refresh tokens. Store only SHA-256 hashes of refresh tokens, enforce rotation and revocation, and put only `sub` and `sid` in JWT claims.

- [ ] **Step 6: Run both test classes**

Run: `dotnet test --filter "FullyQualifiedName~Identity"`
Expected: all tests pass.

- [ ] **Step 7: Commit**

```powershell
git add src tests
git commit -m "feat: add authentication and tenant authorization"
```

### Task 3: Metadata Persistence and Migrations

**Files:**
- Test: `tests/ObservePlatform.IntegrationTests/Metadata/ModelMappingTests.cs`
- Create: `src/ObservePlatform.Api/Infrastructure/Persistence/PlatformDbContext.cs`
- Create: `src/ObservePlatform.Api/Infrastructure/Persistence/Entities/*.cs`
- Create: `src/ObservePlatform.Api/Infrastructure/Persistence/Configurations/*.cs`
- Create: `src/ObservePlatform.Api/Migrations/*`
- Create: `src/ObservePlatform.Api/Modules/Tenancy/TenantEndpoints.cs`
- Create: `src/ObservePlatform.Api/Modules/Dashboard/DashboardEndpoints.cs`
- Create: `src/ObservePlatform.Api/Modules/Alerting/AlertRuleEndpoints.cs`

**Interfaces:**
- Consumes: authenticated user and tenant resolution from Task 2.
- Produces: EF entities for tenants, users, role bindings, sessions, dashboards, dashboard versions, and alert rules.

- [ ] **Step 1: Write the failing model test**

```csharp
[Fact]
public void Tenant_storage_database_is_unique_and_immutable_in_metadata()
{
    var property = context.Model.FindEntityType(typeof(Tenant))!
        .FindProperty(nameof(Tenant.StorageDatabase))!;

    Assert.False(property.IsNullable);
    Assert.Contains(property.GetContainingIndexes(),
        index => index.IsUnique);
}
```

- [ ] **Step 2: Run the integration test and verify RED**

Run: `dotnet test tests/ObservePlatform.IntegrationTests --filter FullyQualifiedName~ModelMappingTests`
Expected: compilation failure because the model does not exist.

- [ ] **Step 3: Implement the model and PostgreSQL migration**

Configure snake_case tables, UUID primary keys, UTC timestamps, unique tenant storage names, unique normalized usernames, and versioned dashboard/rule records.

- [ ] **Step 4: Add minimal CRUD endpoints**

Provide tenant listing/creation, dashboard listing/creation, and alert rule listing/creation. Apply authorization to every endpoint.

- [ ] **Step 5: Run the test and build**

Run: `dotnet test tests/ObservePlatform.IntegrationTests --filter FullyQualifiedName~ModelMappingTests`
Expected: pass.

Run: `dotnet build`
Expected: 0 errors.

- [ ] **Step 6: Commit**

```powershell
git add src tests
git commit -m "feat: add platform metadata persistence"
```

### Task 4: Query Gateway and SQL Validation

**Files:**
- Test: `tests/ObservePlatform.UnitTests/Query/SqlGuardTests.cs`
- Test: `tests/ObservePlatform.UnitTests/Query/TelemetryTemplateCatalogTests.cs`
- Create: `src/ObservePlatform.Api/Modules/Query/SqlGuard.cs`
- Create: `src/ObservePlatform.Api/Modules/Query/TelemetryTemplateCatalog.cs`
- Create: `src/ObservePlatform.Api/Modules/Query/TelemetryQueryService.cs`
- Create: `src/ObservePlatform.Api/Modules/Query/ITelemetryQueryDriver.cs`
- Create: `src/ObservePlatform.Api/Modules/Query/NpgsqlTelemetryQueryDriver.cs`
- Create: `src/ObservePlatform.Api/Modules/Query/QueryEndpoints.cs`

**Interfaces:**
- Consumes: tenant database mapping from Task 3.
- Produces: `SqlGuard.Validate(string, IReadOnlySet<string>)` and `TelemetryQueryService.ExecuteTemplateAsync(...)`.

- [ ] **Step 1: Write failing guard tests**

```csharp
[Theory]
[InlineData("DELETE FROM logs")]
[InlineData("SELECT * FROM information_schema.tables")]
[InlineData("SELECT * FROM other_db.logs")]
[InlineData("SELECT * FROM logs; DROP TABLE logs")]
[InlineData("SELECT * FROM logs WHERE message LIKE '%secret%'")]
public void Rejects_unsafe_sql(string sql)
{
    var result = guard.Validate(sql, new HashSet<string>(["logs", "traces"]));
    Assert.False(result.IsAllowed);
}
```

- [ ] **Step 2: Verify RED**

Run: `dotnet test --filter FullyQualifiedName~SqlGuardTests`
Expected: compilation failure for the missing guard.

- [ ] **Step 3: Implement AST validation**

Parse one statement with SqlParserCS. Permit only `SELECT`, `SHOW`, and `DESCRIBE`. Traverse table references and reject database-qualified names, system schemas, unknown tables, and multi-statement input. Reject `LIKE` with a leading wildcard.

- [ ] **Step 4: Write failing template tests**

```csharp
[Fact]
public void Log_template_requires_time_range_and_tag_filter()
{
    var result = catalog.Render("logs.search", new { from, to });
    Assert.False(result.IsSuccess);
    Assert.Equal(BusinessCodes.QueryShapeRequired, result.Code);
}
```

- [ ] **Step 5: Implement registered templates**

Add `logs.search`, `logs.by_trace`, `traces.by_trace`, `traces.search`, and `metrics.red`. Render fixed SQL with `$1..$n` parameters based on a typed variable model.

- [ ] **Step 6: Add the query driver boundary**

Implement a Npgsql driver that receives only the server-owned database name and bounded parameters. Add a deterministic demo driver for local UI verification when `Telemetry:Driver=Demo`.

- [ ] **Step 7: Run query tests**

Run: `dotnet test --filter "FullyQualifiedName~Query"`
Expected: all tests pass.

- [ ] **Step 8: Commit**

```powershell
git add src tests
git commit -m "feat: add guarded telemetry query gateway"
```

### Task 5: Logs and Trace APIs

**Files:**
- Test: `tests/ObservePlatform.UnitTests/Traces/TraceAssemblerTests.cs`
- Test: `tests/ObservePlatform.IntegrationTests/Api/TraceEndpointTests.cs`
- Create: `src/ObservePlatform.Api/Modules/TraceView/TraceModels.cs`
- Create: `src/ObservePlatform.Api/Modules/TraceView/TraceAssembler.cs`
- Create: `src/ObservePlatform.Api/Modules/TraceView/TraceEndpoints.cs`
- Create: `src/ObservePlatform.Api/Modules/Telemetry/LogEndpoints.cs`

**Interfaces:**
- Consumes: `TelemetryQueryService` from Task 4.
- Produces: `GET /api/v1/logs`, `GET /api/v1/traces/{traceId}`, flattened spans, orphan flags, deduplication, and truncation metadata.

- [ ] **Step 1: Write failing trace assembly test**

```csharp
[Fact]
public void Deduplicates_spans_and_marks_orphans()
{
    var response = assembler.Assemble("trace-1", [root, child, child, orphan]);

    Assert.Equal(3, response.Spans.Count);
    Assert.Contains(response.Spans, span => span.IsOrphan);
}
```

- [ ] **Step 2: Verify RED**

Run: `dotnet test --filter FullyQualifiedName~TraceAssemblerTests`
Expected: compilation failure because the assembler is absent.

- [ ] **Step 3: Implement deterministic assembly**

Sort by timestamp, deduplicate by `span_id`, calculate end time, mark missing parents, enforce 2,000 spans and a response byte budget, and set `truncated`.

- [ ] **Step 4: Add endpoints and audit records**

Resolve one tenant before every log/trace query. Never accept a database name. Return a business-code rejection for missing or unauthorized tenants.

- [ ] **Step 5: Run all tests**

Run: `dotnet test`
Expected: all tests pass.

- [ ] **Step 6: Commit**

```powershell
git add src tests
git commit -m "feat: add logs and trace detail APIs"
```

### Task 6: Collector Configuration Renderer and Local Data Plane

**Files:**
- Test: `tests/ObservePlatform.UnitTests/Ingestion/CollectorConfigRendererTests.cs`
- Test: `tests/ObservePlatform.UnitTests/Ingestion/CollectorConfigSnapshotTests.cs`
- Create: `src/ObservePlatform.Api/Modules/Ingestion/CollectorConfigRenderer.cs`
- Create: `src/ObservePlatform.Api/Modules/Ingestion/CollectorConfigEndpoints.cs`
- Create: `deploy/local/otel-collector.yaml.template`
- Create: `deploy/local/docker-compose.yml`
- Create: `deploy/local/greptime-init.sql`
- Create: `deploy/local/otel-collector.generated.yaml`

**Interfaces:**
- Consumes: tenant metadata from Task 3.
- Produces: deterministic YAML with one routing connector per signal, quarantine exporter, per-tenant databases, and fixed table/pipeline headers.

- [ ] **Step 1: Write the failing renderer test**

```csharp
[Fact]
public void Renders_three_signal_exporters_per_tenant()
{
    var yaml = renderer.Render([TenantA, TenantB]);

    Assert.Equal(2, Count(yaml, "otlphttp/metrics/"));
    Assert.Equal(2, Count(yaml, "otlphttp/logs/"));
    Assert.Equal(2, Count(yaml, "otlphttp/traces/"));
    Assert.Contains("x-greptime-log-table-name: logs", yaml);
}
```

- [ ] **Step 2: Verify RED**

Run: `dotnet test --filter FullyQualifiedName~CollectorConfigRendererTests`
Expected: compilation failure because the renderer is absent.

- [ ] **Step 3: Implement atomic rendering**

Sort tenants by storage database, validate `t_[a-z0-9_]+`, render literal database names, use one routing connector per signal, and include a quarantine exporter plus process-level memory limiter.

- [ ] **Step 4: Add Docker Compose and initialization**

Start PostgreSQL and GreptimeDB, create the platform database, provision two demo tenant databases and logs/traces tables, and run the collector with the generated config.

- [ ] **Step 5: Run renderer and snapshot tests**

Run: `dotnet test --filter "FullyQualifiedName~Ingestion"`
Expected: all tests pass.

- [ ] **Step 6: Commit**

```powershell
git add src tests deploy
git commit -m "feat: render collector config and add local data plane"
```

### Task 7: React SPA

**Files:**
- Create: `src/ObservePlatform.Web/package.json`
- Create: `src/ObservePlatform.Web/vite.config.ts`
- Create: `src/ObservePlatform.Web/tsconfig.json`
- Create: `src/ObservePlatform.Web/index.html`
- Create: `src/ObservePlatform.Web/src/main.tsx`
- Create: `src/ObservePlatform.Web/src/App.tsx`
- Create: `src/ObservePlatform.Web/src/api/client.ts`
- Create: `src/ObservePlatform.Web/src/auth/AuthProvider.tsx`
- Create: `src/ObservePlatform.Web/src/pages/LoginPage.tsx`
- Create: `src/ObservePlatform.Web/src/pages/OverviewPage.tsx`
- Create: `src/ObservePlatform.Web/src/pages/LogsPage.tsx`
- Create: `src/ObservePlatform.Web/src/pages/TracePage.tsx`
- Create: `src/ObservePlatform.Web/src/components/TraceWaterfall.tsx`
- Test: `src/ObservePlatform.Web/src/components/TraceWaterfall.test.tsx`

**Interfaces:**
- Consumes: `/api/v1/auth`, `/api/v1/tenants`, `/api/v1/logs`, and `/api/v1/traces/{id}`.
- Produces: login, tenant overview, log search, trace list-to-detail navigation, and an accessible waterfall.

- [ ] **Step 1: Write the failing waterfall test**

```tsx
it('renders orphan spans with a visible marker', () => {
  render(<TraceWaterfall trace={traceWithOrphan} />);
  expect(screen.getByText('孤儿 Span')).toBeInTheDocument();
});
```

- [ ] **Step 2: Verify RED**

Run: `npm test -- --run src/components/TraceWaterfall.test.tsx`
Expected: test fails because the component is missing.

- [ ] **Step 3: Implement the SPA**

Build a quiet operational UI with a persistent navigation rail, tenant switcher, dense tables, filter controls, and trace detail. Use MUI icons for icon-only controls. Do not add explanatory marketing content.

- [ ] **Step 4: Run frontend tests and build**

Run: `npm test -- --run`
Expected: all tests pass.

Run: `npm run build`
Expected: exit 0.

- [ ] **Step 5: Commit**

```powershell
git add src/ObservePlatform.Web
git commit -m "feat: add observability web console"
```

### Task 8: End-to-End Verification and Operator Guide

**Files:**
- Test: `tests/ObservePlatform.IntegrationTests/Api/AuthorizationFlowTests.cs`
- Create: `README.md`
- Create: `docs/runbooks/local-development.md`
- Create: `docs/architecture/mvp.md`
- Create: `.env.example`

**Interfaces:**
- Consumes: all prior tasks.
- Produces: reproducible startup, seeded demo tenant, verification checklist, and documented known limitations.

- [ ] **Step 1: Write the failing authorization E2E test**

```csharp
[Fact]
public async Task Tenant_user_cannot_query_another_tenant()
{
    var token = await LoginAsTenantUser();
    var response = await client.GetAsync($"/api/v1/logs?tenant={OtherTenant}&service=api");

    Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    Assert.Equal(BusinessCodes.TenantForbidden, await ReadCode(response));
}
```

- [ ] **Step 2: Run it and verify RED**

Run: `dotnet test --filter FullyQualifiedName~AuthorizationFlowTests`
Expected: fail because the endpoint or fixture is absent.

- [ ] **Step 3: Complete the test fixture and endpoint wiring**

Seed admin, two tenant users, two tenants, and demo telemetry. Use `WebApplicationFactory`; isolate each test database.

- [ ] **Step 4: Run backend, frontend, and browser verification**

Run: `dotnet test`
Expected: all tests pass.

Run: `npm test -- --run`
Expected: all tests pass.

Run: `npm run build`
Expected: exit 0.

Run: `docker compose -f deploy/local/docker-compose.yml up -d`
Expected: PostgreSQL, GreptimeDB, and Collector are healthy.

Run: `dotnet run --project src/ObservePlatform.Api`
Expected: API listens locally and serves the built SPA.

Use Playwright to log in, switch tenants, inspect logs, and open a trace waterfall at desktop and mobile widths.

- [ ] **Step 5: Document prerequisites, commands, seeded credentials, and known limitations**

State explicitly that the MVP uses network trust on ingestion, does not implement full HA, and has a demo telemetry driver for environments without a live GreptimeDB.

- [ ] **Step 6: Commit**

```powershell
git add .
git commit -m "docs: add local setup and verification guide"
```

