using System.Collections.Concurrent;
using System.Diagnostics;
using Observatory.Api.Infrastructure.DependencyInjection;

namespace Observatory.Api.Modules.Query;

[RegisterSingleton]
public sealed class TenantQueryGate
{
    private readonly SemaphoreSlim _global;
    private readonly ConcurrentDictionary<Guid, TenantState> _tenants = new();
    private readonly int _defaultConcurrency;
    private readonly int _defaultRequestsPerSecond;

    public TenantQueryGate(TelemetryOptions options)
    {
        _global = new SemaphoreSlim(Math.Max(1, options.MaxConcurrentQueries));
        _defaultConcurrency = Math.Max(1, options.MaxConcurrentQueriesPerTenant);
        _defaultRequestsPerSecond = Math.Max(
            1,
            options.DefaultQueriesPerSecondPerTenant);
    }

    public ValueTask<QueryGateDecision> TryAcquireAsync(
        Guid tenantId,
        int? maxConcurrent = null,
        int? requestsPerSecond = null)
    {
        if (!_global.Wait(0))
        {
            return ValueTask.FromResult(QueryGateDecision.Rejected(
                QueryGateRejection.GlobalConcurrency,
                "平台查询并发已达上限，请稍后重试。"));
        }

        var tenant = _tenants.GetOrAdd(
            tenantId,
            _ => new TenantState());
        var now = Stopwatch.GetTimestamp();
        var concurrencyLimit = Math.Clamp(
            maxConcurrent ?? _defaultConcurrency,
            1,
            256);
        var rateLimit = Math.Clamp(
            requestsPerSecond ?? _defaultRequestsPerSecond,
            1,
            10_000);
        QueryGateRejection rejection;
        lock (tenant.Sync)
        {
            Refill(tenant, rateLimit, now);
            if (tenant.Active >= concurrencyLimit)
            {
                rejection = QueryGateRejection.TenantConcurrency;
            }
            else if (tenant.Tokens < 1)
            {
                rejection = QueryGateRejection.TenantRate;
            }
            else
            {
                tenant.Active++;
                tenant.Tokens -= 1;
                return ValueTask.FromResult(QueryGateDecision.Accepted(
                    new Lease(_global, tenant)));
            }
        }

        _global.Release();
        return ValueTask.FromResult(rejection == QueryGateRejection.TenantRate
            ? QueryGateDecision.Rejected(
                rejection,
                "当前租户查询 QPS 已达上限，请稍后重试。")
            : QueryGateDecision.Rejected(
                rejection,
                "当前租户并发查询已达上限，请稍后重试。"));
    }

    private static void Refill(TenantState tenant, int rateLimit, long now)
    {
        if (tenant.LastRefill == 0)
        {
            tenant.LastRefill = now;
            tenant.Capacity = rateLimit;
            tenant.Tokens = rateLimit;
            return;
        }

        var elapsed = Stopwatch.GetElapsedTime(tenant.LastRefill, now);
        var capacity = Math.Max(rateLimit, tenant.Capacity);
        tenant.Capacity = capacity;
        tenant.Tokens = Math.Min(
            capacity,
            tenant.Tokens + elapsed.TotalSeconds * rateLimit);
        tenant.LastRefill = now;
    }

    private sealed class TenantState
    {
        public object Sync { get; } = new();
        public int Active { get; set; }
        public int Capacity { get; set; }
        public double Tokens { get; set; }
        public long LastRefill { get; set; }
    }

    private sealed class Lease(
        SemaphoreSlim global,
        TenantState tenant) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }

            lock (tenant.Sync)
            {
                tenant.Active = Math.Max(0, tenant.Active - 1);
            }
            global.Release();
        }
    }
}

public enum QueryGateRejection
{
    None,
    GlobalConcurrency,
    TenantConcurrency,
    TenantRate,
}

public sealed record QueryGateDecision(
    IDisposable? Lease,
    QueryGateRejection Rejection,
    string? Message)
{
    public static QueryGateDecision Accepted(IDisposable lease) =>
        new(lease, QueryGateRejection.None, null);

    public static QueryGateDecision Rejected(
        QueryGateRejection rejection,
        string message) =>
        new(null, rejection, message);
}
