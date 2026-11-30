using MiniShop.Application.Abstractions;
using MiniShop.Domain.Common;

namespace MiniShop.Application.Features.Catalog;

/// <summary>
/// Lỗi nghiệp vụ của danh mục → 409 kèm <c>code</c> ổn định (FE dựa vào code, message là tiếng Việt để hiện thẳng).
/// </summary>
public static class CategoryErrors
{
    public const string NameConflict = "category.name_conflict";
    public const string HasProducts = "category.has_products";

    public static DomainException NameTaken(string name) =>
        new(NameConflict, $"Danh mục \"{name}\" đã tồn tại (tên danh mục không phân biệt hoa thường).");

    public static DomainException StillHasProducts(CategoryProductUsage usage) => new(
        HasProducts,
        usage switch
        {
            { Deleted: 0 } => $"Không thể xoá: danh mục còn {usage.Active} sản phẩm. Hãy chuyển hoặc xoá các sản phẩm này trước.",
            { Active: 0 } => $"Không thể xoá: danh mục còn {usage.Deleted} sản phẩm đã xoá. Sản phẩm đã xoá vẫn gắn với "
                + "danh mục để giữ lịch sử, nên danh mục này không xoá được (có thể đổi tên).",
            _ => $"Không thể xoá: danh mục còn {usage.Total} sản phẩm (kể cả {usage.Deleted} sản phẩm đã xoá).",
        });

    /// <summary>Đường đua: sản phẩm được gán vào danh mục ngay sau bước đếm — DB chặn bằng khoá ngoại.</summary>
    public static DomainException StillHasProducts() =>
        new(HasProducts, "Không thể xoá: danh mục vừa được gán sản phẩm. Vui lòng tải lại.");
}
