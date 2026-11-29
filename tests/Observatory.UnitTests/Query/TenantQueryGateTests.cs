using Observatory.Api.Modules.Query;

namespace Observatory.UnitTests.Query;

public sealed class TenantQueryGateTests
{
    [Fact]
    public async Task Limits_concurrency_per_tenant_without_blocking_other_tenants()
    {
        var gate = new TenantQueryGate(new TelemetryOptions
        {
            MaxConcurrentQueries = 8,
            MaxConcurrentQueriesPerTenant = 1,
        });
        var tenantA = Guid.NewGuid();
        var tenantB = Guid.NewGuid();

        var first = await gate.TryAcquireAsync(tenantA);
        var otherTenant = await gate.TryAcquireAsync(tenantB);
        var rejected = await gate.TryAcquireAsync(tenantA);

        Assert.NotNull(first.Lease);
        Assert.NotNull(otherTenant.Lease);
        Assert.Equal(QueryGateRejection.TenantConcurrency, rejected.Rejection);

        first.Lease.Dispose();
        otherTenant.Lease.Dispose();
    }

    [Fact]
    public async Task Releases_a_slot_when_the_lease_is_disposed()
    {
        var gate = new TenantQueryGate(new TelemetryOptions
        {
            MaxConcurrentQueries = 2,
            MaxConcurrentQueriesPerTenant = 1,
        });
        var tenant = Guid.NewGuid();

        var lease = await gate.TryAcquireAsync(tenant);
        var rejected = await gate.TryAcquireAsync(tenant);
        lease.Lease!.Dispose();
        var accepted = await gate.TryAcquireAsync(tenant);

        Assert.NotNull(lease.Lease);
        Assert.Equal(QueryGateRejection.TenantConcurrency, rejected.Rejection);
        Assert.NotNull(accepted.Lease);
        accepted.Lease.Dispose();
    }

    [Fact]
    public async Task Rejects_requests_above_the_tenant_qps_budget()
    {
        var gate = new TenantQueryGate(new TelemetryOptions
        {
            MaxConcurrentQueries = 8,
            MaxConcurrentQueriesPerTenant = 8,
            DefaultQueriesPerSecondPerTenant = 1,
        });
        var tenant = Guid.NewGuid();

        var first = await gate.TryAcquireAsync(tenant, requestsPerSecond: 1);
        var rejected = await gate.TryAcquireAsync(tenant, requestsPerSecond: 1);

        Assert.NotNull(first.Lease);
        Assert.Equal(QueryGateRejection.TenantRate, rejected.Rejection);

        first.Lease.Dispose();
        await Task.Delay(
            TimeSpan.FromMilliseconds(1100),
            TestContext.Current.CancellationToken);
        var refilled = await gate.TryAcquireAsync(tenant, requestsPerSecond: 1);
        Assert.NotNull(refilled.Lease);
        refilled.Lease.Dispose();
    }
}
