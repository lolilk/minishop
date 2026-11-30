namespace MiniShop.Domain.Ordering;

/// <summary>
/// Bảng chuyển trạng thái của <see cref="Order"/> (skill ARCH §4.4) — nguồn sự thật DUY NHẤT: chính các method
/// <see cref="Order.Confirm"/>, <see cref="Order.Complete"/>, <see cref="Order.Cancel"/> kiểm tra qua đây, và read side
/// dùng lại để tính cờ <c>canConfirm/canComplete/canCancel</c> cho FE (không lặp quy tắc ở tầng khác).
/// </summary>
public static class OrderTransitions
{
    /// <summary><c>New</c> → <c>Confirmed</c>.</summary>
    public static bool CanConfirm(OrderStatus from) => from == OrderStatus.New;

    /// <summary><c>Confirmed</c> → <c>Completed</c>.</summary>
    public static bool CanComplete(OrderStatus from) => from == OrderStatus.Confirmed;

    /// <summary><c>New</c> → <c>Cancelled</c> (cả admin lẫn khách; đơn đã xác nhận thì không huỷ được).</summary>
    public static bool CanCancel(OrderStatus from) => from == OrderStatus.New;
}
