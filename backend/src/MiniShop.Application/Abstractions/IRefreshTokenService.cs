namespace MiniShop.Application.Abstractions;

/// <summary>
/// Refresh token: chuỗi ngẫu nhiên đủ entropy, DB chỉ lưu SHA-256 hash. Mỗi lần đăng nhập mở một "family" mới
/// (chuỗi token sinh ra từ cùng một lần login); mỗi lần refresh thu hồi token cũ và phát token mới cùng family.
/// </summary>
public interface IRefreshTokenService
{
    /// <summary>Tạo refresh token mới (family mới) cho người dùng và lưu hash. Token gốc chỉ trả về một lần.</summary>
    Task<IssuedRefreshToken> IssueAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>
    /// Xoay vòng nguyên tử: thu hồi <paramref name="token"/> và phát token mới cùng family. Trả <c>null</c> khi token
    /// không tồn tại, đã hết hạn hoặc đã bị thu hồi. Token đã thu hồi mà bị dùng lại (kể cả thua cuộc đua với một
    /// request refresh song song) được coi là reuse: thu hồi toàn bộ family.
    /// </summary>
    Task<RotatedRefreshToken?> RotateAsync(string token, CancellationToken cancellationToken);

    /// <summary>
    /// Thu hồi mọi token còn hiệu lực cùng family với <paramref name="token"/> (đăng xuất phiên đó). Token lạ thì
    /// không làm gì — idempotent.
    /// </summary>
    Task RevokeFamilyAsync(string token, CancellationToken cancellationToken);
}

/// <summary>Refresh token dạng gốc (chỉ để đặt vào cookie) và thời điểm hết hạn.</summary>
public sealed record IssuedRefreshToken(string Token, DateTimeOffset ExpiresAt)
{
    public override string ToString() => $"{nameof(IssuedRefreshToken)} {{ ExpiresAt = {ExpiresAt:O} }}"; // không in token
}

/// <summary>Kết quả xoay vòng: chủ sở hữu token và token mới (cùng family).</summary>
public sealed record RotatedRefreshToken(Guid UserId, IssuedRefreshToken Token);
