namespace MiniShop.Infrastructure.Identity;

/// <summary>
/// Một refresh token đã phát. Chỉ lưu <see cref="TokenHash"/> (SHA-256 hex của token gốc) — lộ DB không dùng lại
/// được token. Token đủ entropy (512 bit ngẫu nhiên) nên không cần salt/PBKDF2 như mật khẩu.
/// </summary>
/// <remarks>
/// Thiết kế sẵn cho T2.3: xoay vòng đặt <see cref="RevokedAt"/> + <see cref="ReplacedByHash"/> cho token cũ và phát
/// token mới cùng <see cref="FamilyId"/>; token đã thu hồi mà bị dùng lại → thu hồi cả family.
/// </remarks>
public sealed class RefreshToken
{
    /// <summary>SHA-256 = 32 byte = 64 ký tự hex.</summary>
    public const int HashLength = 64;

    public Guid Id { get; init; } = Guid.CreateVersion7();

    public Guid UserId { get; init; }

    /// <summary>Chuỗi phiên: mọi token sinh ra từ cùng một lần đăng nhập.</summary>
    public Guid FamilyId { get; init; }

    public string TokenHash { get; init; } = string.Empty;

    public DateTimeOffset CreatedAt { get; init; }

    public DateTimeOffset ExpiresAt { get; init; }

    public DateTimeOffset? RevokedAt { get; set; }

    /// <summary>Hash của token thay thế khi xoay vòng (T2.3); <c>null</c> nếu thu hồi do đăng xuất/reuse.</summary>
    public string? ReplacedByHash { get; set; }
}
