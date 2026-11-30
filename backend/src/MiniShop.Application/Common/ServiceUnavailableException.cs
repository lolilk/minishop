namespace MiniShop.Application.Common;

/// <summary>
/// Hạ tầng mà use case BẮT BUỘC cần (vd. Redis của giỏ hàng — đó là nơi lưu dữ liệu, không phải cache) tạm thời không
/// tới được. Infrastructure dịch lỗi của client (StackExchange.Redis…) sang exception này để Application/Api không phụ
/// thuộc thư viện đó. Api trả 503 kèm <see cref="Code"/>; client thử lại sau.
/// </summary>
public sealed class ServiceUnavailableException(string code, string message, Exception innerException)
    : Exception(message, innerException)
{
    /// <summary>Mã ổn định cho FE (vd. <c>cart.unavailable</c>).</summary>
    public string Code { get; } = code;
}
