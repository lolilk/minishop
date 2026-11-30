namespace MiniShop.Application.Abstractions;

/// <summary>
/// Gửi email giao dịch (mã xác thực đăng ký). Infrastructure gửi qua SMTP; máy không gửi được thì ném
/// <see cref="Common.ServiceUnavailableException"/> (Api trả 503), không để lộ exception của thư viện mail.
/// </summary>
public interface IEmailSender
{
    Task SendAsync(EmailMessage message, CancellationToken cancellationToken);
}

/// <summary>Một email văn bản thuần (kèm bản HTML tuỳ chọn).</summary>
public sealed record EmailMessage(string To, string Subject, string TextBody, string? HtmlBody = null)
{
    public override string ToString() => $"{nameof(EmailMessage)} {{ Subject = {Subject} }}"; // body chứa OTP
}
