using MiniShop.Domain.Common;

namespace MiniShop.Domain.Ordering;

/// <summary>
/// Raise mỗi lần <see cref="Order"/> chuyển trạng thái thành công (<see cref="Order.Confirm"/>, <see cref="Order.Complete"/>,
/// <see cref="Order.Cancel"/>, <see cref="Order.CancelByCustomer"/>). Được dispatch SAU commit (N2); Api đẩy qua SignalR
/// tới chủ đơn (N8). Chỉ mang định danh, trạng thái mới và thời điểm — không có dữ liệu cá nhân.
/// </summary>
/// <param name="OrderId">Đơn vừa đổi trạng thái.</param>
/// <param name="CustomerId">Chủ đơn — người nhận thông báo.</param>
/// <param name="Status">Trạng thái MỚI.</param>
/// <param name="OccurredAt">Thời điểm chuyển, do tầng gọi truyền vào (Domain không đọc đồng hồ hệ thống).</param>
public sealed record OrderStatusChanged(Guid OrderId, Guid CustomerId, OrderStatus Status, DateTimeOffset OccurredAt) : IDomainEvent;
