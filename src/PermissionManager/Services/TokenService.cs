using System.Security.Claims;
using System.Text;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using PermissionManager.Authorization;
using PermissionManager.Entities;
using PermissionManager.Options;

namespace PermissionManager.Services;

public sealed record TokenResult(string AccessToken, DateTime ExpiresAt);

public interface ITokenService
{
    TokenResult CreateToken(PmUser user, string? sessionId = null);
}

internal sealed class TokenService : ITokenService
{
    private readonly PermissionManagerOptions _options;

    public TokenService(PermissionManagerOptions options)
    {
        _options = options;
    }

    public TokenResult CreateToken(PmUser user, string? sessionId = null)
    {
        var jwt = _options.Jwt;
        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwt.SigningKey));
        var expires = DateTime.UtcNow.AddMinutes(jwt.ExpiryMinutes);

        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = jwt.Issuer,
            Audience = jwt.Audience,
            Expires = expires,
            Subject = new ClaimsIdentity(new[]
            {
                new Claim(PmClaimTypes.UserId, user.Id.ToString()),
                new Claim(PmClaimTypes.UserName, user.UserName),
                new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString())
            }.Concat(sessionId is null ? Array.Empty<Claim>() : new[] { new Claim(PmClaimTypes.SessionId, sessionId) })),
            SigningCredentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256)
        };

        var token = new JsonWebTokenHandler().CreateToken(descriptor);
        return new TokenResult(token, expires);
    }
}
