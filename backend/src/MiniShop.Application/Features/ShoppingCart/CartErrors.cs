using MiniShop.Domain.Common;

namespace MiniShop.Application.Features.ShoppingCart;

/// <summary>
/// Lỗi nghiệp vụ của giỏ phụ thuộc trạng thái giỏ hiện tại → 409 kèm <c>code</c> ổn định (FE rẽ nhánh theo code,
/// message tiếng Việt hiện thẳng). Lỗi dữ liệu đầu vào (số lượng ngoài 1–99) là 400 từ validator.
/// </summary>
public static class CartErrors
{
    public const string LineLimitCode = "cart.line_limit";
    public const string QuantityLimitCode = "cart.quantity_limit";

    /// <summary>Redis của giỏ không tới được → 503.</summary>
    public const string UnavailableCode = "cart.unavailable";

    public const string UnavailableMessage = "Giỏ hàng tạm thời không khả dụng, vui lòng thử lại sau.";

    public static DomainException LineLimitReached() =>
        new(LineLimitCode, $"Giỏ hàng tối đa {CartRules.MaxLines} sản phẩm khác nhau. Hãy bỏ bớt sản phẩm trước khi thêm.");

    public static DomainException QuantityLimitExceeded(int currentQuantity) =>
        new(QuantityLimitCode, $"Mỗi sản phẩm tối đa {CartRules.MaxQuantityPerLine} cái (giỏ đang có {currentQuantity}).");
}
