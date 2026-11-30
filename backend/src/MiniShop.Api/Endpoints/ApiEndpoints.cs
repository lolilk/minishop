namespace MiniShop.Api.Endpoints;

internal static class ApiEndpoints
{
    public const string V1Prefix = "/api/v1";

    /// <summary>
    /// Gom mọi endpoint nghiệp vụ dưới <c>/api/v1</c>. Mỗi nhóm tính năng thêm một dòng <c>v1.MapXxxEndpoints()</c>
    /// (auth ở T2.2, catalog ở G3, cart/orders ở G4, admin ở G3/G5).
    /// </summary>
    /// <remarks>
    /// Secure by default: cả group yêu cầu đăng nhập (policy mặc định). Nhóm public phải ghi rõ <c>AllowAnonymous()</c>
    /// (auth, catalog), nhóm cần role thêm policy riêng (<see cref="Security.AuthorizationPolicies"/>). Không dùng
    /// FallbackPolicy toàn cục vì nó áp cả cho request không khớp route (404 thành 401) và cho OpenAPI/Scalar.
    /// </remarks>
    public static RouteGroupBuilder MapApiV1(this IEndpointRouteBuilder app)
    {
        var v1 = app.MapGroup(V1Prefix)
            .RequireAuthorization()
            .ProducesProblem(StatusCodes.Status500InternalServerError);

        v1.MapAuthEndpoints();
        v1.MapCatalogEndpoints();
        v1.MapCartEndpoints();
        v1.MapOrderEndpoints();
        v1.MapAdminEndpoints();

        return v1;
    }
}
