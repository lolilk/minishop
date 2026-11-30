using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MiniShop.Application.Abstractions;
using MiniShop.Domain.Catalog;
using MiniShop.Domain.ValueObjects;
using MiniShop.Infrastructure.Caching;
using MiniShop.Infrastructure.Persistence;
using StackExchange.Redis;

namespace MiniShop.Api.IntegrationTests.Catalog;

/// <summary>
/// T3.2 — HybridCache cho catalog public, qua HTTP thật + PostgreSQL + Redis thật. "Không chạm DB" được chứng minh bằng
/// cách sửa dữ liệu thẳng trong DB (ExecuteUpdate, không qua invalidator): API vẫn trả bản cũ tới khi xoá tag.
/// </summary>
public sealed class CatalogCacheTests(CatalogCacheFixture fixture) : IClassFixture<CatalogCacheFixture>
{
    private const int _cachedPageLimit = CachedCatalogQueries.MaxCachedPage;

    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    [Fact]
    public async Task List_is_served_from_cache_until_product_is_invalidated()
    {
        var category = await SeedCategoryAsync();
        var product = await SeedProductAsync(category, "Tên cũ");
        using var client = fixture.Api.CreateClient();
        var url = $"/api/v1/products?categoryId={category.Id}";

        (await GetPageAsync(client, url)).Items.Single().Name.ShouldBe("Tên cũ");
        await RenameInDatabaseAsync(product.Id, "Tên mới");

        (await GetPageAsync(client, url)).Items.Single().Name.ShouldBe("Tên cũ"); // lần 2: từ cache, không đọc DB

        await InvalidateProductAsync(product.Id);

        (await GetPageAsync(client, url)).Items.Single().Name.ShouldBe("Tên mới");
    }

    [Fact]
    public async Task Detail_is_served_from_cache_until_product_is_invalidated()
    {
        var category = await SeedCategoryAsync();
        var product = await SeedProductAsync(category, "Chi tiết cũ");
        using var client = fixture.Api.CreateClient();

        (await GetDetailAsync(client, product.Id)).Name.ShouldBe("Chi tiết cũ");
        await RenameInDatabaseAsync(product.Id, "Chi tiết mới");
        (await GetDetailAsync(client, product.Id)).Name.ShouldBe("Chi tiết cũ");

        await InvalidateProductAsync(product.Id);

        (await GetDetailAsync(client, product.Id)).Name.ShouldBe("Chi tiết mới");
    }

    [Fact]
    public async Task Hiding_product_then_invalidating_removes_it_from_list_and_detail_immediately()
    {
        var category = await SeedCategoryAsync();
        var keep = await SeedProductAsync(category, "Còn bán");
        var target = await SeedProductAsync(category, "Sắp ẩn");
        using var client = fixture.Api.CreateClient();
        var url = $"/api/v1/products?categoryId={category.Id}";
        (await GetPageAsync(client, url)).Items.Select(p => p.Id).ShouldBe([target.Id, keep.Id], ignoreOrder: true);
        (await GetDetailAsync(client, target.Id)).Id.ShouldBe(target.Id);

        // Mô phỏng command admin SetVisibility (T3.4): sửa aggregate, SaveChanges, RỒI xoá cache.
        await UpdateProductAsync(target.Id, p => p.Hide());
        (await GetPageAsync(client, url)).Items.Count.ShouldBe(2); // chưa xoá tag → vẫn là bản cache
        await InvalidateProductAsync(target.Id);

        var page = await GetPageAsync(client, url);
        page.Items.Select(p => p.Id).ShouldBe([keep.Id]);
        page.TotalCount.ShouldBe(1);
        using var detail = await client.GetAsync($"/api/v1/products/{target.Id}", _ct);
        detail.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Not_found_detail_is_not_cached_so_shown_product_is_visible_at_once()
    {
        var category = await SeedCategoryAsync();
        var product = await SeedProductAsync(category, "Đang ẩn", visible: false);
        using var client = fixture.Api.CreateClient();
        using (var hidden = await client.GetAsync($"/api/v1/products/{product.Id}", _ct))
        {
            hidden.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        }

        // Hiện lại mà KHÔNG xoá cache: 404 trước đó không được cache nên chi tiết đúng ngay.
        await UpdateProductAsync(product.Id, p => p.Show());

        (await GetDetailAsync(client, product.Id)).Id.ShouldBe(product.Id);
    }

    [Fact]
    public async Task Category_list_is_cached_until_categories_are_invalidated()
    {
        using var client = fixture.Api.CreateClient();
        await GetCategoriesAsync(client); // làm nóng cache
        var category = Category.Create($"Danh mục {UniqueToken()}");
        await using (var scope = fixture.Api.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.Categories.Add(category);
            await db.SaveChangesAsync(_ct);
        }

        (await GetCategoriesAsync(client)).ShouldNotContain(c => c.Id == category.Id);

        await fixture.Api.Services.GetRequiredService<ICatalogCacheInvalidator>().InvalidateCategoriesAsync(_ct);

        (await GetCategoriesAsync(client)).ShouldContain(c => c.Id == category.Id);
    }

    [Fact]
    public async Task Renaming_category_and_invalidating_categories_refreshes_product_category_name()
    {
        var category = await SeedCategoryAsync();
        var product = await SeedProductAsync(category, "Áo");
        using var client = fixture.Api.CreateClient();
        (await GetDetailAsync(client, product.Id)).CategoryName.ShouldBe(category.Name);
        var newName = $"Đổi tên {UniqueToken()}";
        await using (var scope = fixture.Api.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<AppDbContext>().Categories
                .Where(c => c.Id == category.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(c => c.Name, newName), _ct);
        }

        await fixture.Api.Services.GetRequiredService<ICatalogCacheInvalidator>().InvalidateCategoriesAsync(_ct);

        (await GetDetailAsync(client, product.Id)).CategoryName.ShouldBe(newName);
        (await GetPageAsync(client, $"/api/v1/products?categoryId={category.Id}")).Items.Single().CategoryName.ShouldBe(newName);
    }

    [Fact]
    public async Task Entries_are_stored_in_redis_l2_and_shared_with_another_api_instance()
    {
        var category = await SeedCategoryAsync();
        var product = await SeedProductAsync(category, "Bản trong L2");
        var url = $"/api/v1/products?categoryId={category.Id}";
        using (var client = fixture.Api.CreateClient())
        {
            (await GetPageAsync(client, url)).Items.Single().Name.ShouldBe("Bản trong L2");
            await GetDetailAsync(client, product.Id);
        }

        await using (var redis = await ConnectionMultiplexer.ConnectAsync(fixture.RedisConnectionString))
        {
            var keys = new List<string>();
            await foreach (var key in redis.GetServers()[0].KeysAsync(pattern: "minishop:catalog:v1:*"))
            {
                keys.Add(key.ToString());
            }

            keys.ShouldContain($"minishop:catalog:v1:products:list:c={category.Id}:s=Newest:p=1:n=12:q=");
            keys.ShouldContain($"minishop:catalog:v1:products:detail:{product.Id}");
        }

        await RenameInDatabaseAsync(product.Id, "Bản trong DB");

        // Instance thứ hai: L1 rỗng, cùng Redis → đọc được bản L2 do instance thứ nhất ghi (không đọc DB).
        var second = fixture.CreateInstance();
        using var secondClient = second.CreateClient();
        (await GetPageAsync(secondClient, url)).Items.Single().Name.ShouldBe("Bản trong L2");

        // Xoá tag ở instance thứ nhất → instance mới (L1 rỗng) không nhận lại bản cũ từ Redis.
        await InvalidateProductAsync(product.Id);
        var third = fixture.CreateInstance();
        using var thirdClient = third.CreateClient();
        (await GetPageAsync(thirdClient, url)).Items.Single().Name.ShouldBe("Bản trong DB");
        (await GetDetailAsync(thirdClient, product.Id)).Name.ShouldBe("Bản trong DB");
    }

    [Fact]
    public async Task Unreachable_redis_does_not_break_public_requests()
    {
        var category = await SeedCategoryAsync();
        var product = await SeedProductAsync(category, "Không cần Redis");
        var instance = fixture.CreateInstance(redis: "127.0.0.1:1,connectTimeout=1000");
        using var client = instance.CreateClient();
        var url = $"/api/v1/products?categoryId={category.Id}";
        var stopwatch = Stopwatch.StartNew();

        (await GetPageAsync(client, url)).Items.Single().Id.ShouldBe(product.Id);
        (await GetPageAsync(client, url)).Items.Single().Id.ShouldBe(product.Id);
        (await GetDetailAsync(client, product.Id)).Id.ShouldBe(product.Id);
        (await GetCategoriesAsync(client)).ShouldContain(c => c.Id == category.Id);

        // Lệnh Redis lỗi ngay (FailFast), không chờ timeout ở mỗi request.
        stopwatch.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task Free_text_search_deep_pages_odd_page_sizes_and_unknown_categories_do_not_create_list_keys()
    {
        var category = await SeedCategoryAsync();
        var token = UniqueToken();
        var product = await SeedProductAsync(category, $"Tìm {token}");
        // Tắt output cache (N10): câu cuối đo "HybridCache không lưu tìm kiếm" nên request phải tới được endpoint.
        using var client = fixture.CreateInstance(settings: CatalogCacheFixture.OutputCacheDisabled).CreateClient();
        var before = await CountListKeysInRedisAsync();

        for (var i = 0; i < 20; i++)
        {
            await GetPageAsync(client, $"/api/v1/products?search=rac{i}{UniqueToken()}");      // từ khoá tự do
            await GetPageAsync(client, $"/api/v1/products?page={_cachedPageLimit + 1 + i}");     // trang sâu
            await GetPageAsync(client, $"/api/v1/products?categoryId={Guid.NewGuid()}");        // danh mục không tồn tại
        }

        await GetPageAsync(client, "/api/v1/products?pageSize=13");                              // cỡ trang lạ
        (await CountListKeysInRedisAsync()).ShouldBe(before);

        // Không cache → đọc thẳng DB: đổi tên trong DB (không xoá cache) thấy ngay ở kết quả tìm kiếm.
        var url = $"/api/v1/products?search={token}";
        (await GetPageAsync(client, url)).Items.Single().Id.ShouldBe(product.Id);
        await RenameInDatabaseAsync(product.Id, $"Tìm {token} mới");
        (await GetPageAsync(client, url)).Items.Single().Name.ShouldBe($"Tìm {token} mới");
    }

    [Fact]
    public async Task Default_list_and_first_pages_of_a_known_category_are_still_cached_in_redis()
    {
        var category = await SeedCategoryAsync();
        var product = await SeedProductAsync(category, "Mặc định cũ");
        using var client = fixture.Api.CreateClient();
        string[] urls =
        [
            "/api/v1/products",
            $"/api/v1/products?categoryId={category.Id}&sort=price_asc&page={_cachedPageLimit}",
        ];
        foreach (var url in urls)
        {
            await GetPageAsync(client, url);
        }

        var keys = await ListKeysInRedisAsync();
        keys.ShouldContain("minishop:catalog:v1:products:list:c=all:s=Newest:p=1:n=12:q=");
        keys.ShouldContain($"minishop:catalog:v1:products:list:c={category.Id}:s=PriceAsc:p={_cachedPageLimit}:n=12:q=");

        // Danh sách mặc định (mới nhất trước) chứa SP vừa tạo và vẫn trả bản cache sau khi sửa thẳng DB.
        await InvalidateProductAsync(product.Id);
        (await GetPageAsync(client, urls[0])).Items.First().Name.ShouldBe("Mặc định cũ");
        await RenameInDatabaseAsync(product.Id, "Mặc định mới");
        (await GetPageAsync(client, urls[0])).Items.First().Name.ShouldBe("Mặc định cũ");
    }

    [Fact]
    public async Task Detail_entry_expires_after_its_short_ttl_bounding_a_stale_write_race()
    {
        var category = await SeedCategoryAsync();
        var product = await SeedProductAsync(category, "Trước race");
        var instance = fixture.CreateInstance(settings: new Dictionary<string, string>
        {
            ["Caching:Catalog:DetailExpiration"] = "00:00:01",
            ["Caching:Output:Enabled"] = "false", // đo TTL của HybridCache, không phải của output cache (N10)
        });
        using var client = instance.CreateClient();
        (await GetDetailAsync(client, product.Id)).Name.ShouldBe("Trước race");

        // Mô phỏng bản cũ còn trong cache sau khi DB đã đổi mà không ai xoá tag (kết cục của race đọc DB → SetAsync).
        await UpdateProductAsync(product.Id, p => p.Hide());
        (await GetDetailAsync(client, product.Id)).Name.ShouldBe("Trước race");

        await Task.Delay(TimeSpan.FromSeconds(1.5), _ct);

        using var expired = await client.GetAsync($"/api/v1/products/{product.Id}", _ct);
        expired.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Invalidation_completes_even_when_the_request_token_is_already_cancelled()
    {
        var category = await SeedCategoryAsync();
        var product = await SeedProductAsync(category, "Trước khi ngắt");
        using var client = fixture.Api.CreateClient();
        var url = $"/api/v1/products?categoryId={category.Id}";
        (await GetPageAsync(client, url)).Items.Single().Name.ShouldBe("Trước khi ngắt");
        (await GetDetailAsync(client, product.Id)).Name.ShouldBe("Trước khi ngắt");
        await RenameInDatabaseAsync(product.Id, "Sau khi ngắt");

        // Client ngắt đúng lúc handler xoá cache (sau commit): token request đã huỷ.
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();
        var invalidator = fixture.Api.Services.GetRequiredService<ICatalogCacheInvalidator>();
        await invalidator.InvalidateProductAsync(product.Id, cancelled.Token);

        (await GetPageAsync(client, url)).Items.Single().Name.ShouldBe("Sau khi ngắt");
        (await GetDetailAsync(client, product.Id)).Name.ShouldBe("Sau khi ngắt");
    }

    private static string UniqueToken() => Guid.NewGuid().ToString("N")[..12];

    private async Task<Category> SeedCategoryAsync()
    {
        var category = Category.Create($"Danh mục {UniqueToken()}");
        await using var scope = fixture.Api.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.Categories.Add(category);
        await db.SaveChangesAsync(_ct);
        // Như CreateCategoryCommand: danh mục mới phải có trong danh sách danh mục đã cache, nếu không list lọc theo nó
        // không được cache (chỉ cache categoryId của danh mục đang có).
        await fixture.Api.Services.GetRequiredService<ICatalogCacheInvalidator>().InvalidateCategoriesAsync(_ct);
        return category;
    }

    private async Task<Product> SeedProductAsync(Category category, string name, bool visible = true)
    {
        var product = Product.Create(name, "Mô tả", Money.Vnd(100_000m), category.Id, isVisible: visible);
        await using var scope = fixture.Api.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.Products.Add(product);
        await db.SaveChangesAsync(_ct);
        return product;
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

    private async Task UpdateProductAsync(Guid productId, Action<Product> change)
    {
        await using var scope = fixture.Api.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var product = await db.Products.SingleAsync(p => p.Id == productId, _ct);
        change(product);
        await db.SaveChangesAsync(_ct);
    }

    private Task InvalidateProductAsync(Guid productId) =>
        fixture.Api.Services.GetRequiredService<ICatalogCacheInvalidator>().InvalidateProductAsync(productId, _ct);

    private async Task<List<string>> ListKeysInRedisAsync()
    {
        await using var redis = await ConnectionMultiplexer.ConnectAsync(fixture.RedisConnectionString);
        var keys = new List<string>();
        await foreach (var key in redis.GetServers()[0].KeysAsync(pattern: "minishop:catalog:v1:products:list:*"))
        {
            keys.Add(key.ToString());
        }

        return keys;
    }

    private async Task<int> CountListKeysInRedisAsync() => (await ListKeysInRedisAsync()).Count;

    private async Task<PageJson> GetPageAsync(HttpClient client, string url)
    {
        using var response = await client.GetAsync(url, _ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, url);
        return (await response.Content.ReadFromJsonAsync<PageJson>(_ct))!;
    }

    private async Task<ProductJson> GetDetailAsync(HttpClient client, Guid id)
    {
        using var response = await client.GetAsync($"/api/v1/products/{id}", _ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        return (await response.Content.ReadFromJsonAsync<ProductJson>(_ct))!;
    }

    private async Task<List<CategoryJson>> GetCategoriesAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<List<CategoryJson>>("/api/v1/categories", _ct))!;

    private sealed record PageJson(List<ProductJson> Items, int TotalCount);

    private sealed record ProductJson(Guid Id, string Name, Guid CategoryId, string CategoryName);

    private sealed record CategoryJson(Guid Id, string Name);
}
