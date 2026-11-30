using MiniShop.Domain.Ordering;

namespace MiniShop.Application.Features.Orders;

/// <summary>Một dòng trong danh sách "Đơn của tôi".</summary>
/// <param name="Id">Mã đơn.</param>
/// <param name="Status">New | Confirmed | Completed | Cancelled.</param>
/// <param name="Total">Tổng tiền (VND) theo giá đã chốt lúc đặt.</param>
/// <param name="ItemCount">Số dòng sản phẩm.</param>
/// <param name="CreatedAt">Thời điểm đặt.</param>
public sealed record MyOrderSummaryDto(Guid Id, OrderStatus Status, decimal Total, int ItemCount, DateTimeOffset CreatedAt);

/// <summary>Chi tiết đơn của khách. Tên + giá là snapshot lúc đặt (Quy tắc 1).</summary>
/// <param name="Id">Mã đơn.</param>
/// <param name="Status">New | Confirmed | Completed | Cancelled.</param>
/// <param name="Total">Tổng tiền (VND) theo giá đã chốt.</param>
/// <param name="CreatedAt">Thời điểm đặt.</param>
/// <param name="UpdatedAt">Lần đổi trạng thái gần nhất (null nếu chưa đổi).</param>
/// <param name="Shipping">Thông tin giao hàng.</param>
/// <param name="Items">Các dòng của đơn.</param>
/// <param name="CanCancel">Khách còn tự huỷ được không (chỉ khi <c>New</c>).</param>
public sealed record MyOrderDetailDto(
    Guid Id,
    OrderStatus Status,
    decimal Total,
    DateTimeOffset CreatedAt,
    DateTimeOffset? UpdatedAt,
    OrderShippingDto Shipping,
    IReadOnlyList<OrderItemDto> Items,
    bool CanCancel);

/// <summary>Thông tin giao hàng của đơn.</summary>
public sealed record OrderShippingDto(string RecipientName, string Phone, string Address);

/// <summary>Một dòng đơn: tên + đơn giá là snapshot lúc đặt.</summary>
public sealed record OrderItemDto(Guid ProductId, string ProductName, decimal UnitPrice, int Quantity, decimal LineTotal);

/// <summary>Map aggregate → DTO chi tiết (dùng sau khi huỷ, aggregate đã nạp sẵn kèm items).</summary>
public static class OrderDtoMapping
{
    public static MyOrderDetailDto ToMyOrderDetail(this Order order)
    {
        ArgumentNullException.ThrowIfNull(order);
        return new MyOrderDetailDto(
            order.Id,
            order.Status,
            order.Total.Amount,
            order.CreatedAt,
            order.UpdatedAt,
            new OrderShippingDto(order.Shipping.RecipientName, order.Shipping.Phone, order.Shipping.Address),
            [.. order.Items.Select(i => new OrderItemDto(i.ProductId, i.ProductName, i.UnitPrice.Amount, i.Quantity, i.LineTotal.Amount))],
            order.Status == OrderStatus.New);
    }
}
