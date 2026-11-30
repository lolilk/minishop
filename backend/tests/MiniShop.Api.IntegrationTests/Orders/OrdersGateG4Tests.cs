using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MiniShop.Api.IntegrationTests.Auth;
using MiniShop.Api.IntegrationTests.Catalog;
using MiniShop.Application.Abstractions;
using MiniShop.Application.Features.Orders;
using MiniShop.Domain.Catalog;
using MiniShop.Domain.Ordering;
using MiniShop.Domain.ValueObjects;
using MiniShop.Infrastructure.Identity;
using MiniShop.Infrastructure.Persistence;

namespace MiniShop.Api.IntegrationTests.Orders;

/// <summary>
/// Cổng G4 (tester) — chứng minh R1–R3 và F8–F13 theo đúng góc nhìn của khách, đi trọn qua HTTP công khai
/// (giỏ → đặt → <c>Location</c> → chi tiết/danh sách → huỷ) trên PostgreSQL + Redis thật. Bổ sung các biên mà
/// <see cref="PlaceOrderApiTests"/> và <see cref="MyOrdersApiTests"/> chưa có: R1 đọc lại qua API của khách (không chỉ
/// đọc DB), R2 với khách đăng ký/đăng nhập thật (JWT <c>sub</c> thật), huỷ ở mọi trạng thái đóng, quyền trên
/// chi tiết/huỷ, và R3 "hiện lại thì đặt được".
/// </summary>
public sealed class OrdersGateG4Tests(CatalogCacheFixture fixture) : IClassFixture<CatalogCacheFixture>
{
    private const string _orders = "/api/v1/orders";
    private const string _mine = "/api/v1/orders/mine";
    private const string _cart = "/api/v1/cart";
    private const string _adminProducts = "/api/v1/admin/products";
    private const string _password = "P@ssw0rd!23";

    private static readonly object _validShipping = new { name = "Nguyễn Văn A", phone = "0901234567", address = "12 Lê Lợi, Q.1, TP.HCM" };

    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    // ── R1: khách xem lại đơn sau khi admin đổi giá / tên / ẩn sản phẩm ────────────────────────

    [Fact]
    public async Task R1_customer_reads_price_at_order_time_via_location_detail_and_list_after_admin_changes_price_and_hides_product()
    {
        var product = await SeedProductAsync(price: 100_000);
        var (client, _) = await CustomerClientAsync();
        await AddToCartAsync(client, product.Id, 2);

        using var placed = await client.PostAsJsonAsync(_orders, _validShipping, _ct);
        placed.StatusCode.ShouldBe(HttpStatusCode.Created, await placed.Content.ReadAsStringAsync(_ct));
        var location = placed.Headers.Location!.OriginalString;
        var orderId = (await placed.Content.ReadFromJsonAsync<JsonElement>(_ct)).GetProperty("orderId").GetGuid();

        // Admin đổi giá + tên rồi ẩn sản phẩm, đều qua API admin thật.
        using var admin = ClientWithRole(AppRoles.Admin, Guid.CreateVersion7());
        var current = await admin.GetFromJsonAsync<JsonElement>($"{_adminProducts}/{product.Id}", _ct);
        using (var update = await admin.PutAsJsonAsync($"{_adminProducts}/{product.Id}", new
        {
            name = "Tên đã đổi",
            description = (string?)null,
            price = 999_000,
            categoryId = current.GetProperty("categoryId").GetGuid(),
            version = current.GetProperty("version").GetUInt32(),
        }, _ct))
        {
            update.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        using (var hide = await admin.PostAsJsonAsync($"{_adminProducts}/{product.Id}/visibility", new { isVisible = false }, _ct))
        {
            hide.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        }

        // Location trỏ đúng chi tiết đơn, và chi tiết vẫn là snapshot lúc đặt.
        var detail = await client.GetFromJsonAsync<JsonElement>(location, _ct);
        detail.GetProperty("id").GetGuid().ShouldBe(orderId);
        detail.GetProperty("total").GetDecimal().ShouldBe(200_000m); // 100.000 × 2, không phải 999.000 × 2
        var line = detail.GetProperty("items").EnumerateArray().ShouldHaveSingleItem();
        line.GetProperty("productName").GetString().ShouldBe(product.Name);
        line.GetProperty("unitPrice").GetDecimal().ShouldBe(100_000m);
        line.GetProperty("lineTotal").GetDecimal().ShouldBe(200_000m);

        var list = await client.GetFromJsonAsync<JsonElement>(_mine, _ct);
        var summary = list.GetProperty("items").EnumerateArray().ShouldHaveSingleItem();
        summary.GetProperty("id").GetGuid().ShouldBe(orderId);
        summary.GetProperty("total").GetDecimal().ShouldBe(200_000m);
    }

    // ── R2: khách đăng ký + đăng nhập thật, phạm vi theo JWT sub ────────────────────────────────

    [Fact]
    public async Task R2_real_logged_in_customer_cannot_see_or_cancel_another_customers_order_and_gets_same_404_as_missing()
    {
        var product = await SeedProductAsync(price: 50_000);
        using var customerA = await RegisterAndLoginAsync();
        using var customerB = await RegisterAndLoginAsync();
        await AddToCartAsync(customerB, product.Id);
        using var placed = await customerB.PostAsJsonAsync(_orders, _validShipping, _ct);
        placed.StatusCode.ShouldBe(HttpStatusCode.Created, await placed.Content.ReadAsStringAsync(_ct));
        var orderOfB = (await placed.Content.ReadFromJsonAsync<JsonElement>(_ct)).GetProperty("orderId").GetGuid();

        // A: chi tiết và huỷ đơn của B → 404, nội dung y hệt đơn không tồn tại (không lộ sự tồn tại).
        var missing = Guid.CreateVersion7();
        using var viewOther = await customerA.GetAsync($"{_mine}/{orderOfB}", _ct);
        using var viewMissing = await customerA.GetAsync($"{_mine}/{missing}", _ct);
        using var cancelOther = await customerA.PostAsync($"{_mine}/{orderOfB}/cancel", null, _ct);
        using var cancelMissing = await customerA.PostAsync($"{_mine}/{missing}/cancel", null, _ct);
        var otherView = await ShouldBeProblemAsync(viewOther, HttpStatusCode.NotFound);
        var missingView = await ShouldBeProblemAsync(viewMissing, HttpStatusCode.NotFound);
        var otherCancel = await ShouldBeProblemAsync(cancelOther, HttpStatusCode.NotFound);
        var missingCancel = await ShouldBeProblemAsync(cancelMissing, HttpStatusCode.NotFound);
        // detail chỉ nhắc lại id mà chính A gửi lên → bỏ id đó đi rồi so: phần còn lại phải trùng khớp.
        ProblemShape(otherView, orderOfB).ShouldBe(ProblemShape(missingView, missing));
        ProblemShape(otherCancel, orderOfB).ShouldBe(ProblemShape(missingCancel, missing));
        (await customerA.GetFromJsonAsync<JsonElement>(_mine, _ct)).GetProperty("totalCount").GetInt32().ShouldBe(0);

        // B vẫn thấy đơn còn New (A không huỷ được), rồi tự huỷ được.
        (await customerB.GetFromJsonAsync<JsonElement>($"{_mine}/{orderOfB}", _ct)).GetProperty("status").GetString()
            .ShouldBe("New");
        using var cancelOwn = await customerB.PostAsync($"{_mine}/{orderOfB}/cancel", null, _ct);
        cancelOwn.StatusCode.ShouldBe(HttpStatusCode.OK, await cancelOwn.Content.ReadAsStringAsync(_ct));
        var listB = await customerB.GetFromJsonAsync<JsonElement>(_mine, _ct);
        listB.GetProperty("items").EnumerateArray().ShouldHaveSingleItem().GetProperty("status").GetString().ShouldBe("Cancelled");
    }

    [Theory]
    [InlineData(OrderStatus.Confirmed)]
    [InlineData(OrderStatus.Completed)]
    [InlineData(OrderStatus.Cancelled)]
    public async Task R2_customer_cancelling_an_order_that_is_no_longer_new_gets_409_and_status_is_unchanged(OrderStatus status)
    {
        var (client, me) = await CustomerClientAsync();
        var orderId = await SeedOrderInStatusAsync(me, status);

        using var response = await client.PostAsync($"{_mine}/{orderId}/cancel", null, _ct);

        (await ShouldBeProblemAsync(response, HttpStatusCode.Conflict)).GetProperty("code").GetString()
            .ShouldBe(InvalidOrderStateTransitionException.ErrorCode);
        var detail = await client.GetFromJsonAsync<JsonElement>($"{_mine}/{orderId}", _ct);
        detail.GetProperty("status").GetString().ShouldBe(status.ToString());
        detail.GetProperty("canCancel").GetBoolean().ShouldBeFalse();
    }

    [Theory]
    [InlineData("GET", "")]
    [InlineData("POST", "/cancel")]
    public async Task Order_detail_and_cancel_return_401_without_token_and_403_for_admin(string method, string suffix)
    {
        var (_, owner) = await CustomerClientAsync();
        var orderId = await SeedOrderInStatusAsync(owner, OrderStatus.New);
        var url = $"{_mine}/{orderId}{suffix}";

        using var anonymous = fixture.Api.CreateClient();
        using (var response = await anonymous.SendAsync(new HttpRequestMessage(new HttpMethod(method), url), _ct))
        {
            await ShouldBeProblemAsync(response, HttpStatusCode.Unauthorized);
        }

        using var admin = ClientWithRole(AppRoles.Admin, Guid.CreateVersion7());
        using (var response = await admin.SendAsync(new HttpRequestMessage(new HttpMethod(method), url), _ct))
        {
            await ShouldBeProblemAsync(response, HttpStatusCode.Forbidden);
        }

        (await StatusInDbAsync(orderId)).ShouldBe(OrderStatus.New);
    }

    // ── R3: ẩn sau khi đã thêm giỏ → chặn đặt; hiện lại → đặt được ──────────────────────────────

    [Fact]
    public async Task R3_product_hidden_after_adding_to_cart_blocks_checkout_and_showing_it_again_allows_checkout()
    {
        var product = await SeedProductAsync(price: 80_000);
        var (client, customerId) = await CustomerClientAsync();
        await AddToCartAsync(client, product.Id, 2);
        using var admin = ClientWithRole(AppRoles.Admin, Guid.CreateVersion7());

        using (var hide = await admin.PostAsJsonAsync($"{_adminProducts}/{product.Id}/visibility", new { isVisible = false }, _ct))
        {
            hide.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        }

        var cart = await client.GetFromJsonAsync<JsonElement>(_cart, _ct);
        cart.GetProperty("hasUnavailableItems").GetBoolean().ShouldBeTrue();
        cart.GetProperty("items")[0].GetProperty("unavailable").GetBoolean().ShouldBeTrue();
        cart.GetProperty("subtotal").GetDecimal().ShouldBe(0m);

        using (var blocked = await client.PostAsJsonAsync(_orders, _validShipping, _ct))
        {
            (await ShouldBeProblemAsync(blocked, HttpStatusCode.Conflict)).GetProperty("code").GetString()
                .ShouldBe(OrderErrors.ProductUnavailableCode);
        }

        (await CountOrdersAsync(customerId)).ShouldBe(0);

        using (var show = await admin.PostAsJsonAsync($"{_adminProducts}/{product.Id}/visibility", new { isVisible = true }, _ct))
        {
            show.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        }

        using var placed = await client.PostAsJsonAsync(_orders, _validShipping, _ct);
        placed.StatusCode.ShouldBe(HttpStatusCode.Created, await placed.Content.ReadAsStringAsync(_ct));
        (await placed.Content.ReadFromJsonAsync<JsonElement>(_ct)).GetProperty("total").GetDecimal().ShouldBe(160_000m);
        (await CountOrdersAsync(customerId)).ShouldBe(1);
        (await client.GetFromJsonAsync<JsonElement>(_cart, _ct)).GetProperty("items").GetArrayLength().ShouldBe(0);
    }

    // ── Helpers ─────────────────────────────────────────────────────────────────────────────────

    private static (int Status, string? Title, string? Code, string? Detail) ProblemShape(JsonElement problem, Guid requestedId) => (
        problem.GetProperty("status").GetInt32(),
        problem.TryGetProperty("title", out var title) ? title.GetString() : null,
        problem.TryGetProperty("code", out var code) ? code.GetString() : null,
        problem.TryGetProperty("detail", out var detail) ? detail.GetString()?.Replace(requestedId.ToString(), "{id}") : null);

    private async Task AddToCartAsync(HttpClient client, Guid productId, int quantity = 1)
    {
        using var response = await client.PostAsJsonAsync($"{_cart}/items", new { productId, quantity }, _ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(_ct));
    }

    private async Task<HttpClient> RegisterAndLoginAsync()
    {
        var client = fixture.Api.CreateClient();
        var email = $"g4-{Guid.NewGuid():N}@test.local";
        using (var register = await fixture.Api.RegisterVerifiedAsync(client, new { fullName = "Khách G4", email, password = _password }, _ct))
        {
            register.StatusCode.ShouldBe(HttpStatusCode.Created, await register.Content.ReadAsStringAsync(_ct));
        }

        using var login = await client.PostAsJsonAsync("/api/v1/auth/login", new { email, password = _password }, _ct);
        login.StatusCode.ShouldBe(HttpStatusCode.OK, await login.Content.ReadAsStringAsync(_ct));
        var token = (await login.Content.ReadFromJsonAsync<JsonElement>(_ct)).GetProperty("accessToken").GetString();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    private async Task<(HttpClient Client, Guid CustomerId)> CustomerClientAsync()
    {
        await using var scope = fixture.Api.Services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var email = $"g4-{Guid.NewGuid():N}@test.local";
        var user = new AppUser { UserName = email, Email = email, FullName = "Khách G4" };
        (await users.CreateAsync(user)).Succeeded.ShouldBeTrue();
        return (ClientWithRole(AppRoles.Customer, user.Id), user.Id);
    }

    private HttpClient ClientWithRole(string role, Guid userId)
    {
        var token = fixture.Api.Services.GetRequiredService<ITokenService>()
            .CreateAccessToken(new AuthenticatedUser(userId, $"{role}@test.local", role, [role]));
        var client = fixture.Api.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token.Token);
        return client;
    }

    private async Task<Product> SeedProductAsync(decimal price)
    {
        await using var scope = fixture.Api.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var category = Category.Create($"G4 {Guid.NewGuid():N}");
        db.Categories.Add(category);
        var product = Product.Create($"Sản phẩm G4 {Guid.NewGuid():N}", null, Money.Vnd(price), category.Id);
        db.Products.Add(product);
        await db.SaveChangesAsync(_ct);
        return product;
    }

    /// <summary>Đơn của khách ở trạng thái cho trước, đi đúng đường chuyển trạng thái của Domain.</summary>
    private async Task<Guid> SeedOrderInStatusAsync(Guid customerId, OrderStatus status)
    {
        var product = await SeedProductAsync(price: 100_000);
        await using var scope = fixture.Api.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var order = Order.Create(
            customerId,
            ShippingInfo.Create("Nguyễn Văn A", "0901234567", "12 Lê Lợi, Q.1, TP.HCM"),
            [OrderLine.From(product, 1)]);
        switch (status)
        {
            case OrderStatus.Confirmed:
                order.Confirm(DateTimeOffset.UtcNow);
                break;
            case OrderStatus.Completed:
                order.Confirm(DateTimeOffset.UtcNow);
                order.Complete(DateTimeOffset.UtcNow);
                break;
            case OrderStatus.Cancelled:
                order.Cancel(DateTimeOffset.UtcNow);
                break;
        }

        db.Orders.Add(order);
        await db.SaveChangesAsync(_ct);
        order.Status.ShouldBe(status);
        return order.Id;
    }

    private async Task<OrderStatus> StatusInDbAsync(Guid orderId)
    {
        await using var scope = fixture.Api.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return (await db.Orders.AsNoTracking().SingleAsync(o => o.Id == orderId, _ct)).Status;
    }

    private async Task<int> CountOrdersAsync(Guid customerId)
    {
        await using var scope = fixture.Api.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>().Orders.CountAsync(o => o.CustomerId == customerId, _ct);
    }

    private async Task<JsonElement> ShouldBeProblemAsync(HttpResponseMessage response, HttpStatusCode status)
    {
        response.StatusCode.ShouldBe(status, await response.Content.ReadAsStringAsync(_ct));
        response.Content.Headers.ContentType!.MediaType.ShouldBe("application/problem+json");
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(_ct);
        problem.GetProperty("status").GetInt32().ShouldBe((int)status);
        return problem;
    }
}
