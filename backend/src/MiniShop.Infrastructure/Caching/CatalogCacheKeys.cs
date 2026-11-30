using System.Globalization;
using MiniShop.Application.Features.Catalog;

namespace MiniShop.Infrastructure.Caching;

/// <summary>
/// Khoá và tag cache của catalog public. Khoá chỉ dựng từ tham số public đã chuẩn hoá (không user, không role, không dữ
/// liệu admin) và có tiền tố phiên bản: đổi hình dạng DTO thì tăng <c>v1</c> → <c>v2</c> để không đọc nhầm bản cũ trong Redis.
/// </summary>
internal static class CatalogCacheKeys
{
    /// <summary>Tag của mọi danh sách và mọi chi tiết sản phẩm.</summary>
    public const string ProductsTag = "products";

    /// <summary>Tag của danh sách danh mục.</summary>
    public const string CategoriesTag = "categories";

    private const string _prefix = "catalog:v1:";

    public static readonly string[] ListTags = [ProductsTag];

    public static readonly string[] CategoryListTags = [CategoriesTag];

    public const string CategoryList = _prefix + "categories";

    /// <summary>Tag của một sản phẩm: <c>product:{id}</c>.</summary>
    public static string ProductTag(Guid productId) => $"product:{productId}";

    public static string[] DetailTags(Guid productId) => [ProductsTag, ProductTag(productId)];

    public static string ProductDetail(Guid productId) => $"{_prefix}products:detail:{productId}";

    /// <summary>
    /// Đủ MỌI input mà kết quả phụ thuộc (danh mục, sắp xếp, trang, cỡ trang, từ khoá). Từ khoá giữ nguyên văn (đã trim,
    /// không hạ chữ thường — tránh hai từ khoá cho kết quả ILIKE khác nhau dùng chung khoá) và được percent-encode, đặt cuối
    /// khoá: không chứa <c>:</c> hay ký tự điều khiển nên không thể "chạm" sang phần khác của khoá.
    /// </summary>
    public static string ProductList(ProductListCriteria criteria) => string.Create(
        CultureInfo.InvariantCulture,
        $"{_prefix}products:list:c={criteria.CategoryId?.ToString() ?? "all"}:s={criteria.Sort}:p={criteria.Page}:n={criteria.PageSize}:q={(criteria.Search is null ? string.Empty : Uri.EscapeDataString(criteria.Search))}");
}
