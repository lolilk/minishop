namespace MiniShop.Application.Features.Auth;

/// <summary>
/// Tham số bước xác thực email khi đăng ký (section <c>Registration</c>, Infrastructure bind và kiểm lúc khởi động).
/// </summary>
public sealed class RegistrationOtpSettings
{
    public const string SectionName = "Registration";

    /// <summary>
    /// Bật bước xác thực email bằng mã OTP. Mặc định <c>false</c>: <c>/auth/register</c> tạo tài khoản ngay (201), không
    /// gửi email. <c>true</c>: đăng ký 2 bước (202 → <c>/auth/register/verify</c>), cần SMTP thật.
    /// </summary>
    public bool RequireEmailVerification { get; set; }

    /// <summary>Mã (và đăng ký chờ) sống bao lâu kể từ lần gửi gần nhất. Mặc định 10 phút.</summary>
    public TimeSpan CodeLifetime { get; set; } = TimeSpan.FromMinutes(10);

    /// <summary>Khoảng chờ tối thiểu giữa hai lần gửi mã cho cùng một email. Mặc định 60 giây.</summary>
    public TimeSpan ResendCooldown { get; set; } = TimeSpan.FromSeconds(60);

    /// <summary>Nhập sai bấy nhiêu lần thì huỷ đăng ký chờ, phải đăng ký lại. Mặc định 5.</summary>
    public int MaxFailedAttempts { get; set; } = 5;

    public bool IsValid() =>
        CodeLifetime >= TimeSpan.FromMinutes(1)
        && ResendCooldown >= TimeSpan.Zero
        && ResendCooldown < CodeLifetime
        && MaxFailedAttempts is >= 1 and <= 20;
}
