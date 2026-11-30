using MiniShop.Domain.Common;

namespace MiniShop.Domain.ValueObjects;

/// <summary>Thông tin giao hàng (COD) chụp vào đơn lúc đặt: tên người nhận, số điện thoại, địa chỉ.</summary>
public sealed record ShippingInfo
{
    public const int RecipientNameMaxLength = 100;
    public const int PhoneMaxLength = 16;
    public const int AddressMaxLength = 500;

    private const int _phoneMinDigits = 9;
    private const int _phoneMaxDigits = 15;

    private ShippingInfo(string recipientName, string phone, string address)
    {
        RecipientName = recipientName;
        Phone = phone;
        Address = address;
    }

    public string RecipientName { get; }

    /// <summary>Số điện thoại đã chuẩn hoá: bỏ khoảng trắng, dấu chấm, gạch; chỉ còn chữ số (có thể có '+' đầu).</summary>
    public string Phone { get; }

    public string Address { get; }

    public static ShippingInfo Create(string recipientName, string phone, string address) => new(
        Guard.RequiredText(recipientName, RecipientNameMaxLength, "shipping.invalid_name", "Recipient name"),
        NormalizePhone(phone),
        Guard.RequiredText(address, AddressMaxLength, "shipping.invalid_address", "Address"));

    private static string NormalizePhone(string? raw)
    {
        var phone = string.Concat((raw ?? string.Empty).Where(c => c is not (' ' or '.' or '-')));
        var digits = phone.StartsWith('+') ? phone[1..] : phone;

        return digits.Length is >= _phoneMinDigits and <= _phoneMaxDigits && digits.All(char.IsAsciiDigit)
            ? phone
            : throw new DomainException("shipping.invalid_phone", "Phone number is invalid.");
    }
}
