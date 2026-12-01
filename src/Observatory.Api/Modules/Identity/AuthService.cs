using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Observatory.Api.Contracts;
using Observatory.Api.Infrastructure.Persistence;
using Observatory.Api.Infrastructure.DependencyInjection;
using Observatory.Api.Infrastructure.Persistence.Entities;

namespace Observatory.Api.Modules.Identity;

[RegisterScoped]
public sealed class AuthService(
    PlatformDbContext db,
    IPasswordHasher passwordHasher,
    IOptions<AuthOptions> options,
    TimeProvider? timeProvider = null)
{
    private readonly AuthOptions _options = options.Value;
    private readonly TimeProvider _clock = timeProvider ?? TimeProvider.System;

    public async Task<OperationResult<AuthSession>> LoginAsync(
        string userName,
        string password,
        string deviceFingerprint,
        CancellationToken cancellationToken)
    {
        var normalizedUserName = NormalizeUserName(userName);
        var user = await db.Users.SingleOrDefaultAsync(
            item => item.NormalizedUserName == normalizedUserName,
            cancellationToken);

        if (user is null || !user.IsActive)
        {
            return OperationResult<AuthSession>.Failure(
                BusinessCodes.Unauthorized,
                "用户名或密码错误。");
        }

        var now = _clock.GetUtcNow();
        if (user.LockoutEnd is not null && user.LockoutEnd > now)
        {
            return OperationResult<AuthSession>.Failure(
                BusinessCodes.AccountLocked,
                "账号已临时锁定，请稍后再试。");
        }

        if (!passwordHasher.Verify(user.PasswordHash, password))
        {
            user.AccessFailedCount++;
            if (user.AccessFailedCount >= _options.MaxFailedAttempts)
            {
                user.LockoutEnd = now.AddMinutes(_options.LockoutMinutes);
                user.AccessFailedCount = 0;
            }

            await db.SaveChangesAsync(cancellationToken);
            return OperationResult<AuthSession>.Failure(
                BusinessCodes.Unauthorized,
                "用户名或密码错误。");
        }

        user.AccessFailedCount = 0;
        user.LockoutEnd = null;
        user.SecurityStamp++;

        var (session, rawRefreshToken) = CreateSession(user, deviceFingerprint, now);
        db.RefreshSessions.Add(session);
        await db.SaveChangesAsync(cancellationToken);

        return OperationResult<AuthSession>.Success(
            CreateAuthSession(user, session, rawRefreshToken, now));
    }

    public async Task<OperationResult<AuthSession>> RefreshAsync(
        string refreshToken,
        string deviceFingerprint,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(refreshToken))
        {
            return OperationResult<AuthSession>.Failure(
                BusinessCodes.Unauthorized,
                "刷新令牌无效。");
        }

        var tokenHash = HashToken(refreshToken);
        var fingerprintHash = HashToken(deviceFingerprint);
        var session = await db.RefreshSessions.SingleOrDefaultAsync(
            item => item.TokenHash == tokenHash,
            cancellationToken);

        var now = _clock.GetUtcNow();
        if (session is null ||
            session.RevokedAt is not null ||
            session.ExpiresAt <= now ||
            session.DeviceFingerprintHash != fingerprintHash)
        {
            return OperationResult<AuthSession>.Failure(
                BusinessCodes.Unauthorized,
                "刷新令牌已失效。");
        }

        var user = await db.Users.SingleOrDefaultAsync(
            item => item.Id == session.UserId && item.IsActive,
            cancellationToken);
        if (user is null)
        {
            return OperationResult<AuthSession>.Failure(
                BusinessCodes.Unauthorized,
                "用户不可用。");
        }

        var (replacement, rawRefreshToken) = CreateSession(user, deviceFingerprint, now);
        session.RevokedAt = now;
        session.ReplacedBySessionId = replacement.Id;
        db.RefreshSessions.Add(replacement);
        await db.SaveChangesAsync(cancellationToken);

        return OperationResult<AuthSession>.Success(
            CreateAuthSession(user, replacement, rawRefreshToken, now));
    }

    public async Task RevokeAsync(string refreshToken, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(refreshToken))
        {
            return;
        }

        var tokenHash = HashToken(refreshToken);
        var session = await db.RefreshSessions.SingleOrDefaultAsync(
            item => item.TokenHash == tokenHash,
            cancellationToken);

        if (session is not null && session.RevokedAt is null)
        {
            session.RevokedAt = _clock.GetUtcNow();
            await db.SaveChangesAsync(cancellationToken);
        }
    }

    private (RefreshSession Session, string RawToken) CreateSession(
        UserAccount user,
        string deviceFingerprint,
        DateTimeOffset now)
    {
        var refreshToken = Base64UrlEncode(RandomNumberGenerator.GetBytes(48));
        var session = new RefreshSession
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            TokenHash = HashToken(refreshToken),
            DeviceFingerprintHash = HashToken(deviceFingerprint),
            CreatedAt = now,
            ExpiresAt = now.AddDays(_options.RefreshTokenDays),
        };

        return (session, refreshToken);
    }

    private AuthSession CreateAuthSession(
        UserAccount user,
        RefreshSession session,
        string rawRefreshToken,
        DateTimeOffset now)
    {
        var accessExpiresAt = now.AddMinutes(_options.AccessTokenMinutes);
        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_options.SigningKey));
        var credentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);
        var claims = new[]
        {
            new Claim(JwtRegisteredClaimNames.Sub, user.Id.ToString()),
            new Claim("sid", session.Id.ToString()),
        };
        var token = new JwtSecurityToken(
            issuer: _options.Issuer,
            audience: _options.Audience,
            claims: claims,
            notBefore: now.UtcDateTime,
            expires: accessExpiresAt.UtcDateTime,
            signingCredentials: credentials);

        return new AuthSession(
            new JwtSecurityTokenHandler().WriteToken(token),
            rawRefreshToken,
            accessExpiresAt,
            session.ExpiresAt);
    }

    private static string NormalizeUserName(string userName) =>
        userName.Trim().ToUpperInvariant();

    private static string HashToken(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();

    private static string Base64UrlEncode(byte[] value) =>
        Convert.ToBase64String(value).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
