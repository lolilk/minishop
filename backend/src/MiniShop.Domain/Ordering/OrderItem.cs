using MiniShop.Domain.Common;
using MiniShop.Domain.ValueObjects;

namespace MiniShop.Domain.Ordering;

/// <summary>
/// Dòng đơn hàng. Quy tắc 1: <see cref="ProductName"/> và <see cref="UnitPrice"/> là snapshot lúc đặt,
/// không đổi khi admin sửa sản phẩm. Chỉ tạo/sửa qua <see cref="Order"/>.
/// </summary>
public sealed class OrderItem : Entity<Guid>
{
    private OrderItem() { } // EF Core

    public Guid ProductId { get; private set; }
    public string ProductName { get; private set; } = default!;
    public Money UnitPrice { get; private set; }
    public int Quantity { get; private set; }

    public Money LineTotal => UnitPrice.Multiply(Quantity);

    internal static OrderItem Create(Guid productId, string productName, Money unitPrice, int quantity) =>
        quantity <= 0
            ? throw new DomainException("order.invalid_quantity", "Quantity must be positive.")
            : new OrderItem
            {
                Id = Guid.CreateVersion7(),
                ProductId = productId,
                ProductName = productName,
                UnitPrice = unitPrice,
                Quantity = quantity,
            };
}
