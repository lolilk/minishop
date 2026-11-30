using System.ComponentModel.DataAnnotations;

namespace MiniShop.Infrastructure.Email;

/// <summary>
/// Máy chủ SMTP gửi email giao dịch (section <c>Smtp</c>). Dev/compose trỏ vào Mailpit (bắt mọi email, xem ở
/// http://localhost:8025); triển khai thật trỏ vào SMTP của nhà cung cấp (bật <see cref="EnableSsl"/>, có tài khoản).
/// Kiểm lúc khởi động: thiếu <see cref="Host"/> thì app dừng (không có email thì không đăng ký được).
/// </summary>
public sealed class SmtpOptions
{
    public const string SectionName = "Smtp";

    [Required(AllowEmptyStrings = false)]
    public string Host { get; set; } = string.Empty;

    [Range(1, 65535)]
    public int Port { get; set; } = 25;

    /// <summary>STARTTLS. Bắt buộc bật khi gửi qua Internet có tài khoản.</summary>
    public bool EnableSsl { get; set; }

    /// <summary>Trống = không xác thực (Mailpit).</summary>
    public string? UserName { get; set; }

    public string? Password { get; set; }

    [Required(AllowEmptyStrings = false)]
    [EmailAddress]
    public string FromAddress { get; set; } = "no-reply@minishop.local";

    public string FromName { get; set; } = "MiniShop";

    [Range(1, 120)]
    public int TimeoutSeconds { get; set; } = 15;
}
