using Mediator;
using MiniShop.Application.Abstractions;
using MiniShop.Application.Common;

namespace MiniShop.Application.Features.Orders.Queries;

/// <summary>
/// F12 — Chi tiết một đơn của người dùng đang đăng nhập. Truy vấn theo <c>Id</c> VÀ <c>CustomerId</c> (từ JWT):
/// đơn của người khác trả 404 y hệt đơn không tồn tại (Quy tắc 2, không lộ sự tồn tại).
/// </summary>
public sealed record GetMyOrderQuery(Guid Id) : IQuery<MyOrderDetailDto>;

public sealed class GetMyOrderQueryHandler(ICurrentUser currentUser, IOrderQueries orders)
    : IQueryHandler<GetMyOrderQuery, MyOrderDetailDto>
{
    public async ValueTask<MyOrderDetailDto> Handle(GetMyOrderQuery query, CancellationToken cancellationToken) =>
        await orders.GetCustomerOrderAsync(currentUser.RequireUserId(), query.Id, cancellationToken)
        ?? throw new NotFoundException("Order", query.Id);
}
