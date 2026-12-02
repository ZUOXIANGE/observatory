using System.Collections.Concurrent;
using Observatory.Api.Contracts;
using Observatory.Api.Infrastructure.DependencyInjection;
using Observatory.Api.Infrastructure.Observability;
using Observatory.Api.Modules.Ingestion;

namespace Observatory.Api.Modules.Query;

[RegisterSingleton]
public sealed class TenantTableCatalogCache(
    IStreamCatalogDriver catalog,
    TelemetryOptions options,
    PlatformMetrics metrics,
    TimeProvider clock)
{
    private readonly ConcurrentDictionary<string, CacheEntry> _cache =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly SemaphoreSlim _refresh = new(1, 1);
    private readonly TimeSpan _ttl =
        TimeSpan.FromSeconds(Math.Max(1, options.TableCatalogCacheSeconds));

    public async Task<OperationResult<IReadOnlySet<string>>> GetTablesAsync(
        string storageDatabase,
        CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        if (_cache.TryGetValue(storageDatabase, out var cached) &&
            cached.ExpiresAt > now)
        {
            metrics.QueryCacheAccessed("hit", "tenant_tables");
            return OperationResult<IReadOnlySet<string>>.Success(cached.Tables);
        }

        await _refresh.WaitAsync(cancellationToken);
        try
        {
            now = clock.GetUtcNow();
            if (_cache.TryGetValue(storageDatabase, out cached) &&
                cached.ExpiresAt > now)
            {
                metrics.QueryCacheAccessed("hit", "tenant_tables");
                return OperationResult<IReadOnlySet<string>>.Success(cached.Tables);
            }

            metrics.QueryCacheAccessed("miss", "tenant_tables");
            var listed = await catalog.ListAsync(
                storageDatabase,
                cancellationToken);
            if (!listed.IsSuccess)
            {
                return OperationResult<IReadOnlySet<string>>.Failure(
                    listed.Code,
                    listed.Message);
            }

            IReadOnlySet<string> tables = listed.Value!
                .Select(item => item.Name)
                .Where(name => !string.IsNullOrWhiteSpace(name))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            _cache[storageDatabase] = new CacheEntry(
                tables,
                now.Add(_ttl));
            return OperationResult<IReadOnlySet<string>>.Success(tables);
        }
        finally
        {
            _refresh.Release();
        }
    }

    private sealed record CacheEntry(
        IReadOnlySet<string> Tables,
        DateTimeOffset ExpiresAt);
}
