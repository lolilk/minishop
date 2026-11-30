using System.Security.Claims;
using MiniShop.Application.Abstractions;
using MiniShop.Infrastructure.Identity;

namespace MiniShop.Api.Security;

/// <summary>
/// <see cref="ICurrentUser"/> đọc từ principal mà JwtBearer dựng cho request. JwtBearer cấu hình
/// <c>MapInboundClaims = false</c> nên claim giữ tên gốc trong JWT: id ở <c>sub</c>, role ở <c>role</c>
/// (<c>RoleClaimType</c> = <c>role</c> nên <see cref="ClaimsPrincipal.IsInRole"/> đọc đúng claim này).
/// Không có HttpContext (seed lúc khởi động) hoặc chưa xác thực thì ẩn danh.
/// </summary>
public sealed class HttpContextCurrentUser(IHttpContextAccessor accessor) : ICurrentUser
{
    public Guid? UserId
    {
        get
        {
            var principal = AuthenticatedPrincipal;
            return Guid.TryParse(principal?.FindFirstValue(AuthClaimTypes.Subject), out var id) && id != Guid.Empty ? id : null;
        }
    }

    public bool IsAuthenticated => UserId is not null;

    public bool IsInRole(string role) => IsAuthenticated && AuthenticatedPrincipal!.IsInRole(role);

    private ClaimsPrincipal? AuthenticatedPrincipal =>
        accessor.HttpContext?.User is { Identity.IsAuthenticated: true } principal ? principal : null;
}
