using FluentValidation;
using Mediator;
using MiniShop.Application.Abstractions;
using MiniShop.Application.Common;

namespace MiniShop.Application.Features.Catalog.Queries;

/// <summary>F15 — Danh sách danh mục cho admin: phân trang, sắp theo tên, kèm số sản phẩm (không cache).</summary>
public sealed record ListAdminCategoriesQuery(
    int Page = ListAdminCategoriesQuery.DefaultPage,
    int PageSize = ListAdminCategoriesQuery.DefaultPageSize) : IQuery<PagedResult<AdminCategoryDto>>
{
    public const int DefaultPage = 1;
    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 100;
    public const int MaxPage = 10_000;
}

public sealed class ListAdminCategoriesQueryValidator : AbstractValidator<ListAdminCategoriesQuery>
{
    public ListAdminCategoriesQueryValidator()
    {
        RuleFor(x => x.Page)
            .InclusiveBetween(1, ListAdminCategoriesQuery.MaxPage)
            .WithMessage($"Số trang phải từ 1 đến {ListAdminCategoriesQuery.MaxPage}.");

        RuleFor(x => x.PageSize)
            .InclusiveBetween(1, ListAdminCategoriesQuery.MaxPageSize)
            .WithMessage($"Số danh mục mỗi trang phải từ 1 đến {ListAdminCategoriesQuery.MaxPageSize}.");
    }
}

public sealed class ListAdminCategoriesQueryHandler(IAdminCatalogQueries catalog)
    : IQueryHandler<ListAdminCategoriesQuery, PagedResult<AdminCategoryDto>>
{
    public async ValueTask<PagedResult<AdminCategoryDto>> Handle(ListAdminCategoriesQuery query, CancellationToken cancellationToken) =>
        await catalog.ListCategoriesAsync(query.Page, query.PageSize, cancellationToken);
}
