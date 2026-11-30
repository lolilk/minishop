using Microsoft.EntityFrameworkCore;
using MiniShop.Application.Abstractions;
using MiniShop.Application.Common;
using MiniShop.Application.Features.Orders;
using MiniShop.Domain.Ordering;

namespace MiniShop.Infrastructure.Persistence.Queries;

/// <summary>
/// Read side đơn hàng của admin (F17, F18). Lọc trạng thái + sắp theo ngày dùng index <c>(status, created_at)</c>.
/// Quy tắc 1: chỉ đọc <c>orders</c> + <c>order_items</c> (snapshot) + <c>users</c> (thông tin khách), không chạm
/// <c>products</c>. Projection + AsNoTracking, mỗi method tối đa 2 câu SQL (đếm + trang), không N+1.
/// </summary>
internal sealed class AdminOrderQueries(AppDbContext db) : IAdminOrderQueries
{
    public async Task<PagedResult<AdminOrderSummaryDto>> ListOrdersAsync(
        OrderStatus? status, int page, int pageSize, CancellationToken cancellationToken)
    {
        var orders = db.Orders.AsNoTracking();
        if (status is { } wanted)
        {
            orders = orders.Where(o => o.Status == wanted);
        }

        var totalCount = await orders.TagWith("ListAdminOrders.Count").CountAsync(cancellationToken);
        if (totalCount == 0)
        {
            return new PagedResult<AdminOrderSummaryDto>([], page, pageSize, 0);
        }

        // FK orders.customer_id → users (Restrict) nên inner join không làm rơi đơn nào.
        var items = await orders
            .Join(db.Users, o => o.CustomerId, u => u.Id, (o, u) => new { Order = o, Customer = u })
            .OrderByDescending(x => x.Order.CreatedAt)
            .ThenByDescending(x => x.Order.Id) // thứ tự ổn định khi trùng thời điểm
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(x => new AdminOrderSummaryDto(
                x.Order.Id,
                x.Order.Status,
                x.Order.Total.Amount,
                x.Order.Items.Count,
                x.Order.CreatedAt,
                x.Customer.FullName,
                x.Customer.Email ?? string.Empty,
                // Projection cuối: EF lấy cột status rồi gọi Domain ở client (không dịch sang SQL).
                OrderTransitions.CanConfirm(x.Order.Status),
                OrderTransitions.CanComplete(x.Order.Status),
                OrderTransitions.CanCancel(x.Order.Status)))
            .TagWith("ListAdminOrders")
            .ToListAsync(cancellationToken);

        return new PagedResult<AdminOrderSummaryDto>(items, page, pageSize, totalCount);
    }

    public async Task<AdminOrderDetailDto?> GetOrderAsync(Guid orderId, CancellationToken cancellationToken)
    {
        var row = await db.Orders.AsNoTracking()
            .Where(o => o.Id == orderId)
            .Join(db.Users, o => o.CustomerId, u => u.Id, (o, u) => new
            {
                o.Id,
                o.Status,
                Total = o.Total.Amount,
                o.CreatedAt,
                o.UpdatedAt,
                CustomerId = u.Id,
                u.FullName,
                u.Email,
                o.Shipping.RecipientName,
                o.Shipping.Phone,
                o.Shipping.Address,
                Items = o.Items
                    .OrderBy(i => i.Id)
                    .Select(i => new OrderItemDto(
                        i.ProductId, i.ProductName, i.UnitPrice.Amount, i.Quantity, i.UnitPrice.Amount * i.Quantity))
                    .ToList(),
            })
            .TagWith("GetAdminOrder")
            .SingleOrDefaultAsync(cancellationToken);

        return row is null
            ? null
            : new AdminOrderDetailDto(
                row.Id,
                row.Status,
                row.Total,
                row.CreatedAt,
                row.UpdatedAt,
                new OrderCustomerDto(row.CustomerId, row.FullName, row.Email ?? string.Empty),
                new OrderShippingDto(row.RecipientName, row.Phone, row.Address),
                row.Items,
                OrderTransitions.CanConfirm(row.Status),
                OrderTransitions.CanComplete(row.Status),
                OrderTransitions.CanCancel(row.Status));
    }

    public async Task<IReadOnlyList<DailyOrderStatsItemDto>> GetDailyStatsAsync(
        DateOnly firstDay, DateOnly lastDay, CancellationToken cancellationToken) =>
        await DailyStatsQuery(db, firstDay, lastDay).ToListAsync(cancellationToken);

    /// <summary>
    /// Một câu SQL <c>GROUP BY</c> ngày giờ shop. Lọc bằng mốc UTC (tham số so thẳng với cột <c>created_at</c>), chỉ đổi
    /// múi giờ ở khoá nhóm: Npgsql dịch <c>ConvertTimeBySystemTimeZoneId</c> thành
    /// <c>(created_at AT TIME ZONE 'Asia/Ho_Chi_Minh')::date</c> — múi giờ do PostgreSQL tra. Mỗi ngày một dòng → tối đa
    /// 90 dòng về RAM. Tách riêng để test kiểm SQL sinh ra (<c>ToQueryString</c>).
    /// </summary>
    internal static IQueryable<DailyOrderStatsItemDto> DailyStatsQuery(AppDbContext db, DateOnly firstDay, DateOnly lastDay)
    {
        var startUtc = ShopTimeZone.StartOfDayUtc(firstDay);
        var endUtc = ShopTimeZone.StartOfDayUtc(lastDay.AddDays(1));

        return db.Orders.AsNoTracking()
            .Where(o => o.CreatedAt >= startUtc && o.CreatedAt < endUtc)
            .GroupBy(o => DateOnly.FromDateTime(
                TimeZoneInfo.ConvertTimeBySystemTimeZoneId(o.CreatedAt.UtcDateTime, ShopTimeZone.Id)))
            .OrderBy(g => g.Key)
            .Select(g => new DailyOrderStatsItemDto(
                g.Key,
                g.Count(),
                // Quy ước doanh thu: đơn đã huỷ không tính (Mới/Đã xác nhận/Hoàn thành đều tính).
                g.Where(o => o.Status != OrderStatus.Cancelled).Sum(o => o.Total.Amount),
                g.Count(o => o.Status == OrderStatus.New),
                g.Count(o => o.Status == OrderStatus.Confirmed),
                g.Count(o => o.Status == OrderStatus.Completed),
                g.Count(o => o.Status == OrderStatus.Cancelled)))
            .TagWith("GetDailyOrderStats");
    }
}
