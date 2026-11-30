using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MiniShop.Api.Caching;
using MiniShop.Api.Middleware;
using MiniShop.Application.Abstractions;
using MiniShop.Infrastructure.Persistence;

namespace MiniShop.Api.IntegrationTests.Catalog;

/// <summary>
/// N10 — Output caching cho GET public của catalog, qua HTTP thật + PostgreSQL + Redis thật.
/// </summary>
/// <remarks>
/// "Hit output cache" được chứng minh độc lập với HybridCache: (1) danh sách có <c>search</c> KHÔNG được HybridCache lưu
/// (T3.2 chỉ cache tổ hợp hữu hạn) → sửa thẳng DB mà vẫn thấy bản cũ thì chỉ có thể là output cache; (2) response từ
/// output cache có header <c>Age</c> (middleware thêm), response chạy endpoint thì không.
/// </remarks>
public sealed class CatalogOutputCacheTests(CatalogCacheFixture fixture) : IClassFixture<CatalogCacheFixture>
{
    private const string _allowedOrigin = "http://localhost:5173"; // Cors:AllowedOrigins của appsettings.Development.json

    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    [Fact]
    public async Task Anonymous_list_is_replayed_from_output_cache_without_running_the_endpoint()
    {
        var (product, token) = await SeedProductAsync();
        using var client = fixture.Api.CreateClient();
        var url = $"/api/v1/products?search={token}";

        using (var first = await client.GetAsync(url, _ct))
        {
            first.Headers.Age.ShouldBeNull(); // miss: endpoint chạy
            (await ReadPageAsync(first)).Single().Name.ShouldBe(product.Name);
        }

        await RenameInDatabaseAsync(product.Id, $"Đổi thẳng DB {token}");

        using var second = await client.GetAsync(url, _ct);
        second.StatusCode.ShouldBe(HttpStatusCode.OK);
        second.Headers.Age.ShouldNotBeNull(); // hit: bản đã lưu
        (await ReadPageAsync(second)).Single().Name.ShouldBe(product.Name);
    }

    [Fact]
    public async Task Cache_key_varies_by_declared_query_keys_and_ignores_unknown_ones()
    {
        var (product, token) = await SeedProductAsync();
        using var client = fixture.Api.CreateClient();
        await GetPageAsync(client, $"/api/v1/products?search={token}"); // làm nóng
        var renamed = $"Tên mới {token}";
        await RenameInDatabaseAsync(product.Id, renamed);

        // Query lạ không tạo entry mới; tên query không phân biệt hoa thường như model binding.
        (await GetPageAsync(client, $"/api/v1/products?search={token}&utm_source=x")).Single().Name.ShouldBe(product.Name);
        (await GetPageAsync(client, $"/api/v1/products?SEARCH={token}")).Single().Name.ShouldBe(product.Name);

        // Mỗi tham số khai báo là một phần của khoá → entry khác → đọc DB (search không qua HybridCache).
        string[] variants =
        [
            $"/api/v1/products?search={token}&sort=name_asc",
            $"/api/v1/products?search={token}&page=1",
            $"/api/v1/products?search={token}&pageSize=12",
            $"/api/v1/products?search={token}&categoryId={product.CategoryId}",
        ];
        foreach (var url in variants)
        {
            (await GetPageAsync(client, url)).Single().Name.ShouldBe(renamed, url);
        }
    }

    [Fact]
    public async Task Requests_with_authorization_or_cookie_neither_read_nor_write_the_output_cache()
    {
        var (product, token) = await SeedProductAsync();
        var url = $"/api/v1/products?search={token}";
        using var anonymous = fixture.Api.CreateClient();
        using var customer = ClientWithRole("Customer");
        using var bogusBearer = fixture.Api.CreateClient();
        bogusBearer.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "khong-phai-jwt");

        // Request có danh tính chạy trước: KHÔNG được lưu response của nó.
        (await GetPageAsync(customer, url)).Single().Name.ShouldBe(product.Name);
        await RenameInDatabaseAsync(product.Id, $"B {token}");
        using (var anonymousMiss = await anonymous.GetAsync(url, _ct))
        {
            anonymousMiss.Headers.Age.ShouldBeNull();
            (await ReadPageAsync(anonymousMiss)).Single().Name.ShouldBe($"B {token}");
        }

        // Khách ẩn danh đã lưu "B"; request có danh tính KHÔNG được nhận bản đó.
        await RenameInDatabaseAsync(product.Id, $"C {token}");
        (await GetPageAsync(anonymous, url)).Single().Name.ShouldBe($"B {token}");
        foreach (var client in new[] { customer, bogusBearer })
        {
            using var response = await client.GetAsync(url, _ct);
            response.Headers.Age.ShouldBeNull();
            (await ReadPageAsync(response)).Single().Name.ShouldBe($"C {token}");
        }

        using var withCookie = new HttpRequestMessage(HttpMethod.Get, url);
        withCookie.Headers.Add("Cookie", "theme=dark");
        using var cookieResponse = await anonymous.SendAsync(withCookie, _ct);
        cookieResponse.Headers.Age.ShouldBeNull();
        (await ReadPageAsync(cookieResponse)).Single().Name.ShouldBe($"C {token}");
    }

    [Fact]
    public async Task Admin_update_evicts_cached_list_detail_and_categories_immediately()
    {
        using var admin = ClientWithRole("Admin");
        using var anonymous = fixture.Api.CreateClient();
        var category = await CreateCategoryAsync(admin);
        var product = await CreateProductAsync(admin, category);
        var list = $"/api/v1/products?categoryId={category}";
        var detail = $"/api/v1/products/{product.Id}";
        await WarmAsync(anonymous, list, detail, "/api/v1/categories");

        var newName = $"Đổi bởi admin {UniqueToken()}";
        using (var update = await admin.PutAsJsonAsync($"/api/v1/admin/products/{product.Id}", new
        {
            name = newName,
            description = (string?)null,
            price = 99_000,
            categoryId = category,
            version = product.Version,
        }, _ct))
        {
            update.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        (await GetPageAsync(anonymous, list)).Single().Name.ShouldBe(newName);
        (await anonymous.GetFromJsonAsync<JsonElement>(detail, _ct)).GetProperty("name").GetString().ShouldBe(newName);

        var categoryName = $"Danh mục đổi {UniqueToken()}";
        using (var rename = await admin.PutAsJsonAsync($"/api/v1/admin/categories/{category}", new { name = categoryName }, _ct))
        {
            rename.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        }

        (await anonymous.GetFromJsonAsync<List<JsonElement>>("/api/v1/categories", _ct))!
            .ShouldContain(c => c.GetProperty("name").GetString() == categoryName);
        (await anonymous.GetFromJsonAsync<JsonElement>(detail, _ct)).GetProperty("categoryName").GetString()
            .ShouldBe(categoryName);
    }

    [Fact]
    public async Task Hidden_product_disappears_from_cached_list_and_detail_at_once_and_shows_again_when_unhidden()
    {
        using var admin = ClientWithRole("Admin");
        using var anonymous = fixture.Api.CreateClient();
        var category = await CreateCategoryAsync(admin);
        var keep = await CreateProductAsync(admin, category);
        var target = await CreateProductAsync(admin, category);
        var list = $"/api/v1/products?categoryId={category}";
        var detail = $"/api/v1/products/{target.Id}";
        await WarmAsync(anonymous, list, detail);
        using (var hit = await anonymous.GetAsync(detail, _ct))
        {
            hit.Headers.Age.ShouldNotBeNull(); // chắc chắn đang nằm trong output cache
        }

        await SetVisibilityAsync(admin, target.Id, visible: false);

        (await GetPageAsync(anonymous, list)).Select(p => p.Id).ShouldBe([keep.Id]);
        using (var hidden = await anonymous.GetAsync(detail, _ct))
        {
            hidden.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        }

        await SetVisibilityAsync(admin, target.Id, visible: true);

        // 404 trước đó không được lưu → chi tiết đúng ngay.
        using var shown = await anonymous.GetAsync(detail, _ct);
        shown.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await GetPageAsync(anonymous, list)).Select(p => p.Id).ShouldBe([target.Id, keep.Id], ignoreOrder: true);
    }

    [Fact]
    public async Task Error_responses_are_not_cached()
    {
        using var client = fixture.Api.CreateClient();

        foreach (var url in new[] { "/api/v1/products?pageSize=0", $"/api/v1/products/{Guid.NewGuid()}" })
        {
            using var first = await client.GetAsync(url, _ct);
            using var second = await client.GetAsync(url, _ct);
            first.IsSuccessStatusCode.ShouldBeFalse(url);
            second.StatusCode.ShouldBe(first.StatusCode, url);
            second.Headers.Age.ShouldBeNull(url);
        }
    }

    [Fact]
    public async Task Replayed_response_carries_correlation_id_and_cors_headers_of_the_current_request()
    {
        var (_, token) = await SeedProductAsync();
        using var client = fixture.Api.CreateClient();
        var url = $"/api/v1/products?search={token}";
        using (var warm = new HttpRequestMessage(HttpMethod.Get, url))
        {
            warm.Headers.Add("Origin", _allowedOrigin);
            warm.Headers.Add(CorrelationIdMiddleware.HeaderName, "warm-request-1");
            using var response = await client.SendAsync(warm, _ct);
            response.Headers.GetValues("Access-Control-Allow-Origin").ShouldBe([_allowedOrigin]);
        }

        using var foreign = new HttpRequestMessage(HttpMethod.Get, url);
        foreign.Headers.Add("Origin", "https://evil.example");
        foreign.Headers.Add(CorrelationIdMiddleware.HeaderName, "replay-request-2");
        using var replay = await client.SendAsync(foreign, _ct);

        replay.Headers.Age.ShouldNotBeNull();
        replay.Headers.GetValues(CorrelationIdMiddleware.HeaderName).ShouldBe(["replay-request-2"]);
        replay.Headers.Contains("Access-Control-Allow-Origin").ShouldBeFalse(); // không phát lại CORS của request trước
    }

    [Fact]
    public async Task Entry_expires_after_the_configured_ttl()
    {
        var (product, token) = await SeedProductAsync();
        var instance = fixture.CreateInstance(settings: new Dictionary<string, string>
        {
            ["Caching:Output:Expiration"] = "00:00:01",
        });
        using var client = instance.CreateClient();
        var url = $"/api/v1/products?search={token}";
        await GetPageAsync(client, url);
        await RenameInDatabaseAsync(product.Id, $"Hết hạn {token}");
        (await GetPageAsync(client, url)).Single().Name.ShouldBe(product.Name);

        await Task.Delay(TimeSpan.FromSeconds(1.5), _ct);

        (await GetPageAsync(client, url)).Single().Name.ShouldBe($"Hết hạn {token}");
    }

    [Fact]
    public async Task Disabled_output_cache_leaves_every_request_to_the_endpoint()
    {
        var (product, token) = await SeedProductAsync();
        var instance = fixture.CreateInstance(settings: CatalogCacheFixture.OutputCacheDisabled);
        using var client = instance.CreateClient();
        var url = $"/api/v1/products?search={token}";
        await GetPageAsync(client, url);
        await RenameInDatabaseAsync(product.Id, $"Không cache {token}");

        using var response = await client.GetAsync(url, _ct);
        response.Headers.Age.ShouldBeNull();
        (await ReadPageAsync(response)).Single().Name.ShouldBe($"Không cache {token}");
    }

    [Fact]
    public void Host_wraps_the_infrastructure_invalidator_with_output_cache_eviction() =>
        fixture.Api.Services.GetRequiredService<ICatalogCacheInvalidator>().ShouldBeOfType<OutputCacheCatalogInvalidator>();

    // ── Helpers ─────────────────────────────────────────────────────────────────────────────────

    private static string UniqueToken() => Guid.NewGuid().ToString("N")[..12];

    /// <summary>Sản phẩm có tên chứa token riêng (tìm bằng <c>search=token</c> ra đúng 1 dòng).</summary>
    private async Task<(ProductJson Product, string Token)> SeedProductAsync()
    {
        using var admin = ClientWithRole("Admin");
        var category = await CreateCategoryAsync(admin);
        var token = UniqueToken();
        var created = await CreateProductAsync(admin, category, $"Output {token}");
        return (new ProductJson(created.Id, created.Name, category), token);
    }

    private HttpClient ClientWithRole(string role)
    {
        var tokens = fixture.Api.Services.GetRequiredService<ITokenService>();
        var token = tokens.CreateAccessToken(new AuthenticatedUser(Guid.CreateVersion7(), $"{role}@test.local", role, [role]));
        var client = fixture.Api.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token.Token);
        return client;
    }

    private async Task<Guid> CreateCategoryAsync(HttpClient admin)
    {
        using var response = await admin.PostAsJsonAsync("/api/v1/admin/categories", new { name = $"Danh mục {UniqueToken()}" }, _ct);
        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        return (await response.Content.ReadFromJsonAsync<JsonElement>(_ct)).GetProperty("id").GetGuid();
    }

    private async Task<AdminProductJson> CreateProductAsync(HttpClient admin, Guid categoryId, string? name = null)
    {
        using var response = await admin.PostAsJsonAsync(
            "/api/v1/admin/products", new { name = name ?? $"Sản phẩm {UniqueToken()}", price = 150_000, categoryId }, _ct);
        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        return (await response.Content.ReadFromJsonAsync<AdminProductJson>(_ct))!;
    }

    private async Task SetVisibilityAsync(HttpClient admin, Guid productId, bool visible)
    {
        using var response = await admin.PostAsJsonAsync(
            $"/api/v1/admin/products/{productId}/visibility", new { isVisible = visible }, _ct);
        response.IsSuccessStatusCode.ShouldBeTrue();
    }

    /// <summary>Sửa thẳng trong DB, bỏ qua mọi đường xoá cache.</summary>
    private async Task RenameInDatabaseAsync(Guid productId, string name)
    {
        await using var scope = fixture.Api.Services.CreateAsyncScope();
        var updated = await scope.ServiceProvider.GetRequiredService<AppDbContext>().Products
            .Where(p => p.Id == productId)
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.Name, name), _ct);
        updated.ShouldBe(1);
    }

    private async Task WarmAsync(HttpClient client, params string[] urls)
    {
        foreach (var url in urls)
        {
            using var response = await client.GetAsync(url, _ct);
            response.StatusCode.ShouldBe(HttpStatusCode.OK, url);
        }
    }

    private async Task<List<ProductJson>> GetPageAsync(HttpClient client, string url)
    {
        using var response = await client.GetAsync(url, _ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, url);
        return await ReadPageAsync(response);
    }

    private async Task<List<ProductJson>> ReadPageAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<PageJson>(_ct))!.Items;

    private sealed record PageJson(List<ProductJson> Items);

    private sealed record ProductJson(Guid Id, string Name, Guid CategoryId);

    private sealed record AdminProductJson(Guid Id, string Name, uint Version);
}
