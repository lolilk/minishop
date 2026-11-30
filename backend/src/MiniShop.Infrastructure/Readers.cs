using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Hybrid;
using MiniShop.Application;
using MiniShop.Domain;

namespace MiniShop.Infrastructure;

internal sealed class CatalogReader(AppDbContext db, HybridCache cache) : ICatalogReader
{
    public const string Tag = "catalog";
    private static readonly HybridCacheEntryOptions Options = new() { Expiration = TimeSpan.FromMinutes(10) };

    public async Task<PagedResult<ProductSummaryDto>> ListAsync(ProductFilter f, CancellationToken ct) =>
        await cache.GetOrCreateAsync($"products:{f.Search}|{f.CategoryId}|{f.Sort}|{f.Page}|{f.PageSize}",
            async token => await QueryListAsync(f, token), Options, [Tag], ct);

    public async Task<ProductDetailDto?> GetAsync(Guid id, CancellationToken ct) =>
        await cache.GetOrCreateAsync($"product:{id}", async token =>
        {
            var row = await (from p in db.Products.AsNoTracking()
                             join c in db.Categories on p.CategoryId equals c.Id
                             where p.Id == id && !p.IsHidden // Quy tắc 3: ẩn thì khách không thấy
                             select new { p.Id, p.Name, p.Description, p.Price, p.ImageUrl, p.CategoryId, CategoryName = c.Name })
                .FirstOrDefaultAsync(token);
            return row is null ? null
                : new ProductDetailDto(row.Id, row.Name, row.Description, row.Price.Amount, row.ImageUrl, row.CategoryId, row.CategoryName);
        }, Options, [Tag], ct);

    public async Task<IReadOnlyList<CategoryDto>> ListCategoriesAsync(CancellationToken ct) =>
        await cache.GetOrCreateAsync("categories", async token =>
            (IReadOnlyList<CategoryDto>)await db.Categories.AsNoTracking().OrderBy(c => c.Name)
                .Select(c => new CategoryDto(c.Id, c.Name)).ToListAsync(token), Options, [Tag], ct);

    public async Task<PagedResult<AdminProductDto>> ListForAdminAsync(string? search, int page, int pageSize, CancellationToken ct)
    {
        var query = db.Products.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(search)) query = query.Where(p => EF.Functions.ILike(p.Name, $"%{search}%"));
        var total = await query.CountAsync(ct);
        var rows = await (from p in query
                          join c in db.Categories on p.CategoryId equals c.Id
                          orderby p.Name
                          select new { p.Id, p.Name, p.Description, p.Price, p.ImageUrl, p.CategoryId, CategoryName = c.Name, p.IsHidden })
            .Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        return new PagedResult<AdminProductDto>(
            [.. rows.Select(r => new AdminProductDto(r.Id, r.Name, r.Description, r.Price.Amount, r.ImageUrl, r.CategoryId, r.CategoryName, r.IsHidden))],
            page, pageSize, total);
    }

    private async Task<PagedResult<ProductSummaryDto>> QueryListAsync(ProductFilter f, CancellationToken ct)
    {
        var query = db.Products.AsNoTracking().Where(p => !p.IsHidden);
        if (!string.IsNullOrWhiteSpace(f.Search)) query = query.Where(p => EF.Functions.ILike(p.Name, $"%{f.Search}%"));
        if (f.CategoryId is { } categoryId) query = query.Where(p => p.CategoryId == categoryId);
        query = f.Sort switch
        {
            "price_asc" => query.OrderBy(p => p.Price).ThenBy(p => p.Name),
            "price_desc" => query.OrderByDescending(p => p.Price).ThenBy(p => p.Name),
            "newest" => query.OrderByDescending(p => p.CreatedAt),
            _ => query.OrderBy(p => p.Name),
        };
        var total = await query.CountAsync(ct);
        var rows = await (from p in query.Skip((f.Page - 1) * f.PageSize).Take(f.PageSize)
                          join c in db.Categories on p.CategoryId equals c.Id
                          select new { p.Id, p.Name, p.Price, p.ImageUrl, p.CategoryId, CategoryName = c.Name })
            .ToListAsync(ct);
        return new PagedResult<ProductSummaryDto>(
            [.. rows.Select(r => new ProductSummaryDto(r.Id, r.Name, r.Price.Amount, r.ImageUrl, r.CategoryId, r.CategoryName))],
            f.Page, f.PageSize, total);
    }
}

internal sealed class CatalogCache(HybridCache cache) : ICatalogCache
{
    public async Task InvalidateAsync(CancellationToken ct) => await cache.RemoveByTagAsync(CatalogReader.Tag, ct);
}

internal sealed class OrderReader(AppDbContext db) : IOrderReader
{
    public async Task<PagedResult<OrderSummaryDto>> ListAsync(
        Guid? customerId, OrderStatus? status, int page, int pageSize, CancellationToken ct)
    {
        var query = db.Orders.AsNoTracking();
        if (customerId is { } id) query = query.Where(o => o.CustomerId == id);
        if (status is { } s) query = query.Where(o => o.Status == s);
        var total = await query.CountAsync(ct);
        var rows = await query.OrderByDescending(o => o.CreatedAt).Skip((page - 1) * pageSize).Take(pageSize)
            .Select(o => new { o.Id, o.CreatedAt, o.Status, o.Total, o.Shipping.RecipientName })
            .ToListAsync(ct);
        return new PagedResult<OrderSummaryDto>(
            [.. rows.Select(r => new OrderSummaryDto(r.Id, r.CreatedAt, r.Status.ToString(), r.Total.Amount, r.RecipientName))],
            page, pageSize, total);
    }

    public async Task<OrderDetailDto?> GetAsync(Guid id, Guid? customerId, CancellationToken ct)
    {
        var order = await db.Orders.AsNoTracking()
            .FirstOrDefaultAsync(o => o.Id == id && (customerId == null || o.CustomerId == customerId), ct);
        return order is null ? null : new OrderDetailDto(
            order.Id, order.CreatedAt, order.Status.ToString(), order.Total.Amount,
            order.Shipping.RecipientName, order.Shipping.Phone, order.Shipping.Address,
            [.. order.Items.Select(i => new OrderItemDto(i.ProductId, i.ProductName, i.UnitPrice.Amount, i.Quantity, i.LineTotal.Amount))]);
    }
}
