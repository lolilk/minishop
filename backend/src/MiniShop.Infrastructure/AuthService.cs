using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using MiniShop.Application;
using MiniShop.Domain;

namespace MiniShop.Infrastructure;

public sealed class JwtOptions
{
    public string Issuer { get; set; } = "minishop";
    public string Audience { get; set; } = "minishop";
    public string Key { get; set; } = string.Empty; // ≥ 32 ký tự, đặt bằng biến môi trường Jwt__Key
    public int AccessTokenMinutes { get; set; } = 15;
    public int RefreshTokenDays { get; set; } = 7;
}

internal sealed class AuthService(UserManager<AppUser> users, AppDbContext db, IOptions<JwtOptions> options) : IAuthService
{
    private readonly JwtOptions _jwt = options.Value;

    public async Task<UserDto> RegisterAsync(string fullName, Email email, string password, CancellationToken ct)
    {
        if (await users.FindByEmailAsync(email.Value) is not null) throw Guard.FieldError("email", "Email đã được sử dụng.");
        var user = new AppUser { UserName = email.Value, Email = email.Value, FullName = fullName };
        var created = await users.CreateAsync(user, password); // Identity băm mật khẩu
        if (!created.Succeeded) throw Guard.FieldError("password", string.Join(" ", created.Errors.Select(e => e.Description)));
        await users.AddToRoleAsync(user, Roles.Customer);
        return new UserDto(user.Id, user.Email!, user.FullName, [Roles.Customer]);
    }

    public async Task<AuthResult> LoginAsync(Email email, string password, CancellationToken ct)
    {
        var user = await users.FindByEmailAsync(email.Value);
        if (user is null || !await users.CheckPasswordAsync(user, password))
        {
            throw new UnauthorizedException("Email hoặc mật khẩu không đúng.");
        }
        return await IssueAsync(user, ct);
    }

    public async Task<AuthResult> RefreshAsync(string refreshToken, CancellationToken ct)
    {
        var hash = Hash(refreshToken);
        var stored = await db.RefreshTokens.FirstOrDefaultAsync(t => t.TokenHash == hash, ct);
        if (stored is null || stored.RevokedAt is not null || stored.ExpiresAt <= DateTimeOffset.UtcNow)
        {
            throw new UnauthorizedException("Phiên đăng nhập đã hết hạn.");
        }
        stored.RevokedAt = DateTimeOffset.UtcNow; // xoay vòng: token cũ hết dùng được
        var user = await users.FindByIdAsync(stored.UserId.ToString()) ?? throw new UnauthorizedException("Phiên đăng nhập đã hết hạn.");
        return await IssueAsync(user, ct);
    }

    public async Task LogoutAsync(string? refreshToken, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(refreshToken)) return;
        var hash = Hash(refreshToken);
        var stored = await db.RefreshTokens.FirstOrDefaultAsync(t => t.TokenHash == hash, ct);
        if (stored is { RevokedAt: null })
        {
            stored.RevokedAt = DateTimeOffset.UtcNow; // thu hồi khi đăng xuất
            await db.SaveChangesAsync(ct);
        }
    }

    public async Task<UserDto?> GetUserAsync(Guid userId, CancellationToken ct)
    {
        var user = await users.FindByIdAsync(userId.ToString());
        return user is null ? null : new UserDto(user.Id, user.Email!, user.FullName, [.. await users.GetRolesAsync(user)]);
    }

    private async Task<AuthResult> IssueAsync(AppUser user, CancellationToken ct)
    {
        var roles = await users.GetRolesAsync(user);
        var now = DateTimeOffset.UtcNow;
        var accessExpires = now.AddMinutes(_jwt.AccessTokenMinutes);
        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, user.Id.ToString()),
            new(JwtRegisteredClaimNames.Email, user.Email!),
            new(JwtRegisteredClaimNames.Name, user.FullName),
        };
        claims.AddRange(roles.Select(r => new Claim(ClaimTypes.Role, r)));
        var accessToken = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = _jwt.Issuer,
            Audience = _jwt.Audience,
            Subject = new ClaimsIdentity(claims),
            Expires = accessExpires.UtcDateTime,
            SigningCredentials = new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_jwt.Key)), SecurityAlgorithms.HmacSha256),
        });

        var refreshToken = Base64UrlEncoder.Encode(RandomNumberGenerator.GetBytes(32));
        var refreshExpires = now.AddDays(_jwt.RefreshTokenDays);
        db.RefreshTokens.Add(new RefreshToken { UserId = user.Id, TokenHash = Hash(refreshToken), ExpiresAt = refreshExpires });
        await db.SaveChangesAsync(ct);

        return new AuthResult(accessToken, accessExpires, refreshToken, refreshExpires,
            new UserDto(user.Id, user.Email!, user.FullName, [.. roles]));
    }

    private static string Hash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
}
