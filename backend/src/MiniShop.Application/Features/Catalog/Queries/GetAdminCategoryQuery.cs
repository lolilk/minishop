using Mediator;
using MiniShop.Application.Abstractions;
using MiniShop.Application.Common;

namespace MiniShop.Application.Features.Catalog.Queries;

/// <summary>F15 — Một danh mục cho admin (đích của header <c>Location</c> khi tạo). Không có → 404.</summary>
public sealed record GetAdminCategoryQuery(Guid Id) : IQuery<AdminCategoryDto>;

public sealed class GetAdminCategoryQueryHandler(IAdminCatalogQueries catalog)
    : IQueryHandler<GetAdminCategoryQuery, AdminCategoryDto>
{
    public async ValueTask<AdminCategoryDto> Handle(GetAdminCategoryQuery query, CancellationToken cancellationToken) =>
        await catalog.GetCategoryAsync(query.Id, cancellationToken)
        ?? throw new NotFoundException("Category", query.Id);
}
