using Mediator;
using MiniShop.Application.Abstractions;
using MiniShop.Application.Common;

namespace MiniShop.Application.Features.Orders.Queries;

/// <summary>
/// F18 — Chi tiết một đơn bất kỳ cho admin: thông tin khách, địa chỉ giao hàng, các dòng với giá đã chốt (snapshot).
/// Không có → 404.
/// </summary>
public sealed record GetOrderQuery(Guid Id) : IQuery<AdminOrderDetailDto>;

public sealed class GetOrderQueryHandler(IAdminOrderQueries orders) : IQueryHandler<GetOrderQuery, AdminOrderDetailDto>
{
    public async ValueTask<AdminOrderDetailDto> Handle(GetOrderQuery query, CancellationToken cancellationToken) =>
        await orders.GetOrderAsync(query.Id, cancellationToken)
        ?? throw new NotFoundException("Order", query.Id);
}
