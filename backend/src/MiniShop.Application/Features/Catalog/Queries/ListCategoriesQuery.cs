using Mediator;
using MiniShop.Application.Abstractions;

namespace MiniShop.Application.Features.Catalog.Queries;

/// <summary>Danh sách danh mục (bộ lọc F2), sắp theo tên.</summary>
public sealed record ListCategoriesQuery : IQuery<IReadOnlyList<CategoryDto>>;

public sealed class ListCategoriesQueryHandler(ICatalogQueries catalog)
    : IQueryHandler<ListCategoriesQuery, IReadOnlyList<CategoryDto>>
{
    public async ValueTask<IReadOnlyList<CategoryDto>> Handle(ListCategoriesQuery query, CancellationToken cancellationToken) =>
        await catalog.ListCategoriesAsync(cancellationToken);
}
