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
using MiniShop.Domain.Catalog;
using MiniShop.Domain.Ordering;
using MiniShop.Domain.ValueObjects;
using MiniShop.Infrastructure.Identity;
using MiniShop.Infrastructure.Persistence;

namespace MiniShop.Api.IntegrationTests.Orders;

/// <summary>
/// Cổng G5 (tester) — F17–F19 nhìn từ CẢ HAI phía qua HTTP công khai trên PostgreSQL + Redis thật: đơn khách đặt thật
/// (giỏ → <c>POST /orders</c>) xuất hiện ở bảng admin, admin đổi trạng thái thì khách thấy ngay và mất quyền huỷ (R2
/// "chỉ khi Mới"), admin và khách thao tác cùng lúc thì chỉ một bên thắng. Bổ sung cho
/// <see cref="AdminOrdersApiTests"/>/<see cref="AdminOrderTransitionsApiTests"/> (vốn seed đơn thẳng vào DB), và cờ
/// <c>canX</c> so với bảng viết tay (không lấy oracle từ chính <see cref="OrderTransitions"/>).
/// </summary>
public sealed class OrdersGateG5Tests(CatalogCacheFixture fixture) : IClassFixture<CatalogCacheFixture>
{
    private const string _orders = "/api/v1/orders";
    private const string _mine = "/api/v1/orders/mine";
    private const string _cart = "/api/v1/cart";
    private const string _adminOrders = "/api/v1/admin/orders";
    private const string _password = "P@ssw0rd!23";
    private const string _invalidTransition = "order.invalid_transition";
    private const string _concurrencyConflict = "concurrency_conflict";

    private static readonly object _shipping = new { name = "Trần Thị Bình", phone = "0912345678", address = "45 Nguyễn Huệ, Q.1, TP.HCM" };

    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    // ── F17–F19 trọn vòng: khách đặt → admin thấy → xác nhận → hoàn thành; khách thấy theo ───────

    [Fact]
    public async Task Order_placed_by_a_real_customer_is_processed_by_admin_new_to_confirmed_to_completed_and_customer_sees_each_step()
    {
        var product = await SeedProductAsync(price: 120_000);
        var (customer, email) = await RegisterAndLoginAsync("Khách Cổng G5");
        await AddToCartAsync(customer, product.Id, 3);
        var orderId = await PlaceOrderAsync(customer);
        using var admin = AdminClient();

        // F17: bảng admin lọc New có đơn vừa đặt, kèm tên + email tài khoản và tổng theo giá lúc đặt.
        var row = await FindInAdminListAsync(admin, "New", orderId);
        row.ShouldNotBeNull();
        row.Value.GetProperty("customerName").GetString().ShouldBe("Khách Cổng G5");
        row.Value.GetProperty("customerEmail").GetString().ShouldBe(email);
        row.Value.GetProperty("total").GetDecimal().ShouldBe(360_000m); // 120.000 × 3
        row.Value.GetProperty("itemCount").GetInt32().ShouldBe(1);

        // F18: chi tiết có người nhận/SĐT/địa chỉ khách nhập lúc đặt.
        var detail = await admin.GetFromJsonAsync<JsonElement>($"{_adminOrders}/{orderId}", _ct);
        var shipping = detail.GetProperty("shipping");
        shipping.GetProperty("recipientName").GetString().ShouldBe("Trần Thị Bình");
        shipping.GetProperty("phone").GetString().ShouldBe("0912345678");
        shipping.GetProperty("address").GetString().ShouldBe("45 Nguyễn Huệ, Q.1, TP.HCM");
        detail.GetProperty("customer").GetProperty("email").GetString().ShouldBe(email);

        // F19: xác nhận → khách thấy "Confirmed" và không còn huỷ được (R2: chỉ khi Mới).
        await AdminActAsync(admin, orderId, "confirm", expectedStatus: "Confirmed");
        var mine = await customer.GetFromJsonAsync<JsonElement>($"{_mine}/{orderId}", _ct);
        mine.GetProperty("status").GetString().ShouldBe("Confirmed");
        mine.GetProperty("canCancel").GetBoolean().ShouldBeFalse();
        using (var cancel = await customer.PostAsync($"{_mine}/{orderId}/cancel", null, _ct))
        {
            (await ShouldBeProblemAsync(cancel, HttpStatusCode.Conflict)).GetProperty("code").GetString()
                .ShouldBe(_invalidTransition);
        }

        (await FindInAdminListAsync(admin, "New", orderId)).ShouldBeNull();
        (await FindInAdminListAsync(admin, "Confirmed", orderId)).ShouldNotBeNull();

        // Hoàn thành → khách thấy "Completed"; đơn chỉ còn ở bộ lọc Completed.
        await AdminActAsync(admin, orderId, "complete", expectedStatus: "Completed");
        (await customer.GetFromJsonAsync<JsonElement>($"{_mine}/{orderId}", _ct)).GetProperty("status").GetString()
            .ShouldBe("Completed");
        (await customer.GetFromJsonAsync<JsonElement>(_mine, _ct)).GetProperty("items").EnumerateArray()
            .Single(o => o.GetProperty("id").GetGuid() == orderId).GetProperty("status").GetString().ShouldBe("Completed");
        (await FindInAdminListAsync(admin, "Confirmed", orderId)).ShouldBeNull();
        (await FindInAdminListAsync(admin, "Completed", orderId)).ShouldNotBeNull();
    }

    [Fact]
    public async Task Admin_cancelling_a_new_order_is_visible_to_the_customer_and_neither_side_can_act_on_it_again()
    {
        var product = await SeedProductAsync(price: 75_000);
        var (customer, _) = await CustomerClientAsync();
        await AddToCartAsync(customer, product.Id);
        var orderId = await PlaceOrderAsync(customer);
        using var admin = AdminClient();

        await AdminActAsync(admin, orderId, "cancel", expectedStatus: "Cancelled");

        var mine = await customer.GetFromJsonAsync<JsonElement>($"{_mine}/{orderId}", _ct);
        mine.GetProperty("status").GetString().ShouldBe("Cancelled");
        mine.GetProperty("canCancel").GetBoolean().ShouldBeFalse();
        using (var again = await customer.PostAsync($"{_mine}/{orderId}/cancel", null, _ct))
        {
            (await ShouldBeProblemAsync(again, HttpStatusCode.Conflict)).GetProperty("code").GetString().ShouldBe(_invalidTransition);
        }

        foreach (var action in new[] { "confirm", "complete", "cancel" })
        {
            using var response = await admin.PostAsync($"{_adminOrders}/{orderId}/{action}", null, _ct);
            (await ShouldBeProblemAsync(response, HttpStatusCode.Conflict)).GetProperty("code").GetString()
                .ShouldBe(_invalidTransition);
        }

        (await StatusInDbAsync(orderId)).ShouldBe(OrderStatus.Cancelled);
    }

    [Fact]
    public async Task Admin_list_shows_orders_of_every_customer_not_only_the_callers()
    {
        var product = await SeedProductAsync(price: 10_000);
        var (customerA, _) = await CustomerClientAsync();
        var (customerB, _) = await CustomerClientAsync();
        await AddToCartAsync(customerA, product.Id);
        await AddToCartAsync(customerB, product.Id);
        var orderA = await PlaceOrderAsync(customerA);
        var orderB = await PlaceOrderAsync(customerB);
        using var admin = AdminClient();

        (await FindInAdminListAsync(admin, null, orderA)).ShouldNotBeNull();
        (await FindInAdminListAsync(admin, null, orderB)).ShouldNotBeNull();
        (await customerA.GetFromJsonAsync<JsonElement>(_mine, _ct)).GetProperty("items").EnumerateArray()
            .Select(o => o.GetProperty("id").GetGuid()).ShouldBe([orderA]); // khách vẫn chỉ thấy đơn mình
    }

    // ── Đua admin ↔ khách: chỉ một bên thắng, bên kia 409, DB khớp bên thắng ─────────────────────

    [Fact]
    public async Task Admin_confirm_racing_with_customer_cancel_lets_exactly_one_win_and_the_other_gets_409()
    {
        var product = await SeedProductAsync(price: 30_000);
        var (customer, _) = await CustomerClientAsync();
        await AddToCartAsync(customer, product.Id);
        var orderId = await PlaceOrderAsync(customer);
        using var admin = AdminClient();

        var responses = await Task.WhenAll(
            admin.PostAsync($"{_adminOrders}/{orderId}/confirm", null, _ct),
            customer.PostAsync($"{_mine}/{orderId}/cancel", null, _ct));
        try
        {
            var (confirm, cancel) = (responses[0], responses[1]);
            responses.Count(r => r.StatusCode == HttpStatusCode.OK).ShouldBe(1,
                $"confirm={confirm.StatusCode}, cancel={cancel.StatusCode}");
            var loser = responses.Single(r => r.StatusCode != HttpStatusCode.OK);
            (await ShouldBeProblemAsync(loser, HttpStatusCode.Conflict)).GetProperty("code").GetString()
                .ShouldBeOneOf(_concurrencyConflict, _invalidTransition);

            var expected = confirm.StatusCode == HttpStatusCode.OK ? OrderStatus.Confirmed : OrderStatus.Cancelled;
            (await StatusInDbAsync(orderId)).ShouldBe(expected);
            (await customer.GetFromJsonAsync<JsonElement>($"{_mine}/{orderId}", _ct)).GetProperty("status").GetString()
                .ShouldBe(expected.ToString());
        }
        finally
        {
            foreach (var response in responses)
            {
                response.Dispose();
            }
        }
    }

    // ── Cờ canX: so với bảng viết tay ở cả danh sách lẫn chi tiết ───────────────────────────────

    [Theory]
    [InlineData(OrderStatus.New, true, false, true)]
    [InlineData(OrderStatus.Confirmed, false, true, false)]
    [InlineData(OrderStatus.Completed, false, false, false)]
    [InlineData(OrderStatus.Cancelled, false, false, false)]
    public async Task Detail_and_list_flags_match_the_handwritten_state_table(
        OrderStatus status, bool canConfirm, bool canComplete, bool canCancel)
    {
        var (_, customerId) = await CustomerClientAsync();
        var orderId = await SeedOrderInStatusAsync(customerId, status);
        using var admin = AdminClient();

        var detail = await admin.GetFromJsonAsync<JsonElement>($"{_adminOrders}/{orderId}", _ct);
        var row = await FindInAdminListAsync(admin, status.ToString(), orderId);

        detail.GetProperty("status").GetString().ShouldBe(status.ToString());
        row.ShouldNotBeNull();
        foreach (var order in new[] { detail, row.Value })
        {
            order.GetProperty("canConfirm").GetBoolean().ShouldBe(canConfirm, "canConfirm");
            order.GetProperty("canComplete").GetBoolean().ShouldBe(canComplete, "canComplete");
            order.GetProperty("canCancel").GetBoolean().ShouldBe(canCancel, "canCancel");
        }
    }

    // ── Helpers ─────────────────────────────────────────────────────────────────────────────────

    private async Task AdminActAsync(HttpClient admin, Guid orderId, string action, string expectedStatus)
    {
        using var response = await admin.PostAsync($"{_adminOrders}/{orderId}/{action}", null, _ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(_ct));
        (await response.Content.ReadFromJsonAsync<JsonElement>(_ct)).GetProperty("status").GetString().ShouldBe(expectedStatus);
    }

    /// <summary>Dòng của đơn trong bảng admin (lọc theo <paramref name="status"/>, <c>null</c> = tất cả), hoặc <c>null</c>.</summary>
    private async Task<JsonElement?> FindInAdminListAsync(HttpClient admin, string? status, Guid orderId)
    {
        var query = status is null ? "?pageSize=100" : $"?status={status}&pageSize=100";
        var page = await admin.GetFromJsonAsync<JsonElement>($"{_adminOrders}{query}", _ct);
        foreach (var item in page.GetProperty("items").EnumerateArray())
        {
            if (item.GetProperty("id").GetGuid() == orderId)
            {
                return item;
            }
        }

        return null;
    }

    private async Task<Guid> PlaceOrderAsync(HttpClient customer)
    {
        using var placed = await customer.PostAsJsonAsync(_orders, _shipping, _ct);
        placed.StatusCode.ShouldBe(HttpStatusCode.Created, await placed.Content.ReadAsStringAsync(_ct));
        return (await placed.Content.ReadFromJsonAsync<JsonElement>(_ct)).GetProperty("orderId").GetGuid();
    }

    private async Task AddToCartAsync(HttpClient client, Guid productId, int quantity = 1)
    {
        using var response = await client.PostAsJsonAsync($"{_cart}/items", new { productId, quantity }, _ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(_ct));
    }

    private async Task<(HttpClient Client, string Email)> RegisterAndLoginAsync(string fullName)
    {
        var client = fixture.Api.CreateClient();
        var email = $"g5-{Guid.NewGuid():N}@test.local";
        using (var register = await fixture.Api.RegisterVerifiedAsync(client, new { fullName, email, password = _password }, _ct))
        {
            register.StatusCode.ShouldBe(HttpStatusCode.Created, await register.Content.ReadAsStringAsync(_ct));
        }

        using var login = await client.PostAsJsonAsync("/api/v1/auth/login", new { email, password = _password }, _ct);
        login.StatusCode.ShouldBe(HttpStatusCode.OK, await login.Content.ReadAsStringAsync(_ct));
        var token = (await login.Content.ReadFromJsonAsync<JsonElement>(_ct)).GetProperty("accessToken").GetString();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return (client, email);
    }

    private async Task<(HttpClient Client, Guid CustomerId)> CustomerClientAsync()
    {
        await using var scope = fixture.Api.Services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var email = $"g5-{Guid.NewGuid():N}@test.local";
        var user = new AppUser { UserName = email, Email = email, FullName = "Khách G5" };
        (await users.CreateAsync(user)).Succeeded.ShouldBeTrue();
        return (ClientWithRole(AppRoles.Customer, user.Id), user.Id);
    }

    private HttpClient AdminClient() => ClientWithRole(AppRoles.Admin, Guid.CreateVersion7());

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
        var category = Category.Create($"G5 {Guid.NewGuid():N}");
        db.Categories.Add(category);
        var product = Product.Create($"Sản phẩm G5 {Guid.NewGuid():N}", null, Money.Vnd(price), category.Id);
        db.Products.Add(product);
        await db.SaveChangesAsync(_ct);
        return product;
    }

    /// <summary>Đơn ở trạng thái cho trước, đi đúng đường chuyển trạng thái của Domain.</summary>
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

    private async Task<JsonElement> ShouldBeProblemAsync(HttpResponseMessage response, HttpStatusCode status)
    {
        response.StatusCode.ShouldBe(status, await response.Content.ReadAsStringAsync(_ct));
        response.Content.Headers.ContentType!.MediaType.ShouldBe("application/problem+json");
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(_ct);
        problem.GetProperty("status").GetInt32().ShouldBe((int)status);
        return problem;
    }
}
