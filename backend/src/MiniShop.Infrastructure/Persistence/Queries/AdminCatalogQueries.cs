using Microsoft.EntityFrameworkCore;
using MiniShop.Application.Abstractions;
using MiniShop.Application.Common;
using MiniShop.Application.Features.Catalog;
using MiniShop.Domain.Catalog;
using MiniShop.Infrastructure.Persistence.Configurations;

namespace MiniShop.Infrastructure.Persistence.Queries;

/// <summary>
/// Read side của khu quản trị catalog: projection không track, KHÔNG qua cache public. Đếm sản phẩm bằng subquery
/// tương quan (bảng danh mục nhỏ, có index <c>products(category_id, is_visible)</c>). Sản phẩm: KHÔNG lọc
/// <c>is_visible</c> (admin thấy cả hàng ẩn), vẫn giữ filter SoftDelete (hàng đã xoá biến mất).
/// </summary>
internal sealed class AdminCatalogQueries(AppDbContext db) : IAdminCatalogQueries
{
    public async Task<PagedResult<AdminCategoryDto>> ListCategoriesAsync(int page, int pageSize, CancellationToken cancellationToken)
    {
        var totalCount = await db.Categories.TagWith("ListAdminCategories.Count").CountAsync(cancellationToken);
        if (totalCount == 0)
        {
            return new PagedResult<AdminCategoryDto>([], page, pageSize, 0);
        }

        var items = await Project(db.Categories.AsNoTracking()
                .OrderBy(c => EF.Functions.Collate(c.Name, Collations.Vietnamese))
                .ThenBy(c => c.Id)
                .Skip((page - 1) * pageSize)
                .Take(pageSize))
            .TagWith("ListAdminCategories")
            .ToListAsync(cancellationToken);

        return new PagedResult<AdminCategoryDto>(items, page, pageSize, totalCount);
    }

    public Task<AdminCategoryDto?> GetCategoryAsync(Guid id, CancellationToken cancellationToken) =>
        Project(db.Categories.AsNoTracking().Where(c => c.Id == id))
            .TagWith("GetAdminCategory")
            .SingleOrDefaultAsync(cancellationToken);

    public async Task<PagedResult<AdminProductDto>> ListProductsAsync(int page, int pageSize, CancellationToken cancellationToken)
    {
        var totalCount = await db.Products.TagWith("ListAdminProducts.Count").CountAsync(cancellationToken);
        if (totalCount == 0)
        {
            return new PagedResult<AdminProductDto>([], page, pageSize, 0);
        }

        var items = await Project(db.Products.AsNoTracking()
                .OrderByDescending(p => p.CreatedAt)
                .ThenByDescending(p => p.Id)
                .Skip((page - 1) * pageSize)
                .Take(pageSize))
            .TagWith("ListAdminProducts")
            .ToListAsync(cancellationToken);

        return new PagedResult<AdminProductDto>(items, page, pageSize, totalCount);
    }

    public Task<AdminProductDto?> GetProductAsync(Guid id, CancellationToken cancellationToken) =>
        Project(db.Products.AsNoTracking().Where(p => p.Id == id))
            .TagWith("GetAdminProduct")
            .SingleOrDefaultAsync(cancellationToken);

    private IQueryable<AdminProductDto> Project(IQueryable<Product> products) =>
        products.Join(
            db.Categories,
            p => p.CategoryId,
            c => c.Id,
            (p, c) => new AdminProductDto(
                p.Id,
                p.Name,
                p.Description,
                p.Price.Amount,
                p.ImageUrl,
                p.CategoryId,
                c.Name,
                p.IsVisible,
                EF.Property<uint>(p, AggregateConfigurationExtensions.VersionProperty),
                p.CreatedAt,
                p.UpdatedAt));

    private IQueryable<AdminCategoryDto> Project(IQueryable<Category> categories)
    {
        // Gồm cả sản phẩm đã xoá mềm (đếm riêng): admin cần biết vì sao danh mục không xoá được.
        var products = db.Products.IgnoreQueryFilters([QueryFilters.SoftDelete]);
        return categories.Select(c => new AdminCategoryDto(
            c.Id,
            c.Name,
            products.Count(p => p.CategoryId == c.Id && !p.IsDeleted),
            products.Count(p => p.CategoryId == c.Id && p.IsDeleted),
            c.CreatedAt,
            c.UpdatedAt));
    }
}
