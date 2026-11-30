using System.Globalization;
using MiniShop.Application.Abstractions;
using MiniShop.Application.Common;

namespace MiniShop.Application.Features.Auth;

/// <summary>Kết quả của bước "gửi mã": email nhận mã, mã hết hạn lúc nào, khi nào được gửi lại.</summary>
public sealed record RegistrationPending(string Email, DateTimeOffset ExpiresAt, DateTimeOffset ResendAvailableAt);

/// <summary>Mã lỗi ổn định và thông báo của luồng đăng ký có xác thực email.</summary>
public static class RegistrationErrors
{
    /// <summary>Không còn đăng ký chờ (hết hạn, đã dùng, hoặc chưa từng đăng ký) → FE quay về bước nhập thông tin.</summary>
    public const string ExpiredCode = "auth.registration_expired";
    public const string ExpiredMessage = "Mã xác thực đã hết hạn hoặc không còn hiệu lực. Vui lòng đăng ký lại.";

    /// <summary>Nhập sai quá số lần cho phép → đăng ký chờ đã bị huỷ.</summary>
    public const string AttemptsExceededCode = "auth.otp_attempts_exceeded";
    public const string AttemptsExceededMessage = "Bạn đã nhập sai mã quá nhiều lần. Vui lòng đăng ký lại.";

    /// <summary>Gửi lại mã khi chưa hết thời gian chờ.</summary>
    public const string ResendTooSoonCode = "auth.otp_resend_too_soon";

    public static string ResendTooSoonMessage(TimeSpan wait) =>
        string.Create(CultureInfo.InvariantCulture, $"Vui lòng chờ {Math.Ceiling(wait.TotalSeconds)} giây rồi gửi lại mã.");

    public static string WrongCodeMessage(int remaining) =>
        string.Create(CultureInfo.InvariantCulture, $"Mã xác thực không đúng. Bạn còn {remaining} lần thử.");
}

/// <summary>Phần dùng chung của "đăng ký" và "gửi lại mã": sinh mã mới, gửi email, rồi mới lưu đăng ký chờ.</summary>
internal static class RegistrationOtp
{
    /// <summary>Email đã chuẩn hoá: khoá của kho đăng ký chờ và cũng là email của tài khoản sẽ tạo.</summary>
    public static string NormalizeEmail(string email) => email.Trim().ToLowerInvariant();

    /// <summary>Còn trong thời gian chờ gửi lại → 429 kèm số giây phải chờ.</summary>
    public static void EnsureResendAllowed(PendingRegistration? existing, DateTimeOffset now)
    {
        if (existing is not null && now < existing.ResendAvailableAt)
        {
            var wait = existing.ResendAvailableAt - now;
            throw new TooManyRequestsException(
                RegistrationErrors.ResendTooSoonCode, RegistrationErrors.ResendTooSoonMessage(wait), wait);
        }
    }

    /// <summary>
    /// Gửi email TRƯỚC, lưu SAU: SMTP lỗi (503) thì kho không đổi — không có đăng ký chờ nào mà người dùng không nhận được
    /// mã, và mã cũ (nếu có) vẫn dùng được. Lưu đè làm mã cũ mất hiệu lực và đặt lại số lần nhập sai.
    /// </summary>
    public static async Task<RegistrationPending> IssueAsync(
        string email,
        string fullName,
        string passwordHash,
        IPendingRegistrationStore store,
        IEmailSender emailSender,
        RegistrationOtpSettings settings,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var code = RegistrationCode.Generate();
        var pending = new PendingRegistration(
            email,
            fullName,
            passwordHash,
            RegistrationCode.Hash(email, code),
            now + settings.CodeLifetime,
            now + settings.ResendCooldown);

        await emailSender.SendAsync(RegistrationEmail.Create(email, fullName, code, settings.CodeLifetime), cancellationToken);
        await store.SaveAsync(pending, cancellationToken);

        return new RegistrationPending(email, pending.ExpiresAt, pending.ResendAvailableAt);
    }
}

/// <summary>Nội dung email chứa mã xác thực (tiếng Việt, văn bản thuần + HTML đơn giản).</summary>
internal static class RegistrationEmail
{
    public const string Subject = "Mã xác thực đăng ký MiniShop";

    public static EmailMessage Create(string to, string fullName, string code, TimeSpan lifetime)
    {
        var minutes = ((int)Math.Ceiling(lifetime.TotalMinutes)).ToString(CultureInfo.InvariantCulture);
        var text =
            $"""
            Xin chào {fullName},

            Mã xác thực đăng ký tài khoản MiniShop của bạn là: {code}

            Mã có hiệu lực trong {minutes} phút. Không chia sẻ mã này với bất kỳ ai.
            Nếu bạn không đăng ký tài khoản, hãy bỏ qua email này — tài khoản sẽ không được tạo.
            """;
        var safeName = System.Net.WebUtility.HtmlEncode(fullName);
        var html =
            $"""
            <p>Xin chào {safeName},</p>
            <p>Mã xác thực đăng ký tài khoản MiniShop của bạn là:</p>
            <p style="font-size:28px;font-weight:bold;letter-spacing:6px">{code}</p>
            <p>Mã có hiệu lực trong {minutes} phút. Không chia sẻ mã này với bất kỳ ai.</p>
            <p>Nếu bạn không đăng ký tài khoản, hãy bỏ qua email này — tài khoản sẽ không được tạo.</p>
            """;
        return new EmailMessage(to, Subject, text, html);
    }
}
