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
/// T5.1 — Admin xem danh sách (F17) và chi tiết đơn (F18) qua HTTP thật + PostgreSQL thật. DB dùng chung trong lớp nên
/// mỗi test so với chính DB (đếm/sắp bằng SQL) thay vì giả định số đơn tuyệt đối.
/// </summary>
public sealed class AdminOrdersApiTests(CatalogCacheFixture fixture) : IClassFixture<CatalogCacheFixture>
{
    private const string _adminOrders = "/api/v1/admin/orders";

    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    // ── F17: lọc theo trạng thái ────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Filtering_by_each_status_returns_exactly_the_orders_in_that_status()
    {
        var (customerA, _) = await CreateCustomerAsync();
        var (customerB, _) = await CreateCustomerAsync();
        var seeded = new Dictionary<OrderStatus, List<Guid>>();
        foreach (var status in Enum.GetValues<OrderStatus>())
        {
            seeded[status] =
            [
                await SeedOrderInStatusAsync(customerA, status),
                await SeedOrderInStatusAsync(customerB, status),
            ];
        }

        using var admin = AdminClient();
        foreach (var status in Enum.GetValues<OrderStatus>())
        {
            var page = await admin.GetFromJsonAsync<JsonElement>(
                $"{_adminOrders}?status={status}&pageSize=100", _ct);

            var items = page.GetProperty("items").EnumerateArray().ToList();
            page.GetProperty("totalCount").GetInt32().ShouldBe(await CountInDbAsync(status), $"status={status}");
            items.Count.ShouldBe(page.GetProperty("totalCount").GetInt32()); // ≤ 100 đơn: một trang chứa hết
            items.ShouldAllBe(i => i.GetProperty("status").GetString() == status.ToString());
            var ids = items.Select(i => i.GetProperty("id").GetGuid()).ToList();
            seeded[status].ShouldAllBe(id => ids.Contains(id), $"status={status}");
            seeded.Where(kv => kv.Key != status).SelectMany(kv => kv.Value).ShouldAllBe(id => !ids.Contains(id));
        }

        // Không lọc → mọi trạng thái.
        var all = await admin.GetFromJsonAsync<JsonElement>($"{_adminOrders}?pageSize=100", _ct);
        all.GetProperty("totalCount").GetInt32().ShouldBe(await CountInDbAsync(status: null));
        var allIds = all.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("id").GetGuid()).ToList();
        seeded.Values.SelectMany(v => v).ShouldAllBe(id => allIds.Contains(id));
    }

    [Fact]
    public async Task List_is_newest_first_with_id_tie_break_and_pages_without_gaps_or_duplicates()
    {
        var (customer, _) = await CreateCustomerAsync();
        for (var i = 0; i < 5; i++)
        {
            await SeedOrderInStatusAsync(customer, OrderStatus.Confirmed);
        }

        // Hai đơn trùng created_at (và mới hơn mọi đơn khác) → thứ tự phải quyết định bằng Id giảm dần.
        var tieA = await SeedOrderInStatusAsync(customer, OrderStatus.Confirmed);
        var tieB = await SeedOrderInStatusAsync(customer, OrderStatus.Confirmed);
        await using (var scope = fixture.Api.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.Database.ExecuteSqlAsync(
                $"UPDATE orders SET created_at = '2099-01-01T00:00:00Z' WHERE id IN ({tieA}, {tieB})", _ct);
        }

        var expected = await ExpectedOrderAsync(OrderStatus.Confirmed);
        using var admin = AdminClient();
        var page1 = await admin.GetFromJsonAsync<JsonElement>($"{_adminOrders}?status=Confirmed&page=1&pageSize=3", _ct);
        var page2 = await admin.GetFromJsonAsync<JsonElement>($"{_adminOrders}?status=Confirmed&page=2&pageSize=3", _ct);

        page1.GetProperty("page").GetInt32().ShouldBe(1);
        page1.GetProperty("pageSize").GetInt32().ShouldBe(3);
        page1.GetProperty("totalCount").GetInt32().ShouldBe(expected.Count);
        page1.GetProperty("totalPages").GetInt32().ShouldBe((int)Math.Ceiling(expected.Count / 3d));
        var ids1 = Ids(page1);
        var ids2 = Ids(page2);
        ids1.ShouldBe([.. expected.Take(3)]);
        ids2.ShouldBe([.. expected.Skip(3).Take(3)]);
        ids1.Take(2).ShouldBe(new[] { tieA, tieB }.OrderByDescending(id => id)); // trùng thời điểm → Id giảm dần

        var beyond = await admin.GetFromJsonAsync<JsonElement>($"{_adminOrders}?status=Confirmed&page=1000&pageSize=3", _ct);
        beyond.GetProperty("items").GetArrayLength().ShouldBe(0);
        beyond.GetProperty("totalCount").GetInt32().ShouldBe(expected.Count);
    }

    [Fact]
    public async Task List_rows_carry_customer_name_email_total_and_item_count()
    {
        var (customer, email) = await CreateCustomerAsync(fullName: "Trần Thị Bích");
        var orderId = await SeedOrderInStatusAsync(customer, OrderStatus.Completed, price: 75_000, quantity: 4);

        using var admin = AdminClient();
        var page = await admin.GetFromJsonAsync<JsonElement>($"{_adminOrders}?status=Completed&pageSize=100", _ct);

        var row = page.GetProperty("items").EnumerateArray().Single(i => i.GetProperty("id").GetGuid() == orderId);
        row.GetProperty("status").GetString().ShouldBe("Completed");
        row.GetProperty("total").GetDecimal().ShouldBe(300_000m);
        row.GetProperty("itemCount").GetInt32().ShouldBe(1);
        row.GetProperty("customerName").GetString().ShouldBe("Trần Thị Bích");
        row.GetProperty("customerEmail").GetString().ShouldBe(email);
        row.TryGetProperty("createdAt", out _).ShouldBeTrue();
    }

    [Theory]
    [InlineData("status=9", "status")]
    [InlineData("pageSize=0", "pageSize")]
    [InlineData("pageSize=101", "pageSize")]
    [InlineData("page=0", "page")]
    public async Task List_with_out_of_range_parameters_returns_400_with_field_error(string query, string field)
    {
        using var admin = AdminClient();

        using var response = await admin.GetAsync($"{_adminOrders}?{query}", _ct);

        (await ShouldBeProblemAsync(response, HttpStatusCode.BadRequest)).GetProperty("errors").TryGetProperty(field, out _)
            .ShouldBeTrue();
    }

    [Fact]
    public async Task List_with_unknown_status_name_returns_400_problem()
    {
        using var admin = AdminClient();

        using var response = await admin.GetAsync($"{_adminOrders}?status=Shipped", _ct);

        await ShouldBeProblemAsync(response, HttpStatusCode.BadRequest);
    }

    // ── F18: chi tiết ───────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Detail_has_customer_shipping_and_snapshot_prices_even_after_the_product_changes()
    {
        var (customer, email) = await CreateCustomerAsync(fullName: "Lê Văn Cường");
        var orderId = await SeedOrderInStatusAsync(customer, OrderStatus.New, price: 120_000, quantity: 3);
        Guid productId;
        string productName;
        await using (var scope = fixture.Api.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var item = (await db.Orders.AsNoTracking().Include(o => o.Items).SingleAsync(o => o.Id == orderId, _ct)).Items.Single();
            (productId, productName) = (item.ProductId, item.ProductName);
            // Quy tắc 1: sửa giá, đổi tên rồi xoá mềm sản phẩm SAU khi đặt — đơn không đổi.
            await db.Database.ExecuteSqlAsync(
                $"UPDATE products SET price = 999000, name = 'Tên mới', is_deleted = true WHERE id = {productId}", _ct);
        }

        using var admin = AdminClient();
        var detail = await admin.GetFromJsonAsync<JsonElement>($"{_adminOrders}/{orderId}", _ct);

        detail.GetProperty("id").GetGuid().ShouldBe(orderId);
        detail.GetProperty("status").GetString().ShouldBe("New");
        detail.GetProperty("total").GetDecimal().ShouldBe(360_000m);
        var customerJson = detail.GetProperty("customer");
        customerJson.GetProperty("id").GetGuid().ShouldBe(customer);
        customerJson.GetProperty("fullName").GetString().ShouldBe("Lê Văn Cường");
        customerJson.GetProperty("email").GetString().ShouldBe(email);
        var shipping = detail.GetProperty("shipping");
        shipping.GetProperty("recipientName").GetString().ShouldBe("Nguyễn Văn A");
        shipping.GetProperty("phone").GetString().ShouldBe("0901234567");
        shipping.GetProperty("address").GetString().ShouldBe("12 Lê Lợi, Q.1, TP.HCM");
        var line = detail.GetProperty("items").EnumerateArray().ShouldHaveSingleItem();
        line.GetProperty("productId").GetGuid().ShouldBe(productId);
        line.GetProperty("productName").GetString().ShouldBe(productName);
        line.GetProperty("unitPrice").GetDecimal().ShouldBe(120_000m);
        line.GetProperty("quantity").GetInt32().ShouldBe(3);
        line.GetProperty("lineTotal").GetDecimal().ShouldBe(360_000m);
    }

    [Fact]
    public async Task Detail_of_a_missing_order_returns_404()
    {
        using var admin = AdminClient();

        using var response = await admin.GetAsync($"{_adminOrders}/{Guid.CreateVersion7()}", _ct);

        await ShouldBeProblemAsync(response, HttpStatusCode.NotFound);
    }

    // ── Phân quyền: chỉ Admin ───────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("")]
    [InlineData("/{0}")]
    public async Task Admin_order_endpoints_return_401_without_token_and_403_for_a_customer_even_for_own_order(string suffix)
    {
        var (customer, _) = await CreateCustomerAsync();
        var orderId = await SeedOrderInStatusAsync(customer, OrderStatus.New);
        var url = _adminOrders + string.Format(System.Globalization.CultureInfo.InvariantCulture, suffix, orderId);

        using var anonymous = fixture.Api.CreateClient();
        using (var response = await anonymous.GetAsync(url, _ct))
        {
            await ShouldBeProblemAsync(response, HttpStatusCode.Unauthorized);
        }

        using var owner = ClientWithRole(AppRoles.Customer, customer);
        using (var response = await owner.GetAsync(url, _ct))
        {
            await ShouldBeProblemAsync(response, HttpStatusCode.Forbidden);
        }
    }

    // ── Helpers ─────────────────────────────────────────────────────────────────────────────────

    private static List<Guid> Ids(JsonElement page) =>
        [.. page.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("id").GetGuid())];

    /// <summary>Đơn ở trạng thái cho trước, đi đúng đường chuyển trạng thái của Domain.</summary>
    private async Task<Guid> SeedOrderInStatusAsync(Guid customerId, OrderStatus status, decimal price = 100_000, int quantity = 1)
    {
        await using var scope = fixture.Api.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var category = Category.Create($"Admin đơn {Guid.NewGuid():N}");
        db.Categories.Add(category);
        var product = Product.Create($"Sản phẩm {Guid.NewGuid():N}", null, Money.Vnd(price), category.Id);
        db.Products.Add(product);
        var order = Order.Create(
            customerId,
            ShippingInfo.Create("Nguyễn Văn A", "0901234567", "12 Lê Lợi, Q.1, TP.HCM"),
            [OrderLine.From(product, quantity)]);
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
        return order.Id;
    }

    private async Task<int> CountInDbAsync(OrderStatus? status)
    {
        await using var scope = fixture.Api.Services.CreateAsyncScope();
        var orders = scope.ServiceProvider.GetRequiredService<AppDbContext>().Orders.AsNoTracking();
        return status is null ? await orders.CountAsync(_ct) : await orders.CountAsync(o => o.Status == status, _ct);
    }

    /// <summary>Thứ tự kỳ vọng tính bằng SQL độc lập: created_at giảm dần, trùng thì id giảm dần.</summary>
    private async Task<List<Guid>> ExpectedOrderAsync(OrderStatus status)
    {
        await using var scope = fixture.Api.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>().Orders.AsNoTracking()
            .Where(o => o.Status == status)
            .OrderByDescending(o => o.CreatedAt).ThenByDescending(o => o.Id)
            .Select(o => o.Id)
            .ToListAsync(_ct);
    }

    private async Task<(Guid Id, string Email)> CreateCustomerAsync(string fullName = "Khách admin xem")
    {
        await using var scope = fixture.Api.Services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var email = $"admin-orders-{Guid.NewGuid():N}@test.local";
        var user = new AppUser { UserName = email, Email = email, FullName = fullName };
        (await users.CreateAsync(user)).Succeeded.ShouldBeTrue();
        return (user.Id, email);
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

    private async Task<JsonElement> ShouldBeProblemAsync(HttpResponseMessage response, HttpStatusCode status)
    {
        response.StatusCode.ShouldBe(status, await response.Content.ReadAsStringAsync(_ct));
        response.Content.Headers.ContentType!.MediaType.ShouldBe("application/problem+json");
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(_ct);
        problem.GetProperty("status").GetInt32().ShouldBe((int)status);
        return problem;
    }
}
