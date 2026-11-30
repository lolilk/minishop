namespace MiniShop.Infrastructure.Caching;

/// <summary>
/// Thời hạn cache catalog public (section <c>Caching:Catalog</c>). Hết hạn chỉ là lưới an toàn — dữ liệu mới hiện ngay
/// nhờ xoá theo tag (<see cref="HybridCatalogCacheInvalidator"/>), không phải nhờ TTL.
/// </summary>
public sealed class CatalogCacheOptions
{
    public const string SectionName = "Caching:Catalog";

    /// <summary>Thời hạn tổng của một entry (L2 Redis). Mặc định 5 phút.</summary>
    public TimeSpan Expiration { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>
    /// Thời hạn ở L1 (bộ nhớ của tiến trình). Mặc định 1 phút: khi chạy nhiều instance API, L1 ở node KHÁC node đã xoá
    /// tag có thể cũ tối đa chừng này. Phải ≤ <see cref="Expiration"/>.
    /// </summary>
    public TimeSpan LocalExpiration { get; set; } = TimeSpan.FromMinutes(1);

    /// <summary>
    /// Thời hạn (L1 và L2) của entry CHI TIẾT sản phẩm. Mặc định 30 giây. Ngắn hơn danh sách vì nhánh miss của chi tiết
    /// đọc DB rồi mới <c>SetAsync</c>: nếu admin ẩn sản phẩm và xoá tag đúng giữa hai bước đó, bản "đang hiện" vừa đọc
    /// vẫn được ghi vào cache — cửa sổ sai tối đa bằng giá trị này. Giá trị thực dùng = min(giá trị này,
    /// <see cref="Expiration"/>) ở L2 và min(giá trị này, <see cref="LocalExpiration"/>) ở L1.
    /// </summary>
    public TimeSpan DetailExpiration { get; set; } = TimeSpan.FromSeconds(30);
}
