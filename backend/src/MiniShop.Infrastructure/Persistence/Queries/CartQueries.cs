using Microsoft.EntityFrameworkCore;
using MiniShop.Application.Abstractions;
using MiniShop.Application.Features.ShoppingCart;

namespace MiniShop.Infrastructure.Persistence.Queries;

/// <summary>
/// Sản phẩm hiện hành cho giỏ hàng: MỘT query <c>id = ANY(@ids)</c>, projection thẳng ra DTO, không cache. Tắt ĐÚNG
/// filter SoftDelete (không tắt filter khác) để dòng của sản phẩm đã xoá vẫn hiện tên kèm cờ không còn bán.
/// </summary>
internal sealed class CartQueries(AppDbContext db) : ICartQueries
{
    public async Task<IReadOnlyList<CartProductDto>> GetProductsAsync(
        IReadOnlyCollection<Guid> productIds,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(productIds);
        if (productIds.Count == 0)
        {
            return [];
        }

        return await db.Products.AsNoTracking()
            .IgnoreQueryFilters([QueryFilters.SoftDelete])
            .Where(p => productIds.Contains(p.Id))
            .Select(p => new CartProductDto(p.Id, p.Name, p.Price.Amount, p.ImageUrl, p.IsVisible && !p.IsDeleted))
            .TagWith("CartProducts")
            .ToListAsync(cancellationToken);
    }
}
