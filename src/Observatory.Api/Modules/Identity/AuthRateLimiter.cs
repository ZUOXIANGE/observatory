using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using Observatory.Api.Infrastructure.DependencyInjection;

namespace Observatory.Api.Modules.Identity;

[RegisterSingleton]
public sealed class AuthRateLimiter(TimeProvider clock)
{
    private const int PermitLimit = 10;
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(1);
    private readonly ConcurrentDictionary<string, WindowState> _partitions =
        new(StringComparer.Ordinal);
    private long _operations;

    public bool TryAcquire(string action, string identity)
    {
        var now = clock.GetUtcNow();
        var windowIndex = now.ToUnixTimeSeconds() / (long)Window.TotalSeconds;
        var key = $"{action}:{identity}";
        var state = _partitions.GetOrAdd(key, _ => new WindowState());

        lock (state)
        {
            if (state.WindowIndex != windowIndex)
            {
                state.WindowIndex = windowIndex;
                state.Count = 0;
            }

            if (state.Count >= PermitLimit)
            {
                return false;
            }

            state.Count++;
        }

        if (Interlocked.Increment(ref _operations) % 1024 == 0)
        {
            PruneExpired(windowIndex);
        }
        return true;
    }

    public static string NormalizeUserName(string? userName) =>
        string.IsNullOrWhiteSpace(userName)
            ? "anonymous"
            : userName.Trim().ToUpperInvariant();

    public static string HashSecret(string? value) =>
        Convert.ToHexString(
            SHA256.HashData(Encoding.UTF8.GetBytes(value ?? string.Empty)));

    private void PruneExpired(long currentWindowIndex)
    {
        foreach (var item in _partitions)
        {
            WindowState state;
            lock (item.Value)
            {
                state = item.Value;
                if (state.WindowIndex >= currentWindowIndex - 1)
                {
                    continue;
                }
            }

            _partitions.TryRemove(
                new KeyValuePair<string, WindowState>(item.Key, state));
        }
    }

    private sealed class WindowState
    {
        public long WindowIndex { get; set; } = long.MinValue;
        public int Count { get; set; }
    }
}
