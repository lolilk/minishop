using MiniShop.Application.Common;
using MiniShop.Application.Features.Catalog;

namespace MiniShop.Application.Abstractions;

/// <summary>
/// Phía đọc của khu quản trị catalog. KHÔNG cache (dữ liệu admin không trộn với cache public — T3.2) và thấy được dữ
/// liệu không public (số sản phẩm ẩn/đã xoá, audit).
/// </summary>
public interface IAdminCatalogQueries
{
    /// <summary>Một trang danh mục, sắp theo tên (thứ tự tiếng Việt), kèm số sản phẩm.</summary>
    Task<PagedResult<AdminCategoryDto>> ListCategoriesAsync(int page, int pageSize, CancellationToken cancellationToken);

    /// <summary>Một danh mục kèm số sản phẩm; <c>null</c> nếu không có.</summary>
    Task<AdminCategoryDto?> GetCategoryAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>
    /// Một trang sản phẩm chưa xoá — GỒM CẢ sản phẩm đang ẩn (khác phía public) — mới nhất trước, kèm tên danh mục và
    /// <c>version</c> để sửa.
    /// </summary>
    Task<PagedResult<AdminProductDto>> ListProductsAsync(int page, int pageSize, CancellationToken cancellationToken);

    /// <summary>Một sản phẩm chưa xoá (ẩn vẫn thấy); <c>null</c> nếu không có hoặc đã xoá mềm.</summary>
    Task<AdminProductDto?> GetProductAsync(Guid id, CancellationToken cancellationToken);
}
