using FluentValidation;
using Mediator;
using MiniShop.Application.Abstractions;
using MiniShop.Application.Common;

namespace MiniShop.Application.Features.Orders.Queries;

/// <summary>
/// F11 — Lịch sử đơn của người dùng đang đăng nhập, phân trang, mới nhất trước. Quy tắc 2: chủ đơn luôn lấy từ JWT
/// (<see cref="ICurrentUser"/>), không có tham số nào cho phép xem đơn của người khác.
/// </summary>
public sealed record ListMyOrdersQuery(
    int Page = ListMyOrdersQuery.DefaultPage,
    int PageSize = ListMyOrdersQuery.DefaultPageSize) : IQuery<PagedResult<MyOrderSummaryDto>>
{
    public const int DefaultPage = 1;
    public const int DefaultPageSize = 10;
    public const int MaxPageSize = 50;
    public const int MaxPage = 10_000;
}

public sealed class ListMyOrdersQueryValidator : AbstractValidator<ListMyOrdersQuery>
{
    public ListMyOrdersQueryValidator()
    {
        RuleFor(x => x.Page)
            .InclusiveBetween(1, ListMyOrdersQuery.MaxPage)
            .WithMessage($"Số trang phải từ 1 đến {ListMyOrdersQuery.MaxPage}.");

        RuleFor(x => x.PageSize)
            .InclusiveBetween(1, ListMyOrdersQuery.MaxPageSize)
            .WithMessage($"Số đơn mỗi trang phải từ 1 đến {ListMyOrdersQuery.MaxPageSize}.");
    }
}

public sealed class ListMyOrdersQueryHandler(ICurrentUser currentUser, IOrderQueries orders)
    : IQueryHandler<ListMyOrdersQuery, PagedResult<MyOrderSummaryDto>>
{
    public async ValueTask<PagedResult<MyOrderSummaryDto>> Handle(ListMyOrdersQuery query, CancellationToken cancellationToken) =>
        await orders.ListCustomerOrdersAsync(currentUser.RequireUserId(), query.Page, query.PageSize, cancellationToken);
}
