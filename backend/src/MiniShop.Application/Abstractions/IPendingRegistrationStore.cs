namespace MiniShop.Application.Abstractions;

/// <summary>
/// Kho "đăng ký chờ xác thực email": dữ liệu đăng ký chỉ nằm ở đây (có hạn) cho tới khi người dùng nhập đúng OTP, nên
/// email không xác thực không bao giờ thành tài khoản rác trong DB. Hết hạn thì kho tự xoá (Redis TTL).
/// Khoá là email đã chuẩn hoá (chữ thường, bỏ khoảng trắng).
/// </summary>
public interface IPendingRegistrationStore
{
    /// <summary>Ghi (đè) đăng ký chờ của email, đặt lại số lần nhập sai về 0; tự xoá lúc <see cref="PendingRegistration.ExpiresAt"/>.</summary>
    Task SaveAsync(PendingRegistration registration, CancellationToken cancellationToken);

    /// <summary>Đăng ký chờ còn hạn của email, <c>null</c> khi không có hoặc đã hết hạn.</summary>
    Task<PendingRegistration?> GetAsync(string email, CancellationToken cancellationToken);

    /// <summary>
    /// Tăng số lần nhập sai (nguyên tử) và trả số mới; <c>null</c> khi đăng ký chờ không còn (không tạo lại khoá).
    /// </summary>
    Task<int?> IncrementFailedAttemptsAsync(string email, CancellationToken cancellationToken);

    /// <summary>
    /// Xoá đăng ký chờ CHỈ KHI mã của nó vẫn là <paramref name="codeHash"/> (nguyên tử). <c>true</c> = request này "giành"
    /// được đăng ký và được phép tạo tài khoản; hai request đúng mã chạy song song chỉ một cái thắng.
    /// </summary>
    Task<bool> TryConsumeAsync(string email, string codeHash, CancellationToken cancellationToken);

    /// <summary>Xoá đăng ký chờ (vd. nhập sai quá số lần cho phép). Không có thì bỏ qua.</summary>
    Task RemoveAsync(string email, CancellationToken cancellationToken);
}

/// <summary>Một đăng ký chờ xác thực. Không chứa mật khẩu hay mã OTP gốc, chỉ có bản băm.</summary>
/// <param name="Email">Email đã chuẩn hoá.</param>
/// <param name="FullName">Họ tên đã trim.</param>
/// <param name="PasswordHash">Mật khẩu đã băm bằng password hasher của Identity.</param>
/// <param name="CodeHash">Mã OTP đã băm (<see cref="Features.Auth.RegistrationCode"/>).</param>
/// <param name="ExpiresAt">Mã (và cả đăng ký chờ) hết hạn lúc này.</param>
/// <param name="ResendAvailableAt">Trước thời điểm này không gửi lại mã (chống spam hộp thư).</param>
/// <param name="FailedAttempts">Số lần nhập sai mã.</param>
public sealed record PendingRegistration(
    string Email,
    string FullName,
    string PasswordHash,
    string CodeHash,
    DateTimeOffset ExpiresAt,
    DateTimeOffset ResendAvailableAt,
    int FailedAttempts = 0)
{
    public override string ToString() => $"{nameof(PendingRegistration)} {{ Email = {Email} }}"; // không in hash
}
