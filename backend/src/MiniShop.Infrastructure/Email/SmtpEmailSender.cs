using System.Net;
using System.Net.Mail;
using System.Net.Mime;
using System.Net.Sockets;
using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MiniShop.Application.Abstractions;
using MiniShop.Application.Common;

namespace MiniShop.Infrastructure.Email;

/// <summary>
/// <see cref="IEmailSender"/> qua <see cref="SmtpClient"/> của BCL (không thêm package). Mỗi email một client (SmtpClient
/// không an toàn đa luồng). Lỗi SMTP/mạng → <see cref="ServiceUnavailableException"/> (503 <c>email.unavailable</c>);
/// log chỉ ghi loại lỗi, không ghi nội dung (có mã OTP).
/// </summary>
/// <remarks>
/// Microsoft khuyên MailKit cho ứng dụng mới vì SmtpClient không hỗ trợ đủ giao thức hiện đại (OAuth2, nhiều kiểu TLS).
/// Với Mailpit và SMTP có STARTTLS + user/password (đủ cho đề bài) SmtpClient chạy tốt; đổi sang MailKit chỉ chạm lớp này.
/// </remarks>
internal sealed partial class SmtpEmailSender(IOptions<SmtpOptions> options, ILogger<SmtpEmailSender> logger) : IEmailSender
{
    public const string UnavailableCode = "email.unavailable";
    public const string UnavailableMessage = "Không gửi được email xác thực lúc này, vui lòng thử lại sau.";

    public async Task SendAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        var smtp = options.Value;

        using var mail = new MailMessage
        {
            From = new MailAddress(smtp.FromAddress, smtp.FromName, Encoding.UTF8),
            Subject = message.Subject,
            SubjectEncoding = Encoding.UTF8,
            Body = message.TextBody,
            BodyEncoding = Encoding.UTF8,
            IsBodyHtml = false,
        };
        mail.To.Add(new MailAddress(message.To));
        if (message.HtmlBody is { } html)
        {
            mail.AlternateViews.Add(AlternateView.CreateAlternateViewFromString(html, Encoding.UTF8, MediaTypeNames.Text.Html));
        }

        using var client = new SmtpClient(smtp.Host, smtp.Port)
        {
            EnableSsl = smtp.EnableSsl,
            DeliveryMethod = SmtpDeliveryMethod.Network,
            Timeout = smtp.TimeoutSeconds * 1000,
        };
        if (!string.IsNullOrEmpty(smtp.UserName))
        {
            client.Credentials = new NetworkCredential(smtp.UserName, smtp.Password);
        }

        try
        {
            await client.SendMailAsync(mail, cancellationToken);
        }
        catch (Exception ex) when (ex is SmtpException or SocketException or IOException or InvalidOperationException)
        {
            LogSendFailed(logger, ex.GetType().Name);
            throw new ServiceUnavailableException(UnavailableCode, UnavailableMessage, ex);
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Sending email failed ({ExceptionType})")]
    private static partial void LogSendFailed(ILogger logger, string exceptionType);
}
