using Microsoft.EntityFrameworkCore;
using MiniShop.Application.Abstractions;
using MiniShop.Application.Common;
using MiniShop.Application.Features.Orders;
using MiniShop.Domain.Ordering;

namespace MiniShop.Infrastructure.Persistence.Queries;

/// <summary>
/// Read side "Đơn của tôi". Quy tắc 2: <c>customer_id</c> nằm trong WHERE của mọi câu SQL (index
/// <c>(customer_id, created_at)</c>). Quy tắc 1: chỉ đọc <c>orders</c> + <c>order_items</c> (snapshot), không chạm
/// <c>products</c>. Projection + AsNoTracking: không nạp aggregate.
/// </summary>
internal sealed class OrderQueries(AppDbContext db) : IOrderQueries
{
    public async Task<PagedResult<MyOrderSummaryDto>> ListCustomerOrdersAsync(
        Guid customerId, int page, int pageSize, CancellationToken cancellationToken)
    {
        var rows = db.Orders.AsNoTracking().Where(o => o.CustomerId == customerId);

        var totalCount = await rows.TagWith("ListMyOrders.Count").CountAsync(cancellationToken);
        if (totalCount == 0)
        {
            return new PagedResult<MyOrderSummaryDto>([], page, pageSize, 0);
        }

        var items = await rows
            .OrderByDescending(o => o.CreatedAt)
            .ThenByDescending(o => o.Id) // thứ tự ổn định khi trùng thời điểm
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(o => new MyOrderSummaryDto(o.Id, o.Status, o.Total.Amount, o.Items.Count, o.CreatedAt))
            .TagWith("ListMyOrders")
            .ToListAsync(cancellationToken);

        return new PagedResult<MyOrderSummaryDto>(items, page, pageSize, totalCount);
    }

    public async Task<MyOrderDetailDto?> GetCustomerOrderAsync(Guid customerId, Guid orderId, CancellationToken cancellationToken)
    {
        var row = await db.Orders.AsNoTracking()
            .Where(o => o.Id == orderId && o.CustomerId == customerId)
            .Select(o => new
            {
                o.Id,
                o.Status,
                Total = o.Total.Amount,
                o.CreatedAt,
                o.UpdatedAt,
                o.Shipping.RecipientName,
                o.Shipping.Phone,
                o.Shipping.Address,
                Items = o.Items
                    .OrderBy(i => i.Id)
                    .Select(i => new OrderItemDto(
                        i.ProductId, i.ProductName, i.UnitPrice.Amount, i.Quantity, i.UnitPrice.Amount * i.Quantity))
                    .ToList(),
            })
            .TagWith("GetMyOrder")
            .SingleOrDefaultAsync(cancellationToken);

        return row is null
            ? null
            : new MyOrderDetailDto(
                row.Id,
                row.Status,
                row.Total,
                row.CreatedAt,
                row.UpdatedAt,
                new OrderShippingDto(row.RecipientName, row.Phone, row.Address),
                row.Items,
                row.Status == OrderStatus.New);
    }
}
