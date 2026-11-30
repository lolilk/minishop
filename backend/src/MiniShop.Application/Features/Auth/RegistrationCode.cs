using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace MiniShop.Application.Features.Auth;

/// <summary>
/// Mã OTP 6 chữ số cho bước xác thực email khi đăng ký. Sinh bằng <see cref="RandomNumberGenerator"/> (CSPRNG), lưu
/// dưới dạng <c>salt:HMAC-SHA256(salt, email:mã)</c> nên đọc được kho cũng không thấy mã gốc; so sánh bằng
/// <see cref="CryptographicOperations.FixedTimeEquals"/> để không lộ mã qua thời gian phản hồi.
/// </summary>
/// <remarks>
/// Không gian 10^6 mã nhỏ, nên hash KHÔNG thay cho giới hạn số lần thử: chống dò nằm ở
/// <see cref="RegistrationOtpSettings.MaxFailedAttempts"/> + TTL ngắn + rate limit theo IP.
/// </remarks>
public static class RegistrationCode
{
    public const int Length = 6;

    private const int _saltBytes = 16;

    public static string Generate() =>
        RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6", CultureInfo.InvariantCulture);

    public static string Hash(string email, string code)
    {
        var salt = RandomNumberGenerator.GetBytes(_saltBytes);
        return Convert.ToHexString(salt) + ":" + Convert.ToHexString(Mac(salt, email, code));
    }

    public static bool Verify(string email, string code, string storedHash)
    {
        var separator = storedHash.IndexOf(':', StringComparison.Ordinal);
        if (separator <= 0)
        {
            return false;
        }

        byte[] salt, expected;
        try
        {
            salt = Convert.FromHexString(storedHash.AsSpan(0, separator));
            expected = Convert.FromHexString(storedHash.AsSpan(separator + 1));
        }
        catch (FormatException)
        {
            return false;
        }

        return CryptographicOperations.FixedTimeEquals(Mac(salt, email, code), expected);
    }

    /// <summary>Đúng 6 chữ số ASCII (không nhận chữ số Unicode khác như '٣').</summary>
    public static bool IsWellFormed(string? code) =>
        code is { Length: Length } && code.All(char.IsAsciiDigit);

    private static byte[] Mac(byte[] salt, string email, string code) =>
        HMACSHA256.HashData(salt, Encoding.UTF8.GetBytes(email + ":" + code));
}
