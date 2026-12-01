using System.Globalization;
using Observatory.Api.Modules.Identity;

namespace Observatory.UnitTests.Identity;

public sealed class AuthRateLimiterTests
{
    [Fact]
    public void Partitions_login_attempts_by_normalized_user_name()
    {
        var clock = new ManualTimeProvider(DateTimeOffset.Parse("2026-11-30T00:00:00Z", CultureInfo.InvariantCulture));
        var limiter = new AuthRateLimiter(clock);

        for (var index = 0; index < 10; index++)
        {
            Assert.True(limiter.TryAcquire(
                "login",
                AuthRateLimiter.NormalizeUserName("tenant-user")));
        }

        Assert.False(limiter.TryAcquire(
            "login",
            AuthRateLimiter.NormalizeUserName("TENANT-USER")));
        Assert.True(limiter.TryAcquire(
            "login",
            AuthRateLimiter.NormalizeUserName("another-user")));
    }

    [Fact]
    public void Allows_attempts_again_in_the_next_window()
    {
        var clock = new ManualTimeProvider(DateTimeOffset.Parse("2026-11-30T00:00:00Z", CultureInfo.InvariantCulture));
        var limiter = new AuthRateLimiter(clock);
        for (var index = 0; index < 10; index++)
        {
            Assert.True(limiter.TryAcquire("refresh", "token"));
        }
        Assert.False(limiter.TryAcquire("refresh", "token"));

        clock.Advance(TimeSpan.FromMinutes(1));

        Assert.True(limiter.TryAcquire("refresh", "token"));
    }

    [Fact]
    public void Different_users_do_not_share_an_upstream_ip_partition()
    {
        var clock = new ManualTimeProvider(DateTimeOffset.Parse("2026-11-30T00:00:00Z", CultureInfo.InvariantCulture));
        var limiter = new AuthRateLimiter(clock);

        for (var index = 0; index < 25; index++)
        {
            Assert.True(limiter.TryAcquire(
                "login",
                AuthRateLimiter.NormalizeUserName($"user-{index}")));
        }
    }

    private sealed class ManualTimeProvider : TimeProvider
    {
        private DateTimeOffset _now;

        public ManualTimeProvider(DateTimeOffset now) => _now = now;

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan duration) => _now += duration;
    }
}
