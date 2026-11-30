using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MiniShop.Api.IntegrationTests.Catalog;
using MiniShop.Application.Abstractions;
using MiniShop.Application.Common;
using MiniShop.Domain.Catalog;
using MiniShop.Domain.Ordering;
using MiniShop.Domain.ValueObjects;
using MiniShop.Infrastructure.Identity;
using MiniShop.Infrastructure.Persistence;
using MiniShop.Infrastructure.Persistence.Queries;

namespace MiniShop.Api.IntegrationTests.Orders;

/// <summary>
/// N10 — <c>GET /api/v1/admin/orders/stats/daily</c> qua HTTP thật + PostgreSQL thật: gộp theo ngày giờ VN ở DB, lấp
/// ngày trống, quy ước doanh thu, 400/401/403. DB dùng chung trong lớp nên mỗi test đặt đơn vào một khoảng ngày riêng
/// (năm khác nhau, xa hiện tại) để không lẫn với đơn của test khác.
/// </summary>
public sealed class AdminDailyOrderStatsApiTests(CatalogCacheFixture fixture) : IClassFixture<CatalogCacheFixture>
{
    private const string _stats = "/api/v1/admin/orders/stats/daily";

    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    [Fact]
    public async Task Groups_by_vietnam_day_fills_empty_days_and_excludes_cancelled_orders_from_revenue()
    {
        var (customer, _) = await CreateCustomerAsync();
        // Ranh giới ngày VN = 17:00 UTC hôm trước.
        await SeedOrderAsync(customer, OrderStatus.New, 100_000, At("2301-02-28T16:59:59Z"));      // VN 28/02 23:59 — ngoài khoảng
        await SeedOrderAsync(customer, OrderStatus.New, 100_000, At("2301-03-01T16:59:59Z"));      // VN 01/03 23:59
        await SeedOrderAsync(customer, OrderStatus.Confirmed, 200_000, At("2301-03-01T17:00:00Z")); // VN 02/03 00:00
        await SeedOrderAsync(customer, OrderStatus.Completed, 75_000, At("2301-03-02T10:00:00Z"), quantity: 2);
        await SeedOrderAsync(customer, OrderStatus.Cancelled, 50_000, At("2301-03-02T12:00:00Z"));  // không vào doanh thu
        await SeedOrderAsync(customer, OrderStatus.Cancelled, 30_000, At("2301-03-04T01:00:00Z"));  // ngày chỉ có đơn huỷ
        await SeedOrderAsync(customer, OrderStatus.New, 100_000, At("2301-03-05T16:59:59Z"));      // VN 05/03 23:59
        await SeedOrderAsync(customer, OrderStatus.New, 100_000, At("2301-03-05T17:00:00Z"));      // VN 06/03 — ngoài khoảng

        using var admin = AdminClient();
        var stats = await admin.GetFromJsonAsync<JsonElement>($"{_stats}?from=2301-03-01&to=2301-03-05", _ct);

        stats.GetProperty("from").GetString().ShouldBe("2301-03-01");
        stats.GetProperty("to").GetString().ShouldBe("2301-03-05");
        stats.GetProperty("timeZone").GetString().ShouldBe("Asia/Ho_Chi_Minh");
        Days(stats).ShouldBe(
        [
            new Day("2301-03-01", 1, 100_000m, 1, 0, 0, 0),
            new Day("2301-03-02", 3, 350_000m, 0, 1, 1, 1),   // 200.000 + 75.000 × 2; đơn huỷ 50.000 không tính
            new Day("2301-03-03", 0, 0m, 0, 0, 0, 0),         // ngày trống
            new Day("2301-03-04", 1, 0m, 0, 0, 0, 1),         // có đơn nhưng toàn đơn huỷ → doanh thu 0
            new Day("2301-03-05", 1, 100_000m, 1, 0, 0, 0),
        ]);
    }

    [Fact]
    public async Task Aggregation_runs_in_postgres_as_a_single_group_by_on_the_shop_day()
    {
        await using var scope = fixture.Api.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var sql = AdminOrderQueries.DailyStatsQuery(db, new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30)).ToQueryString();

        sql.ShouldContain("GROUP BY");
        sql.ShouldContain("AT TIME ZONE");
        sql.ShouldContain("Asia/Ho_Chi_Minh");
        sql.ShouldContain("count(*)", Case.Insensitive);
        sql.ShouldContain("sum(", Case.Insensitive);
        sql.ShouldNotContain("order_items"); // tổng tiền là snapshot trên orders (Quy tắc 1), không join dòng/sản phẩm
        sql.ShouldNotContain("products");
    }

    [Fact]
    public async Task Range_without_any_order_returns_every_day_with_zeros()
    {
        using var admin = AdminClient();

        var stats = await admin.GetFromJsonAsync<JsonElement>($"{_stats}?from=2302-01-01&to=2302-03-31", _ct);

        var days = Days(stats);
        days.Count.ShouldBe(90); // tối đa cho phép
        days[0].Date.ShouldBe("2302-01-01");
        days[^1].Date.ShouldBe("2302-03-31");
        days.ShouldAllBe(d => d.OrderCount == 0 && d.Revenue == 0m);
    }

    [Fact]
    public async Task Without_parameters_returns_the_last_30_days_ending_today_in_shop_time()
    {
        var todayBefore = ShopTimeZone.Today(TimeProvider.System);
        using var admin = AdminClient();

        var stats = await admin.GetFromJsonAsync<JsonElement>(_stats, _ct);

        var todayAfter = ShopTimeZone.Today(TimeProvider.System);
        var to = DateOnly.ParseExact(stats.GetProperty("to").GetString()!, "yyyy-MM-dd", CultureInfo.InvariantCulture);
        var from = DateOnly.ParseExact(stats.GetProperty("from").GetString()!, "yyyy-MM-dd", CultureInfo.InvariantCulture);
        to.ShouldBeInRange(todayBefore, todayAfter); // chỉ khác nhau nếu test chạy đúng lúc qua nửa đêm
        from.ShouldBe(to.AddDays(-29));
        Days(stats).Select(d => d.Date).ShouldBe(
            Enumerable.Range(0, 30).Select(i => from.AddDays(i).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)));
    }

    [Theory]
    [InlineData("from=2026-11-02&to=2026-11-01", "from")]  // from > to
    [InlineData("from=2026-01-01&to=2026-04-01", "to")]    // 91 ngày
    [InlineData("from=01-11-2026", "from")]                // sai định dạng
    [InlineData("to=2026-02-30", "to")]                    // ngày không tồn tại
    [InlineData("from=9000-01-01", "from")]                // to mặc định = hôm nay < from
    public async Task Invalid_range_returns_400_validation_problem_with_field_error(string query, string field)
    {
        using var admin = AdminClient();

        using var response = await admin.GetAsync($"{_stats}?{query}", _ct);

        var problem = await ShouldBeProblemAsync(response, HttpStatusCode.BadRequest);
        problem.GetProperty("errors").EnumerateObject().Select(e => e.Name).ShouldBe([field]);
    }

    [Fact]
    public async Task Stats_return_401_without_token_and_403_for_a_customer()
    {
        using var anonymous = fixture.Api.CreateClient();
        using (var response = await anonymous.GetAsync(_stats, _ct))
        {
            await ShouldBeProblemAsync(response, HttpStatusCode.Unauthorized);
        }

        var (customer, _) = await CreateCustomerAsync();
        using var owner = ClientWithRole(AppRoles.Customer, customer);
        using (var response = await owner.GetAsync(_stats, _ct))
        {
            await ShouldBeProblemAsync(response, HttpStatusCode.Forbidden);
        }
    }

    // ── Helpers ─────────────────────────────────────────────────────────────────────────────────

    private sealed record Day(
        string Date, int OrderCount, decimal Revenue, int NewCount, int ConfirmedCount, int CompletedCount, int CancelledCount);

    private static List<Day> Days(JsonElement stats) =>
    [
        .. stats.GetProperty("days").EnumerateArray().Select(d => new Day(
            d.GetProperty("date").GetString()!,
            d.GetProperty("orderCount").GetInt32(),
            d.GetProperty("revenue").GetDecimal(),
            d.GetProperty("newCount").GetInt32(),
            d.GetProperty("confirmedCount").GetInt32(),
            d.GetProperty("completedCount").GetInt32(),
            d.GetProperty("cancelledCount").GetInt32())),
    ];

    private static DateTimeOffset At(string utc) => DateTimeOffset.Parse(utc, CultureInfo.InvariantCulture);

    /// <summary>Đơn ở trạng thái cho trước (đi đúng đường Domain), rồi đặt lại created_at bằng SQL.</summary>
    private async Task SeedOrderAsync(Guid customerId, OrderStatus status, decimal price, DateTimeOffset createdAt, int quantity = 1)
    {
        await using var scope = fixture.Api.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var category = Category.Create($"Thống kê {Guid.NewGuid():N}");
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
                order.Confirm(createdAt);
                break;
            case OrderStatus.Completed:
                order.Confirm(createdAt);
                order.Complete(createdAt);
                break;
            case OrderStatus.Cancelled:
                order.Cancel(createdAt);
                break;
        }

        db.Orders.Add(order);
        await db.SaveChangesAsync(_ct);
        var utc = createdAt.ToUniversalTime();
        await db.Database.ExecuteSqlAsync($"UPDATE orders SET created_at = {utc} WHERE id = {order.Id}", _ct);
    }

    private async Task<(Guid Id, string Email)> CreateCustomerAsync()
    {
        await using var scope = fixture.Api.Services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var email = $"order-stats-{Guid.NewGuid():N}@test.local";
        var user = new AppUser { UserName = email, Email = email, FullName = "Khách thống kê" };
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
