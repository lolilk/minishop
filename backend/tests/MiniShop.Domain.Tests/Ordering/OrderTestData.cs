using MiniShop.Domain.Ordering;
using MiniShop.Domain.ValueObjects;

namespace MiniShop.Domain.Tests.Ordering;

/// <summary>Dữ liệu và cách dựng đơn dùng chung cho <see cref="OrderTests"/> và <see cref="OrderStateMachineTests"/>.</summary>
internal static class OrderTestData
{
    public static readonly ShippingInfo Shipping = ShippingInfo.Create("An", "0901234567", "1 Lê Lợi, Q.1");
    public static readonly DateTimeOffset At = new(2026, 11, 22, 8, 0, 0, TimeSpan.Zero);

    public static OrderLine Line(string name, decimal price, int quantity, bool isVisible = true, bool isDeleted = false) =>
        new(Guid.NewGuid(), name, Money.Vnd(price), quantity, isVisible, isDeleted);

    public static Order NewOrder(Guid? customerId = null) =>
        Order.Create(customerId ?? Guid.NewGuid(), Shipping, [Line("Áo", 100_000, 2)]);

    /// <summary>Đưa đơn tới trạng thái cần thử bằng chính các hành vi hợp lệ của aggregate.</summary>
    public static Order InStatus(OrderStatus status, Guid? customerId = null)
    {
        var order = NewOrder(customerId);
        switch (status)
        {
            case OrderStatus.New:
                break;
            case OrderStatus.Confirmed:
                order.Confirm(At);
                break;
            case OrderStatus.Completed:
                order.Confirm(At);
                order.Complete(At);
                break;
            case OrderStatus.Cancelled:
                order.Cancel(At);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(status), status, null);
        }

        order.Status.ShouldBe(status);
        return order;
    }
}
