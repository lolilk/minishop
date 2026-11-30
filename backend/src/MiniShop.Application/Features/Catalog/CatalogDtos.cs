namespace MiniShop.Application.Features.Catalog;

/// <summary>Sản phẩm trong danh sách public (F1–F3). Chỉ dữ liệu public: không có cờ ẩn/xoá, audit, version.</summary>
/// <param name="Id">Id sản phẩm.</param>
/// <param name="Name">Tên sản phẩm.</param>
/// <param name="Price">Giá hiện hành (VND, số nguyên đồng).</param>
/// <param name="ImageUrl">Đường dẫn ảnh; null khi chưa có ảnh.</param>
/// <param name="CategoryId">Id danh mục.</param>
/// <param name="CategoryName">Tên danh mục.</param>
public sealed record ProductSummaryDto(
    Guid Id,
    string Name,
    decimal Price,
    string? ImageUrl,
    Guid CategoryId,
    string CategoryName);

/// <summary>Chi tiết sản phẩm public (F4).</summary>
/// <param name="Id">Id sản phẩm.</param>
/// <param name="Name">Tên sản phẩm.</param>
/// <param name="Description">Mô tả; null khi không có.</param>
/// <param name="Price">Giá hiện hành (VND, số nguyên đồng).</param>
/// <param name="ImageUrl">Đường dẫn ảnh; null khi chưa có ảnh.</param>
/// <param name="CategoryId">Id danh mục.</param>
/// <param name="CategoryName">Tên danh mục.</param>
public sealed record ProductDetailDto(
    Guid Id,
    string Name,
    string? Description,
    decimal Price,
    string? ImageUrl,
    Guid CategoryId,
    string CategoryName);

/// <summary>Danh mục sản phẩm (bộ lọc ở trang danh sách).</summary>
/// <param name="Id">Id danh mục.</param>
/// <param name="Name">Tên danh mục.</param>
public sealed record CategoryDto(Guid Id, string Name);

/// <summary>Thứ tự sắp xếp danh sách sản phẩm public (whitelist; không dựng biểu thức từ chuỗi client).</summary>
public enum ProductSort
{
    /// <summary>Mới nhất trước (mặc định).</summary>
    Newest,

    /// <summary>Giá tăng dần.</summary>
    PriceAsc,

    /// <summary>Giá giảm dần.</summary>
    PriceDesc,

    /// <summary>Tên A → Z.</summary>
    NameAsc,
}

/// <summary>
/// Bộ lọc ĐÃ chuẩn hoá cho danh sách sản phẩm public: search đã trim (rỗng → null), sort đã parse. Chỉ chứa tham số
/// public nên dùng trực tiếp làm khoá cache được (T3.2) — hai request tương đương cho cùng một giá trị.
/// </summary>
public sealed record ProductListCriteria(int Page, int PageSize, Guid? CategoryId, string? Search, ProductSort Sort);
