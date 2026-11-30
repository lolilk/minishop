namespace MiniShop.Application.Abstractions;

/// <summary>Phát access token (JWT) ngắn hạn cho người dùng đã xác thực.</summary>
public interface ITokenService
{
    /// <summary>JWT ký HMAC, sống theo cấu hình (mặc định 15 phút), chỉ chứa claim cần thiết (<c>sub</c>, <c>role</c>).</summary>
    AccessToken CreateAccessToken(AuthenticatedUser user);
}

/// <summary>Access token và thời điểm hết hạn.</summary>
public sealed record AccessToken(string Token, DateTimeOffset ExpiresAt)
{
    public override string ToString() => $"{nameof(AccessToken)} {{ ExpiresAt = {ExpiresAt:O} }}"; // không in token
}
