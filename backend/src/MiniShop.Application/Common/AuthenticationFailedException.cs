namespace MiniShop.Application.Common;

/// <summary>
/// Không xác thực được (sai thông tin đăng nhập, tài khoản bị khoá tạm, refresh token không hợp lệ...).
/// Tầng Api map thành 401 với thông báo chung, không nói rõ lý do để không lộ email nào đã đăng ký.
/// </summary>
public sealed class AuthenticationFailedException(string code = AuthenticationFailedException.InvalidCredentials)
    : Exception("Authentication failed.")
{
    /// <summary>Sai email/mật khẩu hoặc tài khoản đang bị khoá.</summary>
    public const string InvalidCredentials = "auth.invalid_credentials";

    /// <summary>
    /// Refresh token thiếu, lạ, hết hạn, đã thu hồi (đăng xuất/reuse) hoặc chủ token không còn hợp lệ.
    /// FE coi là hết phiên và chuyển về đăng nhập.
    /// </summary>
    public const string InvalidRefreshToken = "auth.invalid_refresh_token";

    /// <summary>Mã ổn định cho FE (không dựa vào text).</summary>
    public string Code { get; } = code;
}
