using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using MiniShop.Application.Abstractions;
using MiniShop.Application.Common;
using MiniShop.Application.Features.Catalog;
using MiniShop.Application.Features.Catalog.Queries;
using MiniShop.Infrastructure.Persistence.Queries;

namespace MiniShop.Infrastructure.Caching;

/// <summary>
/// Decorator của <see cref="ICatalogQueries"/>: HybridCache (L1 bộ nhớ + L2 Redis nếu có) trước <see cref="CatalogQueries"/>.
/// Chỉ cache DTO public; xoá theo tag qua <see cref="ICatalogCacheInvalidator"/>.
/// </summary>
/// <remarks>
/// <para>
/// Mỗi lần miss truy vấn DB trong một scope DI RIÊNG: HybridCache gộp các request trùng khoá vào một lần gọi factory
/// (chống stampede), nên factory có thể chạy tiếp sau khi request khởi xướng đã huỷ và scope của nó đã dispose. Dùng
/// DbContext riêng thì request đang chờ không bao giờ nhận DbContext đã dispose.
/// </para>
/// <para>
/// Chi tiết sản phẩm KHÔNG cache kết quả null (không có / ẩn / đã xoá): (1) id ngẫu nhiên là vô hạn — cache 404 cho phép
/// làm phình L1/Redis bằng GUID rác; (2) sản phẩm ẩn được hiện lại thì trang chi tiết đúng ngay cả khi lệnh xoá tag bị lỡ.
/// Đổi lại nhánh miss của chi tiết không có chống stampede (đọc khoá chính, rẻ). Nhánh miss là "đọc DB → SetAsync": nếu
/// admin ẩn sản phẩm và xoá tag đúng giữa hai bước, bản "đang hiện" vẫn được ghi → entry chi tiết có TTL ngắn riêng
/// (<see cref="CatalogCacheOptions.DetailExpiration"/>, mặc định 30 giây) để chặn trên cửa sổ đó.
/// </para>
/// <para>
/// Danh sách chỉ cache tổ hợp có số lượng HỮU HẠN (xem <see cref="IsCacheableListAsync"/>): người ẩn danh không thể tạo
/// khoá mới vô hạn bằng từ khoá tự do, trang sâu, cỡ trang lạ hay <c>categoryId</c> ngẫu nhiên. Tổ hợp khác đọc thẳng DB
/// (tìm kiếm đã có index GIN trigram).
/// </para>
/// </remarks>
internal sealed class CachedCatalogQueries(
    HybridCache cache,
    IServiceScopeFactory scopeFactory,
    IOptions<CatalogCacheOptions> options) : ICatalogQueries
{
    /// <summary>Chỉ đọc L1/L2: không gọi factory, không ghi gì.</summary>
    private static readonly HybridCacheEntryOptions _readOnly = new()
    {
        Flags = HybridCacheEntryFlags.DisableUnderlyingData
                | HybridCacheEntryFlags.DisableLocalCacheWrite
                | HybridCacheEntryFlags.DisableDistributedCacheWrite,
    };

    /// <summary>Trang lớn nhất của danh sách được cache. Trang sâu hơn hiếm khi được xem, đọc thẳng DB.</summary>
    internal const int MaxCachedPage = 5;

    private readonly HybridCacheEntryOptions _entryOptions = new()
    {
        Expiration = options.Value.Expiration,
        LocalCacheExpiration = options.Value.LocalExpiration,
    };

    private readonly HybridCacheEntryOptions _detailEntryOptions = new()
    {
        Expiration = Min(options.Value.DetailExpiration, options.Value.Expiration),
        LocalCacheExpiration = Min(options.Value.DetailExpiration, options.Value.LocalExpiration),
    };

    public async Task<PagedResult<ProductSummaryDto>> ListVisibleProductsAsync(
        ProductListCriteria criteria,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(criteria);

        if (!await IsCacheableListAsync(criteria, cancellationToken))
        {
            return await QueryAsync(scopeFactory, q => q.ListVisibleProductsAsync(criteria, cancellationToken));
        }

        return await cache.GetOrCreateAsync(
            CatalogCacheKeys.ProductList(criteria),
            (scopeFactory, criteria),
            static (state, ct) => QueryAsync(state.scopeFactory, q => q.ListVisibleProductsAsync(state.criteria, ct)),
            _entryOptions,
            CatalogCacheKeys.ListTags,
            cancellationToken);
    }

    public async Task<ProductDetailDto?> GetVisibleProductAsync(Guid id, CancellationToken cancellationToken)
    {
        var key = CatalogCacheKeys.ProductDetail(id);
        var cached = await cache.GetOrCreateAsync<ProductDetailDto?>(
            key,
            static _ => ValueTask.FromResult<ProductDetailDto?>(null),
            _readOnly,
            cancellationToken: cancellationToken);
        if (cached is not null)
        {
            return cached;
        }

        var product = await QueryAsync(scopeFactory, q => q.GetVisibleProductAsync(id, cancellationToken));
        if (product is not null)
        {
            await cache.SetAsync(key, product, _detailEntryOptions, CatalogCacheKeys.DetailTags(id), cancellationToken);
        }

        return product;
    }

    public async Task<IReadOnlyList<CategoryDto>> ListCategoriesAsync(CancellationToken cancellationToken) =>
        await cache.GetOrCreateAsync(
            CatalogCacheKeys.CategoryList,
            scopeFactory,
            static (factory, ct) => QueryAsync(factory, q => q.ListCategoriesAsync(ct)),
            _entryOptions,
            CatalogCacheKeys.CategoryListTags,
            cancellationToken);

    /// <summary>
    /// Chỉ cache khi: không có từ khoá, trang ≤ <see cref="MaxCachedPage"/>, cỡ trang mặc định (FE luôn dùng 12), và
    /// <c>categoryId</c> trống hoặc là danh mục ĐANG có (tra danh sách danh mục đã cache, không thêm truy vấn DB khi
    /// hit). Số khoá tối đa = (1 + số danh mục) × số cách sắp xếp × <see cref="MaxCachedPage"/> — do admin quyết định,
    /// không phụ thuộc input của khách.
    /// </summary>
    private async ValueTask<bool> IsCacheableListAsync(ProductListCriteria criteria, CancellationToken cancellationToken)
    {
        if (criteria.Search is not null
            || criteria.Page > MaxCachedPage
            || criteria.PageSize != ListProductsQuery.DefaultPageSize)
        {
            return false;
        }

        if (criteria.CategoryId is not { } categoryId)
        {
            return true;
        }

        var categories = await ListCategoriesAsync(cancellationToken);
        return categories.Any(c => c.Id == categoryId);
    }

    private static TimeSpan Min(TimeSpan a, TimeSpan b) => a < b ? a : b;

    private static async ValueTask<T> QueryAsync<T>(IServiceScopeFactory scopeFactory, Func<CatalogQueries, Task<T>> query)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        return await query(scope.ServiceProvider.GetRequiredService<CatalogQueries>());
    }
}
