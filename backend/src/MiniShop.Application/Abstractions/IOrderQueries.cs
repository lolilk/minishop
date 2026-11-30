using MiniShop.Application.Common;
using MiniShop.Application.Features.Orders;

namespace MiniShop.Application.Abstractions;

/// <summary>
/// Phía đọc "Đơn của tôi" (CQRS read side): projection thẳng ra DTO, không track. Quy tắc 2: mọi method nhận
/// <c>customerId</c> và lọc theo nó ngay trong SQL. Quy tắc 1: giá/tên đọc từ snapshot <c>order_items</c>, không join
/// <c>products</c>.
/// </summary>
public interface IOrderQueries
{
    /// <summary>Một trang đơn của <paramref name="customerId"/>, mới nhất trước.</summary>
    Task<PagedResult<MyOrderSummaryDto>> ListCustomerOrdersAsync(
        Guid customerId, int page, int pageSize, CancellationToken cancellationToken);

    /// <summary>Chi tiết đơn nếu tồn tại VÀ thuộc <paramref name="customerId"/>; ngược lại <c>null</c>.</summary>
    Task<MyOrderDetailDto?> GetCustomerOrderAsync(Guid customerId, Guid orderId, CancellationToken cancellationToken);
}
