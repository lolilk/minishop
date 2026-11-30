using FluentValidation;
using Mediator;
using MiniShop.Application.Abstractions;
using MiniShop.Application.Common;

namespace MiniShop.Application.Features.Catalog.Queries;

/// <summary>
/// F16 — Danh sách sản phẩm cho admin: phân trang, mới nhất trước, GỒM CẢ sản phẩm đang ẩn (không cache, không lẫn với
/// danh sách public). Sản phẩm đã xoá mềm không xuất hiện.
/// </summary>
public sealed record ListAdminProductsQuery(
    int Page = ListAdminProductsQuery.DefaultPage,
    int PageSize = ListAdminProductsQuery.DefaultPageSize) : IQuery<PagedResult<AdminProductDto>>
{
    public const int DefaultPage = 1;
    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 100;
    public const int MaxPage = 10_000;
}

public sealed class ListAdminProductsQueryValidator : AbstractValidator<ListAdminProductsQuery>
{
    public ListAdminProductsQueryValidator()
    {
        RuleFor(x => x.Page)
            .InclusiveBetween(1, ListAdminProductsQuery.MaxPage)
            .WithMessage($"Số trang phải từ 1 đến {ListAdminProductsQuery.MaxPage}.");

        RuleFor(x => x.PageSize)
            .InclusiveBetween(1, ListAdminProductsQuery.MaxPageSize)
            .WithMessage($"Số sản phẩm mỗi trang phải từ 1 đến {ListAdminProductsQuery.MaxPageSize}.");
    }
}

public sealed class ListAdminProductsQueryHandler(IAdminCatalogQueries catalog)
    : IQueryHandler<ListAdminProductsQuery, PagedResult<AdminProductDto>>
{
    public async ValueTask<PagedResult<AdminProductDto>> Handle(ListAdminProductsQuery query, CancellationToken cancellationToken) =>
        await catalog.ListProductsAsync(query.Page, query.PageSize, cancellationToken);
}
