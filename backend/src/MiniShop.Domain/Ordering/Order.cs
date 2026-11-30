using MiniShop.Domain.Catalog;
using MiniShop.Domain.Common;
using MiniShop.Domain.ValueObjects;

namespace MiniShop.Domain.Ordering;

/// <summary>
/// Aggregate đơn hàng. Mọi chuyển trạng thái đi qua method của aggregate:
/// <list type="bullet">
/// <item><c>New</c> → <c>Confirmed</c> (<see cref="Confirm"/>) → <c>Completed</c> (<see cref="Complete"/>)</item>
/// <item><c>New</c> → <c>Cancelled</c> (<see cref="Cancel"/>, <see cref="CancelByCustomer"/>)</item>
/// </list>
/// Chuyển sai luồng ném <see cref="InvalidOrderStateTransitionException"/>; chuyển hợp lệ raise <see cref="OrderStatusChanged"/>.
/// Thời điểm chuyển được truyền vào (Domain không gọi <c>DateTime.UtcNow</c>, để test xác định và đồng hồ nằm ở tầng ngoài).
/// </summary>
public sealed class Order : AuditableAggregateRoot<Guid>
{
    private readonly List<OrderItem> _items = [];

    private Order() { } // EF Core

    public Guid CustomerId { get; private set; }
    public ShippingInfo Shipping { get; private set; } = default!;
    public OrderStatus Status { get; private set; }
    public Money Total { get; private set; }
    public IReadOnlyList<OrderItem> Items => _items.AsReadOnly();

    /// <summary>
    /// Tạo đơn mới ở trạng thái <c>New</c> và raise <see cref="OrderPlaced"/>.
    /// Chặn giỏ rỗng, sản phẩm trùng dòng và sản phẩm ẩn/đã xoá (Quy tắc 3);
    /// snapshot tên + đơn giá vào từng dòng (Quy tắc 1).
    /// </summary>
    public static Order Create(Guid customerId, ShippingInfo shipping, IReadOnlyCollection<OrderLine> lines)
    {
        ArgumentNullException.ThrowIfNull(shipping);
        if (lines is null || lines.Count == 0)
        {
            throw new DomainException("order.empty", "Cannot place an order with an empty cart.");
        }

        var order = new Order
        {
            Id = Guid.CreateVersion7(),
            CustomerId = Guard.RequiredId(customerId, "order.invalid_customer", "Customer"),
            Shipping = shipping,
            Status = OrderStatus.New,
        };

        foreach (var line in lines)
        {
            if (!line.IsAvailableForSale)
            {
                throw new DomainException("order.product_unavailable", $"Product {line.ProductId} is not available.");
            }

            if (order._items.Exists(i => i.ProductId == line.ProductId))
            {
                throw new DomainException("order.duplicate_product", $"Product {line.ProductId} appears more than once.");
            }

            var productName = Guard.RequiredText(line.ProductName, Product.NameMaxLength, "order.invalid_product_name", "Product name");
            order._items.Add(OrderItem.Create(line.ProductId, productName, line.UnitPrice, line.Quantity));
        }

        order.Total = order._items.Aggregate(Money.Zero, (sum, item) => sum.Add(item.LineTotal));
        order.Raise(new OrderPlaced(order.Id, order.CustomerId, order.Total));
        return order;
    }

    /// <summary>Admin xác nhận đơn: <c>New</c> → <c>Confirmed</c>. Raise <see cref="OrderStatusChanged"/>.</summary>
    /// <param name="occurredAt">Thời điểm chuyển (tầng Application lấy từ <see cref="TimeProvider"/>).</param>
    public void Confirm(DateTimeOffset occurredAt) =>
        Transition(OrderTransitions.CanConfirm(Status), OrderStatus.Confirmed, "confirm", occurredAt);

    /// <summary>Admin hoàn thành đơn: <c>Confirmed</c> → <c>Completed</c>. Raise <see cref="OrderStatusChanged"/>.</summary>
    /// <param name="occurredAt">Thời điểm chuyển.</param>
    public void Complete(DateTimeOffset occurredAt) =>
        Transition(OrderTransitions.CanComplete(Status), OrderStatus.Completed, "complete", occurredAt);

    /// <summary>Huỷ đơn (admin). Chỉ khi đơn còn <c>New</c>. Raise <see cref="OrderStatusChanged"/>.</summary>
    /// <param name="occurredAt">Thời điểm chuyển.</param>
    public void Cancel(DateTimeOffset occurredAt) =>
        Transition(OrderTransitions.CanCancel(Status), OrderStatus.Cancelled, "cancel", occurredAt);

    /// <summary>
    /// Khách tự huỷ (Quy tắc 2): phải là chủ đơn (<see cref="OrderNotOwnedException"/> → 404)
    /// và đơn còn <c>New</c> (<see cref="InvalidOrderStateTransitionException"/> → 409).
    /// </summary>
    /// <param name="customerId">Người yêu cầu huỷ (từ JWT).</param>
    /// <param name="occurredAt">Thời điểm chuyển.</param>
    public void CancelByCustomer(Guid customerId, DateTimeOffset occurredAt)
    {
        if (customerId != CustomerId)
        {
            throw new OrderNotOwnedException(Id);
        }

        Cancel(occurredAt);
    }

    /// <summary>
    /// Điểm chuyển trạng thái DUY NHẤT: sai luồng thì ném và không đổi gì (không raise); hợp lệ thì đổi
    /// <see cref="Status"/> và raise đúng một <see cref="OrderStatusChanged"/>.
    /// </summary>
    private void Transition(bool allowed, OrderStatus next, string action, DateTimeOffset occurredAt)
    {
        if (!allowed)
        {
            throw new InvalidOrderStateTransitionException(Status, action);
        }

        Status = next;
        Raise(new OrderStatusChanged(Id, CustomerId, next, occurredAt));
    }
}
