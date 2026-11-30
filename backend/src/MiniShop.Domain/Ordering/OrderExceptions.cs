using MiniShop.Domain.Common;

namespace MiniShop.Domain.Ordering;

/// <summary>Chuyển trạng thái đơn sai luồng. Tầng Api map thành 409 Conflict.</summary>
public sealed class InvalidOrderStateTransitionException(OrderStatus from, string action)
    : DomainException(ErrorCode, $"Cannot {action} an order in status {from}.")
{
    public const string ErrorCode = "order.invalid_transition";

    public OrderStatus From { get; } = from;
    public string Action { get; } = action;
}

/// <summary>
/// Quy tắc 2: khách thao tác trên đơn không phải của mình. Tầng Api map thành 404
/// (không tiết lộ đơn tồn tại).
/// </summary>
public sealed class OrderNotOwnedException(Guid orderId)
    : DomainException(ErrorCode, $"Order {orderId} does not belong to the current customer.")
{
    public const string ErrorCode = "order.not_owned";

    public Guid OrderId { get; } = orderId;
}
