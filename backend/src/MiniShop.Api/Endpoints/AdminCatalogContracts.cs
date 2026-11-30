namespace MiniShop.Api.Endpoints;

/// <summary>Tạo danh mục.</summary>
public sealed record CreateCategoryRequest
{
    /// <summary>Tên danh mục: bắt buộc, được trim, tối đa 100 ký tự, không trùng (không phân biệt hoa thường).</summary>
    public required string Name { get; init; }
}

/// <summary>Đổi tên danh mục.</summary>
public sealed record UpdateCategoryRequest
{
    /// <summary>Tên mới: bắt buộc, được trim, tối đa 100 ký tự, không trùng danh mục khác (không phân biệt hoa thường).</summary>
    public required string Name { get; init; }
}

/// <summary>Tạo sản phẩm. Ảnh tải lên riêng qua <c>POST /api/v1/admin/products/{id}/image</c>.</summary>
public sealed record CreateProductRequest
{
    /// <summary>Tên: bắt buộc, được trim, tối đa 200 ký tự.</summary>
    public required string Name { get; init; }

    /// <summary>Mô tả: không bắt buộc, tối đa 2000 ký tự; rỗng/khoảng trắng → không có mô tả.</summary>
    public string? Description { get; init; }

    /// <summary>Giá VND: số nguyên, lớn hơn 0, tối đa 1.000.000.000.</summary>
    public required decimal Price { get; init; }

    /// <summary>Danh mục phải tồn tại (không có → 400 <c>errors.categoryId</c>).</summary>
    public required Guid CategoryId { get; init; }

    /// <summary>Hiện ngay ở trang khách hay không; mặc định <c>true</c>.</summary>
    public bool IsVisible { get; init; } = true;
}

/// <summary>Sửa sản phẩm (không gồm ẩn/hiện và ảnh — có endpoint riêng).</summary>
public sealed record UpdateProductRequest
{
    /// <summary>Tên: bắt buộc, được trim, tối đa 200 ký tự.</summary>
    public required string Name { get; init; }

    /// <summary>Mô tả: không bắt buộc, tối đa 2000 ký tự; rỗng/khoảng trắng → xoá mô tả.</summary>
    public string? Description { get; init; }

    /// <summary>Giá VND: số nguyên, lớn hơn 0, tối đa 1.000.000.000. Đơn đã đặt giữ giá cũ.</summary>
    public required decimal Price { get; init; }

    /// <summary>Danh mục phải tồn tại.</summary>
    public required Guid CategoryId { get; init; }

    /// <summary>
    /// <c>version</c> lấy từ lần đọc sản phẩm gần nhất. Sản phẩm đã bị ghi sau lần đọc đó → 409
    /// <c>concurrency_conflict</c>; tải lại rồi sửa tiếp.
    /// </summary>
    public required uint Version { get; init; }
}

/// <summary>Ẩn/hiện sản phẩm ở trang khách.</summary>
public sealed record SetProductVisibilityRequest
{
    /// <summary><c>true</c> = hiện, <c>false</c> = ẩn.</summary>
    public required bool IsVisible { get; init; }
}
