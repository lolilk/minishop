using MiniShop.Application.Common;
using MiniShop.Application.Features.Orders;
using MiniShop.Domain.Ordering;

namespace MiniShop.Application.Abstractions;

/// <summary>
/// Phía đọc đơn hàng của khu quản trị (F17, F18): thấy đơn của MỌI khách, nên chỉ được gọi từ endpoint AdminOnly.
/// Projection thẳng ra DTO, không track. Quy tắc 1: giá/tên đọc từ snapshot <c>order_items</c>, không join
/// <c>products</c>.
/// </summary>
public interface IAdminOrderQueries
{
    /// <summary>
    /// Một trang đơn, mới nhất trước (trùng thời điểm thì theo <c>Id</c>). <paramref name="status"/> = <c>null</c> là mọi
    /// trạng thái.
    /// </summary>
    Task<PagedResult<AdminOrderSummaryDto>> ListOrdersAsync(
        OrderStatus? status, int page, int pageSize, CancellationToken cancellationToken);

    /// <summary>Chi tiết đơn kèm thông tin khách và địa chỉ giao hàng; <c>null</c> nếu không có.</summary>
    Task<AdminOrderDetailDto?> GetOrderAsync(Guid orderId, CancellationToken cancellationToken);

    /// <summary>
    /// N10 — Gộp đơn theo ngày đặt (giờ shop, <see cref="Common.ShopTimeZone"/>) từ <paramref name="firstDay"/> đến
    /// <paramref name="lastDay"/> (tính cả hai đầu). Gộp ngay trong DB (GROUP BY), CHỈ trả ngày có đơn, tăng dần; lấp ngày trống
    /// là việc của Application. Doanh thu chỉ cộng đơn không bị huỷ.
    /// </summary>
    Task<IReadOnlyList<DailyOrderStatsItemDto>> GetDailyStatsAsync(
        DateOnly firstDay, DateOnly lastDay, CancellationToken cancellationToken);
}
