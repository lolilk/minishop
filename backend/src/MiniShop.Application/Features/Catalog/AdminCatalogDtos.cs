namespace MiniShop.Application.Features.Catalog;

/// <summary>Danh mục trong khu quản trị (F15), kèm số sản phẩm đang tham chiếu.</summary>
/// <param name="Id">Id danh mục.</param>
/// <param name="Name">Tên danh mục.</param>
/// <param name="ProductCount">Số sản phẩm chưa xoá (gồm cả đang ẩn).</param>
/// <param name="DeletedProductCount">
/// Số sản phẩm đã xoá mềm vẫn thuộc danh mục. Danh mục chỉ xoá được khi <c>productCount + deletedProductCount = 0</c>.
/// </param>
/// <param name="CreatedAt">Thời điểm tạo.</param>
/// <param name="UpdatedAt">Thời điểm sửa gần nhất; null nếu chưa sửa.</param>
public sealed record AdminCategoryDto(
    Guid Id,
    string Name,
    int ProductCount,
    int DeletedProductCount,
    DateTimeOffset CreatedAt,
    DateTimeOffset? UpdatedAt);

/// <summary>Sản phẩm trong khu quản trị (F16): thấy cả sản phẩm đang ẩn; sản phẩm đã xoá mềm không xuất hiện.</summary>
/// <param name="Id">Id sản phẩm.</param>
/// <param name="Name">Tên sản phẩm.</param>
/// <param name="Description">Mô tả; null khi không có.</param>
/// <param name="Price">Giá hiện hành (VND, số nguyên đồng).</param>
/// <param name="ImageUrl">Đường dẫn ảnh tĩnh (vd <c>/uploads/products/….webp</c>); null khi chưa có ảnh.</param>
/// <param name="CategoryId">Id danh mục.</param>
/// <param name="CategoryName">Tên danh mục.</param>
/// <param name="IsVisible">Đang hiện ở trang khách hay không.</param>
/// <param name="Version">
/// Phiên bản dữ liệu (optimistic concurrency). Gửi lại nguyên giá trị này khi sửa; người khác đã sửa trước → 409.
/// Mỗi lần ghi (sửa, ẩn/hiện, đổi ảnh) đều đổi version.
/// </param>
/// <param name="CreatedAt">Thời điểm tạo.</param>
/// <param name="UpdatedAt">Thời điểm sửa gần nhất; null nếu chưa sửa.</param>
public sealed record AdminProductDto(
    Guid Id,
    string Name,
    string? Description,
    decimal Price,
    string? ImageUrl,
    Guid CategoryId,
    string CategoryName,
    bool IsVisible,
    uint Version,
    DateTimeOffset CreatedAt,
    DateTimeOffset? UpdatedAt);
