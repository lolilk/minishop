using Microsoft.EntityFrameworkCore;
using MiniShop.Application.Abstractions;
using MiniShop.Application.Common;
using MiniShop.Application.Features.Catalog;

namespace MiniShop.Infrastructure.Persistence.Queries;

/// <summary>
/// Read side public của catalog. Quy tắc 3 ở MỘT chỗ (<see cref="VisibleProducts"/>): <c>is_visible</c> lọc tường minh,
/// <c>is_deleted</c> do named query filter SoftDelete lo. Kết quả là DTO projection (Mapperly) — không track entity.
/// </summary>
internal sealed class CatalogQueries(AppDbContext db) : ICatalogQueries
{
    /// <summary>Ký tự escape cho LIKE: từ khoá chứa <c>%</c>/<c>_</c> được tìm đúng nghĩa đen, không thành wildcard.</summary>
    private const string _likeEscape = "\\";

    public async Task<PagedResult<ProductSummaryDto>> ListVisibleProductsAsync(
        ProductListCriteria criteria,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(criteria);

        var rows = VisibleProducts();
        if (criteria.CategoryId is { } categoryId)
        {
            rows = rows.Where(x => x.Product.CategoryId == categoryId);
        }

        if (criteria.Search is { } search)
        {
            // ILIKE '%…%' có tham số (không ghép SQL); index GIN pg_trgm trên products.name phục vụ được kiểu này.
            var pattern = $"%{EscapeLike(search)}%";
            rows = rows.Where(x => EF.Functions.ILike(x.Product.Name, pattern, _likeEscape));
        }

        var totalCount = await rows.TagWith("ListPublicProducts.Count").CountAsync(cancellationToken);
        if (totalCount == 0)
        {
            return new PagedResult<ProductSummaryDto>([], criteria.Page, criteria.PageSize, 0);
        }

        var items = await Sort(rows, criteria.Sort)
            .Skip((criteria.Page - 1) * criteria.PageSize)
            .Take(criteria.PageSize)
            .ProjectToSummary()
            .TagWith("ListPublicProducts")
            .ToListAsync(cancellationToken);

        return new PagedResult<ProductSummaryDto>(items, criteria.Page, criteria.PageSize, totalCount);
    }

    public Task<ProductDetailDto?> GetVisibleProductAsync(Guid id, CancellationToken cancellationToken) =>
        VisibleProducts()
            .Where(x => x.Product.Id == id)
            .ProjectToDetail()
            .TagWith("GetPublicProduct")
            .SingleOrDefaultAsync(cancellationToken);

    public async Task<IReadOnlyList<CategoryDto>> ListCategoriesAsync(CancellationToken cancellationToken) =>
        await db.Categories.AsNoTracking()
            .OrderBy(c => EF.Functions.Collate(c.Name, Collations.Vietnamese)) // "Áo" trước "Túi xách" (không theo byte)
            .ThenBy(c => c.Id)
            .ProjectToDto()
            .TagWith("ListCategories")
            .ToListAsync(cancellationToken);

    /// <summary>Sản phẩm public (Quy tắc 3) kèm tên danh mục.</summary>
    private IQueryable<ProductWithCategory> VisibleProducts() =>
        db.Products.AsNoTracking()
            .Where(p => p.IsVisible)
            .Join(
                db.Categories.AsNoTracking(),
                p => p.CategoryId,
                c => c.Id,
                (p, c) => new ProductWithCategory { Product = p, CategoryName = c.Name });

    /// <summary>Whitelist → OrderBy cố định; luôn có khoá phụ duy nhất (id) để phân trang ổn định.</summary>
    private static IQueryable<ProductWithCategory> Sort(IQueryable<ProductWithCategory> rows, ProductSort sort) => sort switch
    {
        ProductSort.PriceAsc => rows.OrderBy(x => x.Product.Price.Amount).ThenBy(x => x.Product.Id),
        ProductSort.PriceDesc => rows.OrderByDescending(x => x.Product.Price.Amount).ThenBy(x => x.Product.Id),
        ProductSort.NameAsc => rows.OrderBy(x => x.Product.Name).ThenBy(x => x.Product.Id),
        _ => rows.OrderByDescending(x => x.Product.CreatedAt).ThenByDescending(x => x.Product.Id),
    };

    private static string EscapeLike(string value) => value
        .Replace(_likeEscape, _likeEscape + _likeEscape, StringComparison.Ordinal)
        .Replace("%", _likeEscape + "%", StringComparison.Ordinal)
        .Replace("_", _likeEscape + "_", StringComparison.Ordinal);
}
