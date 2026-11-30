using MiniShop.Domain.Ordering;
using static MiniShop.Domain.Tests.Ordering.OrderTestData;

namespace MiniShop.Domain.Tests.Ordering;

/// <summary>
/// Phủ đủ 12 ô của bảng chuyển trạng thái (4 trạng thái × 3 hành động) — skill ARCH §4.4. Ô hợp lệ raise đúng một
/// <see cref="OrderStatusChanged"/>; ô sai luồng không raise gì (N8).
/// </summary>
public sealed class OrderStateMachineTests
{
    public enum OrderAction
    {
        Confirm,
        Complete,
        Cancel,
    }

    /// <summary>Từ trạng thái, hành động, trạng thái kỳ vọng (<c>null</c> = phải ném lỗi chuyển trạng thái).</summary>
    public static TheoryData<OrderStatus, OrderAction, OrderStatus?> AllTransitions => new()
    {
        { OrderStatus.New, OrderAction.Confirm, OrderStatus.Confirmed },
        { OrderStatus.New, OrderAction.Complete, null },
        { OrderStatus.New, OrderAction.Cancel, OrderStatus.Cancelled },
        { OrderStatus.Confirmed, OrderAction.Confirm, null },
        { OrderStatus.Confirmed, OrderAction.Complete, OrderStatus.Completed },
        { OrderStatus.Confirmed, OrderAction.Cancel, null },
        { OrderStatus.Completed, OrderAction.Confirm, null },
        { OrderStatus.Completed, OrderAction.Complete, null },
        { OrderStatus.Completed, OrderAction.Cancel, null },
        { OrderStatus.Cancelled, OrderAction.Confirm, null },
        { OrderStatus.Cancelled, OrderAction.Complete, null },
        { OrderStatus.Cancelled, OrderAction.Cancel, null },
    };

    [Theory, MemberData(nameof(AllTransitions))]
    public void Transition_follows_state_table(OrderStatus from, OrderAction action, OrderStatus? expected)
    {
        var order = InStatus(from);
        order.ClearDomainEvents(); // chỉ xét event của hành động đang thử, không phải của bước dựng trạng thái
        var at = At.AddMinutes(5);

        if (expected is { } next)
        {
            Apply(order, action, at);
            order.Status.ShouldBe(next);
            order.DomainEvents.ShouldHaveSingleItem()
                .ShouldBe(new OrderStatusChanged(order.Id, order.CustomerId, next, at));
        }
        else
        {
            var ex = Should.Throw<InvalidOrderStateTransitionException>(() => Apply(order, action, at));
            ex.Code.ShouldBe(InvalidOrderStateTransitionException.ErrorCode);
            ex.From.ShouldBe(from);
            order.Status.ShouldBe(from);
            order.DomainEvents.ShouldBeEmpty();
        }
    }

    /// <summary>Cờ <c>canX</c> mà read side trả cho FE khớp đúng 12 ô của bảng: cờ bật ⇔ hành động không ném lỗi.</summary>
    [Theory, MemberData(nameof(AllTransitions))]
    public void Can_flags_agree_with_the_state_table(OrderStatus from, OrderAction action, OrderStatus? expected)
    {
        var can = action switch
        {
            OrderAction.Confirm => OrderTransitions.CanConfirm(from),
            OrderAction.Complete => OrderTransitions.CanComplete(from),
            OrderAction.Cancel => OrderTransitions.CanCancel(from),
            _ => throw new ArgumentOutOfRangeException(nameof(action), action, null),
        };

        can.ShouldBe(expected is not null);
    }

    [Fact]
    public void New_order_can_be_confirmed_then_completed()
    {
        var order = NewOrder();

        order.Confirm(At);
        order.Complete(At);

        order.Status.ShouldBe(OrderStatus.Completed);
        order.DomainEvents.OfType<OrderStatusChanged>().Select(e => e.Status)
            .ShouldBe([OrderStatus.Confirmed, OrderStatus.Completed]); // đúng thứ tự, mỗi bước một event
    }

    private static void Apply(Order order, OrderAction action, DateTimeOffset at)
    {
        switch (action)
        {
            case OrderAction.Confirm:
                order.Confirm(at);
                break;
            case OrderAction.Complete:
                order.Complete(at);
                break;
            case OrderAction.Cancel:
                order.Cancel(at);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(action), action, null);
        }
    }
}
