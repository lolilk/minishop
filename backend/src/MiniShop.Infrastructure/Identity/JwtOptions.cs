using System.ComponentModel.DataAnnotations;
using System.Text;
using Microsoft.IdentityModel.Tokens;

namespace MiniShop.Infrastructure.Identity;

/// <summary>
/// Cấu hình JWT + refresh token (mục <c>Jwt</c>). <see cref="SigningKey"/> là secret: user-secrets/biến môi trường
/// <c>Jwt__SigningKey</c>, chỉ <c>appsettings.Development.json</c> có giá trị dev. Thiếu/sai thì app fail lúc khởi động.
/// </summary>
public sealed class JwtOptions
{
    public const string SectionName = "Jwt";

    [Required]
    public string Issuer { get; init; } = string.Empty;

    [Required]
    public string Audience { get; init; } = string.Empty;

    /// <summary>Khoá HMAC-SHA256, tối thiểu 32 ký tự (256 bit).</summary>
    [Required, MinLength(32)]
    public string SigningKey { get; init; } = string.Empty;

    [Range(1, 60)]
    public int AccessTokenMinutes { get; init; } = 15;

    [Range(1, 30)]
    public int RefreshTokenDays { get; init; } = 7;

    internal SymmetricSecurityKey CreateSigningKey() => new(Encoding.UTF8.GetBytes(SigningKey));
}
