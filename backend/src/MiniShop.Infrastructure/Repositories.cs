using Microsoft.EntityFrameworkCore;
using MiniShop.Application;
using MiniShop.Domain;

namespace MiniShop.Infrastructure;

internal sealed class ProductReader(AppDbContext db) : IProductReader
{
    public async Task<PagedResult<ProductDto>> ListAsync(string? search, int page, int pageSize, CancellationToken ct)
    {
        var query = db.Products.AsNoTracking().Where(p => !p.IsHidden); // Quy tắc 3: ẩn thì khách không thấy
        if (!string.IsNullOrWhiteSpace(search))
        {
            query = query.Where(p => EF.Functions.ILike(p.Name, $"%{search.Trim()}%")); // tham số hoá, không nối chuỗi SQL
        }

        var total = await query.CountAsync(ct);
        var rows = await query.OrderBy(p => p.Name).Skip((page - 1) * pageSize).Take(pageSize)
            .Select(p => new { p.Id, p.Name, p.Price }) // projection: chỉ lấy cột cần
            .ToListAsync(ct);
        return new PagedResult<ProductDto>([.. rows.Select(r => new ProductDto(r.Id, r.Name, r.Price.Amount))], page, pageSize, total);
    }
}

internal sealed class OrderRepository(AppDbContext db) : IOrderRepository
{
    public Task<Order?> GetAsync(Guid id, CancellationToken ct) => db.Orders.FirstOrDefaultAsync(o => o.Id == id, ct);

    public async Task<IReadOnlyList<OrderDto>> ListAsync(CancellationToken ct)
    {
        var orders = await db.Orders.AsNoTracking().OrderBy(o => o.CreatedAt).ToListAsync(ct);
        return [.. orders.Select(o => new OrderDto(o.Id, o.Status.ToString(), o.Total.Amount))];
    }
}
