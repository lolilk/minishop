namespace MiniShop.Application.Features.Orders;

/// <summary>
/// Số điện thoại di động Việt Nam của người nhận hàng. Nhận các cách viết thường gặp — <c>0901234567</c>,
/// <c>+84 901 234 567</c>, <c>84901234567</c>, <c>090.123.4567</c>, <c>090-123-4567</c> — và chuẩn hoá về dạng nội
/// địa 10 chữ số <c>0xxxxxxxxx</c> để lưu và hiển thị thống nhất.
/// </summary>
/// <remarks>
/// Đầu số di động hiện hành (sau đợt chuyển 11 → 10 số năm 2018): 03[2-9], 05[25689], 07[06-9], 08[1-9], 09x. Số cố
/// định và đầu số lạ bị từ chối: shipper COD cần gọi được di động. FE (Zod) dùng cùng biểu thức sau khi bỏ khoảng
/// trắng/dấu chấm/gạch: <c>^(?:\+?84|0)(3[2-9]|5[25689]|7[06-9]|8[1-9]|9\d)\d{7}$</c>.
/// </remarks>
public static class VietnamesePhoneNumber
{
    /// <summary>Độ dài tối đa của chuỗi nhập (kể cả khoảng trắng/dấu ngăn cách) — chặn chuỗi rác dài trước khi xử lý.</summary>
    public const int MaxInputLength = 20;

    /// <summary>Thông báo lỗi dùng chung cho validator.</summary>
    public const string InvalidMessage = "Số điện thoại không hợp lệ. Nhập số di động Việt Nam, ví dụ 0901234567 hoặc +84901234567.";

    private const int _nationalDigits = 9; // sau số 0 / mã quốc gia 84

    /// <summary>Chuẩn hoá về <c>0xxxxxxxxx</c>; <c>false</c> nếu không phải số di động Việt Nam hợp lệ.</summary>
    public static bool TryNormalize(string? raw, out string normalized)
    {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(raw) || raw.Length > MaxInputLength)
        {
            return false;
        }

        var compact = string.Concat(raw.Where(c => c is not (' ' or '.' or '-')));
        var national = compact switch
        {
            ['+', '8', '4', .. var rest] => rest,
            ['8', '4', .. var rest] when rest.Length == _nationalDigits => rest,
            ['0', .. var rest] => rest,
            _ => null,
        };

        if (national is not { Length: _nationalDigits } || !national.All(char.IsAsciiDigit) || !HasMobilePrefix(national))
        {
            return false;
        }

        normalized = "0" + national;
        return true;
    }

    /// <summary>Như <see cref="TryNormalize"/> nhưng ném khi không hợp lệ (handler gọi sau khi validator đã chặn).</summary>
    public static string Normalize(string raw) =>
        TryNormalize(raw, out var normalized)
            ? normalized
            : throw new ArgumentException("Phone number is not a valid Vietnamese mobile number.", nameof(raw));

    private static bool HasMobilePrefix(string national) => (national[0], national[1]) switch
    {
        ('3', >= '2' and <= '9') => true,
        ('5', '2' or '5' or '6' or '8' or '9') => true,
        ('7', '0' or (>= '6' and <= '9')) => true,
        ('8', >= '1' and <= '9') => true,
        ('9', _) => true,
        _ => false,
    };
}
