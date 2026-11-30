using MiniShop.Domain.Catalog;
using MiniShop.Domain.ValueObjects;

namespace MiniShop.Domain.Ordering;

/// <summary>
/// Đầu vào cho <see cref="Order.Create"/>: ảnh chụp sản phẩm đọc từ DB lúc đặt + số lượng khách chọn.
/// Không giữ tham chiếu tới <see cref="Product"/> để Order không phụ thuộc aggregate khác.
/// </summary>
/// <remarks>
/// Constructor và init là <c>internal</c>: code ngoài Domain chỉ tạo được qua <see cref="From"/>,
/// nên không thể tự dựng dòng với giá tuỳ ý hoặc "giả" cờ hiện/xoá (bảo vệ R1, R3).
/// </remarks>
public sealed record OrderLine
{
    internal OrderLine(Guid productId, string productName, Money unitPrice, int quantity, bool isVisible, bool isDeleted)
    {
        ProductId = productId;
        ProductName = productName;
        UnitPrice = unitPrice;
        Quantity = quantity;
        IsVisible = isVisible;
        IsDeleted = isDeleted;
    }

    /// <summary>Id sản phẩm.</summary>
    public Guid ProductId { get; internal init; }

    /// <summary>Tên sản phẩm lúc đặt.</summary>
    public string ProductName { get; internal init; }

    /// <summary>Giá sản phẩm lúc đặt.</summary>
    public Money UnitPrice { get; internal init; }

    /// <summary>Số lượng khách chọn.</summary>
    public int Quantity { get; internal init; }

    /// <summary>Sản phẩm đang hiện hay không.</summary>
    public bool IsVisible { get; internal init; }

    /// <summary>Sản phẩm đã bị xoá mềm hay chưa.</summary>
    public bool IsDeleted { get; internal init; }

    /// <summary>Quy tắc 3: chỉ đặt được sản phẩm đang hiện và chưa bị xoá.</summary>
    public bool IsAvailableForSale => IsVisible && !IsDeleted;

    /// <summary>Chụp tên, giá và cờ ẩn/xoá hiện tại của sản phẩm.</summary>
    public static OrderLine From(Product product, int quantity)
    {
        ArgumentNullException.ThrowIfNull(product);
        return new(product.Id, product.Name, product.Price, quantity, product.IsVisible, product.IsDeleted);
    }
}
