using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using MiniShop.Api.IntegrationTests.Auth;
using MiniShop.Application.Abstractions;
using MiniShop.Domain.Catalog;
using MiniShop.Domain.ValueObjects;
using MiniShop.Infrastructure.Persistence;

namespace MiniShop.Api.IntegrationTests.Catalog;

/// <summary>
/// T3.1 — Catalog public (F1–F4, Quy tắc 3) qua HTTP thật + PostgreSQL thật, KHÔNG gửi token. Mỗi test tự tạo danh mục
/// riêng (tên ngẫu nhiên) và lọc theo danh mục đó, nên không phụ thuộc dữ liệu seed hay thứ tự chạy. Seed ghi thẳng DB
/// rồi gọi <see cref="ICatalogCacheInvalidator"/> như command admin (HybridCache L1 bật sẵn từ T3.2).
/// </summary>
public sealed class CatalogApiTests(AuthApiFactory factory) : IClassFixture<AuthApiFactory>
{
    private static readonly string[] _categoryFields = ["id", "name"];

    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    [Fact]
    public async Task List_is_public_and_excludes_hidden_and_soft_deleted_products()
    {
        var category = await SeedCategoryAsync();
        var visible = await SeedProductAsync(category, "Áo khoác", 300_000m);
        var hidden = await SeedProductAsync(category, "Áo ẩn", 200_000m, visible: false);
        var deleted = await SeedProductAsync(category, "Áo đã xoá", 100_000m, deleted: true);
        using var client = factory.CreateClient();

        using var response = await client.GetAsync($"/api/v1/products?categoryId={category.Id}", _ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var page = await ReadPageAsync(response);
        page.Items.Select(p => p.Id).ShouldBe([visible.Id]);
        page.TotalCount.ShouldBe(1);
        page.Items.ShouldNotContain(p => p.Id == hidden.Id || p.Id == deleted.Id);
        var item = page.Items.Single();
        item.Name.ShouldBe("Áo khoác");
        item.Price.ShouldBe(300_000m);
        item.CategoryId.ShouldBe(category.Id);
        item.CategoryName.ShouldBe(category.Name);
    }

    [Fact]
    public async Task List_without_category_filter_also_hides_unavailable_products()
    {
        var category = await SeedCategoryAsync();
        var token = UniqueToken();
        var visible = await SeedProductAsync(category, $"Mũ {token} hiện", 50_000m);
        await SeedProductAsync(category, $"Mũ {token} ẩn", 50_000m, visible: false);
        await SeedProductAsync(category, $"Mũ {token} xoá", 50_000m, deleted: true);
        using var client = factory.CreateClient();

        var page = await GetPageAsync(client, $"/api/v1/products?search={token}&pageSize=50");

        page.Items.Select(p => p.Id).ShouldBe([visible.Id]);
        page.TotalCount.ShouldBe(1);
    }

    [Fact]
    public async Task Detail_returns_public_fields_of_a_visible_product()
    {
        var category = await SeedCategoryAsync();
        var product = await SeedProductAsync(category, "Giày chạy", 1_150_000m, description: "Đế êm.");
        using var client = factory.CreateClient();

        using var response = await client.GetAsync($"/api/v1/products/{product.Id}", _ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(_ct));
        var root = json.RootElement;
        root.GetProperty("id").GetGuid().ShouldBe(product.Id);
        root.GetProperty("name").GetString().ShouldBe("Giày chạy");
        root.GetProperty("description").GetString().ShouldBe("Đế êm.");
        root.GetProperty("price").GetDecimal().ShouldBe(1_150_000m);
        root.GetProperty("categoryId").GetGuid().ShouldBe(category.Id);
        root.GetProperty("categoryName").GetString().ShouldBe(category.Name);
        // Chỉ dữ liệu public: không lộ cờ ẩn/xoá, audit hay version (xmin). imageUrl null bị bỏ (WhenWritingNull).
        root.EnumerateObject().Select(p => p.Name)
            .ShouldBe(["id", "name", "description", "price", "categoryId", "categoryName"], ignoreOrder: true);
    }

    [Theory]
    [InlineData(false, true)]  // đang ẩn
    [InlineData(true, false)]  // đã xoá mềm (Delete() cũng ẩn luôn)
    public async Task Detail_of_hidden_or_soft_deleted_product_returns_404_problem(bool deleted, bool hidden)
    {
        var category = await SeedCategoryAsync();
        var product = await SeedProductAsync(category, "Không bán", 10_000m, visible: !hidden, deleted: deleted);
        using var client = factory.CreateClient();

        using var response = await client.GetAsync($"/api/v1/products/{product.Id}", _ct);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        response.Content.Headers.ContentType!.MediaType.ShouldBe("application/problem+json");
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>(_ct);
        problem!.Status.ShouldBe(404);
    }

    [Fact]
    public async Task Detail_of_unknown_id_returns_404()
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync($"/api/v1/products/{Guid.NewGuid()}", _ct);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Pagination_reports_total_count_and_pages_without_overlap()
    {
        var category = await SeedCategoryAsync();
        var ids = new List<Guid>();
        for (var i = 1; i <= 5; i++)
        {
            ids.Add((await SeedProductAsync(category, $"Tất {i}", 10_000m * i)).Id);
        }

        await SeedProductAsync(category, "Tất ẩn", 1_000m, visible: false); // không được tính vào totalCount
        using var client = factory.CreateClient();
        var url = $"/api/v1/products?categoryId={category.Id}&pageSize=2&sort=price_asc";

        var page1 = await GetPageAsync(client, url + "&page=1");
        var page2 = await GetPageAsync(client, url + "&page=2");
        var page3 = await GetPageAsync(client, url + "&page=3");
        var page4 = await GetPageAsync(client, url + "&page=4");

        foreach (var page in new[] { page1, page2, page3, page4 })
        {
            page.TotalCount.ShouldBe(5);
            page.TotalPages.ShouldBe(3);
            page.PageSize.ShouldBe(2);
        }

        page1.Page.ShouldBe(1);
        page1.Items.Count.ShouldBe(2);
        page2.Items.Count.ShouldBe(2);
        page3.Items.Count.ShouldBe(1);
        page4.Items.ShouldBeEmpty(); // vượt trang cuối: rỗng, không lỗi
        page1.Items.Concat(page2.Items).Concat(page3.Items).Select(p => p.Id).ShouldBe(ids); // giá tăng = thứ tự tạo
    }

    [Fact]
    public async Task Default_page_size_is_12()
    {
        var category = await SeedCategoryAsync();
        for (var i = 0; i < 13; i++)
        {
            await SeedProductAsync(category, $"Balo {i}", 100_000m);
        }

        using var client = factory.CreateClient();

        var page = await GetPageAsync(client, $"/api/v1/products?categoryId={category.Id}");

        page.Page.ShouldBe(1);
        page.PageSize.ShouldBe(12);
        page.Items.Count.ShouldBe(12);
        page.TotalCount.ShouldBe(13);
        page.TotalPages.ShouldBe(2);
    }

    [Fact]
    public async Task Search_is_case_insensitive_substring_and_combines_with_category()
    {
        var category = await SeedCategoryAsync();
        var otherCategory = await SeedCategoryAsync();
        var token = UniqueToken();
        var match = await SeedProductAsync(category, $"Áo THUN {token} basic", 149_000m);
        await SeedProductAsync(category, "Quần jean", 499_000m);
        var otherCategoryMatch = await SeedProductAsync(otherCategory, $"Áo thun {token} khác", 159_000m);
        using var client = factory.CreateClient();

        var lower = await GetPageAsync(client, $"/api/v1/products?search={Uri.EscapeDataString($"thun {token.ToLowerInvariant()}")}");
        var inCategory = await GetPageAsync(client, $"/api/v1/products?search={token.ToUpperInvariant()}&categoryId={category.Id}");
        var padded = await GetPageAsync(client, $"/api/v1/products?search={Uri.EscapeDataString($"  {token}  ")}");

        lower.Items.Select(p => p.Id).ShouldBe([match.Id, otherCategoryMatch.Id], ignoreOrder: true);
        lower.TotalCount.ShouldBe(2);
        inCategory.Items.Select(p => p.Id).ShouldBe([match.Id]);
        padded.TotalCount.ShouldBe(2); // từ khoá được trim
    }

    [Fact]
    public async Task Search_treats_like_wildcards_literally()
    {
        var category = await SeedCategoryAsync();
        var token = UniqueToken();
        var withPercent = await SeedProductAsync(category, $"Giảm 50% {token}", 100_000m);
        await SeedProductAsync(category, $"Giảm 50 {token}", 100_000m);
        using var client = factory.CreateClient();

        var percent = await GetPageAsync(client, $"/api/v1/products?categoryId={category.Id}&search={Uri.EscapeDataString("50%")}");
        var underscore = await GetPageAsync(client, $"/api/v1/products?categoryId={category.Id}&search=_");
        var wildcardOnly = await GetPageAsync(client, $"/api/v1/products?categoryId={category.Id}&search={Uri.EscapeDataString("%")}");

        percent.Items.Select(p => p.Id).ShouldBe([withPercent.Id]);
        underscore.Items.ShouldBeEmpty();
        wildcardOnly.Items.Select(p => p.Id).ShouldBe([withPercent.Id]);
    }

    [Fact]
    public async Task Search_without_match_returns_empty_page()
    {
        using var client = factory.CreateClient();

        var page = await GetPageAsync(client, $"/api/v1/products?search={UniqueToken()}");

        page.Items.ShouldBeEmpty();
        page.TotalCount.ShouldBe(0);
        page.TotalPages.ShouldBe(0);
    }

    [Theory]
    [InlineData("price_asc", new[] { "B", "C", "A" })]
    [InlineData("price_desc", new[] { "A", "C", "B" })]
    [InlineData("name_asc", new[] { "A", "B", "C" })]
    [InlineData("newest", new[] { "C", "B", "A" })]
    [InlineData("", new[] { "C", "B", "A" })] // bỏ trống = newest
    public async Task Sort_orders_products_by_whitelisted_option(string sort, string[] expectedNames)
    {
        var category = await SeedCategoryAsync();
        var a = await SeedProductAsync(category, "A", 300_000m);
        var b = await SeedProductAsync(category, "B", 100_000m);
        var c = await SeedProductAsync(category, "C", 200_000m);
        // Ghim created_at (như AdminProductApiTests): A cũ nhất, C mới nhất. Không dựa vào thứ tự SaveChanges vì đồng
        // hồ VM Colima có lúc bị chỉnh lùi ~110 ms giữa hai lần lưu → nhánh newest đỏ ngẫu nhiên.
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.Database.ExecuteSqlAsync(
                $"UPDATE products SET created_at = '2099-01-01T00:00:00Z' WHERE id = {a.Id}", _ct);
            await db.Database.ExecuteSqlAsync(
                $"UPDATE products SET created_at = '2099-01-02T00:00:00Z' WHERE id = {b.Id}", _ct);
            await db.Database.ExecuteSqlAsync(
                $"UPDATE products SET created_at = '2099-01-03T00:00:00Z' WHERE id = {c.Id}", _ct);
        }

        using var client = factory.CreateClient();

        var page = await GetPageAsync(client, $"/api/v1/products?categoryId={category.Id}&sort={sort}");

        page.Items.Select(p => p.Name).ShouldBe(expectedNames);
    }

    [Theory]
    [InlineData("page=0", "page")]
    [InlineData("page=10001", "page")]
    [InlineData("pageSize=0", "pageSize")]
    [InlineData("pageSize=51", "pageSize")]
    [InlineData("sort=price", "sort")]
    [InlineData("sort=PRICE_ASC", "sort")]
    [InlineData("sort=name;DROP TABLE products", "sort")]
    [InlineData("categoryId=00000000-0000-0000-0000-000000000000", "categoryId")]
    public async Task Invalid_query_returns_400_with_field_error(string query, string field)
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync($"/api/v1/products?{query}", _ct);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>(_ct);
        problem!.Errors.Keys.ShouldBe([field]);
    }

    [Fact]
    public async Task Search_longer_than_100_characters_returns_400()
    {
        using var client = factory.CreateClient();

        using var ok = await client.GetAsync($"/api/v1/products?search={new string('a', 100)}", _ct);
        using var tooLong = await client.GetAsync($"/api/v1/products?search={new string('a', 101)}", _ct);

        ok.StatusCode.ShouldBe(HttpStatusCode.OK);
        tooLong.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await tooLong.Content.ReadFromJsonAsync<ValidationProblemDetails>(_ct))!.Errors.Keys.ShouldBe(["search"]);
    }

    [Fact]
    public async Task Categories_are_public_and_expose_only_id_and_name()
    {
        var category = await SeedCategoryAsync();
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/api/v1/categories", _ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(_ct));
        var categories = json.RootElement.EnumerateArray().ToList();
        categories.ShouldContain(c => c.GetProperty("id").GetGuid() == category.Id
                                      && c.GetProperty("name").GetString() == category.Name);
        categories.ShouldAllBe(c => c.EnumerateObject().Select(p => p.Name).SequenceEqual(_categoryFields));
    }

    [Fact]
    public async Task Categories_are_sorted_by_name()
    {
        var prefix = UniqueToken();
        var b = await SeedCategoryAsync($"{prefix} B");
        var a = await SeedCategoryAsync($"{prefix} A");
        using var client = factory.CreateClient();

        var categories = await client.GetFromJsonAsync<List<CategoryJson>>("/api/v1/categories", _ct);

        var mine = categories!.Where(c => c.Name.StartsWith(prefix, StringComparison.Ordinal)).Select(c => c.Id).ToList();
        mine.ShouldBe([a.Id, b.Id]);
    }

    [Fact]
    public async Task Trigram_index_can_serve_substring_ilike_search()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.OpenConnectionAsync(_ct);
        await using var transaction = await db.Database.BeginTransactionAsync(_ct);
        // Bảng nhỏ thì planner chọn seq scan; tắt seq scan để hỏi "index có DÙNG ĐƯỢC cho ILIKE '%x%' không".
        await db.Database.ExecuteSqlRawAsync("SET LOCAL enable_seqscan = off", _ct);

        var command = db.Database.GetDbConnection().CreateCommand();
        await using (command)
        {
            command.Transaction = transaction.GetDbTransaction();
            command.CommandText = "EXPLAIN SELECT id FROM products WHERE name ILIKE '%thun%'";
            var plan = new List<string>();
            await using var reader = await command.ExecuteReaderAsync(_ct);
            while (await reader.ReadAsync(_ct))
            {
                plan.Add(reader.GetString(0));
            }

            string.Join('\n', plan).ShouldContain("ix_products_name");
        }
    }

    private static string UniqueToken() => "t" + Guid.NewGuid().ToString("N")[..12];

    private async Task<Category> SeedCategoryAsync(string? name = null)
    {
        var category = Category.Create(name ?? $"Danh mục {UniqueToken()}");
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.Categories.Add(category);
        await db.SaveChangesAsync(_ct);
        // Như command admin (T3.3): ghi xong thì xoá cache catalog, để list/categories đã cache ở test khác không che dữ liệu mới.
        await scope.ServiceProvider.GetRequiredService<ICatalogCacheInvalidator>().InvalidateCategoriesAsync(_ct);
        return category;
    }

    private async Task<Product> SeedProductAsync(
        Category category,
        string name,
        decimal price,
        bool visible = true,
        bool deleted = false,
        string? description = null)
    {
        var product = Product.Create(name, description, Money.Vnd(price), category.Id, isVisible: visible);
        if (deleted)
        {
            product.Delete();
        }

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.Products.Add(product);
        await db.SaveChangesAsync(_ct);
        await scope.ServiceProvider.GetRequiredService<ICatalogCacheInvalidator>().InvalidateProductAsync(product.Id, _ct);
        return product;
    }

    private async Task<PageJson> GetPageAsync(HttpClient client, string url)
    {
        using var response = await client.GetAsync(url, _ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, url);
        return await ReadPageAsync(response);
    }

    private async Task<PageJson> ReadPageAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<PageJson>(_ct))!;

    private sealed record PageJson(List<ProductJson> Items, int Page, int PageSize, int TotalCount, int TotalPages);

    private sealed record ProductJson(Guid Id, string Name, decimal Price, string? ImageUrl, Guid CategoryId, string CategoryName);

    private sealed record CategoryJson(Guid Id, string Name);
}
