using System.Text;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using MiniShop.Api.IntegrationTests.Api;

namespace MiniShop.Api.IntegrationTests.Realtime;

/// <summary>Phát JWT giống <c>JwtTokenService</c> (iss/aud/khoá của <see cref="ApiFactory"/>) mà không cần DB.</summary>
internal static class TestJwt
{
    public static string For(Guid userId, string role = "Customer", TimeSpan? lifetime = null)
    {
        var now = DateTime.UtcNow;
        var expires = now.Add(lifetime ?? TimeSpan.FromMinutes(15));
        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = "minishop-api",
            Audience = "minishop-web",
            Claims = new Dictionary<string, object> { ["sub"] = userId.ToString(), ["role"] = role },
            IssuedAt = expires.AddMinutes(-15),
            NotBefore = expires.AddMinutes(-15),
            Expires = expires,
            SigningCredentials = new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(ApiFactory.TestSigningKey)), SecurityAlgorithms.HmacSha256),
        });
    }
}
