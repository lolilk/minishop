using Microsoft.EntityFrameworkCore;
using MiniShop.Application.Abstractions;
using MiniShop.Domain.Catalog;

namespace MiniShop.Infrastructure.Persistence.Repositories;

internal sealed class CategoryRepository(AppDbContext db) : ICategoryRepository
{
    public Task<Category?> GetByIdAsync(Guid id, CancellationToken cancellationToken) =>
        db.Categories.SingleOrDefaultAsync(c => c.Id == id, cancellationToken);

    public Task<bool> ExistsAsync(Guid id, CancellationToken cancellationToken) =>
        db.Categories.AsNoTracking().AnyAsync(c => c.Id == id, cancellationToken);

    // Cùng collation với unique index ix_categories_name → kết quả khớp đúng thứ DB sẽ chặn (và dùng được index).
    public Task<bool> NameExistsAsync(string name, Guid? excludeId, CancellationToken cancellationToken) =>
        db.Categories.AsNoTracking()
            .Where(c => EF.Functions.Collate(c.Name, Collations.CaseInsensitive) == name)
            .Where(c => excludeId == null || c.Id != excludeId)
            .TagWith("CategoryNameExists")
            .AnyAsync(cancellationToken);

    public async Task<CategoryProductUsage> CountProductsAsync(Guid categoryId, CancellationToken cancellationToken)
    {
        // Bỏ filter SoftDelete: sản phẩm đã xoá mềm vẫn giữ FK tới danh mục, đếm thiếu thì DELETE sẽ vướng FK (500).
        var counts = await db.Products.IgnoreQueryFilters([QueryFilters.SoftDelete]).AsNoTracking()
            .Where(p => p.CategoryId == categoryId)
            .GroupBy(p => p.IsDeleted)
            .Select(g => new { IsDeleted = g.Key, Count = g.Count() })
            .TagWith("CountCategoryProducts")
            .ToListAsync(cancellationToken);

        return new CategoryProductUsage(
            Active: counts.SingleOrDefault(c => !c.IsDeleted)?.Count ?? 0,
            Deleted: counts.SingleOrDefault(c => c.IsDeleted)?.Count ?? 0);
    }

    public void Add(Category category) => db.Categories.Add(category);

    public void Remove(Category category) => db.Categories.Remove(category);
}
