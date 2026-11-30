using MiniShop.Api.Presentation;
using MiniShop.Domain.Ordering;

namespace MiniShop.Api.IntegrationTests.Api;

/// <summary>Bảng nhãn trạng thái đơn (khớp <c>ORDER_STATUS_LABEL</c> ở FE) phải phủ mọi giá trị enum.</summary>
public sealed class OrderStatusDisplayNamesTests
{
    public static TheoryData<OrderStatus> AllStatuses() => new(Enum.GetValues<OrderStatus>());

    [Theory, MemberData(nameof(AllStatuses))]
    public void Every_status_has_a_label_and_does_not_fall_back_to_the_enum_name(OrderStatus status)
    {
        OrderStatusDisplayNames.Labels.ShouldContainKey(status);
        var label = status.ToDisplayName();
        label.ShouldNotBeNullOrWhiteSpace();
        label.ShouldNotBe(status.ToString());
    }

    [Fact]
    public void Labels_match_the_frontend_order_status_labels()
    {
        // Bản sao có chủ đích của frontend/src/features/orders/order-format.ts (ORDER_STATUS_LABEL).
        OrderStatusDisplayNames.Labels.ShouldBe(
            new Dictionary<OrderStatus, string>
            {
                [OrderStatus.New] = "Mới",
                [OrderStatus.Confirmed] = "Đã xác nhận",
                [OrderStatus.Completed] = "Hoàn thành",
                [OrderStatus.Cancelled] = "Đã huỷ",
            },
            ignoreOrder: true);
    }
}
