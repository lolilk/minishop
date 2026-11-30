using Microsoft.EntityFrameworkCore;
using MiniShop.Application;
using MiniShop.Domain;

namespace MiniShop.Infrastructure;

internal sealed class CategoryRepository(AppDbContext db) : ICategoryRepository
{
    public Task<Category?> GetAsync(Guid id, CancellationToken ct) => db.Categories.FirstOrDefaultAsync(c => c.Id == id, ct);

    public Task<bool> NameExistsAsync(string name, Guid? exceptId, CancellationToken ct) =>
        db.Categories.AnyAsync(c => c.Name.ToLower() == name.ToLower() && c.Id != exceptId, ct);

    // IgnoreQueryFilters: sản phẩm đã xoá mềm vẫn còn khoá ngoại tới danh mục
    public Task<bool> HasProductsAsync(Guid id, CancellationToken ct) =>
        db.Products.IgnoreQueryFilters().AnyAsync(p => p.CategoryId == id, ct);

    public void Add(Category category) => db.Categories.Add(category);
    public void Remove(Category category) => db.Categories.Remove(category);
}

internal sealed class ProductRepository(AppDbContext db) : IProductRepository
{
    public Task<Product?> GetAsync(Guid id, CancellationToken ct) => db.Products.FirstOrDefaultAsync(p => p.Id == id, ct);

    public async Task<IReadOnlyList<Product>> GetManyAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct) =>
        await db.Products.Where(p => ids.Contains(p.Id)).ToListAsync(ct);

    public void Add(Product product) => db.Products.Add(product);
}

internal sealed class OrderRepository(AppDbContext db) : IOrderRepository
{
    public Task<Order?> GetAsync(Guid id, CancellationToken ct) => db.Orders.FirstOrDefaultAsync(o => o.Id == id, ct);

    public Task<Order?> GetForCustomerAsync(Guid id, Guid customerId, CancellationToken ct) =>
        db.Orders.FirstOrDefaultAsync(o => o.Id == id && o.CustomerId == customerId, ct);

    public void Add(Order order) => db.Orders.Add(order);
}
