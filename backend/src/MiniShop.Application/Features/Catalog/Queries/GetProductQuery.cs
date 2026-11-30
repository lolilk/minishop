using Mediator;
using MiniShop.Application.Abstractions;
using MiniShop.Application.Common;

namespace MiniShop.Application.Features.Catalog.Queries;

/// <summary>F4 — Chi tiết sản phẩm public. Quy tắc 3: đang ẩn hoặc đã xoá → 404 như không tồn tại.</summary>
public sealed record GetProductQuery(Guid Id) : IQuery<ProductDetailDto>;

public sealed class GetProductQueryHandler(ICatalogQueries catalog) : IQueryHandler<GetProductQuery, ProductDetailDto>
{
    public async ValueTask<ProductDetailDto> Handle(GetProductQuery query, CancellationToken cancellationToken) =>
        await catalog.GetVisibleProductAsync(query.Id, cancellationToken)
        ?? throw new NotFoundException("Product", query.Id);
}
