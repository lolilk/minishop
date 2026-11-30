using System.Security.Claims;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using MiniShop.Application.Abstractions;

namespace MiniShop.Infrastructure.Identity;

/// <summary>
/// Phát JWT HS256. Payload chỉ có <c>sub</c> (user id), <c>role</c> và <c>jti</c> (+ iss/aud/iat/nbf/exp chuẩn):
/// JWT chỉ được Base64 hoá, ai cũng đọc được nên không đưa email/họ tên vào.
/// </summary>
internal sealed class JwtTokenService(IOptions<JwtOptions> options, TimeProvider clock) : ITokenService
{
    private static readonly JsonWebTokenHandler _handler = new();

    public AccessToken CreateAccessToken(AuthenticatedUser user)
    {
        var jwt = options.Value;
        var now = clock.GetUtcNow();
        var expiresAt = now.AddMinutes(jwt.AccessTokenMinutes);

        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, user.Id.ToString()),
            new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString()),
        };
        claims.AddRange(user.Roles.Select(role => new Claim(AuthClaimTypes.Role, role)));

        var token = _handler.CreateToken(new SecurityTokenDescriptor
        {
            Issuer = jwt.Issuer,
            Audience = jwt.Audience,
            Subject = new ClaimsIdentity(claims),
            IssuedAt = now.UtcDateTime,
            NotBefore = now.UtcDateTime,
            Expires = expiresAt.UtcDateTime,
            SigningCredentials = new SigningCredentials(jwt.CreateSigningKey(), SecurityAlgorithms.HmacSha256),
        });

        return new AccessToken(token, expiresAt);
    }
}

/// <summary>Tên claim ngắn trong JWT (không map sang URI dài của WS-Federation khi đọc lại).</summary>
public static class AuthClaimTypes
{
    public const string Subject = JwtRegisteredClaimNames.Sub;
    public const string Role = "role";
}
