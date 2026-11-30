namespace MiniShop.Application.Abstractions;

/// <summary>
/// Xoá cache của phía đọc public (<see cref="ICatalogQueries"/>) sau khi admin ghi thay đổi. Handler admin gọi port này
/// <b>sau</b> khi <see cref="IUnitOfWork.SaveChangesAsync"/> thành công — commit lỗi thì không xoá, cache vẫn khớp DB.
/// </summary>
/// <remarks>
/// Quên gọi = khách thấy dữ liệu cũ tới khi hết hạn cache (vài phút), và sản phẩm vừa ẩn vẫn nằm trong danh sách
/// (Quy tắc 3 chỉ còn được chặn ở bước đặt hàng). Mọi command làm đổi dữ liệu public của sản phẩm/danh mục đều phải gọi.
/// Implementation KHÔNG được bỏ dở việc xoá khi <c>cancellationToken</c> bị huỷ: lúc gọi, DB đã commit, client ngắt kết
/// nối không được làm cache lệch DB. Token chỉ để giữ chữ ký nhất quán.
/// </remarks>
public interface ICatalogCacheInvalidator
{
    /// <summary>
    /// Một sản phẩm đổi dữ liệu public (tạo, sửa tên/giá/mô tả/ảnh/danh mục, ẩn/hiện, xoá mềm): xoá chi tiết của nó và
    /// mọi trang danh sách (sản phẩm có thể vào/ra hoặc đổi vị trí ở bất kỳ trang nào).
    /// </summary>
    Task InvalidateProductAsync(Guid productId, CancellationToken cancellationToken);

    /// <summary>Thay đổi chạm nhiều sản phẩm một lúc: xoá mọi danh sách và mọi chi tiết sản phẩm.</summary>
    Task InvalidateProductsAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Danh mục đổi (tạo, đổi tên, xoá): xoá danh sách danh mục và mọi cache sản phẩm, vì DTO sản phẩm chứa
    /// <c>categoryName</c>.
    /// </summary>
    Task InvalidateCategoriesAsync(CancellationToken cancellationToken);
}
