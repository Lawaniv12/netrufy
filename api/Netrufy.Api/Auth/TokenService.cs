using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Netrufy.Api.Data;
using Netrufy.Api.Services;

namespace Netrufy.Api.Auth;

public class JwtSettings
{
    public string Issuer { get; set; } = "netrufy-api";
    public string Audience { get; set; } = "netrufy-app";
    /// <summary>At least 32 characters. Set it with the Jwt__SigningKey environment variable in production.</summary>
    public string SigningKey { get; set; } = "";
    public int AccessTokenMinutes { get; set; } = 60;
    public int RefreshTokenDays { get; set; } = 14;

    public SymmetricSecurityKey Key() => new(Encoding.UTF8.GetBytes(SigningKey));
}

public record AuthUserDto(Guid Id, string Email);
public record AuthSession(string AccessToken, string RefreshToken, DateTimeOffset ExpiresAt, AuthUserDto User);

public class TokenService(AppDbContext db, IOptions<JwtSettings> options)
{
    private readonly JwtSettings settings = options.Value;

    public async Task<AuthSession> IssueAsync(AppUser user)
    {
        var refresh = Tokens.NewToken();
        db.RefreshTokens.Add(new RefreshToken
        {
            UserId = user.Id,
            TokenHash = Tokens.Sha256(refresh),
            ExpiresAt = DateTimeOffset.UtcNow.AddDays(settings.RefreshTokenDays),
        });
        await db.SaveChangesAsync();
        return CreateSession(user, refresh);
    }

    /// <summary>Swaps a refresh token for a new pair. Reusing a revoked token signs the account out everywhere.</summary>
    public async Task<AuthSession?> RefreshAsync(string refreshToken)
    {
        var hash = Tokens.Sha256(refreshToken);
        var stored = await db.RefreshTokens.SingleOrDefaultAsync(t => t.TokenHash == hash);
        if (stored is null) return null;
        if (stored.RevokedAt is { } revokedAt)
        {
            // Two tabs refreshing together is normal; an old token replayed later suggests theft.
            if (DateTimeOffset.UtcNow - revokedAt > TimeSpan.FromMinutes(1)) await RevokeAllAsync(stored.UserId);
            return null;
        }
        if (stored.ExpiresAt <= DateTimeOffset.UtcNow) return null;

        var user = await db.Users.SingleOrDefaultAsync(u => u.Id == stored.UserId);
        if (user is null || (user.LockoutEnd is { } end && end > DateTimeOffset.UtcNow)) return null;

        // Only one concurrent refresh may win, so two tabs cannot both mint tokens from the same one.
        var revoked = await db.RefreshTokens
            .Where(t => t.Id == stored.Id && t.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAt, DateTimeOffset.UtcNow));
        if (revoked == 0) return null;

        return await IssueAsync(user);
    }

    public Task RevokeAsync(string refreshToken)
    {
        var hash = Tokens.Sha256(refreshToken);
        return db.RefreshTokens.Where(t => t.TokenHash == hash && t.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAt, DateTimeOffset.UtcNow));
    }

    public Task RevokeAllAsync(Guid userId) =>
        db.RefreshTokens.Where(t => t.UserId == userId && t.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAt, DateTimeOffset.UtcNow));

    private AuthSession CreateSession(AppUser user, string refreshToken)
    {
        var expires = DateTimeOffset.UtcNow.AddMinutes(settings.AccessTokenMinutes);
        var token = new JwtSecurityToken(
            issuer: settings.Issuer,
            audience: settings.Audience,
            claims:
            [
                new Claim(JwtRegisteredClaimNames.Sub, user.Id.ToString()),
                new Claim(JwtRegisteredClaimNames.Email, user.Email ?? ""),
                new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString()),
            ],
            notBefore: DateTime.UtcNow,
            expires: expires.UtcDateTime,
            signingCredentials: new SigningCredentials(settings.Key(), SecurityAlgorithms.HmacSha256));
        var accessToken = new JwtSecurityTokenHandler().WriteToken(token);
        return new AuthSession(accessToken, refreshToken, expires, new AuthUserDto(user.Id, user.Email ?? ""));
    }
}

public static class ClaimsPrincipalExtensions
{
    public static Guid UserId(this ClaimsPrincipal user) =>
        Guid.TryParse(user.FindFirstValue(JwtRegisteredClaimNames.Sub), out var id) ? id : Guid.Empty;
}
