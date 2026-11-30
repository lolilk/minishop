using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MiniShop.Api.IntegrationTests.Catalog;
using MiniShop.Application.Abstractions;
using MiniShop.Application.Features.ShoppingCart;
using MiniShop.Domain.Catalog;
using MiniShop.Domain.ValueObjects;
using MiniShop.Infrastructure.Persistence;
using StackExchange.Redis;

namespace MiniShop.Api.IntegrationTests.ShoppingCart;

/// <summary>
/// T4.1 — Giỏ hàng Redis (F8, F9, Quy tắc 3) qua HTTP thật + PostgreSQL + Redis thật (Testcontainers). Mỗi test dùng
/// một khách mới (user id ngẫu nhiên trong JWT) và sản phẩm riêng nên không phụ thuộc thứ tự chạy. Trạng thái trong
/// Redis (khoá, field, TTL) được đọc thẳng bằng StackExchange.Redis để chứng minh, không chỉ tin vào response.
/// </summary>
public sealed class CartApiTests(CatalogCacheFixture fixture) : IClassFixture<CatalogCacheFixture>
{
    private const string _cart = "/api/v1/cart";
    private const string _items = "/api/v1/cart/items";

    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    // ── Thêm ────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Add_returns_cart_with_current_product_data_and_stores_hash_with_ttl()
    {
        var product = await SeedProductAsync(price: 150_000);
        var (client, userId) = CustomerClient();

        using var response = await client.PostAsJsonAsync(_items, new { productId = product.Id, quantity = 2 }, _ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var cart = (await response.Content.ReadFromJsonAsync<CartJson>(_ct))!;
        var item = cart.Items.ShouldHaveSingleItem();
        item.ProductId.ShouldBe(product.Id);
        item.Name.ShouldBe(product.Name);
        item.UnitPrice.ShouldBe(150_000m);
        item.Quantity.ShouldBe(2);
        item.LineTotal.ShouldBe(300_000m);
        item.Unavailable.ShouldBeFalse();
        cart.TotalQuantity.ShouldBe(2);
        cart.Subtotal.ShouldBe(300_000m);
        cart.HasUnavailableItems.ShouldBeFalse();

        await using var redis = await RedisAsync();
        var db = redis.GetDatabase();
        var key = $"minishop:cart:{userId}";
        (await db.KeyTypeAsync(key)).ShouldBe(RedisType.Hash);
        (await db.HashGetAsync(key, product.Id.ToString())).ToString().ShouldBe("2");
        var ttl = (await db.KeyTimeToLiveAsync(key))!.Value;
        ttl.ShouldBeGreaterThan(TimeSpan.FromDays(7) - TimeSpan.FromMinutes(1));
        ttl.ShouldBeLessThanOrEqualTo(TimeSpan.FromDays(7));
    }

    [Fact]
    public async Task Adding_the_same_product_again_adds_up_quantity_and_default_quantity_is_1()
    {
        var product = await SeedProductAsync();
        var (client, _) = CustomerClient();

        (await AddAsync(client, product.Id)).StatusCode.ShouldBe(HttpStatusCode.OK);
        using var response = await client.PostAsJsonAsync(_items, new { productId = product.Id }, _ct); // quantity mặc định 1

        var cart = (await response.Content.ReadFromJsonAsync<CartJson>(_ct))!;
        cart.Items.ShouldHaveSingleItem().Quantity.ShouldBe(2);
    }

    [Fact]
    public async Task Concurrent_adds_of_the_same_product_are_not_lost()
    {
        var product = await SeedProductAsync();
        var (client, _) = CustomerClient();

        var responses = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => AddAsync(client, product.Id)));

        responses.ShouldAllBe(r => r.StatusCode == HttpStatusCode.OK);
        (await GetCartAsync(client)).Items.ShouldHaveSingleItem().Quantity.ShouldBe(20);
        DisposeAll(responses);
    }

    [Fact]
    public async Task Adding_beyond_99_per_line_returns_409_and_keeps_quantity_even_under_concurrency()
    {
        var product = await SeedProductAsync();
        var (client, _) = CustomerClient();
        (await AddAsync(client, product.Id, 90)).StatusCode.ShouldBe(HttpStatusCode.OK);

        var responses = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => AddAsync(client, product.Id)));

        responses.Count(r => r.StatusCode == HttpStatusCode.OK).ShouldBe(9);
        var rejected = responses.Where(r => r.StatusCode != HttpStatusCode.OK).ToList();
        rejected.Count.ShouldBe(11);
        foreach (var response in rejected)
        {
            (await ShouldBeProblemAsync(response, HttpStatusCode.Conflict)).GetProperty("code").GetString()
                .ShouldBe(CartErrors.QuantityLimitCode);
        }

        (await GetCartAsync(client)).Items.ShouldHaveSingleItem().Quantity.ShouldBe(CartRules.MaxQuantityPerLine);
        DisposeAll(responses);
    }

    [Fact]
    public async Task Cart_holds_at_most_50_distinct_products_even_under_concurrency()
    {
        var products = await SeedProductsAsync(CartRules.MaxLines + 1);
        var (client, _) = CustomerClient();

        var responses = await Task.WhenAll(products.Select(p => AddAsync(client, p.Id)));

        responses.Count(r => r.StatusCode == HttpStatusCode.OK).ShouldBe(CartRules.MaxLines);
        var rejected = responses.Single(r => r.StatusCode != HttpStatusCode.OK);
        (await ShouldBeProblemAsync(rejected, HttpStatusCode.Conflict)).GetProperty("code").GetString()
            .ShouldBe(CartErrors.LineLimitCode);
        (await GetCartAsync(client)).Items.Count.ShouldBe(CartRules.MaxLines);
        DisposeAll(responses);
    }

    [Theory]
    [InlineData("hidden")]
    [InlineData("deleted")]
    [InlineData("unknown")]
    public async Task Adding_hidden_deleted_or_unknown_product_returns_404_and_writes_nothing(string kind)
    {
        var id = kind switch
        {
            "hidden" => (await SeedProductAsync(visible: false)).Id,
            "deleted" => (await SeedProductAsync(configure: p => p.Delete())).Id,
            _ => Guid.NewGuid(),
        };
        var (client, userId) = CustomerClient();

        using var response = await AddAsync(client, id);

        await ShouldBeProblemAsync(response, HttpStatusCode.NotFound);
        await using var redis = await RedisAsync();
        (await redis.GetDatabase().KeyExistsAsync($"minishop:cart:{userId}")).ShouldBeFalse();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(100)]
    public async Task Add_or_update_with_quantity_outside_1_to_99_returns_400_on_quantity(int quantity)
    {
        var product = await SeedProductAsync();
        var (client, _) = CustomerClient();

        using var add = await AddAsync(client, product.Id, quantity);
        (await ShouldBeProblemAsync(add, HttpStatusCode.BadRequest)).GetProperty("errors").EnumerateObject()
            .Select(e => e.Name).ShouldBe(["quantity"]);

        (await AddAsync(client, product.Id)).StatusCode.ShouldBe(HttpStatusCode.OK);
        using var update = await client.PutAsJsonAsync($"{_items}/{product.Id}", new { quantity }, _ct);
        (await ShouldBeProblemAsync(update, HttpStatusCode.BadRequest)).GetProperty("errors").EnumerateObject()
            .Select(e => e.Name).ShouldBe(["quantity"]);
        (await GetCartAsync(client)).Items.ShouldHaveSingleItem().Quantity.ShouldBe(1);
    }

    [Fact]
    public async Task Add_with_empty_product_id_returns_400_on_product_id()
    {
        var (client, _) = CustomerClient();

        using var response = await AddAsync(client, Guid.Empty);

        (await ShouldBeProblemAsync(response, HttpStatusCode.BadRequest)).GetProperty("errors").EnumerateObject()
            .Select(e => e.Name).ShouldBe(["productId"]);
    }

    // ── Sửa / xoá ───────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Update_sets_exact_quantity_and_renews_ttl()
    {
        var product = await SeedProductAsync(price: 20_000);
        var (client, userId) = CustomerClient();
        (await AddAsync(client, product.Id, 3)).StatusCode.ShouldBe(HttpStatusCode.OK);
        await using var redis = await RedisAsync();
        var db = redis.GetDatabase();
        var key = $"minishop:cart:{userId}";
        await db.KeyExpireAsync(key, TimeSpan.FromMinutes(1)); // giả lập giỏ sắp hết hạn

        using var response = await client.PutAsJsonAsync($"{_items}/{product.Id}", new { quantity = 5 }, _ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var cart = (await response.Content.ReadFromJsonAsync<CartJson>(_ct))!;
        cart.Items.ShouldHaveSingleItem().Quantity.ShouldBe(5);
        cart.Subtotal.ShouldBe(100_000m);
        (await db.KeyTimeToLiveAsync(key))!.Value.ShouldBeGreaterThan(TimeSpan.FromDays(6));
    }

    [Fact]
    public async Task Add_renews_ttl_but_reading_the_cart_does_not()
    {
        var product = await SeedProductAsync();
        var (client, userId) = CustomerClient();
        (await AddAsync(client, product.Id)).StatusCode.ShouldBe(HttpStatusCode.OK);
        await using var redis = await RedisAsync();
        var db = redis.GetDatabase();
        var key = $"minishop:cart:{userId}";
        await db.KeyExpireAsync(key, TimeSpan.FromMinutes(1));

        await GetCartAsync(client);
        (await db.KeyTimeToLiveAsync(key))!.Value.ShouldBeLessThanOrEqualTo(TimeSpan.FromMinutes(1));

        (await AddAsync(client, product.Id)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await db.KeyTimeToLiveAsync(key))!.Value.ShouldBeGreaterThan(TimeSpan.FromDays(6));
    }

    [Fact]
    public async Task Update_of_a_line_not_in_cart_returns_404_and_does_not_create_it()
    {
        var product = await SeedProductAsync();
        var (client, _) = CustomerClient();

        using var response = await client.PutAsJsonAsync($"{_items}/{product.Id}", new { quantity = 2 }, _ct);

        await ShouldBeProblemAsync(response, HttpStatusCode.NotFound);
        (await GetCartAsync(client)).Items.ShouldBeEmpty();
    }

    [Fact]
    public async Task Remove_drops_the_line_is_idempotent_and_last_removal_deletes_the_key()
    {
        var keep = await SeedProductAsync();
        var drop = await SeedProductAsync();
        var (client, userId) = CustomerClient();
        (await AddAsync(client, keep.Id)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await AddAsync(client, drop.Id)).StatusCode.ShouldBe(HttpStatusCode.OK);

        using (var response = await client.DeleteAsync($"{_items}/{drop.Id}", _ct))
        {
            response.StatusCode.ShouldBe(HttpStatusCode.OK);
            (await response.Content.ReadFromJsonAsync<CartJson>(_ct))!.Items.Select(i => i.ProductId).ShouldBe([keep.Id]);
        }

        using (var again = await client.DeleteAsync($"{_items}/{drop.Id}", _ct))
        {
            again.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        using (var last = await client.DeleteAsync($"{_items}/{keep.Id}", _ct))
        {
            (await last.Content.ReadFromJsonAsync<CartJson>(_ct))!.Items.ShouldBeEmpty();
        }

        await using var redis = await RedisAsync();
        (await redis.GetDatabase().KeyExistsAsync($"minishop:cart:{userId}")).ShouldBeFalse();
    }

    [Fact]
    public async Task Clear_returns_204_and_deletes_the_cart()
    {
        var product = await SeedProductAsync();
        var (client, userId) = CustomerClient();
        (await AddAsync(client, product.Id, 4)).StatusCode.ShouldBe(HttpStatusCode.OK);

        using var response = await client.DeleteAsync(_cart, _ct);

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        var cart = await GetCartAsync(client);
        cart.Items.ShouldBeEmpty();
        cart.TotalQuantity.ShouldBe(0);
        cart.Subtotal.ShouldBe(0m);
        await using var redis = await RedisAsync();
        (await redis.GetDatabase().KeyExistsAsync($"minishop:cart:{userId}")).ShouldBeFalse();
    }

    // ── Quy tắc 3 + dữ liệu hiện hành ───────────────────────────────────────────────────────────

    [Fact]
    public async Task Product_hidden_by_admin_after_adding_is_flagged_unavailable_and_excluded_from_subtotal()
    {
        var hidden = await SeedProductAsync(price: 100_000);
        var kept = await SeedProductAsync(price: 30_000);
        var (client, _) = CustomerClient();
        (await AddAsync(client, hidden.Id, 2)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await AddAsync(client, kept.Id)).StatusCode.ShouldBe(HttpStatusCode.OK);

        using var admin = ClientWithRole("Admin");
        using (var hide = await admin.PostAsJsonAsync($"/api/v1/admin/products/{hidden.Id}/visibility", new { isVisible = false }, _ct))
        {
            hide.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        }

        var cart = await GetCartAsync(client);
        var line = cart.Items.Single(i => i.ProductId == hidden.Id);
        line.Unavailable.ShouldBeTrue();
        line.Name.ShouldBe(hidden.Name);
        line.Quantity.ShouldBe(2);
        cart.Items.Single(i => i.ProductId == kept.Id).Unavailable.ShouldBeFalse();
        cart.HasUnavailableItems.ShouldBeTrue();
        cart.Subtotal.ShouldBe(30_000m);
        cart.TotalQuantity.ShouldBe(3);

        // Không thêm được nữa (404), nhưng dòng cũ vẫn bỏ được.
        using (var addAgain = await AddAsync(client, hidden.Id))
        {
            await ShouldBeProblemAsync(addAgain, HttpStatusCode.NotFound);
        }

        // Hiện lại → còn bán ngay (giỏ không đọc qua cache catalog).
        using (var show = await admin.PostAsJsonAsync($"/api/v1/admin/products/{hidden.Id}/visibility", new { isVisible = true }, _ct))
        {
            show.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        }

        (await GetCartAsync(client)).HasUnavailableItems.ShouldBeFalse();
    }

    [Fact]
    public async Task Product_soft_deleted_after_adding_stays_in_cart_as_unavailable()
    {
        var product = await SeedProductAsync(price: 50_000);
        var (client, _) = CustomerClient();
        (await AddAsync(client, product.Id)).StatusCode.ShouldBe(HttpStatusCode.OK);

        using var admin = ClientWithRole("Admin");
        using (var delete = await admin.DeleteAsync($"/api/v1/admin/products/{product.Id}", _ct))
        {
            delete.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        }

        var cart = await GetCartAsync(client);
        var line = cart.Items.ShouldHaveSingleItem();
        line.Unavailable.ShouldBeTrue();
        line.Name.ShouldBe(product.Name);
        cart.Subtotal.ShouldBe(0m);
    }

    [Fact]
    public async Task Cart_shows_the_current_price_not_the_price_when_added()
    {
        var product = await SeedProductAsync(price: 100_000);
        var (client, _) = CustomerClient();
        (await AddAsync(client, product.Id, 2)).StatusCode.ShouldBe(HttpStatusCode.OK);

        await UpdateProductAsync(product.Id, p => p.ChangePrice(Money.Vnd(80_000)));

        var cart = await GetCartAsync(client);
        cart.Items.ShouldHaveSingleItem().UnitPrice.ShouldBe(80_000m);
        cart.Subtotal.ShouldBe(160_000m);
    }

    [Fact]
    public async Task Each_customer_sees_only_their_own_cart()
    {
        var product = await SeedProductAsync();
        var (alice, _) = CustomerClient();
        var (bob, _) = CustomerClient();

        (await AddAsync(alice, product.Id, 3)).StatusCode.ShouldBe(HttpStatusCode.OK);

        (await GetCartAsync(bob)).Items.ShouldBeEmpty();
        (await GetCartAsync(alice)).Items.ShouldHaveSingleItem().Quantity.ShouldBe(3);
    }

    // ── TTL hết hạn, Redis lỗi ──────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Cart_expires_after_ttl_without_writes()
    {
        var product = await SeedProductAsync();
        var instance = fixture.CreateInstance(settings: new Dictionary<string, string> { ["Cart:Ttl"] = "00:00:01" });
        var (client, userId) = CustomerClient(instance);
        (await AddAsync(client, product.Id)).StatusCode.ShouldBe(HttpStatusCode.OK);
        await using var redis = await RedisAsync();
        (await redis.GetDatabase().KeyTimeToLiveAsync($"minishop:cart:{userId}"))!.Value
            .ShouldBeLessThanOrEqualTo(TimeSpan.FromSeconds(1));

        await Task.Delay(TimeSpan.FromSeconds(2.5), _ct);

        (await GetCartAsync(client)).Items.ShouldBeEmpty();
        (await redis.GetDatabase().KeyExistsAsync($"minishop:cart:{userId}")).ShouldBeFalse();
    }

    [Fact]
    public async Task Unreachable_redis_returns_503_cart_unavailable_quickly()
    {
        var instance = fixture.CreateInstance(redis: "127.0.0.1:1");
        var (client, _) = CustomerClient(instance);
        var stopwatch = Stopwatch.StartNew();

        using var response = await client.GetAsync(_cart, _ct);

        var problem = await ShouldBeProblemAsync(response, HttpStatusCode.ServiceUnavailable);
        problem.GetProperty("code").GetString().ShouldBe(CartErrors.UnavailableCode);
        problem.GetRawText().ShouldNotContain("127.0.0.1"); // không lộ địa chỉ Redis
        stopwatch.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(10));
    }

    // ── Quyền ───────────────────────────────────────────────────────────────────────────────────

    public static TheoryData<string, string> CartOperations => new()
    {
        { "GET", _cart },
        { "DELETE", _cart },
        { "POST", _items },
        { "PUT", $"{_items}/{Guid.NewGuid()}" },
        { "DELETE", $"{_items}/{Guid.NewGuid()}" },
    };

    [Theory]
    [MemberData(nameof(CartOperations))]
    public async Task Cart_endpoints_return_401_without_token(string method, string url)
    {
        using var client = fixture.Api.CreateClient();

        using var response = await client.SendAsync(Request(method, url), _ct);

        await ShouldBeProblemAsync(response, HttpStatusCode.Unauthorized);
    }

    [Theory]
    [MemberData(nameof(CartOperations))]
    public async Task Cart_endpoints_return_403_for_admin(string method, string url)
    {
        using var client = ClientWithRole("Admin");

        using var response = await client.SendAsync(Request(method, url), _ct);

        await ShouldBeProblemAsync(response, HttpStatusCode.Forbidden);
    }

    // ── Helpers ─────────────────────────────────────────────────────────────────────────────────

    private static HttpRequestMessage Request(string method, string url) => new(new HttpMethod(method), url)
    {
        Content = method is "POST" or "PUT" ? JsonContent.Create(new { productId = Guid.NewGuid(), quantity = 1 }) : null,
    };

    private static void DisposeAll(IEnumerable<HttpResponseMessage> responses)
    {
        foreach (var response in responses)
        {
            response.Dispose();
        }
    }

    private Task<HttpResponseMessage> AddAsync(HttpClient client, Guid productId, int quantity = 1) =>
        client.PostAsJsonAsync(_items, new { productId, quantity }, _ct);

    private async Task<CartJson> GetCartAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<CartJson>(_cart, _ct))!;

    private (HttpClient Client, Guid UserId) CustomerClient(WebApplicationFactory<Program>? host = null)
    {
        var userId = Guid.CreateVersion7();
        return (ClientWithRole("Customer", host, userId), userId);
    }

    private HttpClient ClientWithRole(string role, WebApplicationFactory<Program>? host = null, Guid? userId = null)
    {
        host ??= fixture.Api;
        var tokens = host.Services.GetRequiredService<ITokenService>();
        var token = tokens.CreateAccessToken(
            new AuthenticatedUser(userId ?? Guid.CreateVersion7(), $"{role}@test.local", role, [role]));
        var client = host.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token.Token);
        return client;
    }

    private async Task<ConnectionMultiplexer> RedisAsync() =>
        await ConnectionMultiplexer.ConnectAsync(fixture.RedisConnectionString);

    private async Task<Product> SeedProductAsync(decimal price = 100_000, bool visible = true, Action<Product>? configure = null) =>
        (await SeedProductsAsync(1, price, visible, configure))[0];

    private async Task<List<Product>> SeedProductsAsync(
        int count,
        decimal price = 100_000,
        bool visible = true,
        Action<Product>? configure = null)
    {
        await using var scope = fixture.Api.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var category = Category.Create($"Giỏ {Guid.NewGuid():N}");
        db.Categories.Add(category);
        var products = Enumerable.Range(0, count)
            .Select(i => Product.Create($"Sản phẩm giỏ {i} {Guid.NewGuid():N}", null, Money.Vnd(price), category.Id, visible))
            .ToList();
        foreach (var product in products)
        {
            configure?.Invoke(product);
        }

        db.Products.AddRange(products);
        await db.SaveChangesAsync(_ct);
        return products;
    }

    private async Task UpdateProductAsync(Guid id, Action<Product> change)
    {
        await using var scope = fixture.Api.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        change(await db.Products.SingleAsync(p => p.Id == id, _ct));
        await db.SaveChangesAsync(_ct);
    }

    private async Task<JsonElement> ShouldBeProblemAsync(HttpResponseMessage response, HttpStatusCode status)
    {
        response.StatusCode.ShouldBe(status);
        response.Content.Headers.ContentType!.MediaType.ShouldBe("application/problem+json");
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(_ct);
        problem.GetProperty("status").GetInt32().ShouldBe((int)status);
        return problem;
    }

    private sealed record CartJson(List<CartItemJson> Items, int TotalQuantity, decimal Subtotal, bool HasUnavailableItems);

    private sealed record CartItemJson(
        Guid ProductId,
        string Name,
        decimal UnitPrice,
        string? ImageUrl,
        int Quantity,
        decimal LineTotal,
        bool Unavailable);
}
