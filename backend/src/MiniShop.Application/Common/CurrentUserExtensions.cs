using MiniShop.Application.Abstractions;

namespace MiniShop.Application.Common;

public static class CurrentUserExtensions
{
    /// <summary>
    /// Id người dùng của request (claim <c>sub</c> trong JWT) — use case của khách (giỏ, đơn) chỉ lấy chủ sở hữu từ đây,
    /// không bao giờ từ body/query. Endpoint đã bắt đăng nhập nên thiếu id là lỗi cấu hình (500), không phải lỗi client.
    /// </summary>
    public static Guid RequireUserId(this ICurrentUser currentUser)
    {
        ArgumentNullException.ThrowIfNull(currentUser);
        return currentUser.UserId
            ?? throw new InvalidOperationException("Use case cần người dùng đã xác thực nhưng request không có user id (sub).");
    }
}
