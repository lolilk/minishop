using System.Net;

namespace MiniShop.Api.IntegrationTests.Api;

/// <summary>OpenAPI (/openapi/v1.json) và Scalar (/scalar) chỉ bật ở Development.</summary>
public sealed class OpenApiDevelopmentTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    [Fact]
    public async Task Scalar_ui_is_served_in_development()
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/scalar", TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Content.Headers.ContentType!.MediaType.ShouldBe("text/html");
        (await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).ShouldContain("MiniShop API");
    }

    [Fact]
    public async Task OpenApi_document_is_served_in_development()
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/openapi/v1.json", TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var json = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        json.ShouldContain("\"openapi\"");
        json.ShouldContain("MiniShop API");
    }

    [Fact]
    public async Task OpenApi_document_describes_auth_and_catalog_operations_for_client_generation()
    {
        using var client = factory.CreateClient();

        var json = await client.GetStringAsync("/openapi/v1.json", TestContext.Current.CancellationToken);
        using var document = System.Text.Json.JsonDocument.Parse(json);
        var paths = document.RootElement.GetProperty("paths");

        var login = paths.GetProperty("/api/v1/auth/login").GetProperty("post");
        login.GetProperty("operationId").GetString().ShouldBe("Login");
        login.GetProperty("responses").EnumerateObject().Select(r => r.Name)
            .ShouldBe(["200", "400", "401", "429", "500"], ignoreOrder: true);

        // Register: 201 (tạo ngay, mặc định) hoặc 202 (bật xác thực email) → verify (201); resend gửi lại mã (202).
        var register = paths.GetProperty("/api/v1/auth/register").GetProperty("post");
        register.GetProperty("operationId").GetString().ShouldBe("Register");
        register.GetProperty("responses").EnumerateObject().Select(r => r.Name)
            .ShouldBe(["201", "202", "400", "429", "500", "503"], ignoreOrder: true);

        var verify = paths.GetProperty("/api/v1/auth/register/verify").GetProperty("post");
        verify.GetProperty("operationId").GetString().ShouldBe("VerifyRegistration");
        verify.GetProperty("responses").EnumerateObject().Select(r => r.Name)
            .ShouldBe(["201", "400", "429", "500", "503"], ignoreOrder: true);

        var resend = paths.GetProperty("/api/v1/auth/register/resend").GetProperty("post");
        resend.GetProperty("operationId").GetString().ShouldBe("ResendRegistrationCode");
        resend.GetProperty("responses").EnumerateObject().Select(r => r.Name)
            .ShouldBe(["202", "400", "429", "500", "503"], ignoreOrder: true);

        var refresh = paths.GetProperty("/api/v1/auth/refresh").GetProperty("post");
        refresh.GetProperty("operationId").GetString().ShouldBe("Refresh");
        refresh.TryGetProperty("requestBody", out _).ShouldBeFalse(); // refresh token chỉ đi qua cookie
        refresh.GetProperty("responses").EnumerateObject().Select(r => r.Name)
            .ShouldBe(["200", "401", "403", "500"], ignoreOrder: true); // 403: Origin lạ

        var logout = paths.GetProperty("/api/v1/auth/logout").GetProperty("post");
        logout.GetProperty("operationId").GetString().ShouldBe("Logout");
        logout.GetProperty("responses").EnumerateObject().Select(r => r.Name)
            .ShouldBe(["204", "403", "500"], ignoreOrder: true);

        var adminPing = paths.GetProperty("/api/v1/admin/ping").GetProperty("get");
        adminPing.GetProperty("operationId").GetString().ShouldBe("AdminPing");
        adminPing.GetProperty("responses").EnumerateObject().Select(r => r.Name)
            .ShouldBe(["204", "401", "403", "500"], ignoreOrder: true);

        var listProducts = paths.GetProperty("/api/v1/products").GetProperty("get");
        listProducts.GetProperty("operationId").GetString().ShouldBe("ListProducts");
        listProducts.GetProperty("responses").EnumerateObject().Select(r => r.Name)
            .ShouldBe(["200", "400", "500"], ignoreOrder: true);
        listProducts.TryGetProperty("security", out _).ShouldBeFalse();
        listProducts.GetProperty("parameters").EnumerateArray().Select(p => p.GetProperty("name").GetString())
            .ShouldBe(["page", "pageSize", "categoryId", "search", "sort"], ignoreOrder: true);

        var getProduct = paths.GetProperty("/api/v1/products/{id}").GetProperty("get");
        getProduct.GetProperty("operationId").GetString().ShouldBe("GetProduct");
        getProduct.GetProperty("responses").EnumerateObject().Select(r => r.Name)
            .ShouldBe(["200", "404", "500"], ignoreOrder: true);

        var listCategories = paths.GetProperty("/api/v1/categories").GetProperty("get");
        listCategories.GetProperty("operationId").GetString().ShouldBe("ListCategories");
        listCategories.GetProperty("responses").EnumerateObject().Select(r => r.Name)
            .ShouldBe(["200", "500"], ignoreOrder: true);

        // Giỏ hàng (T4.1): CustomerOnly → 401/403; Redis lỗi → 503.
        var getCart = paths.GetProperty("/api/v1/cart").GetProperty("get");
        getCart.GetProperty("operationId").GetString().ShouldBe("GetCart");
        getCart.GetProperty("responses").EnumerateObject().Select(r => r.Name)
            .ShouldBe(["200", "401", "403", "500", "503"], ignoreOrder: true);
        paths.GetProperty("/api/v1/cart").GetProperty("delete").GetProperty("operationId").GetString().ShouldBe("ClearCart");
        var addCartItem = paths.GetProperty("/api/v1/cart/items").GetProperty("post");
        addCartItem.GetProperty("operationId").GetString().ShouldBe("AddCartItem");
        addCartItem.GetProperty("responses").EnumerateObject().Select(r => r.Name)
            .ShouldBe(["200", "400", "401", "403", "404", "409", "500", "503"], ignoreOrder: true);
        var cartItem = paths.GetProperty("/api/v1/cart/items/{productId}");
        cartItem.GetProperty("put").GetProperty("operationId").GetString().ShouldBe("UpdateCartItem");
        cartItem.GetProperty("delete").GetProperty("operationId").GetString().ShouldBe("RemoveCartItem");

        // Đặt hàng (T4.2): CustomerOnly → 401/403; 201 + Location; giỏ trống/field sai → 400; SP ngừng bán → 409.
        var placeOrder = paths.GetProperty("/api/v1/orders").GetProperty("post");
        placeOrder.GetProperty("operationId").GetString().ShouldBe("PlaceOrder");
        placeOrder.GetProperty("tags")[0].GetString().ShouldBe("Orders");
        placeOrder.GetProperty("responses").EnumerateObject().Select(r => r.Name)
            .ShouldBe(["201", "400", "401", "403", "409", "500", "503"], ignoreOrder: true);

        // Admin đơn hàng (T5.1): AdminOnly → 401/403; status là enum để orval sinh union type cho FE.
        var listAdminOrders = paths.GetProperty("/api/v1/admin/orders").GetProperty("get");
        listAdminOrders.GetProperty("operationId").GetString().ShouldBe("ListAdminOrders");
        listAdminOrders.GetProperty("tags")[0].GetString().ShouldBe("AdminOrders");
        listAdminOrders.GetProperty("responses").EnumerateObject().Select(r => r.Name)
            .ShouldBe(["200", "400", "401", "403", "500"], ignoreOrder: true);
        listAdminOrders.GetProperty("parameters").EnumerateArray().Select(p => p.GetProperty("name").GetString())
            .ShouldBe(["status", "page", "pageSize"], ignoreOrder: true);
        listAdminOrders.GetProperty("parameters").EnumerateArray()
            .Single(p => p.GetProperty("name").GetString() == "status")
            .GetProperty("schema").GetProperty("$ref").GetString().ShouldBe("#/components/schemas/OrderStatus");
        var getAdminOrder = paths.GetProperty("/api/v1/admin/orders/{id}").GetProperty("get");
        getAdminOrder.GetProperty("operationId").GetString().ShouldBe("GetAdminOrder");
        getAdminOrder.GetProperty("responses").EnumerateObject().Select(r => r.Name)
            .ShouldBe(["200", "401", "403", "404", "500"], ignoreOrder: true);
        // F19: endpoint hành động, trả AdminOrderDetailDto; 404 không có đơn, 409 sai luồng/concurrency.
        foreach (var (action, operationId) in new[]
        {
            ("confirm", "ConfirmAdminOrder"), ("complete", "CompleteAdminOrder"), ("cancel", "CancelAdminOrder"),
        })
        {
            var transition = paths.GetProperty($"/api/v1/admin/orders/{{id}}/{action}").GetProperty("post");
            transition.GetProperty("operationId").GetString().ShouldBe(operationId);
            transition.GetProperty("tags")[0].GetString().ShouldBe("AdminOrders");
            transition.GetProperty("responses").EnumerateObject().Select(r => r.Name)
                .ShouldBe(["200", "401", "403", "404", "409", "500"], ignoreOrder: true);
            transition.GetProperty("responses").GetProperty("200").GetProperty("content").GetProperty("application/json")
                .GetProperty("schema").GetProperty("$ref").GetString().ShouldBe("#/components/schemas/AdminOrderDetailDto");
        }

        // N10: thống kê theo ngày; from/to là chuỗi format date để orval sinh string (yyyy-MM-dd).
        var dailyStats = paths.GetProperty("/api/v1/admin/orders/stats/daily").GetProperty("get");
        dailyStats.GetProperty("operationId").GetString().ShouldBe("GetAdminDailyOrderStats");
        dailyStats.GetProperty("tags")[0].GetString().ShouldBe("AdminOrders");
        dailyStats.GetProperty("responses").EnumerateObject().Select(r => r.Name)
            .ShouldBe(["200", "400", "401", "403", "500"], ignoreOrder: true);
        dailyStats.GetProperty("responses").GetProperty("200").GetProperty("content").GetProperty("application/json")
            .GetProperty("schema").GetProperty("$ref").GetString().ShouldBe("#/components/schemas/DailyOrderStatsDto");
        dailyStats.GetProperty("parameters").EnumerateArray()
            .Select(p => (p.GetProperty("name").GetString(), p.GetProperty("schema").GetProperty("format").GetString()))
            .ShouldBe([("from", "date"), ("to", "date")], ignoreOrder: true);

        var schemas = document.RootElement.GetProperty("components").GetProperty("schemas");
        // ProblemDetails có code + traceId để orval sinh type cho FE (rẽ nhánh theo code).
        foreach (var problemSchema in new[] { "ProblemDetails", "HttpValidationProblemDetails" })
        {
            var properties = schemas.GetProperty(problemSchema).GetProperty("properties");
            properties.GetProperty("code").GetProperty("type").EnumerateArray().Select(t => t.GetString())
                .ShouldBe(["null", "string"], ignoreOrder: true);
            properties.GetProperty("traceId").GetProperty("type").GetString().ShouldBe("string");
        }

        // Catalog: số là number/integer (không kèm string); thuộc tính nullable bị bỏ khi null nên không "required".
        var summary = schemas.GetProperty("ProductSummaryDto");
        summary.GetProperty("properties").EnumerateObject().Select(p => p.Name)
            .ShouldBe(["id", "name", "price", "imageUrl", "categoryId", "categoryName"], ignoreOrder: true);
        summary.GetProperty("properties").GetProperty("price").GetProperty("type").GetString().ShouldBe("number");
        summary.GetProperty("required").EnumerateArray().Select(e => e.GetString())
            .ShouldBe(["id", "name", "price", "categoryId", "categoryName"], ignoreOrder: true);
        schemas.GetProperty("ProductDetailDto").GetProperty("required").EnumerateArray().Select(e => e.GetString())
            .ShouldBe(["id", "name", "price", "categoryId", "categoryName"], ignoreOrder: true);
        var paged = schemas.GetProperty("PagedResultOfProductSummaryDto").GetProperty("properties");
        paged.EnumerateObject().Select(p => p.Name)
            .ShouldBe(["items", "page", "pageSize", "totalCount", "totalPages"], ignoreOrder: true);
        paged.GetProperty("totalCount").GetProperty("type").GetString().ShouldBe("integer");

        schemas.GetProperty("CartItemDto").GetProperty("properties").EnumerateObject().Select(p => p.Name)
            .ShouldBe(["productId", "name", "unitPrice", "imageUrl", "quantity", "lineTotal", "unavailable"], ignoreOrder: true);
        schemas.GetProperty("CartDto").GetProperty("properties").EnumerateObject().Select(p => p.Name)
            .ShouldBe(["items", "totalQuantity", "subtotal", "hasUnavailableItems"], ignoreOrder: true);

        schemas.GetProperty("PlaceOrderRequest").GetProperty("properties").EnumerateObject().Select(p => p.Name)
            .ShouldBe(["name", "phone", "address"], ignoreOrder: true);
        schemas.GetProperty("PlaceOrderResult").GetProperty("properties").EnumerateObject().Select(p => p.Name)
            .ShouldBe(["orderId", "status", "total", "itemCount", "createdAt"], ignoreOrder: true);

        schemas.GetProperty("AdminOrderSummaryDto").GetProperty("properties").EnumerateObject().Select(p => p.Name)
            .ShouldBe(
                ["id", "status", "total", "itemCount", "createdAt", "customerName", "customerEmail",
                    "canConfirm", "canComplete", "canCancel"],
                ignoreOrder: true);
        schemas.GetProperty("AdminOrderDetailDto").GetProperty("properties").EnumerateObject().Select(p => p.Name)
            .ShouldBe(
                ["id", "status", "total", "createdAt", "updatedAt", "customer", "shipping", "items",
                    "canConfirm", "canComplete", "canCancel"],
                ignoreOrder: true);
        schemas.GetProperty("OrderCustomerDto").GetProperty("properties").EnumerateObject().Select(p => p.Name)
            .ShouldBe(["id", "fullName", "email"], ignoreOrder: true);
        schemas.GetProperty("DailyOrderStatsDto").GetProperty("required").EnumerateArray().Select(e => e.GetString())
            .ShouldBe(["from", "to", "timeZone", "days"], ignoreOrder: true);
        schemas.GetProperty("DailyOrderStatsItemDto").GetProperty("required").EnumerateArray().Select(e => e.GetString())
            .ShouldBe(
                ["date", "orderCount", "revenue", "newCount", "confirmedCount", "completedCount", "cancelledCount"],
                ignoreOrder: true);

        schemas.GetProperty("LoginRequest").GetProperty("required").EnumerateArray().Select(e => e.GetString())
            .ShouldBe(["email", "password"], ignoreOrder: true);
        schemas.GetProperty("AuthTokenResponse").GetProperty("properties").EnumerateObject().Select(p => p.Name)
            .ShouldBe(["accessToken", "tokenType", "expiresAt", "user"], ignoreOrder: true);
    }
}

public sealed class OpenApiProductionTests(ProductionApiFactory factory) : IClassFixture<ProductionApiFactory>
{
    [Theory]
    [InlineData("/scalar")]
    [InlineData("/openapi/v1.json")]
    public async Task OpenApi_and_scalar_are_not_exposed_outside_development(string path)
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(path, TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }
}
