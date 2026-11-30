using Microsoft.EntityFrameworkCore;
using MiniShop.Application.Abstractions;
using MiniShop.Domain.Catalog;
using MiniShop.Infrastructure.Persistence.Configurations;

namespace MiniShop.Infrastructure.Persistence.Repositories;

internal sealed class ProductRepository(AppDbContext db) : IProductRepository
{
    public Task<Product?> GetByIdAsync(Guid id, CancellationToken cancellationToken) =>
        db.Products.SingleOrDefaultAsync(p => p.Id == id, cancellationToken);

    public async Task<IReadOnlyList<Product>> GetByIdsAsync(
        IReadOnlyCollection<Guid> ids,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ids);
        if (ids.Count == 0)
        {
            return [];
        }

        // Một query `id = ANY(@ids)` thay vì N lần GetById.
        return await db.Products.Where(p => ids.Contains(p.Id)).ToListAsync(cancellationToken);
    }

    public void Add(Product product) => db.Products.Add(product);

    // Giá trị GỐC của token xmin quyết định mệnh đề WHERE xmin = @v của câu UPDATE (không phải giá trị vừa đọc từ DB).
    public void SetExpectedVersion(Product product, uint version) =>
        db.Entry(product).Property<uint>(AggregateConfigurationExtensions.VersionProperty).OriginalValue = version;
}
