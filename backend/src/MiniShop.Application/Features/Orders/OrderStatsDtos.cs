namespace MiniShop.Application.Features.Orders;

/// <summary>
/// Thống kê đơn theo ngày cho biểu đồ admin (N10). <c>days</c> có ĐỦ mọi ngày từ <c>from</c> đến <c>to</c> (kể cả hai
/// đầu), tăng dần; ngày không có đơn mang số 0.
/// </summary>
/// <param name="From">Ngày đầu (yyyy-MM-dd, giờ shop) — đã áp mặc định nếu request bỏ trống.</param>
/// <param name="To">Ngày cuối (yyyy-MM-dd, giờ shop), tính cả ngày này.</param>
/// <param name="TimeZone">Múi giờ IANA dùng để chia ngày (<c>Asia/Ho_Chi_Minh</c>).</param>
/// <param name="Days">Mỗi ngày một phần tử, tăng dần theo ngày.</param>
public sealed record DailyOrderStatsDto(DateOnly From, DateOnly To, string TimeZone, IReadOnlyList<DailyOrderStatsItemDto> Days);

/// <summary>
/// Số đơn và doanh thu của một ngày (ngày = ngày ĐẶT đơn theo giờ shop). Đếm theo trạng thái HIỆN TẠI của đơn.
/// </summary>
/// <param name="Date">Ngày (yyyy-MM-dd, giờ shop).</param>
/// <param name="OrderCount">Tổng số đơn đặt trong ngày, gồm cả đơn đã huỷ.</param>
/// <param name="Revenue">Tổng tiền (VND) của các đơn KHÔNG bị huỷ (Mới + Đã xác nhận + Hoàn thành), theo giá đã chốt.</param>
/// <param name="NewCount">Số đơn đang ở trạng thái Mới.</param>
/// <param name="ConfirmedCount">Số đơn đang ở trạng thái Đã xác nhận.</param>
/// <param name="CompletedCount">Số đơn đang ở trạng thái Hoàn thành.</param>
/// <param name="CancelledCount">Số đơn đã huỷ.</param>
public sealed record DailyOrderStatsItemDto(
    DateOnly Date,
    int OrderCount,
    decimal Revenue,
    int NewCount,
    int ConfirmedCount,
    int CompletedCount,
    int CancelledCount)
{
    /// <summary>Ngày không có đơn nào.</summary>
    public static DailyOrderStatsItemDto Empty(DateOnly date) => new(date, 0, 0m, 0, 0, 0, 0);
}
