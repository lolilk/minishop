using Microsoft.AspNetCore.OutputCaching;
using Microsoft.Extensions.Options;
using MiniShop.Application.Abstractions;

namespace MiniShop.Api.Caching;

/// <summary>
/// Output caching cho GET public của catalog (N10, mục <c>Caching:Output</c>). Lớp này đứng TRƯỚC HybridCache (T3.2):
/// hit thì trả nguyên byte response đã lưu, không chạy endpoint, Mediator hay serialize JSON.
/// </summary>
public sealed class CatalogOutputCacheOptions
{
    public const string SectionName = "Caching:Output";

    /// <summary>Tắt = endpoint catalog chạy như trước (chỉ còn HybridCache). Mặc định bật.</summary>
    public bool Enabled { get; init; } = true;

    /// <summary>
    /// TTL của một response đã lưu. Mặc định 30 giây. Dữ liệu mới hiện ngay nhờ xoá theo tag
    /// (<see cref="OutputCacheCatalogInvalidator"/>); TTL chỉ chặn trên cửa sổ race "request đọc bản cũ trước khi admin
    /// xoá tag rồi lưu response SAU khi xoá" và độ cũ giữa nhiều instance (store in-memory không chia sẻ).
    /// </summary>
    public TimeSpan Expiration { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>Tổng dung lượng tối đa của store in-memory (MB). Đầy thì entry cũ bị đẩy ra. Mặc định 32 MB.</summary>
    public int SizeLimitMegabytes { get; init; } = 32;
}

internal static class CatalogOutputCache
{
    /// <summary>Mọi response sản phẩm (danh sách + chi tiết): xoá khi đổi nhiều sản phẩm hoặc đổi danh mục.</summary>
    public const string ProductsTag = "catalog:products";

    /// <summary>Mọi trang danh sách sản phẩm: một sản phẩm đổi thì có thể vào/ra/đổi vị trí ở bất kỳ trang nào.</summary>
    public const string ProductListTag = "catalog:products:list";

    /// <summary>Danh sách danh mục.</summary>
    public const string CategoriesTag = "catalog:categories";

    /// <summary>
    /// Query mà danh sách phụ thuộc — khoá cache gồm đúng các key này (không phân biệt hoa thường tên key). Query lạ
    /// (<c>?utm=…</c>) bị bỏ qua: không tạo entry mới, và endpoint vốn không đọc chúng.
    /// </summary>
    internal static readonly string[] ProductListQueryKeys = ["page", "pageSize", "categoryId", "search", "sort"];

    /// <summary>Response phải nhỏ: trang 50 sản phẩm chỉ vài chục KB. Lớn hơn thì không lưu.</summary>
    private const long _maximumBodySize = 1024 * 1024;

    /// <summary>Policy của <c>GET /products</c>.</summary>
    public static readonly IOutputCachePolicy ProductList = new CatalogOutputCachePolicy(
        ProductListQueryKeys, static _ => [ProductsTag, ProductListTag]);

    /// <summary>Policy của <c>GET /products/{id}</c> — thêm tag riêng của sản phẩm để sửa một SP chỉ xoá chi tiết của nó.</summary>
    public static readonly IOutputCachePolicy ProductDetail = new CatalogOutputCachePolicy(
        [], static http => Guid.TryParse(http.Request.RouteValues["id"]?.ToString(), out var id)
            ? [ProductsTag, ProductTag(id)]
            : null);

    /// <summary>Policy của <c>GET /categories</c>.</summary>
    public static readonly IOutputCachePolicy Categories = new CatalogOutputCachePolicy([], static _ => [CategoriesTag]);

    /// <summary>Tag chi tiết một sản phẩm: <c>catalog:product:{id}</c> (Guid dạng chuẩn, chữ thường).</summary>
    public static string ProductTag(Guid productId) => $"catalog:product:{productId:D}";

    /// <summary>
    /// Đăng ký Output Caching built-in (store in-memory mặc định) và bọc <see cref="ICatalogCacheInvalidator"/> của
    /// Infrastructure để mọi command admin đang xoá HybridCache cũng xoá luôn response đã lưu. Phải gọi SAU
    /// <c>AddInfrastructure</c>.
    /// </summary>
    public static IServiceCollection AddCatalogOutputCache(this IServiceCollection services)
    {
        services.AddOptions<CatalogOutputCacheOptions>()
            .BindConfiguration(CatalogOutputCacheOptions.SectionName)
            .Validate(
                o => o.Expiration > TimeSpan.Zero && o.Expiration <= TimeSpan.FromMinutes(10)
                     && o.SizeLimitMegabytes is >= 1 and <= 1024,
                "Caching:Output: Expiration phải trong (0, 10 phút], SizeLimitMegabytes trong 1–1024.")
            .ValidateOnStart();

        services.AddOutputCache();
        services.AddOptions<OutputCacheOptions>()
            .Configure<IOptions<CatalogOutputCacheOptions>>((output, catalog) =>
            {
                output.SizeLimit = catalog.Value.SizeLimitMegabytes * 1024L * 1024L;
                output.MaximumBodySize = _maximumBodySize;
                output.DefaultExpirationTimeSpan = catalog.Value.Expiration;
            });

        DecorateInvalidator(services);
        return services;
    }

    private static void DecorateInvalidator(IServiceCollection services)
    {
        var inner = services.LastOrDefault(d => d.ServiceType == typeof(ICatalogCacheInvalidator))
            ?? throw new InvalidOperationException(
                "Chưa có ICatalogCacheInvalidator: gọi AddInfrastructure() trước AddApi() (AddCatalogOutputCache bọc nó).");
        services.Remove(inner);
        services.Add(ServiceDescriptor.Describe(
            typeof(ICatalogCacheInvalidator),
            sp => new OutputCacheCatalogInvalidator(CreateInner(sp, inner), sp.GetRequiredService<IOutputCacheStore>()),
            inner.Lifetime));
    }

    private static ICatalogCacheInvalidator CreateInner(IServiceProvider sp, ServiceDescriptor inner) =>
        (ICatalogCacheInvalidator)(inner.ImplementationInstance
            ?? inner.ImplementationFactory?.Invoke(sp)
            ?? ActivatorUtilities.CreateInstance(sp, inner.ImplementationType!));
}
