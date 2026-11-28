using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using ObservePlatform.Api.Contracts;
using ObservePlatform.Api.Infrastructure.Persistence;
using ObservePlatform.Api.Infrastructure.Persistence.Entities;
using ObservePlatform.Api.Modules.Identity;

namespace ObservePlatform.UnitTests.Identity;

public sealed class AuthServiceTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Login_stores_only_a_hash_of_the_refresh_token()
    {
        await using var db = CreateDatabase();
        var user = SeedUser(db, "admin", "CorrectHorseBatteryStaple!");
        await db.SaveChangesAsync(Token);
        var service = CreateService(db);

        var result = await service.LoginAsync(
            user.UserName,
            "CorrectHorseBatteryStaple!",
            "test-device",
            Token);

        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Value);
        Assert.NotEmpty(result.Value.AccessToken);
        Assert.NotEmpty(result.Value.RefreshToken);

        var session = await db.RefreshSessions.SingleAsync(Token);
        Assert.NotEqual(result.Value.RefreshToken, session.TokenHash);
        Assert.Equal(64, session.TokenHash.Length);
    }

    [Fact]
    public async Task Refresh_rotates_and_revokes_the_previous_session()
    {
        await using var db = CreateDatabase();
        var user = SeedUser(db, "admin", "CorrectHorseBatteryStaple!");
        await db.SaveChangesAsync(Token);
        var service = CreateService(db);
        var login = await service.LoginAsync(
            user.UserName,
            "CorrectHorseBatteryStaple!",
            "test-device",
            Token);

        var refreshed = await service.RefreshAsync(
            login.Value!.RefreshToken,
            "test-device",
            Token);

        Assert.True(refreshed.IsSuccess);
        Assert.NotEqual(login.Value.RefreshToken, refreshed.Value!.RefreshToken);

        var sessions = await db.RefreshSessions
            .OrderBy(item => item.CreatedAt)
            .ToListAsync(Token);
        Assert.Equal(2, sessions.Count);
        Assert.NotNull(sessions[0].RevokedAt);
        Assert.Equal(sessions[1].Id, sessions[0].ReplacedBySessionId);
        Assert.Null(sessions[1].RevokedAt);
    }

    [Fact]
    public async Task Login_locks_an_account_after_repeated_failures()
    {
        await using var db = CreateDatabase();
        var user = SeedUser(db, "locked", "CorrectHorseBatteryStaple!");
        await db.SaveChangesAsync(Token);
        var service = CreateService(db);

        for (var attempt = 0; attempt < 5; attempt++)
        {
            await service.LoginAsync(user.UserName, "wrong", "test-device", Token);
        }

        var result = await service.LoginAsync(
            user.UserName,
            "CorrectHorseBatteryStaple!",
            "test-device",
            Token);

        Assert.False(result.IsSuccess);
        Assert.Equal(BusinessCodes.AccountLocked, result.Code);
    }

    private static PlatformDbContext CreateDatabase()
    {
        var options = new DbContextOptionsBuilder<PlatformDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        return new PlatformDbContext(options);
    }

    private static UserAccount SeedUser(PlatformDbContext db, string userName, string password)
    {
        var user = new UserAccount
        {
            Id = Guid.NewGuid(),
            UserName = userName,
            NormalizedUserName = userName.ToUpperInvariant(),
            PasswordHash = new Argon2PasswordHasher().Hash(password),
            IsPlatformAdmin = true,
            CreatedAt = DateTimeOffset.UtcNow,
        };

        db.Users.Add(user);
        return user;
    }

    private static AuthService CreateService(PlatformDbContext db)
    {
        var options = Options.Create(new AuthOptions
        {
            Issuer = "observe-platform-tests",
            Audience = "observe-platform-tests",
            SigningKey = "a-test-signing-key-that-is-at-least-thirty-two-bytes",
            AccessTokenMinutes = 15,
            RefreshTokenDays = 7,
        });

        return new AuthService(db, new Argon2PasswordHasher(), options);
    }
}
