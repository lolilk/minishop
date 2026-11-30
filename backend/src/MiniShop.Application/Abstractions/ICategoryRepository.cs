using MiniShop.Domain.Catalog;

namespace MiniShop.Application.Abstractions;

/// <summary>
/// Phía ghi của aggregate <see cref="Category"/> (F15). Đọc để hiển thị cho admin đi qua
/// <see cref="IAdminCatalogQueries"/> (projection), không qua đây.
/// </summary>
public interface ICategoryRepository
{
    /// <summary>Danh mục được track để sửa/xoá; <c>null</c> nếu không có.</summary>
    Task<Category?> GetByIdAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Danh mục có tồn tại không (gán sản phẩm vào danh mục — F16).</summary>
    Task<bool> ExistsAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>
    /// Đã có danh mục khác (khác <paramref name="excludeId"/>) mang tên này chưa — so sánh KHÔNG phân biệt hoa thường,
    /// cùng quy tắc với unique index trong DB (index là chốt chặn cuối khi hai request chạy đua).
    /// </summary>
    Task<bool> NameExistsAsync(string name, Guid? excludeId, CancellationToken cancellationToken);

    /// <summary>
    /// Số sản phẩm đang tham chiếu danh mục, TÍNH CẢ sản phẩm đã xoá mềm (chúng vẫn giữ khoá ngoại tới danh mục).
    /// </summary>
    Task<CategoryProductUsage> CountProductsAsync(Guid categoryId, CancellationToken cancellationToken);

    void Add(Category category);

    void Remove(Category category);
}

/// <summary>Sản phẩm còn tham chiếu một danh mục.</summary>
/// <param name="Active">Chưa xoá (gồm cả đang ẩn).</param>
/// <param name="Deleted">Đã xoá mềm.</param>
public sealed record CategoryProductUsage(int Active, int Deleted)
{
    public int Total => Active + Deleted;
}
