using FluentValidation;
using Mediator;
using MiniShop.Application.Abstractions;
using MiniShop.Application.Common;
using MiniShop.Domain.Ordering;

namespace MiniShop.Application.Features.Orders.Queries;

/// <summary>
/// F17 — Danh sách đơn của mọi khách cho admin: lọc theo trạng thái (bỏ trống = tất cả), phân trang, mới nhất trước.
/// </summary>
public sealed record ListOrdersQuery(
    OrderStatus? Status = null,
    int Page = ListOrdersQuery.DefaultPage,
    int PageSize = ListOrdersQuery.DefaultPageSize) : IQuery<PagedResult<AdminOrderSummaryDto>>
{
    public const int DefaultPage = 1;
    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 100;
    public const int MaxPage = 10_000;
}

public sealed class ListOrdersQueryValidator : AbstractValidator<ListOrdersQuery>
{
    public ListOrdersQueryValidator()
    {
        // Enum nhận cả số (vd. status=9) khi bind query string → chặn giá trị ngoài 4 trạng thái.
        RuleFor(x => x.Status)
            .IsInEnum()
            .WithMessage($"Trạng thái phải là một trong: {string.Join(", ", Enum.GetNames<OrderStatus>())}.");

        RuleFor(x => x.Page)
            .InclusiveBetween(1, ListOrdersQuery.MaxPage)
            .WithMessage($"Số trang phải từ 1 đến {ListOrdersQuery.MaxPage}.");

        RuleFor(x => x.PageSize)
            .InclusiveBetween(1, ListOrdersQuery.MaxPageSize)
            .WithMessage($"Số đơn mỗi trang phải từ 1 đến {ListOrdersQuery.MaxPageSize}.");
    }
}

public sealed class ListOrdersQueryHandler(IAdminOrderQueries orders)
    : IQueryHandler<ListOrdersQuery, PagedResult<AdminOrderSummaryDto>>
{
    public async ValueTask<PagedResult<AdminOrderSummaryDto>> Handle(ListOrdersQuery query, CancellationToken cancellationToken) =>
        await orders.ListOrdersAsync(query.Status, query.Page, query.PageSize, cancellationToken);
}
