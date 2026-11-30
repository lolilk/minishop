namespace MiniShop.Application.Features.ShoppingCart;

/// <summary>Giỏ hàng của khách (F8, F9) — giá là giá HIỆN HÀNH, chỉ để xem; giá chốt khi đặt hàng (Quy tắc 1).</summary>
/// <param name="Items">Các dòng của giỏ.</param>
/// <param name="TotalQuantity">Tổng số lượng mọi dòng (badge trên header), kể cả dòng không còn bán.</param>
/// <param name="Subtotal">Tạm tính (VND) — CHỈ cộng các dòng còn bán.</param>
/// <param name="HasUnavailableItems">Có dòng không còn bán: FE cảnh báo, đặt hàng sẽ bị từ chối tới khi bỏ dòng đó.</param>
public sealed record CartDto(IReadOnlyList<CartItemDto> Items, int TotalQuantity, decimal Subtotal, bool HasUnavailableItems)
{
    public static CartDto Empty { get; } = new([], 0, 0m, HasUnavailableItems: false);
}

/// <summary>Một dòng giỏ hàng.</summary>
/// <param name="ProductId">Id sản phẩm.</param>
/// <param name="Name">Tên hiện hành của sản phẩm.</param>
/// <param name="UnitPrice">Giá hiện hành (VND).</param>
/// <param name="ImageUrl">Đường dẫn ảnh; null khi chưa có ảnh.</param>
/// <param name="Quantity">Số lượng (1–99).</param>
/// <param name="LineTotal">UnitPrice × Quantity.</param>
/// <param name="Unavailable">Sản phẩm đã bị ẩn hoặc xoá sau khi thêm vào giỏ (Quy tắc 3): không đặt được, không tính vào Subtotal.</param>
public sealed record CartItemDto(
    Guid ProductId,
    string Name,
    decimal UnitPrice,
    string? ImageUrl,
    int Quantity,
    decimal LineTotal,
    bool Unavailable);

/// <summary>Thông tin hiện hành của một sản phẩm cho giỏ (gồm cả sản phẩm đang ẩn / đã xoá mềm).</summary>
/// <param name="Id">Id sản phẩm.</param>
/// <param name="Name">Tên hiện hành.</param>
/// <param name="Price">Giá hiện hành (VND).</param>
/// <param name="ImageUrl">Ảnh; null khi chưa có.</param>
/// <param name="IsAvailable">Đang hiện và chưa xoá (Quy tắc 3).</param>
public sealed record CartProductDto(Guid Id, string Name, decimal Price, string? ImageUrl, bool IsAvailable);
