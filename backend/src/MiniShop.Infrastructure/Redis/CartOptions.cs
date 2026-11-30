namespace MiniShop.Infrastructure.Redis;

/// <summary>Cấu hình kho giỏ hàng (section <c>Cart</c>).</summary>
public sealed class CartOptions
{
    public const string SectionName = "Cart";

    /// <summary>
    /// Thời hạn (TTL) của giỏ kể từ lần GHI cuối (thêm/sửa/bỏ dòng). Mặc định 7 ngày: khách bỏ giỏ quá lâu thì Redis tự
    /// xoá, không phình mãi. Xem giỏ không gia hạn. Tối thiểu 1 giây.
    /// </summary>
    public TimeSpan Ttl { get; set; } = TimeSpan.FromDays(7);
}
