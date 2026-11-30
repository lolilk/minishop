namespace MiniShop.Api.Endpoints;

/// <summary>
/// Đặt hàng COD từ giỏ hiện tại. Chỉ gồm thông tin giao hàng: chủ đơn lấy từ access token, sản phẩm + số lượng lấy
/// từ giỏ trên server, giá lấy từ DB lúc đặt — client không gửi được giá hay id người dùng.
/// </summary>
/// <remarks>
/// Các field để nullable có chủ đích: thiếu field vẫn tới validator và nhận 400 <c>errors.&lt;field&gt;</c> (FE gắn
/// đúng ô) thay vì 400 chung của lỗi đọc JSON.
/// </remarks>
public sealed record PlaceOrderRequest
{
    /// <summary>Họ tên người nhận, 1–100 ký tự (đã trim).</summary>
    public string? Name { get; init; }

    /// <summary>
    /// Số di động Việt Nam: <c>0901234567</c>, <c>+84901234567</c>, <c>84901234567</c>; cho phép khoảng trắng, dấu chấm,
    /// gạch. Lưu dạng <c>0xxxxxxxxx</c>.
    /// </summary>
    public string? Phone { get; init; }

    /// <summary>Địa chỉ giao hàng, 5–500 ký tự (đã trim).</summary>
    public string? Address { get; init; }
}
