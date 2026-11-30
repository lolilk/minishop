using Microsoft.AspNetCore.SignalR;
using MiniShop.Infrastructure.Identity;

namespace MiniShop.Api.Realtime;

/// <summary>
/// <c>UserIdentifier</c> của một kết nối SignalR = claim <c>sub</c> (user id) của JWT.
/// </summary>
/// <remarks>
/// Mặc định SignalR (<c>DefaultUserIdProvider</c>) đọc <see cref="System.Security.Claims.ClaimTypes.NameIdentifier"/>.
/// JwtBearer ở đây đặt <c>MapInboundClaims = false</c> nên <c>sub</c> KHÔNG được đổi thành NameIdentifier → mặc định
/// trả <c>null</c> và <c>Clients.User(customerId)</c> không bao giờ tới ai (không lỗi, chỉ im lặng).
/// </remarks>
internal sealed class SubjectUserIdProvider : IUserIdProvider
{
    public string? GetUserId(HubConnectionContext connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        return connection.User?.FindFirst(AuthClaimTypes.Subject)?.Value;
    }
}
