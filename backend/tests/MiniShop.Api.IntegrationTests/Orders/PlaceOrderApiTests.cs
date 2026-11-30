using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MiniShop.Api.IntegrationTests.Catalog;
using MiniShop.Application.Abstractions;
using MiniShop.Application.Common;
using MiniShop.Application.Features.Orders;
using MiniShop.Application.Features.ShoppingCart;
using MiniShop.Domain.Catalog;
using MiniShop.Domain.Ordering;
using MiniShop.Domain.ValueObjects;
using MiniShop.Infrastructure.Identity;
using MiniShop.Infrastructure.Persistence;
using StackExchange.Redis;

namespace MiniShop.Api.IntegrationTests.Orders;

/// <summary>
/// T4.2 — PlaceOrder (F10, Quy tắc 1, 3) qua HTTP thật + PostgreSQL + Redis thật (Testcontainers). Mỗi test dùng một
/// khách THẬT trong bảng users (orders.customer_id có FK) và sản phẩm riêng nên không phụ thuộc thứ tự chạy. Kết quả
/// được kiểm thẳng trong DB (orders, order_items) và Redis (giỏ, khoá đặt hàng), không chỉ tin vào response.
/// </summary>
public sealed class PlaceOrderApiTests(CatalogCacheFixture fixture) : IClassFixture<CatalogCacheFixture>
{
    private const string _orders = "/api/v1/orders";
    private const string _cartItems = "/api/v1/cart/items";

    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    // ── Thành công ──────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Placing_an_order_saves_order_and_snapshot_items_clears_cart_and_returns_201_with_location()
    {
        var shirt = await SeedProductAsync(price: 150_000);
        var cap = await SeedProductAsync(price: 45_000);
        var (client, customerId) = await CustomerClientAsync();
        await AddToCartAsync(client, shirt.Id, 2);
        await AddToCartAsync(client, cap.Id, 1);

        using var response = await PlaceAsync(client, new { name = "  Nguyễn Văn A ", phone = "+84 90 123 4567", address = " 12 Lê Lợi, Q.1, TP.HCM " });

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        var body = (await response.Content.ReadFromJsonAsync<PlacedJson>(_ct))!;
        body.Status.ShouldBe("New");
        body.Total.ShouldBe(345_000m); // 150.000 × 2 + 45.000
        body.ItemCount.ShouldBe(2);
        response.Headers.Location!.OriginalString.ShouldBe($"/api/v1/orders/mine/{body.OrderId}");

        await using var scope = fixture.Api.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var order = await db.Orders.AsNoTracking().Include(o => o.Items).SingleAsync(o => o.Id == body.OrderId, _ct);
        order.CustomerId.ShouldBe(customerId);              // từ JWT
        order.Status.ShouldBe(OrderStatus.New);
        order.Total.ShouldBe(Money.Vnd(345_000));
        order.Shipping.RecipientName.ShouldBe("Nguyễn Văn A");
        order.Shipping.Phone.ShouldBe("0901234567");        // chuẩn hoá +84 → 0
        order.Shipping.Address.ShouldBe("12 Lê Lợi, Q.1, TP.HCM");
        order.CreatedBy.ShouldBe(customerId);
        order.Items.Select(i => (i.ProductId, i.ProductName, i.UnitPrice.Amount, i.Quantity)).ShouldBe(
            [(shirt.Id, shirt.Name, 150_000m, 2), (cap.Id, cap.Name, 45_000m, 1)], ignoreOrder: true);

        await using var redis = await RedisAsync();
        (await redis.GetDatabase().KeyExistsAsync($"minishop:cart:{customerId}")).ShouldBeFalse();
        (await redis.GetDatabase().KeyExistsAsync($"minishop:checkout-lock:{customerId}")).ShouldBeFalse();
        (await GetCartAsync(client)).GetProperty("items").GetArrayLength().ShouldBe(0);
    }

    [Fact]
    public async Task R1_order_keeps_the_price_at_order_time_after_admin_changes_the_price()
    {
        var product = await SeedProductAsync(price: 100_000);
        var (client, _) = await CustomerClientAsync();
        await AddToCartAsync(client, product.Id, 3);
        var orderId = await PlaceSuccessfullyAsync(client);

        // Admin đổi giá + tên qua API thật (có version / xmin) SAU khi đơn đã đặt.
        using var admin = ClientWithRole(AppRoles.Admin, Guid.CreateVersion7());
        var current = await admin.GetFromJsonAsync<JsonElement>($"/api/v1/admin/products/{product.Id}", _ct);
        using (var update = await admin.PutAsJsonAsync($"/api/v1/admin/products/{product.Id}", new
        {
            name = "Tên mới sau khi đặt",
            description = (string?)null,
            price = 250_000,
            categoryId = current.GetProperty("categoryId").GetGuid(),
            version = current.GetProperty("version").GetUInt32(),
        }, _ct))
        {
            update.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        // Đọc THẲNG cột trong DB: order_items giữ snapshot, orders.total không bị tính lại.
        await using var scope = fixture.Api.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var items = await db.Database
            .SqlQuery<ItemRow>($"SELECT product_name AS \"ProductName\", unit_price AS \"UnitPrice\", quantity AS \"Quantity\" FROM order_items WHERE order_id = {orderId}")
            .ToListAsync(_ct);
        items.ShouldHaveSingleItem().ShouldBe(new ItemRow(product.Name, 100_000m, 3));
        var total = await db.Database.SqlQuery<decimal>($"SELECT total AS \"Value\" FROM orders WHERE id = {orderId}").SingleAsync(_ct);
        total.ShouldBe(300_000m);
        (await db.Products.AsNoTracking().SingleAsync(p => p.Id == product.Id, _ct)).Price.ShouldBe(Money.Vnd(250_000));
    }

    [Theory]
    [InlineData("0901234567")]
    [InlineData("090 123 4567")]
    [InlineData("090.123.4567")]
    [InlineData("090-123-4567")]
    [InlineData("+84901234567")]
    [InlineData("84901234567")]
    public async Task Phone_is_stored_in_normalized_0xxxxxxxxx_form(string phone)
    {
        var product = await SeedProductAsync();
        var (client, _) = await CustomerClientAsync();
        await AddToCartAsync(client, product.Id);

        var orderId = await PlaceSuccessfullyAsync(client, phone);

        await using var scope = fixture.Api.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        (await db.Orders.AsNoTracking().SingleAsync(o => o.Id == orderId, _ct)).Shipping.Phone.ShouldBe("0901234567");
    }

    // ── Giỏ trống, sản phẩm ngừng bán (Quy tắc 3) ───────────────────────────────────────────────

    [Fact]
    public async Task Empty_cart_returns_400_empty_cart_and_creates_no_order()
    {
        var (client, customerId) = await CustomerClientAsync();

        using var response = await PlaceAsync(client, ValidShipping());

        var problem = await ShouldBeProblemAsync(response, HttpStatusCode.BadRequest);
        problem.GetProperty("code").GetString().ShouldBe(OrderErrors.EmptyCartCode);
        (await CountOrdersAsync(customerId)).ShouldBe(0);
    }

    [Theory]
    [InlineData("hidden")]
    [InlineData("deleted")]
    public async Task Product_hidden_or_deleted_after_adding_to_cart_returns_409_and_keeps_the_cart(string change)
    {
        var gone = await SeedProductAsync(price: 100_000);
        var kept = await SeedProductAsync(price: 30_000);
        var (client, customerId) = await CustomerClientAsync();
        await AddToCartAsync(client, gone.Id, 2);
        await AddToCartAsync(client, kept.Id);

        using var admin = ClientWithRole(AppRoles.Admin, Guid.CreateVersion7());
        using (var adminResponse = change == "hidden"
            ? await admin.PostAsJsonAsync($"/api/v1/admin/products/{gone.Id}/visibility", new { isVisible = false }, _ct)
            : await admin.DeleteAsync($"/api/v1/admin/products/{gone.Id}", _ct))
        {
            adminResponse.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        }

        using var response = await PlaceAsync(client, ValidShipping());

        var problem = await ShouldBeProblemAsync(response, HttpStatusCode.Conflict);
        problem.GetProperty("code").GetString().ShouldBe(OrderErrors.ProductUnavailableCode);
        problem.GetProperty("detail").GetString()!.ShouldContain("ngừng bán");
        (await CountOrdersAsync(customerId)).ShouldBe(0);

        // Giỏ KHÔNG bị xoá: còn nguyên 2 dòng, dòng ngừng bán được đánh dấu để khách tự bỏ.
        await using var redis = await RedisAsync();
        var hash = await redis.GetDatabase().HashGetAllAsync($"minishop:cart:{customerId}");
        hash.ToDictionary(e => e.Name.ToString(), e => e.Value.ToString()).ShouldBe(
            new Dictionary<string, string> { [gone.Id.ToString()] = "2", [kept.Id.ToString()] = "1" }, ignoreOrder: true);
        (await redis.GetDatabase().KeyExistsAsync($"minishop:checkout-lock:{customerId}")).ShouldBeFalse();
        var cart = await GetCartAsync(client);
        cart.GetProperty("hasUnavailableItems").GetBoolean().ShouldBeTrue();

        // Bỏ dòng ngừng bán → đặt được với phần còn lại.
        using (var remove = await client.DeleteAsync($"{_cartItems}/{gone.Id}", _ct))
        {
            remove.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        var orderId = await PlaceSuccessfullyAsync(client);
        await using var scope = fixture.Api.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        (await db.Orders.AsNoTracking().Include(o => o.Items).SingleAsync(o => o.Id == orderId, _ct))
            .Items.ShouldHaveSingleItem().ProductId.ShouldBe(kept.Id);
    }

    // ── Validator ───────────────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("12345")]
    [InlineData("0123456789")]     // đầu số 01x không còn là di động
    [InlineData("0241234567")]     // số cố định Hà Nội (02x)
    [InlineData("090123456")]      // thiếu 1 số
    [InlineData("09012345678")]    // thừa 1 số
    [InlineData("+1 415 555 0100")]
    [InlineData("09012a4567")]
    [InlineData(null)]
    public async Task Invalid_or_missing_phone_returns_400_with_errors_phone_only(string? phone)
    {
        var product = await SeedProductAsync();
        var (client, customerId) = await CustomerClientAsync();
        await AddToCartAsync(client, product.Id);

        using var response = await PlaceAsync(client, new { name = "Nguyễn Văn A", phone, address = "12 Lê Lợi, Q.1" });

        var problem = await ShouldBeProblemAsync(response, HttpStatusCode.BadRequest);
        var errors = problem.GetProperty("errors");
        errors.EnumerateObject().Select(e => e.Name).ShouldBe(["phone"]);
        errors.GetProperty("phone")[0].GetString()!.ShouldContain("số điện thoại", Case.Insensitive);
        (await CountOrdersAsync(customerId)).ShouldBe(0);
        (await GetCartAsync(client)).GetProperty("items").GetArrayLength().ShouldBe(1); // giỏ còn nguyên
    }

    [Fact]
    public async Task Missing_or_too_long_name_and_address_return_400_on_those_fields()
    {
        var (client, _) = await CustomerClientAsync();

        using (var missing = await PlaceAsync(client, new { phone = "0901234567" }))
        {
            (await ShouldBeProblemAsync(missing, HttpStatusCode.BadRequest)).GetProperty("errors").EnumerateObject()
                .Select(e => e.Name).ShouldBe(["name", "address"], ignoreOrder: true);
        }

        using (var tooLong = await PlaceAsync(client, new
        {
            name = new string('a', ShippingInfo.RecipientNameMaxLength + 1),
            phone = "0901234567",
            address = new string('b', ShippingInfo.AddressMaxLength + 1),
        }))
        {
            (await ShouldBeProblemAsync(tooLong, HttpStatusCode.BadRequest)).GetProperty("errors").EnumerateObject()
                .Select(e => e.Name).ShouldBe(["name", "address"], ignoreOrder: true);
        }

        using var tooShort = await PlaceAsync(client, new { name = "A", phone = "0901234567", address = "Q1" });
        (await ShouldBeProblemAsync(tooShort, HttpStatusCode.BadRequest)).GetProperty("errors").EnumerateObject()
            .Select(e => e.Name).ShouldBe(["address"]);
    }

    // ── Chống đặt trùng, Redis lỗi khi xoá giỏ ──────────────────────────────────────────────────

    [Fact]
    public async Task Double_submit_creates_exactly_one_order()
    {
        var product = await SeedProductAsync(price: 70_000);
        var (client, customerId) = await CustomerClientAsync();
        await AddToCartAsync(client, product.Id, 2);

        var responses = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => PlaceAsync(client, ValidShipping())));

        responses.Count(r => r.StatusCode == HttpStatusCode.Created).ShouldBe(1);
        foreach (var rejected in responses.Where(r => r.StatusCode != HttpStatusCode.Created))
        {
            // Tới khi khoá đang giữ → 409 checkout_in_progress; tới sau khi giỏ đã xoá → 400 empty_cart.
            var problem = await rejected.Content.ReadFromJsonAsync<JsonElement>(_ct);
            problem.GetProperty("code").GetString().ShouldBeOneOf(OrderErrors.CheckoutInProgressCode, OrderErrors.EmptyCartCode);
        }

        (await CountOrdersAsync(customerId)).ShouldBe(1);
        foreach (var response in responses)
        {
            response.Dispose();
        }
    }

    [Fact]
    public async Task Order_in_progress_lock_returns_409_and_leaves_cart_and_lock_untouched()
    {
        var product = await SeedProductAsync();
        var (client, customerId) = await CustomerClientAsync();
        await AddToCartAsync(client, product.Id);
        await using var redis = await RedisAsync();
        var db = redis.GetDatabase();
        var lockKey = $"minishop:checkout-lock:{customerId}";
        await db.StringSetAsync(lockKey, "other-request", TimeSpan.FromMinutes(1)); // giả lập request khác đang đặt

        using var response = await PlaceAsync(client, ValidShipping());

        (await ShouldBeProblemAsync(response, HttpStatusCode.Conflict)).GetProperty("code").GetString()
            .ShouldBe(OrderErrors.CheckoutInProgressCode);
        (await db.StringGetAsync(lockKey)).ToString().ShouldBe("other-request"); // không xoá nhầm khoá của người khác
        (await db.KeyExistsAsync($"minishop:cart:{customerId}")).ShouldBeTrue();
        (await CountOrdersAsync(customerId)).ShouldBe(0);

        await db.KeyDeleteAsync(lockKey);
        await PlaceSuccessfullyAsync(client);
    }

    [Fact]
    public async Task Order_succeeds_even_when_clearing_the_cart_fails_after_commit()
    {
        var product = await SeedProductAsync();
        await using var host = WithHookedCartStore();
        var (client, customerId) = await CustomerClientAsync(host);
        await AddToCartAsync(client, product.Id);
        Hooks(host).FailRemoveOrdered = true;

        using var response = await PlaceAsync(client, ValidShipping());

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        (await CountOrdersAsync(customerId)).ShouldBe(1);
        await using var redis = await RedisAsync();
        (await redis.GetDatabase().KeyExistsAsync($"minishop:cart:{customerId}")).ShouldBeTrue(); // xoá lỗi, đơn vẫn có
        (await redis.GetDatabase().KeyExistsAsync($"minishop:checkout-lock:{customerId}")).ShouldBeFalse();
    }

    [Fact]
    public async Task Cart_changes_from_another_tab_between_reading_the_cart_and_clearing_it_are_kept()
    {
        var ordered = await SeedProductAsync(price: 50_000);
        var addedMeanwhile = await SeedProductAsync(price: 20_000);
        var removedMeanwhile = await SeedProductAsync(price: 10_000);
        await using var host = WithHookedCartStore();
        var (client, customerId) = await CustomerClientAsync(host);
        await AddToCartAsync(client, ordered.Id, 2);
        await AddToCartAsync(client, removedMeanwhile.Id, 1);
        using var otherTab = ClientWithRole(AppRoles.Customer, customerId, host);

        // Chèn đúng vào khe giữa lúc PlaceOrder đọc giỏ và lúc xoá giỏ: tab khác thêm SP mới, tăng SP đang đặt và bỏ một
        // dòng đang đặt — qua HTTP thật (Add/Update/Remove không bị khoá đặt hàng chặn).
        Hooks(host).AfterNextGet = async () =>
        {
            await AddToCartAsync(otherTab, addedMeanwhile.Id, 1);
            await AddToCartAsync(otherTab, ordered.Id, 3);
            using var remove = await otherTab.DeleteAsync($"{_cartItems}/{removedMeanwhile.Id}", _ct);
            remove.StatusCode.ShouldBe(HttpStatusCode.OK);
        };

        var orderId = await PlaceSuccessfullyAsync(client);

        await using var scope = fixture.Api.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        (await db.Orders.AsNoTracking().Include(o => o.Items).SingleAsync(o => o.Id == orderId, _ct))
            .Items.Select(i => (i.ProductId, i.Quantity))
            .ShouldBe([(ordered.Id, 2), (removedMeanwhile.Id, 1)], ignoreOrder: true); // đơn = giỏ lúc đọc
        await using var redis = await RedisAsync();
        var hash = await redis.GetDatabase().HashGetAllAsync($"minishop:cart:{customerId}");
        hash.ToDictionary(e => e.Name.ToString(), e => e.Value.ToString()).ShouldBe(
            new Dictionary<string, string>
            {
                [addedMeanwhile.Id.ToString()] = "1", // thêm sau lúc đọc giỏ: không mất
                [ordered.Id.ToString()] = "3",        // 5 − 2 đã đặt
            },
            ignoreOrder: true);
        (await redis.GetDatabase().KeyTimeToLiveAsync($"minishop:cart:{customerId}"))!.Value
            .ShouldBeGreaterThan(TimeSpan.FromDays(6));
    }

    [Fact]
    public async Task Unreachable_redis_returns_503_and_creates_no_order()
    {
        var instance = fixture.CreateInstance(redis: "127.0.0.1:1");
        var (client, customerId) = await CustomerClientAsync(instance);

        using var response = await PlaceAsync(client, ValidShipping());

        (await ShouldBeProblemAsync(response, HttpStatusCode.ServiceUnavailable)).GetProperty("code").GetString()
            .ShouldBe("cart.unavailable");
        (await CountOrdersAsync(customerId)).ShouldBe(0);
    }

    // ── Quyền ───────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Place_order_returns_401_without_token()
    {
        using var client = fixture.Api.CreateClient();

        using var response = await PlaceAsync(client, ValidShipping());

        await ShouldBeProblemAsync(response, HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Place_order_returns_403_for_admin()
    {
        using var client = ClientWithRole(AppRoles.Admin, Guid.CreateVersion7());

        using var response = await PlaceAsync(client, ValidShipping());

        await ShouldBeProblemAsync(response, HttpStatusCode.Forbidden);
    }

    // ── Helpers ─────────────────────────────────────────────────────────────────────────────────

    private static object ValidShipping(string phone = "0901234567") =>
        new { name = "Nguyễn Văn A", phone, address = "12 Lê Lợi, Q.1, TP.HCM" };

    private Task<HttpResponseMessage> PlaceAsync(HttpClient client, object body) => client.PostAsJsonAsync(_orders, body, _ct);

    private async Task<Guid> PlaceSuccessfullyAsync(HttpClient client, string phone = "0901234567")
    {
        using var response = await PlaceAsync(client, ValidShipping(phone));
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(_ct));
        return (await response.Content.ReadFromJsonAsync<PlacedJson>(_ct))!.OrderId;
    }

    private async Task AddToCartAsync(HttpClient client, Guid productId, int quantity = 1)
    {
        using var response = await client.PostAsJsonAsync(_cartItems, new { productId, quantity }, _ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    private async Task<JsonElement> GetCartAsync(HttpClient client) =>
        await client.GetFromJsonAsync<JsonElement>("/api/v1/cart", _ct);

    private async Task<int> CountOrdersAsync(Guid customerId)
    {
        await using var scope = fixture.Api.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>().Orders.CountAsync(o => o.CustomerId == customerId, _ct);
    }

    /// <summary>Khách thật trong bảng users (FK của orders.customer_id) + client mang access token của khách đó.</summary>
    private async Task<(HttpClient Client, Guid CustomerId)> CustomerClientAsync(WebApplicationFactory<Program>? host = null)
    {
        await using var scope = fixture.Api.Services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var email = $"order-{Guid.NewGuid():N}@test.local";
        var user = new AppUser { UserName = email, Email = email, FullName = "Khách đặt hàng" };
        (await users.CreateAsync(user)).Succeeded.ShouldBeTrue();
        return (ClientWithRole(AppRoles.Customer, user.Id, host), user.Id);
    }

    private HttpClient ClientWithRole(string role, Guid userId, WebApplicationFactory<Program>? host = null)
    {
        host ??= fixture.Api;
        var token = host.Services.GetRequiredService<ITokenService>()
            .CreateAccessToken(new AuthenticatedUser(userId, $"{role}@test.local", role, [role]));
        var client = host.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token.Token);
        return client;
    }

    /// <summary>Host cùng DB/Redis nhưng <see cref="ICartStore"/> được bọc bởi <see cref="HookedCartStore"/> để chèn lỗi/thao tác.</summary>
    private WebApplicationFactory<Program> WithHookedCartStore() => fixture.Api.WithWebHostBuilder(builder =>
        builder.ConfigureTestServices(services =>
        {
            var original = services.Single(d => d.ServiceType == typeof(ICartStore)).ImplementationType!;
            services.AddSingleton(original);
            services.AddSingleton<ICartStore>(sp => new HookedCartStore((ICartStore)sp.GetRequiredService(original)));
        }));

    private static HookedCartStore Hooks(WebApplicationFactory<Program> host) =>
        (HookedCartStore)host.Services.GetRequiredService<ICartStore>();

    private async Task<ConnectionMultiplexer> RedisAsync() =>
        await ConnectionMultiplexer.ConnectAsync(fixture.RedisConnectionString);

    private async Task<Product> SeedProductAsync(decimal price = 100_000)
    {
        await using var scope = fixture.Api.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var category = Category.Create($"Đơn {Guid.NewGuid():N}");
        db.Categories.Add(category);
        var product = Product.Create($"Sản phẩm đơn {Guid.NewGuid():N}", null, Money.Vnd(price), category.Id);
        db.Products.Add(product);
        await db.SaveChangesAsync(_ct);
        return product;
    }

    private async Task<JsonElement> ShouldBeProblemAsync(HttpResponseMessage response, HttpStatusCode status)
    {
        response.StatusCode.ShouldBe(status);
        response.Content.Headers.ContentType!.MediaType.ShouldBe("application/problem+json");
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(_ct);
        problem.GetProperty("status").GetInt32().ShouldBe((int)status);
        return problem;
    }

    private sealed record PlacedJson(Guid OrderId, string Status, decimal Total, int ItemCount, DateTimeOffset CreatedAt);

    private sealed record ItemRow(string ProductName, decimal UnitPrice, int Quantity);

    /// <summary>Bọc kho thật: <see cref="AfterNextGet"/> chạy MỘT lần ngay sau lần đọc giỏ kế tiếp (khe giữa đọc và xoá
    /// của PlaceOrder); <see cref="FailRemoveOrdered"/> giả lập Redis chết ngay sau commit.</summary>
    private sealed class HookedCartStore(ICartStore inner) : ICartStore
    {
        private Func<Task>? _afterNextGet;

        public Func<Task>? AfterNextGet
        {
            get => Volatile.Read(ref _afterNextGet);
            set => Volatile.Write(ref _afterNextGet, value);
        }

        public bool FailRemoveOrdered { get; set; }

        public async Task<Cart> GetAsync(Guid userId, CancellationToken cancellationToken)
        {
            var cart = await inner.GetAsync(userId, cancellationToken);
            if (Interlocked.Exchange(ref _afterNextGet, null) is { } hook)
            {
                await hook();
            }

            return cart;
        }

        public Task<CartAddResult> AddAsync(Guid userId, Guid productId, int quantity, CartLimits limits, CancellationToken cancellationToken) =>
            inner.AddAsync(userId, productId, quantity, limits, cancellationToken);

        public Task<bool> UpdateQuantityAsync(Guid userId, Guid productId, int quantity, CancellationToken cancellationToken) =>
            inner.UpdateQuantityAsync(userId, productId, quantity, cancellationToken);

        public Task RemoveAsync(Guid userId, Guid productId, CancellationToken cancellationToken) =>
            inner.RemoveAsync(userId, productId, cancellationToken);

        public Task ClearAsync(Guid userId, CancellationToken cancellationToken) => inner.ClearAsync(userId, cancellationToken);

        public Task RemoveOrderedAsync(Guid userId, IReadOnlyDictionary<Guid, int> orderedQuantities, CancellationToken cancellationToken) =>
            FailRemoveOrdered
                // Đúng thứ RedisCartStore ném khi mất kết nối Redis.
                ? throw new ServiceUnavailableException(
                    CartErrors.UnavailableCode, CartErrors.UnavailableMessage, new InvalidOperationException("simulated"))
                : inner.RemoveOrderedAsync(userId, orderedQuantities, cancellationToken);

        public Task<string?> TryLockCheckoutAsync(Guid userId, TimeSpan duration, CancellationToken cancellationToken) =>
            inner.TryLockCheckoutAsync(userId, duration, cancellationToken);

        public Task UnlockCheckoutAsync(Guid userId, string lockToken, CancellationToken cancellationToken) =>
            inner.UnlockCheckoutAsync(userId, lockToken, cancellationToken);
    }
}
