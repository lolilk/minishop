using MiniShop.Infrastructure.Identity;

namespace MiniShop.Api.Security;

/// <summary>
/// Policy phân quyền theo role (claim <c>role</c> trong JWT). Gắn ở <b>route group</b>, không rải theo từng endpoint:
/// <c>/admin</c> dùng <see cref="AdminOnly"/>, các group của khách (giỏ, đơn) dùng <see cref="CustomerOnly"/>.
/// </summary>
/// <remarks>
/// Policy mặc định (<c>RequireAuthorization()</c> không tên) = đã đăng nhập; group <c>/api/v1</c> gắn sẵn nên mọi
/// endpoint mới đều bắt buộc đăng nhập trừ khi khai báo <c>AllowAnonymous()</c> (secure by default).
/// </remarks>
public static class AuthorizationPolicies
{
    public const string AdminOnly = nameof(AdminOnly);
    public const string CustomerOnly = nameof(CustomerOnly);

    public static IServiceCollection AddApiAuthorization(this IServiceCollection services)
    {
        services.AddAuthorizationBuilder()
            .AddPolicy(AdminOnly, policy => policy.RequireAuthenticatedUser().RequireRole(AppRoles.Admin))
            .AddPolicy(CustomerOnly, policy => policy.RequireAuthenticatedUser().RequireRole(AppRoles.Customer));

        return services;
    }
}
