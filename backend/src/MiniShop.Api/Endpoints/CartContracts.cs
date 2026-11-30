namespace MiniShop.Api.Endpoints;

/// <summary>Thêm sản phẩm vào giỏ. Chủ giỏ lấy từ access token, không nhận từ body.</summary>
public sealed record AddCartItemRequest
{
    /// <summary>Sản phẩm đang bán (không có / đang ẩn / đã xoá → 404).</summary>
    public required Guid ProductId { get; init; }

    /// <summary>Số lượng CỘNG THÊM vào dòng sẵn có: 1–99, mặc định 1. Tổng của dòng tối đa 99 (vượt → 409 <c>cart.quantity_limit</c>).</summary>
    public int Quantity { get; init; } = 1;
}

/// <summary>Đặt số lượng cho một dòng đã có trong giỏ.</summary>
public sealed record UpdateCartItemRequest
{
    /// <summary>Số lượng mới: 1–99. Muốn bỏ dòng dùng <c>DELETE /api/v1/cart/items/{productId}</c>.</summary>
    public required int Quantity { get; init; }
}
