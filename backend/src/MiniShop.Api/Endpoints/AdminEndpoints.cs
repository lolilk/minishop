using Microsoft.AspNetCore.Http.HttpResults;
using MiniShop.Api.Security;

namespace MiniShop.Api.Endpoints;

internal static class AdminEndpoints
{
    /// <summary>
    /// <c>/api/v1/admin</c>: khu quản trị (F14). Policy <see cref="AuthorizationPolicies.AdminOnly"/> gắn một lần ở
    /// group nên mọi endpoint con (danh mục, sản phẩm ở G3; đơn hàng ở G5) tự động: chưa đăng nhập → 401, đăng nhập
    /// nhưng không phải Admin → 403 (ProblemDetails).
    /// </summary>
    public static RouteGroupBuilder MapAdminEndpoints(this RouteGroupBuilder api)
    {
        var admin = api.MapGroup("/admin")
            .RequireAuthorization(AuthorizationPolicies.AdminOnly)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        // Tag đặt theo từng nhóm con (không ở group /admin) để mỗi operation chỉ có MỘT tag — orval tags-split.
        admin.MapGet("/ping", Ping)
            .WithTags("Admin")
            .WithName("AdminPing")
            .WithSummary("Kiểm tra access token hiện tại có quyền Admin (204), dùng khi vào khu quản trị");

        admin.MapAdminCategoryEndpoints();
        admin.MapAdminProductEndpoints();
        admin.MapAdminOrderEndpoints();

        return api;
    }

    private static NoContent Ping() => TypedResults.NoContent();
}
