using Mediator;
using MiniShop.Application.Abstractions;
using MiniShop.Application.Common;

namespace MiniShop.Application.Features.Catalog.Queries;

/// <summary>
/// F16 — Một sản phẩm cho admin (đích của <c>Location</c> khi tạo; nguồn <c>version</c> khi sửa). Ẩn vẫn thấy; không có
/// hoặc đã xoá → 404.
/// </summary>
public sealed record GetAdminProductQuery(Guid Id) : IQuery<AdminProductDto>;

public sealed class GetAdminProductQueryHandler(IAdminCatalogQueries catalog)
    : IQueryHandler<GetAdminProductQuery, AdminProductDto>
{
    public async ValueTask<AdminProductDto> Handle(GetAdminProductQuery query, CancellationToken cancellationToken) =>
        await catalog.GetProductAsync(query.Id, cancellationToken)
        ?? throw new NotFoundException("Product", query.Id);
}
