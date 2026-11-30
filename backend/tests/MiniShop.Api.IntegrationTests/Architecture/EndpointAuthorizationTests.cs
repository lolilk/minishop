using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using MiniShop.Api.IntegrationTests.Api;
using MiniShop.Api.Security;

namespace MiniShop.Api.IntegrationTests.Architecture;

/// <summary>
/// Phân quyền khai báo ở route group, kiểm trên metadata của MỌI endpoint thật (kể cả endpoint thêm ở task sau):
/// <c>/api/v1/admin/*</c> luôn có AdminOnly; endpoint dưới <c>/api/v1</c> mặc định phải đăng nhập, public phải
/// <c>AllowAnonymous</c> có chủ đích (auth, catalog public); request DTO không bao giờ mang id người dùng (Quy tắc 2).
/// </summary>
public sealed class EndpointAuthorizationTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    // Endpoint được phép anonymous. Thêm route public mới thì bổ sung ở đây — có chủ đích, có review.
    // So khớp theo ranh giới đoạn route: "/api/v1/products" khớp chính nó và "/api/v1/products/{id}", không khớp
    // "/api/v1/products-xyz" hay "/api/v1/admin/products".
    private static readonly string[] _anonymousPrefixes = ["/api/v1/auth", "/api/v1/products", "/api/v1/categories"];

    [Fact]
    public void Every_admin_endpoint_requires_the_AdminOnly_policy()
    {
        var admin = ApiEndpoints().Where(e => Route(e).StartsWith("/api/v1/admin/", StringComparison.Ordinal)).ToList();

        admin.ShouldNotBeEmpty();
        admin.ShouldAllBe(e =>
            e.Metadata.GetOrderedMetadata<IAuthorizeData>().Any(a => a.Policy == AuthorizationPolicies.AdminOnly)
            && e.Metadata.GetMetadata<IAllowAnonymous>() == null);
    }

    [Fact]
    public void Every_api_endpoint_requires_authentication_unless_explicitly_public()
    {
        foreach (var endpoint in ApiEndpoints())
        {
            var route = Route(endpoint);
            var isAnonymous = endpoint.Metadata.GetMetadata<IAllowAnonymous>() is not null;
            if (_anonymousPrefixes.Any(p => route == p || route.StartsWith(p + "/", StringComparison.Ordinal)))
            {
                isAnonymous.ShouldBeTrue($"{route} nằm trong nhóm public nhưng chưa AllowAnonymous.");
                continue;
            }

            isAnonymous.ShouldBeFalse($"{route} là anonymous ngoài danh sách cho phép.");
            endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>().ShouldNotBeEmpty($"{route} không yêu cầu đăng nhập.");
        }
    }

    [Fact]
    public void Order_hub_endpoints_require_authentication()
    {
        var hub = ApiEndpoints().Where(e => e.Metadata.GetMetadata<HubMetadata>() is not null).ToList();

        hub.Select(Route).ShouldBe(["/api/v1/hubs/orders/negotiate", "/api/v1/hubs/orders"], ignoreOrder: true);
        hub.ShouldAllBe(e => e.Metadata.GetOrderedMetadata<IAuthorizeData>().Any()
                             && e.Metadata.GetMetadata<IAllowAnonymous>() == null);
    }

    [Fact]
    public void Request_contracts_never_carry_a_user_or_customer_id()
    {
        string[] forbidden = ["CustomerId", "UserId", "OwnerId"];
        var requests = typeof(Program).Assembly.GetTypes()
            .Where(t => t.Name.EndsWith("Request", StringComparison.Ordinal) && !t.IsAbstract)
            .ToList();

        requests.ShouldNotBeEmpty();
        foreach (var request in requests)
        {
            request.GetProperties().Select(p => p.Name).ShouldNotContain(
                name => forbidden.Contains(name, StringComparer.OrdinalIgnoreCase),
                $"{request.Name} nhận id người dùng từ client; phải lấy từ ICurrentUser (JWT).");
        }
    }

    /// <summary>
    /// T6.2 — mass assignment (OWASP API3/A04): handler chỉ bind DTO riêng của Api (<c>*Request</c>) hoặc tham số đơn
    /// (id, phân trang, enum lọc), không bao giờ bind thẳng entity Domain/Identity hay command của Application; và DTO
    /// không có field đặc quyền (trạng thái đơn, role, audit, tổng tiền...) mà server phải tự quyết.
    /// </summary>
    [Fact]
    public void Endpoint_handlers_bind_only_dedicated_request_contracts_without_privileged_fields()
    {
        System.Reflection.Assembly[] internalModel =
        [
            typeof(Domain.Common.DomainException).Assembly,
            typeof(Application.AssemblyReference).Assembly,
            typeof(Infrastructure.AssemblyReference).Assembly,
        ];
        string[] privileged =
        [
            "Status", "Role", "Roles", "IsAdmin", "PasswordHash", "SecurityStamp", "EmailConfirmed", "LockoutEnd",
            "CreatedAt", "CreatedBy", "UpdatedAt", "UpdatedBy", "IsDeleted", "DeletedAt",
            "Total", "TotalAmount", "UnitPrice", "Code", "ImageUrl", "ImagePath",
        ];

        // Hub SignalR (N8) không bind tham số từ request (không có MethodInfo); quyền truy cập của nó do
        // Order_hub_endpoints_require_authentication kiểm.
        var endpoints = ApiEndpoints().Where(e => e.Metadata.GetMetadata<HubMetadata>() is null).ToList();
        endpoints.ShouldNotBeEmpty();
        foreach (var endpoint in endpoints)
        {
            var handler = endpoint.Metadata.GetMetadata<System.Reflection.MethodInfo>();
            handler.ShouldNotBeNull($"{Route(endpoint)} không có MethodInfo trong metadata.");
            foreach (var parameter in handler.GetParameters())
            {
                var type = Nullable.GetUnderlyingType(parameter.ParameterType) ?? parameter.ParameterType;
                if (type.IsInterface || type.IsEnum || type.IsPrimitive || type == typeof(CancellationToken))
                {
                    continue; // service DI (ISender...), enum lọc, số/bool
                }

                internalModel.ShouldNotContain(
                    type.Assembly,
                    $"{Route(endpoint)} bind trực tiếp {type.Name} (model nội bộ) — dùng DTO *Request riêng ở Api.");
                if (type.Name.EndsWith("Request", StringComparison.Ordinal) && type.Assembly == typeof(Program).Assembly)
                {
                    type.GetProperties().Select(p => p.Name).ShouldNotContain(
                        name => privileged.Contains(name, StringComparer.OrdinalIgnoreCase),
                        $"{type.Name} nhận field đặc quyền từ client.");
                }
            }
        }
    }

    private List<RouteEndpoint> ApiEndpoints()
    {
        _ = factory.Server; // khởi động host để endpoint được map
        return [.. factory.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .Where(e => Route(e).StartsWith("/api/v1/", StringComparison.Ordinal))];
    }

    private static string Route(RouteEndpoint endpoint) => "/" + endpoint.RoutePattern.RawText!.TrimStart('/');
}
