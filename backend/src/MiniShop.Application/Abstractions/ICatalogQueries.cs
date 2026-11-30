using MiniShop.Application.Common;
using MiniShop.Application.Features.Catalog;

namespace MiniShop.Application.Abstractions;

/// <summary>
/// Phía đọc public của catalog (CQRS read side). Infrastructure trả thẳng DTO bằng projection, không track, không đi
/// qua aggregate. Quy tắc 3: mọi method chỉ thấy sản phẩm đang hiện và chưa xoá mềm.
/// </summary>
public interface ICatalogQueries
{
    /// <summary>Một trang sản phẩm đang bán, lọc/tìm/sắp xếp theo <paramref name="criteria"/>; thứ tự ổn định.</summary>
    Task<PagedResult<ProductSummaryDto>> ListVisibleProductsAsync(ProductListCriteria criteria, CancellationToken cancellationToken);

    /// <summary>Chi tiết sản phẩm đang bán; <c>null</c> nếu không có, đang ẩn hoặc đã xoá mềm.</summary>
    Task<ProductDetailDto?> GetVisibleProductAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Mọi danh mục, sắp theo tên.</summary>
    Task<IReadOnlyList<CategoryDto>> ListCategoriesAsync(CancellationToken cancellationToken);
}
