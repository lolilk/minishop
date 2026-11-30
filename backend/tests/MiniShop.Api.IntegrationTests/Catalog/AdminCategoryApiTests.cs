using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MiniShop.Application.Abstractions;
using MiniShop.Domain.Catalog;
using MiniShop.Domain.ValueObjects;
using MiniShop.Infrastructure.Persistence;

namespace MiniShop.Api.IntegrationTests.Catalog;

/// <summary>
/// T3.3 — Admin CRUD danh mục (F15) qua HTTP thật + PostgreSQL + Redis thật (HybridCache L1+L2 như khi chạy). Access
/// token phát bằng <see cref="ITokenService"/> của chính host (không đăng nhập mỗi test → không vướng rate limit login).
/// Mỗi test tự tạo danh mục có tên ngẫu nhiên nên không phụ thuộc seed hay thứ tự chạy.
/// </summary>
public sealed class AdminCategoryApiTests(CatalogCacheFixture fixture) : IClassFixture<CatalogCacheFixture>
{
    private const string _base = "/api/v1/admin/categories";

    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    [Fact]
    public async Task Create_returns_201_with_location_of_the_new_category()
    {
        using var client = AdminClient();
        var name = $"Bàn ghế {UniqueToken()}";

        using var response = await client.PostAsJsonAsync(_base, new { name = $"  {name}  " }, _ct);

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        var created = (await response.Content.ReadFromJsonAsync<AdminCategoryJson>(_ct))!;
        created.Name.ShouldBe(name); // đã trim
        created.ProductCount.ShouldBe(0);
        created.DeletedProductCount.ShouldBe(0);
        response.Headers.Location!.OriginalString.ShouldBe($"{_base}/{created.Id}");

        var fetched = await client.GetFromJsonAsync<AdminCategoryJson>(response.Headers.Location, _ct);
        fetched!.Id.ShouldBe(created.Id);
        fetched.Name.ShouldBe(name);
        fetched.CreatedAt.ShouldBe(created.CreatedAt, TimeSpan.FromMilliseconds(1));
        fetched.UpdatedAt.ShouldBeNull();
    }

    [Fact]
    public async Task Created_category_shows_up_in_public_list_immediately()
    {
        using var client = AdminClient();
        using var anonymous = fixture.Api.CreateClient();
        await GetPublicCategoriesAsync(anonymous); // làm nóng cache public

        var created = await CreateAsync(client, $"Mới {UniqueToken()}");

        (await GetPublicCategoriesAsync(anonymous)).ShouldContain(c => c.Id == created.Id && c.Name == created.Name);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public async Task Create_without_name_returns_400_with_name_error(string? name)
    {
        using var client = AdminClient();

        using var response = await client.PostAsJsonAsync(_base, new { name }, _ct);

        var problem = await ShouldBeProblemAsync(response, HttpStatusCode.BadRequest);
        if (name is not null)
        {
            problem.GetProperty("errors").GetProperty("name")[0].GetString().ShouldBe("Vui lòng nhập tên danh mục.");
        }
    }

    [Fact]
    public async Task Create_with_too_long_name_returns_400_but_surrounding_spaces_do_not_count()
    {
        using var client = AdminClient();
        var token = UniqueToken();

        using var tooLong = await client.PostAsJsonAsync(_base, new { name = token + new string('x', Category.NameMaxLength - token.Length + 1) }, _ct);
        var problem = await ShouldBeProblemAsync(tooLong, HttpStatusCode.BadRequest);
        problem.GetProperty("errors").GetProperty("name")[0].GetString().ShouldBe("Tên danh mục tối đa 100 ký tự.");

        var exact = token + new string('x', Category.NameMaxLength - token.Length);
        using var ok = await client.PostAsJsonAsync(_base, new { name = $"   {exact}   " }, _ct);
        ok.StatusCode.ShouldBe(HttpStatusCode.Created);
    }

    [Fact]
    public async Task Create_with_existing_name_in_another_case_returns_409_name_conflict()
    {
        using var client = AdminClient();
        var name = $"Áo khoác {UniqueToken()}";
        await CreateAsync(client, name);

        using var response = await client.PostAsJsonAsync(_base, new { name = $" {name.ToUpperInvariant()} " }, _ct);

        var problem = await ShouldBeProblemAsync(response, HttpStatusCode.Conflict);
        problem.GetProperty("code").GetString().ShouldBe("category.name_conflict");
        problem.GetProperty("detail").GetString()!.ShouldContain(name.ToUpperInvariant());
    }

    [Fact]
    public async Task Same_name_with_different_accents_is_a_different_category()
    {
        using var client = AdminClient();
        var token = UniqueToken();

        await CreateAsync(client, $"Áo {token}");

        using var response = await client.PostAsJsonAsync(_base, new { name = $"Ao {token}" }, _ct);
        response.StatusCode.ShouldBe(HttpStatusCode.Created);
    }

    [Fact]
    public async Task Unique_index_turns_a_lost_create_race_into_409_name_conflict()
    {
        // Mô phỏng đường đua một cách tất định: bước kiểm tra trước của handler "không thấy" tên đã có → chỉ còn
        // unique index (không phân biệt hoa thường) chặn; UnitOfWork + handler phải dịch thành 409, không phải 500.
        var name = $"Đua tạo {UniqueToken()}";
        using (var client = AdminClient())
        {
            await CreateAsync(client, name);
        }

        await using var blind = WithBlindRepository();
        using var racer = AdminClient(blind);
        using var response = await racer.PostAsJsonAsync(_base, new { name = name.ToUpperInvariant() }, _ct);

        var problem = await ShouldBeProblemAsync(response, HttpStatusCode.Conflict);
        problem.GetProperty("code").GetString().ShouldBe("category.name_conflict");
        (await CountCategoriesNamedAsync(name)).ShouldBe(1);
    }

    [Fact]
    public async Task Unique_index_turns_a_lost_rename_race_into_409_name_conflict()
    {
        using var client = AdminClient();
        var taken = await CreateAsync(client, $"Đã có {UniqueToken()}");
        var other = await CreateAsync(client, $"Đổi tên {UniqueToken()}");

        await using var blind = WithBlindRepository();
        using var racer = AdminClient(blind);
        using var response = await racer.PutAsJsonAsync($"{_base}/{other.Id}", new { name = taken.Name.ToLowerInvariant() }, _ct);

        var problem = await ShouldBeProblemAsync(response, HttpStatusCode.Conflict);
        problem.GetProperty("code").GetString().ShouldBe("category.name_conflict");
    }

    [Fact]
    public async Task Foreign_key_turns_a_lost_delete_race_into_409_has_products()
    {
        // Sản phẩm được gán vào danh mục sau bước đếm: FK Restrict chặn DELETE → 409, không lọt DbUpdateException (500).
        using var client = AdminClient();
        var category = await CreateAsync(client, $"Đua xoá {UniqueToken()}");
        await SeedProductAsync(category.Id, "Vừa thêm");

        await using var blind = WithBlindRepository();
        using var racer = AdminClient(blind);
        using var response = await racer.DeleteAsync($"{_base}/{category.Id}", _ct);

        var problem = await ShouldBeProblemAsync(response, HttpStatusCode.Conflict);
        problem.GetProperty("code").GetString().ShouldBe("category.has_products");
        (await client.GetAsync($"{_base}/{category.Id}", _ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Concurrent_creates_of_the_same_name_create_exactly_one_and_the_rest_get_409()
    {
        var name = $"Đua {UniqueToken()}";
        string[] variants = [name, name.ToUpperInvariant(), name.ToLowerInvariant(), name, name.ToUpperInvariant(), name];

        var responses = await Task.WhenAll(variants.Select(async variant =>
        {
            using var client = AdminClient();
            using var response = await client.PostAsJsonAsync(_base, new { name = variant }, _ct);
            var body = await response.Content.ReadFromJsonAsync<JsonElement>(_ct);
            return (response.StatusCode, Body: body);
        }));

        responses.Count(r => r.StatusCode == HttpStatusCode.Created).ShouldBe(1);
        var conflicts = responses.Where(r => r.StatusCode != HttpStatusCode.Created).ToList();
        conflicts.ShouldAllBe(r => r.StatusCode == HttpStatusCode.Conflict);
        conflicts.ShouldAllBe(r => r.Body.GetProperty("code").GetString() == "category.name_conflict");
        (await CountCategoriesNamedAsync(name)).ShouldBe(1);
    }

    [Fact]
    public async Task Rename_is_visible_at_once_in_public_categories_and_products()
    {
        using var client = AdminClient();
        using var anonymous = fixture.Api.CreateClient();
        var category = await CreateAsync(client, $"Tên cũ {UniqueToken()}");
        var product = await SeedProductAsync(category.Id, "Sản phẩm của danh mục");
        await fixture.Api.Services.GetRequiredService<ICatalogCacheInvalidator>().InvalidateProductsAsync(_ct);

        // Làm nóng cache public (list danh mục, list sản phẩm, chi tiết) với tên cũ.
        (await GetPublicCategoriesAsync(anonymous)).ShouldContain(c => c.Id == category.Id && c.Name == category.Name);
        (await GetPublicProductsAsync(anonymous, category.Id)).Single().CategoryName.ShouldBe(category.Name);
        (await anonymous.GetFromJsonAsync<PublicProductJson>($"/api/v1/products/{product.Id}", _ct))!.CategoryName.ShouldBe(category.Name);

        var newName = $"Tên mới {UniqueToken()}";
        using var response = await client.PutAsJsonAsync($"{_base}/{category.Id}", new { name = $" {newName} " }, _ct);

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await GetPublicCategoriesAsync(anonymous)).ShouldContain(c => c.Id == category.Id && c.Name == newName);
        (await GetPublicProductsAsync(anonymous, category.Id)).Single().CategoryName.ShouldBe(newName);
        (await anonymous.GetFromJsonAsync<PublicProductJson>($"/api/v1/products/{product.Id}", _ct))!.CategoryName.ShouldBe(newName);
        var admin = await client.GetFromJsonAsync<AdminCategoryJson>($"{_base}/{category.Id}", _ct);
        admin!.Name.ShouldBe(newName);
        admin.UpdatedAt.ShouldNotBeNull();
    }

    [Fact]
    public async Task Rename_to_own_name_in_another_case_is_allowed()
    {
        using var client = AdminClient();
        var category = await CreateAsync(client, $"áo sơ mi {UniqueToken()}");

        using var response = await client.PutAsJsonAsync($"{_base}/{category.Id}", new { name = category.Name.ToUpperInvariant() }, _ct);

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await client.GetFromJsonAsync<AdminCategoryJson>($"{_base}/{category.Id}", _ct))!.Name.ShouldBe(category.Name.ToUpperInvariant());
    }

    [Fact]
    public async Task Rename_to_another_categorys_name_returns_409_and_keeps_old_name()
    {
        using var client = AdminClient();
        var first = await CreateAsync(client, $"Thứ nhất {UniqueToken()}");
        var second = await CreateAsync(client, $"Thứ hai {UniqueToken()}");

        using var response = await client.PutAsJsonAsync($"{_base}/{second.Id}", new { name = first.Name.ToLowerInvariant() }, _ct);

        var problem = await ShouldBeProblemAsync(response, HttpStatusCode.Conflict);
        problem.GetProperty("code").GetString().ShouldBe("category.name_conflict");
        (await client.GetFromJsonAsync<AdminCategoryJson>($"{_base}/{second.Id}", _ct))!.Name.ShouldBe(second.Name);
    }

    [Fact]
    public async Task Rename_with_blank_name_returns_400()
    {
        using var client = AdminClient();
        var category = await CreateAsync(client, $"Giữ tên {UniqueToken()}");

        using var response = await client.PutAsJsonAsync($"{_base}/{category.Id}", new { name = " " }, _ct);

        var problem = await ShouldBeProblemAsync(response, HttpStatusCode.BadRequest);
        problem.GetProperty("errors").TryGetProperty("name", out _).ShouldBeTrue();
    }

    [Fact]
    public async Task Unknown_id_returns_404_for_get_update_and_delete()
    {
        using var client = AdminClient();
        var url = $"{_base}/{Guid.CreateVersion7()}";

        using var get = await client.GetAsync(url, _ct);
        await ShouldBeProblemAsync(get, HttpStatusCode.NotFound);
        using var put = await client.PutAsJsonAsync(url, new { name = $"Không có {UniqueToken()}" }, _ct);
        await ShouldBeProblemAsync(put, HttpStatusCode.NotFound);
        using var delete = await client.DeleteAsync(url, _ct);
        await ShouldBeProblemAsync(delete, HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Delete_empty_category_returns_204_and_removes_it_everywhere()
    {
        using var client = AdminClient();
        using var anonymous = fixture.Api.CreateClient();
        var category = await CreateAsync(client, $"Sẽ xoá {UniqueToken()}");
        (await GetPublicCategoriesAsync(anonymous)).ShouldContain(c => c.Id == category.Id);

        using var response = await client.DeleteAsync($"{_base}/{category.Id}", _ct);

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        using var get = await client.GetAsync($"{_base}/{category.Id}", _ct);
        get.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await GetPublicCategoriesAsync(anonymous)).ShouldNotContain(c => c.Id == category.Id);
    }

    [Fact]
    public async Task Delete_category_with_products_returns_409_has_products()
    {
        using var client = AdminClient();
        var category = await CreateAsync(client, $"Còn hàng {UniqueToken()}");
        await SeedProductAsync(category.Id, "Đang bán");
        await SeedProductAsync(category.Id, "Đang ẩn", visible: false);

        using var response = await client.DeleteAsync($"{_base}/{category.Id}", _ct);

        var problem = await ShouldBeProblemAsync(response, HttpStatusCode.Conflict);
        problem.GetProperty("code").GetString().ShouldBe("category.has_products");
        problem.GetProperty("detail").GetString()!.ShouldContain("còn 2 sản phẩm");
        (await client.GetAsync($"{_base}/{category.Id}", _ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Delete_category_with_only_soft_deleted_products_returns_409_not_500()
    {
        // Việc tồn từ cổng G1: sản phẩm xoá mềm vẫn giữ FK Restrict → phải đếm cả chúng, không để DbUpdateException lọt.
        using var client = AdminClient();
        var category = await CreateAsync(client, $"Chỉ còn hàng đã xoá {UniqueToken()}");
        await SeedProductAsync(category.Id, "Đã xoá", deleted: true);

        using var response = await client.DeleteAsync($"{_base}/{category.Id}", _ct);

        var problem = await ShouldBeProblemAsync(response, HttpStatusCode.Conflict);
        problem.GetProperty("code").GetString().ShouldBe("category.has_products");
        problem.GetProperty("detail").GetString()!.ShouldContain("còn 1 sản phẩm đã xoá");
        var admin = await client.GetFromJsonAsync<AdminCategoryJson>($"{_base}/{category.Id}", _ct);
        admin!.ProductCount.ShouldBe(0);
        admin.DeletedProductCount.ShouldBe(1);
    }

    [Fact]
    public async Task Delete_category_with_active_and_soft_deleted_products_mentions_both()
    {
        using var client = AdminClient();
        var category = await CreateAsync(client, $"Lẫn lộn {UniqueToken()}");
        await SeedProductAsync(category.Id, "Đang bán");
        await SeedProductAsync(category.Id, "Đã xoá", deleted: true);

        using var response = await client.DeleteAsync($"{_base}/{category.Id}", _ct);

        var problem = await ShouldBeProblemAsync(response, HttpStatusCode.Conflict);
        problem.GetProperty("detail").GetString()!.ShouldContain("còn 2 sản phẩm (kể cả 1 sản phẩm đã xoá)");
    }

    [Fact]
    public async Task Admin_list_is_paged_sorted_in_vietnamese_order_and_counts_products()
    {
        using var client = AdminClient();
        var token = UniqueToken();
        var tui = await CreateAsync(client, $"Túi {token}");
        var ao = await CreateAsync(client, $"Áo {token}");
        var den = await CreateAsync(client, $"Đèn {token}");
        var but = await CreateAsync(client, $"Bút {token}");
        await SeedProductAsync(ao.Id, "Áo 1");
        await SeedProductAsync(ao.Id, "Áo 2", visible: false);
        await SeedProductAsync(ao.Id, "Áo 3", deleted: true);

        var page = (await client.GetFromJsonAsync<AdminPageJson>($"{_base}?page=1&pageSize=100", _ct))!;

        page.Page.ShouldBe(1);
        page.PageSize.ShouldBe(100);
        page.TotalCount.ShouldBeGreaterThanOrEqualTo(4);
        page.Items.Count.ShouldBe(Math.Min(page.TotalCount, 100));
        // Thứ tự từ điển tiếng Việt (theo byte thì Áo, Đèn đứng sau Túi).
        page.Items.Where(c => c.Name.EndsWith(token, StringComparison.Ordinal)).Select(c => c.Id)
            .ShouldBe([ao.Id, but.Id, den.Id, tui.Id]);
        var aoRow = page.Items.Single(c => c.Id == ao.Id);
        aoRow.ProductCount.ShouldBe(2);        // đang bán + đang ẩn
        aoRow.DeletedProductCount.ShouldBe(1);

        var second = (await client.GetFromJsonAsync<AdminPageJson>($"{_base}?page=2&pageSize=1", _ct))!;
        second.Items.Count.ShouldBe(1);
        second.Items[0].Id.ShouldBe(page.Items[1].Id);
        second.TotalPages.ShouldBe(page.TotalCount);
    }

    [Fact]
    public async Task Public_categories_are_sorted_in_vietnamese_order()
    {
        using var client = AdminClient();
        using var anonymous = fixture.Api.CreateClient();
        var token = UniqueToken();
        var tui = await CreateAsync(client, $"Túi xách {token}");
        var ao = await CreateAsync(client, $"Áo {token}");
        var dochoi = await CreateAsync(client, $"Đồ chơi {token}");
        var giay = await CreateAsync(client, $"Giày dép {token}");

        var mine = (await GetPublicCategoriesAsync(anonymous))
            .Where(c => c.Name.EndsWith(token, StringComparison.Ordinal)).Select(c => c.Id);

        mine.ShouldBe([ao.Id, dochoi.Id, giay.Id, tui.Id]);
    }

    [Theory]
    [InlineData("?pageSize=0")]
    [InlineData("?pageSize=101")]
    [InlineData("?page=0")]
    public async Task Admin_list_with_invalid_paging_returns_400(string query)
    {
        using var client = AdminClient();

        using var response = await client.GetAsync(_base + query, _ct);

        await ShouldBeProblemAsync(response, HttpStatusCode.BadRequest);
    }

    public static TheoryData<string, string> Endpoints => new()
    {
        { "GET", _base },
        { "GET", $"{_base}/{Guid.Empty}" },
        { "POST", _base },
        { "PUT", $"{_base}/{Guid.Empty}" },
        { "DELETE", $"{_base}/{Guid.Empty}" },
    };

    [Theory]
    [MemberData(nameof(Endpoints))]
    public async Task Without_token_returns_401(string method, string url)
    {
        using var client = fixture.Api.CreateClient();

        using var response = await client.SendAsync(Request(method, url), _ct);

        await ShouldBeProblemAsync(response, HttpStatusCode.Unauthorized);
    }

    [Theory]
    [MemberData(nameof(Endpoints))]
    public async Task Customer_token_returns_403(string method, string url)
    {
        using var client = ClientWithRole("Customer");

        using var response = await client.SendAsync(Request(method, url), _ct);

        await ShouldBeProblemAsync(response, HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Customer_cannot_create_a_category()
    {
        using var client = ClientWithRole("Customer");
        var name = $"Lén lút {UniqueToken()}";

        using var response = await client.PostAsJsonAsync(_base, new { name }, _ct);

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await CountCategoriesNamedAsync(name)).ShouldBe(0);
    }

    private static HttpRequestMessage Request(string method, string url) => new(new HttpMethod(method), url)
    {
        Content = method is "POST" or "PUT" ? JsonContent.Create(new { name = "Bất kỳ" }) : null,
    };

    private static string UniqueToken() => Guid.NewGuid().ToString("N")[..12];

    private HttpClient AdminClient(WebApplicationFactory<Program>? host = null) => ClientWithRole("Admin", host);

    private HttpClient ClientWithRole(string role, WebApplicationFactory<Program>? host = null)
    {
        host ??= fixture.Api;
        var tokens = host.Services.GetRequiredService<ITokenService>();
        var token = tokens.CreateAccessToken(new AuthenticatedUser(Guid.CreateVersion7(), $"{role}@test.local", role, [role]));
        var client = host.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token.Token);
        return client;
    }

    /// <summary>
    /// Host cùng DB/Redis nhưng <see cref="ICategoryRepository"/> "mù": kiểm tra trùng tên luôn trả false và đếm sản phẩm
    /// luôn trả 0 — như thể request khác vừa ghi sau bước kiểm tra. Ghi thật vẫn đi qua repository gốc.
    /// </summary>
    private WebApplicationFactory<Program> WithBlindRepository() => fixture.Api.WithWebHostBuilder(builder =>
        builder.ConfigureTestServices(services =>
        {
            var original = services.Single(d => d.ServiceType == typeof(ICategoryRepository)).ImplementationType!;
            services.AddScoped(original);
            services.AddScoped<ICategoryRepository>(sp => new BlindCategoryRepository((ICategoryRepository)sp.GetRequiredService(original)));
        }));

    private async Task<AdminCategoryJson> CreateAsync(HttpClient client, string name)
    {
        using var response = await client.PostAsJsonAsync(_base, new { name }, _ct);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, name);
        return (await response.Content.ReadFromJsonAsync<AdminCategoryJson>(_ct))!;
    }

    private async Task<Product> SeedProductAsync(Guid categoryId, string name, bool visible = true, bool deleted = false)
    {
        var product = Product.Create(name, null, Money.Vnd(100_000m), categoryId, isVisible: visible);
        if (deleted)
        {
            product.Delete();
        }

        await using var scope = fixture.Api.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.Products.Add(product);
        await db.SaveChangesAsync(_ct);
        return product;
    }

    private async Task<int> CountCategoriesNamedAsync(string name)
    {
        await using var scope = fixture.Api.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>().Categories
            .CountAsync(c => EF.Functions.ILike(c.Name, name), _ct); // tên test không chứa % hay _
    }

    private async Task<List<PublicCategoryJson>> GetPublicCategoriesAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<List<PublicCategoryJson>>("/api/v1/categories", _ct))!;

    private async Task<List<PublicProductJson>> GetPublicProductsAsync(HttpClient client, Guid categoryId) =>
        (await client.GetFromJsonAsync<PublicPageJson>($"/api/v1/products?categoryId={categoryId}", _ct))!.Items;

    private async Task<JsonElement> ShouldBeProblemAsync(HttpResponseMessage response, HttpStatusCode status)
    {
        response.StatusCode.ShouldBe(status);
        response.Content.Headers.ContentType!.MediaType.ShouldBe("application/problem+json");
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(_ct);
        problem.GetProperty("status").GetInt32().ShouldBe((int)status);
        return problem;
    }

    private sealed record AdminCategoryJson(
        Guid Id,
        string Name,
        int ProductCount,
        int DeletedProductCount,
        DateTimeOffset CreatedAt,
        DateTimeOffset? UpdatedAt);

    private sealed record AdminPageJson(List<AdminCategoryJson> Items, int Page, int PageSize, int TotalCount, int TotalPages);

    private sealed record PublicCategoryJson(Guid Id, string Name);

    private sealed record PublicProductJson(Guid Id, string Name, Guid CategoryId, string CategoryName);

    private sealed record PublicPageJson(List<PublicProductJson> Items);

    private sealed class BlindCategoryRepository(ICategoryRepository inner) : ICategoryRepository
    {
        public Task<Category?> GetByIdAsync(Guid id, CancellationToken cancellationToken) => inner.GetByIdAsync(id, cancellationToken);

        public Task<bool> ExistsAsync(Guid id, CancellationToken cancellationToken) => inner.ExistsAsync(id, cancellationToken);

        public Task<bool> NameExistsAsync(string name, Guid? excludeId, CancellationToken cancellationToken) => Task.FromResult(false);

        public Task<CategoryProductUsage> CountProductsAsync(Guid categoryId, CancellationToken cancellationToken) =>
            Task.FromResult(new CategoryProductUsage(0, 0));

        public void Add(Category category) => inner.Add(category);

        public void Remove(Category category) => inner.Remove(category);
    }
}
