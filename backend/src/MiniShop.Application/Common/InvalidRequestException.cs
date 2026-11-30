namespace MiniShop.Application.Common;

/// <summary>
/// Request đúng hình dạng nhưng không thực hiện được với dữ liệu hiện tại của CHÍNH người gửi và không gắn với một ô
/// cụ thể của form (vd. đặt hàng khi giỏ đang trống). Tầng Api map thành 400 ProblemDetails kèm <see cref="Code"/>
/// ổn định; <see cref="Exception.Message"/> là câu tiếng Việt FE hiện thẳng. Lỗi theo field dùng
/// <c>ValidationException</c>; lỗi do trạng thái tài nguyên dùng chung (sản phẩm ngừng bán, sai trạng thái đơn) là 409.
/// </summary>
public sealed class InvalidRequestException(string code, string message) : Exception(message)
{
    /// <summary>Mã ổn định cho FE (vd. <c>order.empty_cart</c>).</summary>
    public string Code { get; } = code;
}
