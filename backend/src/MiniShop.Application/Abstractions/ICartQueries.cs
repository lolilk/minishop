using MiniShop.Application.Features.ShoppingCart;

namespace MiniShop.Application.Abstractions;

/// <summary>
/// Phía đọc sản phẩm cho giỏ hàng (F8, F9). Khác <see cref="ICatalogQueries"/>: đọc THẲNG DB (không qua cache — dữ liệu cũ
/// ở giỏ là bug) và trả cả sản phẩm đang ẩn hoặc đã xoá mềm kèm cờ <see cref="CartProductDto.IsAvailable"/>, để giỏ hiện
/// được dòng "không còn bán" thay vì lặng lẽ mất dòng (Quy tắc 3).
/// </summary>
public interface ICartQueries
{
    /// <summary>Thông tin hiện hành của các sản phẩm trong <paramref name="productIds"/>; id không tồn tại thì vắng mặt.</summary>
    Task<IReadOnlyList<CartProductDto>> GetProductsAsync(IReadOnlyCollection<Guid> productIds, CancellationToken cancellationToken);
}
