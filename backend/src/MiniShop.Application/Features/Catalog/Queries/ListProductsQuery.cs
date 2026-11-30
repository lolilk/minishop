using System.Collections.Frozen;
using FluentValidation;
using Mediator;
using MiniShop.Application.Abstractions;
using MiniShop.Application.Common;

namespace MiniShop.Application.Features.Catalog.Queries;

/// <summary>
/// F1–F3 — Danh sách sản phẩm public: phân trang, lọc theo danh mục, tìm theo tên (không phân biệt hoa thường,
/// chuỗi con), sắp xếp theo whitelist. Quy tắc 3: chỉ sản phẩm đang hiện và chưa xoá.
/// </summary>
public sealed record ListProductsQuery(
    int Page = ListProductsQuery.DefaultPage,
    int PageSize = ListProductsQuery.DefaultPageSize,
    Guid? CategoryId = null,
    string? Search = null,
    string? Sort = null) : IQuery<PagedResult<ProductSummaryDto>>
{
    public const int DefaultPage = 1;
    public const int DefaultPageSize = 12;
    public const int MaxPageSize = 50;

    /// <summary>Chặn trên để (Page − 1) × PageSize không tràn int và không OFFSET quá sâu.</summary>
    public const int MaxPage = 10_000;

    public const int SearchMaxLength = 100;

    /// <summary>Giá trị <c>sort</c> hợp lệ (phân biệt hoa thường). Bỏ trống = <see cref="ProductSort.Newest"/>.</summary>
    public static readonly FrozenDictionary<string, ProductSort> SortOptions = new Dictionary<string, ProductSort>(StringComparer.Ordinal)
    {
        ["newest"] = ProductSort.Newest,
        ["price_asc"] = ProductSort.PriceAsc,
        ["price_desc"] = ProductSort.PriceDesc,
        ["name_asc"] = ProductSort.NameAsc,
    }.ToFrozenDictionary(StringComparer.Ordinal);

    /// <summary>Chuẩn hoá thành tiêu chí truy vấn (gọi SAU khi validator đã chạy).</summary>
    public ProductListCriteria ToCriteria() => new(
        Page,
        PageSize,
        CategoryId,
        string.IsNullOrWhiteSpace(Search) ? null : Search.Trim(),
        string.IsNullOrEmpty(Sort) ? ProductSort.Newest : SortOptions[Sort]);
}

public sealed class ListProductsQueryValidator : AbstractValidator<ListProductsQuery>
{
    public ListProductsQueryValidator()
    {
        RuleFor(x => x.Page)
            .InclusiveBetween(1, ListProductsQuery.MaxPage)
            .WithMessage($"Số trang phải từ 1 đến {ListProductsQuery.MaxPage}.");

        RuleFor(x => x.PageSize)
            .InclusiveBetween(1, ListProductsQuery.MaxPageSize)
            .WithMessage($"Số sản phẩm mỗi trang phải từ 1 đến {ListProductsQuery.MaxPageSize}.");

        RuleFor(x => x.CategoryId)
            .NotEqual(Guid.Empty)
            .WithMessage("Danh mục không hợp lệ.");

        RuleFor(x => x.Search)
            .Must(search => search is null || search.Trim().Length <= ListProductsQuery.SearchMaxLength)
            .WithMessage($"Từ khoá tìm kiếm tối đa {ListProductsQuery.SearchMaxLength} ký tự.");

        RuleFor(x => x.Sort)
            .Must(sort => string.IsNullOrEmpty(sort) || ListProductsQuery.SortOptions.ContainsKey(sort))
            .WithMessage($"Cách sắp xếp phải là một trong: {string.Join(", ", ListProductsQuery.SortOptions.Keys)}.");
    }
}

public sealed class ListProductsQueryHandler(ICatalogQueries catalog)
    : IQueryHandler<ListProductsQuery, PagedResult<ProductSummaryDto>>
{
    public async ValueTask<PagedResult<ProductSummaryDto>> Handle(ListProductsQuery query, CancellationToken cancellationToken) =>
        await catalog.ListVisibleProductsAsync(query.ToCriteria(), cancellationToken);
}
