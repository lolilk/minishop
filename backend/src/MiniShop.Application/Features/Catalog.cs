using FluentValidation;
using Mediator;

namespace MiniShop.Application;

public sealed record GetProductsQuery(string? Search, Guid? CategoryId, string Sort, int Page, int PageSize)
    : IQuery<PagedResult<ProductSummaryDto>>;

public sealed class GetProductsQueryValidator : AbstractValidator<GetProductsQuery>
{
    public static readonly string[] Sorts = ["name", "price_asc", "price_desc", "newest"];

    public GetProductsQueryValidator()
    {
        RuleFor(x => x.Page).GreaterThanOrEqualTo(1).WithMessage("Trang phải từ 1.");
        RuleFor(x => x.PageSize).InclusiveBetween(1, 50).WithMessage("Mỗi trang từ 1 đến 50 sản phẩm.");
        RuleFor(x => x.Search).MaximumLength(100).WithMessage("Từ khoá tối đa 100 ký tự.");
        RuleFor(x => x.Sort).Must(s => Sorts.Contains(s)).WithMessage("Kiểu sắp xếp: name, price_asc, price_desc, newest.");
    }
}

public sealed class GetProductsQueryHandler(ICatalogReader reader) : IQueryHandler<GetProductsQuery, PagedResult<ProductSummaryDto>>
{
    public async ValueTask<PagedResult<ProductSummaryDto>> Handle(GetProductsQuery q, CancellationToken ct) =>
        await reader.ListAsync(new ProductFilter(q.Search?.Trim(), q.CategoryId, q.Sort, q.Page, q.PageSize), ct);
}

public sealed record GetProductQuery(Guid Id) : IQuery<ProductDetailDto>;

public sealed class GetProductQueryHandler(ICatalogReader reader) : IQueryHandler<GetProductQuery, ProductDetailDto>
{
    public async ValueTask<ProductDetailDto> Handle(GetProductQuery q, CancellationToken ct) =>
        await reader.GetAsync(q.Id, ct) ?? throw new NotFoundException("Không tìm thấy sản phẩm."); // ẩn cũng là 404
}

public sealed record GetCategoriesQuery : IQuery<IReadOnlyList<CategoryDto>>;

public sealed class GetCategoriesQueryHandler(ICatalogReader reader) : IQueryHandler<GetCategoriesQuery, IReadOnlyList<CategoryDto>>
{
    public async ValueTask<IReadOnlyList<CategoryDto>> Handle(GetCategoriesQuery q, CancellationToken ct) =>
        await reader.ListCategoriesAsync(ct);
}
