using Microsoft.Extensions.Caching.Hybrid;
using MiniShop.Application.Abstractions;

namespace MiniShop.Infrastructure.Caching;

/// <summary>
/// Xoá cache catalog bằng tag của HybridCache. Tag bị xoá có hiệu lực ngay ở L1 của tiến trình này và được ghi xuống L2;
/// L1 của instance KHÁC có thể cũ tối đa <see cref="CatalogCacheOptions.LocalExpiration"/> (đề chạy một instance).
/// </summary>
/// <remarks>
/// Mọi lệnh xoá dùng <see cref="CancellationToken.None"/>, KHÔNG dùng token của request: handler gọi port này sau khi
/// DB đã commit, client ngắt kết nối đúng lúc đó mà huỷ việc xoá thì khách thấy dữ liệu cũ (vd. sản phẩm vừa ẩn) tới hết
/// TTL. Lệnh xoá chạm L1 + Redis (FailFast khi Redis mất kết nối) nên không treo request.
/// </remarks>
internal sealed class HybridCatalogCacheInvalidator(HybridCache cache) : ICatalogCacheInvalidator
{
    private static readonly string[] _categoriesAndProducts = [CatalogCacheKeys.CategoriesTag, CatalogCacheKeys.ProductsTag];

    public async Task InvalidateProductAsync(Guid productId, CancellationToken cancellationToken)
    {
        await cache.RemoveByTagAsync([CatalogCacheKeys.ProductsTag, CatalogCacheKeys.ProductTag(productId)], CancellationToken.None);
        // Xoá thẳng khoá chi tiết: bản ghi bị gỡ khỏi Redis thật (không chỉ bị đánh dấu hết hiệu lực theo tag).
        await cache.RemoveAsync(CatalogCacheKeys.ProductDetail(productId), CancellationToken.None);
    }

    public async Task InvalidateProductsAsync(CancellationToken cancellationToken) =>
        await cache.RemoveByTagAsync(CatalogCacheKeys.ProductsTag, CancellationToken.None);

    public async Task InvalidateCategoriesAsync(CancellationToken cancellationToken) =>
        await cache.RemoveByTagAsync(_categoriesAndProducts, CancellationToken.None);
}
