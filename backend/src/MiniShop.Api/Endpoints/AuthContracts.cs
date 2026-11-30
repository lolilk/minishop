namespace MiniShop.Api.Endpoints;

/// <summary>Đăng ký tài khoản khách.</summary>
public sealed record RegisterRequest
{
    /// <summary>Họ tên (tối đa 100 ký tự).</summary>
    public required string FullName { get; init; }

    /// <summary>Email đăng nhập, duy nhất.</summary>
    public required string Email { get; init; }

    /// <summary>Mật khẩu: tối thiểu 8 ký tự, có chữ hoa, chữ thường, chữ số và ký tự đặc biệt.</summary>
    public required string Password { get; init; }
}

/// <summary>Nhập mã OTP đã gửi tới email để hoàn tất đăng ký.</summary>
public sealed record VerifyRegistrationRequest
{
    /// <summary>Email đã dùng ở bước đăng ký.</summary>
    public required string Email { get; init; }

    /// <summary>Mã 6 chữ số trong email.</summary>
    public required string Otp { get; init; }
}

/// <summary>Gửi lại mã OTP cho đăng ký đang chờ.</summary>
public sealed record ResendRegistrationCodeRequest
{
    public required string Email { get; init; }
}

/// <summary>
/// Đăng ký đang chờ xác thực email: mã đã gửi, CHƯA có tài khoản. Gọi <c>/auth/register/verify</c> với mã trong email.
/// </summary>
/// <param name="Email">Email nhận mã (đã chuẩn hoá chữ thường).</param>
/// <param name="ExpiresAt">Mã hết hạn lúc này; quá hạn thì phải đăng ký lại.</param>
/// <param name="ResendAvailableAt">Từ lúc này mới được gọi <c>/auth/register/resend</c>.</param>
public sealed record RegistrationPendingResponse(string Email, DateTimeOffset ExpiresAt, DateTimeOffset ResendAvailableAt);

/// <summary>Đăng nhập bằng email + mật khẩu.</summary>
public sealed record LoginRequest
{
    public required string Email { get; init; }

    public required string Password { get; init; }
}

/// <summary>Thông tin người dùng hiện tại.</summary>
/// <param name="Id">Id người dùng (trùng claim <c>sub</c> của access token).</param>
/// <param name="Email">Email đăng nhập.</param>
/// <param name="FullName">Họ tên.</param>
/// <param name="Roles">Role: <c>Admin</c> và/hoặc <c>Customer</c>.</param>
public sealed record AuthUserResponse(Guid Id, string Email, string FullName, IReadOnlyList<string> Roles);

/// <summary>
/// Access token trả trong body (SPA giữ trong bộ nhớ). Refresh token KHÔNG có ở đây: nằm trong cookie HttpOnly
/// <c>ms_refresh</c> (Path=/api/v1/auth).
/// </summary>
/// <param name="AccessToken">JWT, gửi kèm header <c>Authorization: Bearer …</c>.</param>
/// <param name="TokenType">Luôn là <c>Bearer</c>.</param>
/// <param name="ExpiresAt">Thời điểm access token hết hạn (15 phút sau khi phát).</param>
/// <param name="User">Người dùng đã đăng nhập.</param>
public sealed record AuthTokenResponse(string AccessToken, string TokenType, DateTimeOffset ExpiresAt, AuthUserResponse User);
