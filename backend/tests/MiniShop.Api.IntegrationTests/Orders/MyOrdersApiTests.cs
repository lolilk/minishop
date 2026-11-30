using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MiniShop.Api.IntegrationTests.Catalog;
using MiniShop.Application.Abstractions;
using MiniShop.Domain.Catalog;
using MiniShop.Domain.Ordering;
using MiniShop.Domain.ValueObjects;
using MiniShop.Infrastructure.Identity;
using MiniShop.Infrastructure.Persistence;

namespace MiniShop.Api.IntegrationTests.Orders;

/// <summary>
/// T4.3 — "Đơn của tôi" (F11–F13, Quy tắc 2, đọc snapshot theo Quy tắc 1) qua HTTP thật + PostgreSQL thật. Mỗi test tự
/// tạo khách thật (FK orders.customer_id) và đơn riêng nên không phụ thuộc thứ tự chạy.
/// </summary>
public sealed class MyOrdersApiTests(CatalogCacheFixture fixture) : IClassFixture<CatalogCacheFixture>
{
    private const string _mine = "/api/v1/orders/mine";

    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    // ── F11: danh sách ──────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task List_returns_only_my_orders_newest_first_with_paging()
    {
        var (client, me) = await CustomerClientAsync();
        var (_, other) = await CustomerClientAsync();
        var first = await SeedOrderAsync(me);
        var second = await SeedOrderAsync(me);
        var third = await SeedOrderAsync(me, quantity: 2);
        await SeedOrderAsync(other);
        // Ghim created_at (như AdminOrdersApiTests): first cũ nhất, third mới nhất. Không dựa vào thứ tự lưu vì đồng hồ
        // VM Colima có lúc bị chỉnh lùi ~110 ms giữa hai lần lưu → thứ tự "mới nhất trước" đỏ ngẫu nhiên.
        await using (var scope = fixture.Api.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.Database.ExecuteSqlAsync(
                $"UPDATE orders SET created_at = '2099-01-01T00:00:00Z' WHERE id = {first.Id}", _ct);
            await db.Database.ExecuteSqlAsync(
                $"UPDATE orders SET created_at = '2099-01-02T00:00:00Z' WHERE id = {second.Id}", _ct);
            await db.Database.ExecuteSqlAsync(
                $"UPDATE orders SET created_at = '2099-01-03T00:00:00Z' WHERE id = {third.Id}", _ct);
        }

        var page1 = await client.GetFromJsonAsync<JsonElement>($"{_mine}?page=1&pageSize=2", _ct);
        page1.GetProperty("totalCount").GetInt32().ShouldBe(3);
        page1.GetProperty("totalPages").GetInt32().ShouldBe(2);
        var ids = page1.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("id").GetGuid()).ToList();
        ids.ShouldBe([third.Id, second.Id]);
        var top = page1.GetProperty("items")[0];
        top.GetProperty("status").GetString().ShouldBe("New");
        top.GetProperty("total").GetDecimal().ShouldBe(third.Total.Amount);
        top.GetProperty("itemCount").GetInt32().ShouldBe(1);

        var page2 = await client.GetFromJsonAsync<JsonElement>($"{_mine}?page=2&pageSize=2", _ct);
        page2.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("id").GetGuid()).ShouldBe([first.Id]);
    }

    [Fact]
    public async Task List_with_invalid_page_size_returns_400()
    {
        var (client, _) = await CustomerClientAsync();

        using var response = await client.GetAsync($"{_mine}?pageSize=0", _ct);

        (await ShouldBeProblemAsync(response, HttpStatusCode.BadRequest)).GetProperty("errors").TryGetProperty("pageSize", out _)
            .ShouldBeTrue();
    }

    [Fact]
    public async Task My_orders_require_a_customer_token()
    {
        using var anonymous = fixture.Api.CreateClient();
        using (var response = await anonymous.GetAsync(_mine, _ct))
        {
            await ShouldBeProblemAsync(response, HttpStatusCode.Unauthorized);
        }

        using var admin = ClientWithRole(AppRoles.Admin, Guid.CreateVersion7());
        using (var response = await admin.GetAsync(_mine, _ct))
        {
            await ShouldBeProblemAsync(response, HttpStatusCode.Forbidden);
        }
    }

    // ── F12: chi tiết (snapshot) ────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Detail_reads_name_and_price_from_the_order_snapshot_not_the_current_product()
    {
        var (client, me) = await CustomerClientAsync();
        var order = await SeedOrderAsync(me, price: 120_000, quantity: 3);
        var item = order.Items.Single();

        // Sửa thẳng sản phẩm SAU khi đặt: đổi giá, đổi tên, rồi xoá mềm.
        await using (var scope = fixture.Api.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.Database.ExecuteSqlAsync(
                $"UPDATE products SET price = 999000, name = 'Tên mới', is_deleted = true WHERE id = {item.ProductId}", _ct);
        }

        var detail = await client.GetFromJsonAsync<JsonElement>($"{_mine}/{order.Id}", _ct);

        detail.GetProperty("id").GetGuid().ShouldBe(order.Id);
        detail.GetProperty("status").GetString().ShouldBe("New");
        detail.GetProperty("canCancel").GetBoolean().ShouldBeTrue();
        detail.GetProperty("total").GetDecimal().ShouldBe(360_000m);
        detail.GetProperty("shipping").GetProperty("phone").GetString().ShouldBe("0901234567");
        var line = detail.GetProperty("items").EnumerateArray().ShouldHaveSingleItem();
        line.GetProperty("productId").GetGuid().ShouldBe(item.ProductId);
        line.GetProperty("productName").GetString().ShouldBe(item.ProductName);
        line.GetProperty("unitPrice").GetDecimal().ShouldBe(120_000m);
        line.GetProperty("quantity").GetInt32().ShouldBe(3);
        line.GetProperty("lineTotal").GetDecimal().ShouldBe(360_000m);
    }

    // ── Quy tắc 2: đơn người khác → 404 ─────────────────────────────────────────────────────────

    [Fact]
    public async Task Customer_A_viewing_or_cancelling_customer_B_order_gets_404_like_a_missing_order()
    {
        var (clientA, _) = await CustomerClientAsync();
        var (_, customerB) = await CustomerClientAsync();
        var orderOfB = await SeedOrderAsync(customerB);

        using (var view = await clientA.GetAsync($"{_mine}/{orderOfB.Id}", _ct))
        {
            await ShouldBeProblemAsync(view, HttpStatusCode.NotFound);
        }

        using (var cancel = await clientA.PostAsync($"{_mine}/{orderOfB.Id}/cancel", null, _ct))
        {
            await ShouldBeProblemAsync(cancel, HttpStatusCode.NotFound);
        }

        using (var missing = await clientA.PostAsync($"{_mine}/{Guid.CreateVersion7()}/cancel", null, _ct))
        {
            await ShouldBeProblemAsync(missing, HttpStatusCode.NotFound);
        }

        (await StatusInDbAsync(orderOfB.Id)).ShouldBe(OrderStatus.New); // không bị huỷ
        var listA = await clientA.GetFromJsonAsync<JsonElement>(_mine, _ct);
        listA.GetProperty("totalCount").GetInt32().ShouldBe(0);
    }

    // ── F13: huỷ ────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Cancelling_a_new_order_returns_200_cancelled_and_a_second_cancel_returns_409()
    {
        var (client, me) = await CustomerClientAsync();
        var order = await SeedOrderAsync(me);

        using (var response = await client.PostAsync($"{_mine}/{order.Id}/cancel", null, _ct))
        {
            response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(_ct));
            var body = await response.Content.ReadFromJsonAsync<JsonElement>(_ct);
            body.GetProperty("status").GetString().ShouldBe("Cancelled");
            body.GetProperty("canCancel").GetBoolean().ShouldBeFalse();
        }

        (await StatusInDbAsync(order.Id)).ShouldBe(OrderStatus.Cancelled);

        using var again = await client.PostAsync($"{_mine}/{order.Id}/cancel", null, _ct);
        (await ShouldBeProblemAsync(again, HttpStatusCode.Conflict))
            .GetProperty("code").GetString().ShouldBe(InvalidOrderStateTransitionException.ErrorCode);
    }

    [Fact]
    public async Task Cancelling_a_confirmed_order_returns_409_and_keeps_it_confirmed()
    {
        var (client, me) = await CustomerClientAsync();
        var order = await SeedOrderAsync(me, confirm: true);

        using var response = await client.PostAsync($"{_mine}/{order.Id}/cancel", null, _ct);

        (await ShouldBeProblemAsync(response, HttpStatusCode.Conflict))
            .GetProperty("code").GetString().ShouldBe(InvalidOrderStateTransitionException.ErrorCode);
        (await StatusInDbAsync(order.Id)).ShouldBe(OrderStatus.Confirmed);
        var detail = await client.GetFromJsonAsync<JsonElement>($"{_mine}/{order.Id}", _ct);
        detail.GetProperty("canCancel").GetBoolean().ShouldBeFalse();
    }

    [Fact]
    public async Task Cancel_racing_with_a_concurrent_change_is_rejected_by_xmin()
    {
        var (_, me) = await CustomerClientAsync();
        var seeded = await SeedOrderAsync(me);

        // Phiên của khách nạp đơn (còn New) …
        await using var customerScope = fixture.Api.Services.CreateAsyncScope();
        var stale = await customerScope.ServiceProvider.GetRequiredService<IOrderRepository>().GetByIdAsync(seeded.Id, _ct);

        // … trong lúc đó admin xác nhận và lưu trước.
        await using (var adminScope = fixture.Api.Services.CreateAsyncScope())
        {
            var adminDb = adminScope.ServiceProvider.GetRequiredService<AppDbContext>();
            (await adminDb.Orders.SingleAsync(o => o.Id == seeded.Id, _ct)).Confirm(DateTimeOffset.UtcNow);
            await adminDb.SaveChangesAsync(_ct);
        }

        stale!.CancelByCustomer(me, DateTimeOffset.UtcNow); // trên bản cũ vẫn là New nên domain cho phép
        await Should.ThrowAsync<DbUpdateConcurrencyException>(
            () => customerScope.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(_ct));
        (await StatusInDbAsync(seeded.Id)).ShouldBe(OrderStatus.Confirmed);
    }

    // ── Helpers ─────────────────────────────────────────────────────────────────────────────────

    private async Task<Order> SeedOrderAsync(Guid customerId, decimal price = 100_000, int quantity = 1, bool confirm = false)
    {
        await using var scope = fixture.Api.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var category = Category.Create($"Đơn của tôi {Guid.NewGuid():N}");
        db.Categories.Add(category);
        var product = Product.Create($"Sản phẩm {Guid.NewGuid():N}", null, Money.Vnd(price), category.Id);
        db.Products.Add(product);
        var order = Order.Create(
            customerId,
            ShippingInfo.Create("Nguyễn Văn A", "0901234567", "12 Lê Lợi, Q.1, TP.HCM"),
            [OrderLine.From(product, quantity)]);
        db.Orders.Add(order);
        await db.SaveChangesAsync(_ct);
        if (confirm)
        {
            order.Confirm(DateTimeOffset.UtcNow);
            await db.SaveChangesAsync(_ct);
        }

        return order;
    }

    private async Task<OrderStatus> StatusInDbAsync(Guid orderId)
    {
        await using var scope = fixture.Api.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return (await db.Orders.AsNoTracking().SingleAsync(o => o.Id == orderId, _ct)).Status;
    }

    private async Task<(HttpClient Client, Guid CustomerId)> CustomerClientAsync()
    {
        await using var scope = fixture.Api.Services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var email = $"mine-{Guid.NewGuid():N}@test.local";
        var user = new AppUser { UserName = email, Email = email, FullName = "Khách xem đơn" };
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

    private async Task<JsonElement> ShouldBeProblemAsync(HttpResponseMessage response, HttpStatusCode status)
    {
        response.StatusCode.ShouldBe(status, await response.Content.ReadAsStringAsync(_ct));
        response.Content.Headers.ContentType!.MediaType.ShouldBe("application/problem+json");
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(_ct);
        problem.GetProperty("status").GetInt32().ShouldBe((int)status);
        return problem;
    }
}
