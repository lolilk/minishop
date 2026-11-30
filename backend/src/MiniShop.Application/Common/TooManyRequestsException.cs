namespace MiniShop.Application.Common;

/// <summary>
/// Thao tác hợp lệ nhưng gọi lại quá sớm theo quy tắc nghiệp vụ (vd. gửi lại mã OTP trước khi hết thời gian chờ).
/// Khác rate limiter theo IP ở Api: đây là giới hạn theo dữ liệu (theo email). Api trả 429 kèm <c>Retry-After</c> và
/// <see cref="Code"/>.
/// </summary>
public sealed class TooManyRequestsException(string code, string message, TimeSpan retryAfter) : Exception(message)
{
    /// <summary>Mã ổn định cho FE (vd. <c>auth.otp_resend_too_soon</c>).</summary>
    public string Code { get; } = code;

    /// <summary>Thời gian còn phải chờ (Api làm tròn lên thành giây).</summary>
    public TimeSpan RetryAfter { get; } = retryAfter;
}
