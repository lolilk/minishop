using Microsoft.AspNetCore.OutputCaching;
using MiniShop.Application.Abstractions;

namespace MiniShop.Api.Caching;

/// <summary>
/// Decorator của <see cref="ICatalogCacheInvalidator"/> (Infrastructure, HybridCache): sau khi xoá HybridCache thì xoá
/// response đã lưu trong output cache theo tag. Command admin không đổi gì — vẫn gọi đúng port sau <c>SaveChanges</c>.
/// </summary>
/// <remarks>
/// <para>
/// Thứ tự: HybridCache TRƯỚC, output cache SAU. Ngược lại thì một request chen giữa hai bước sẽ miss output cache, đọc
/// HybridCache còn bản cũ rồi lưu lại response cũ tới hết TTL. Output cache vẫn được xoá (<c>finally</c>) kể cả khi
/// bước HybridCache ném lỗi (vd. Redis lỗi).
/// </para>
/// <para>
/// Dùng <see cref="CancellationToken.None"/> như <c>HybridCatalogCacheInvalidator</c>: lúc gọi DB đã commit, client
/// ngắt kết nối không được để lại response cũ (sản phẩm vừa ẩn vẫn hiện — Quy tắc 3).
/// </para>
/// </remarks>
internal sealed class OutputCacheCatalogInvalidator(ICatalogCacheInvalidator inner, IOutputCacheStore store)
    : ICatalogCacheInvalidator
{
    public async Task InvalidateProductAsync(Guid productId, CancellationToken cancellationToken)
    {
        try
        {
            await inner.InvalidateProductAsync(productId, cancellationToken);
        }
        finally
        {
            await store.EvictByTagAsync(CatalogOutputCache.ProductListTag, CancellationToken.None);
            await store.EvictByTagAsync(CatalogOutputCache.ProductTag(productId), CancellationToken.None);
        }
    }

    public async Task InvalidateProductsAsync(CancellationToken cancellationToken)
    {
        try
        {
            await inner.InvalidateProductsAsync(cancellationToken);
        }
        finally
        {
            await store.EvictByTagAsync(CatalogOutputCache.ProductsTag, CancellationToken.None);
        }
    }

    public async Task InvalidateCategoriesAsync(CancellationToken cancellationToken)
    {
        try
        {
            await inner.InvalidateCategoriesAsync(cancellationToken);
        }
        finally
        {
            // DTO sản phẩm chứa categoryName → đổi danh mục thì xoá cả response sản phẩm.
            await store.EvictByTagAsync(CatalogOutputCache.CategoriesTag, CancellationToken.None);
            await store.EvictByTagAsync(CatalogOutputCache.ProductsTag, CancellationToken.None);
        }
    }
}
