using MiniShop.Application.Common;
using MiniShop.Domain.Common;

namespace MiniShop.Application.Features.Orders;

/// <summary>
/// Lỗi nghiệp vụ của đặt hàng, có <c>code</c> ổn định để FE rẽ nhánh (message tiếng Việt hiện thẳng cho khách).
/// </summary>
public static class OrderErrors
{
    /// <summary>Giỏ trống → 400 (lỗi của chính request: không có gì để đặt).</summary>
    public const string EmptyCartCode = "order.empty_cart";

    /// <summary>
    /// Giỏ có sản phẩm đã bị ẩn hoặc xoá sau khi thêm (Quy tắc 3) → 409; trùng mã với lỗi của <c>Order.Create</c>.
    /// Giỏ được GIỮ NGUYÊN để khách thấy dòng <c>unavailable</c> và tự bỏ.
    /// </summary>
    public const string ProductUnavailableCode = "order.product_unavailable";

    /// <summary>Một request đặt hàng khác của cùng khách đang chạy (bấm hai lần) → 409.</summary>
    public const string CheckoutInProgressCode = "order.checkout_in_progress";

    public static InvalidRequestException EmptyCart() =>
        new(EmptyCartCode, "Giỏ hàng đang trống. Hãy thêm sản phẩm trước khi đặt hàng.");

    public static DomainException ProductUnavailable(Exception? innerException = null)
    {
        const string message =
            "Giỏ hàng có sản phẩm đã ngừng bán. Vui lòng bỏ các sản phẩm đó khỏi giỏ rồi đặt hàng lại.";
        return innerException is null
            ? new DomainException(ProductUnavailableCode, message)
            : new DomainException(ProductUnavailableCode, message, innerException);
    }

    public static DomainException CheckoutInProgress() =>
        new(CheckoutInProgressCode, "Đơn hàng của bạn đang được xử lý. Vui lòng đợi trong giây lát.");
}
