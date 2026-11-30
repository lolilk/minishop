using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using MiniShop.Application.Abstractions;

namespace MiniShop.Api.IntegrationTests.Catalog;

/// <summary>
/// Cổng G3 (tester) — bổ sung các biên chưa có test riêng: sản phẩm bị ẩn/xoá mềm khi ĐÃ nằm trong NHIỀU khoá cache public
/// (list theo tìm kiếm, sắp xếp, danh mục và chi tiết), upload/thay ảnh sau khi chi tiết đã được cache, và biên phân trang
/// của danh sách admin. Chỉ đi qua HTTP công khai; PostgreSQL + Redis thật (HybridCache L1+L2).
/// </summary>
public sealed class CatalogGateG3Tests(CatalogCacheFixture fixture) : IClassFixture<CatalogCacheFixture>
{
    private const string _adminProducts = "/api/v1/admin/products";
    private const string _adminCategories = "/api/v1/admin/categories";

    private static readonly byte[] _png = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==");

    private static readonly byte[] _jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, .. "JFIF"u8, 0x00, 0x01, 0x01, 0x00, 0xFF, 0xD9];

    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    // ── R3: ẩn / xoá mềm sau khi đã vào cache public ────────────────────────────────────────────

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Product_cached_under_every_public_key_disappears_everywhere_after_hide_or_soft_delete(bool softDelete)
    {
        using var admin = AdminClient();
        using var anonymous = fixture.Api.CreateClient();
        var category = await CreateCategoryAsync(admin);
        var token = UniqueToken();
        var product = await CreateProductAsync(admin, category, $"Mũ {token}");
        string[] listUrls =
        [
            $"/api/v1/products?categoryId={category}",
            $"/api/v1/products?search={token}",
            $"/api/v1/products?search={token.ToUpperInvariant()}&sort=price_desc",
            $"/api/v1/products?categoryId={category}&search={token}&sort=name_asc&pageSize=50",
        ];

        // Làm nóng mọi khoá cache public có chứa sản phẩm.
        foreach (var url in listUrls)
        {
            (await ListIdsAsync(anonymous, url)).ShouldContain(product, customMessage: url);
        }

        (await anonymous.GetAsync($"/api/v1/products/{product}", _ct)).StatusCode.ShouldBe(HttpStatusCode.OK);

        using var change = softDelete
            ? await admin.DeleteAsync($"{_adminProducts}/{product}", _ct)
            : await admin.PostAsJsonAsync($"{_adminProducts}/{product}/visibility", new { isVisible = false }, _ct);

        change.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        foreach (var url in listUrls)
        {
            (await ListIdsAsync(anonymous, url)).ShouldNotContain(product, customMessage: url);
        }

        using var detail = await anonymous.GetAsync($"/api/v1/products/{product}", _ct);
        detail.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        detail.Content.Headers.ContentType!.MediaType.ShouldBe("application/problem+json");
    }

    [Fact]
    public async Task Product_shown_again_appears_in_list_keys_that_were_cached_while_it_was_hidden()
    {
        using var admin = AdminClient();
        using var anonymous = fixture.Api.CreateClient();
        var category = await CreateCategoryAsync(admin);
        var token = UniqueToken();
        var product = await CreateProductAsync(admin, category, $"Khăn {token}", isVisible: false);
        var url = $"/api/v1/products?search={token}";
        (await ListIdsAsync(anonymous, url)).ShouldBeEmpty(); // cache "rỗng" khi SP đang ẩn
        (await anonymous.GetAsync($"/api/v1/products/{product}", _ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);

        using var show = await admin.PostAsJsonAsync($"{_adminProducts}/{product}/visibility", new { isVisible = true }, _ct);

        show.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await ListIdsAsync(anonymous, url)).ShouldBe([product]);
        (await anonymous.GetAsync($"/api/v1/products/{product}", _ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    // ── Ảnh: upload / thay ảnh khi chi tiết đã được cache ───────────────────────────────────────

    [Fact]
    public async Task Uploading_then_replacing_image_updates_cached_public_detail_and_list_and_old_url_stops_serving()
    {
        using var admin = AdminClient();
        using var anonymous = fixture.Api.CreateClient();
        var category = await CreateCategoryAsync(admin);
        var product = await CreateProductAsync(admin, category, $"Túi {UniqueToken()}");
        (await PublicDetailAsync(anonymous, product)).ImageUrl().ShouldBeNull();
        (await PublicListItemAsync(anonymous, category, product)).ImageUrl().ShouldBeNull();

        var firstUrl = await UploadAsync(admin, product, _png, "a.png", "image/png");

        (await PublicDetailAsync(anonymous, product)).ImageUrl().ShouldBe(firstUrl);
        (await PublicListItemAsync(anonymous, category, product)).ImageUrl().ShouldBe(firstUrl);

        var secondUrl = await UploadAsync(admin, product, _jpeg, "b.jpg", "image/jpeg");

        secondUrl.ShouldNotBe(firstUrl);
        secondUrl.ShouldEndWith(".jpg");
        (await PublicDetailAsync(anonymous, product)).ImageUrl().ShouldBe(secondUrl);
        (await PublicListItemAsync(anonymous, category, product)).ImageUrl().ShouldBe(secondUrl);
        (await anonymous.GetAsync(firstUrl, _ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        using var image = await anonymous.GetAsync(secondUrl, _ct);
        image.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await image.Content.ReadAsByteArrayAsync(_ct)).ShouldBe(_jpeg);
    }

    [Fact]
    public async Task Rejected_upload_keeps_the_current_image_in_admin_and_public_detail()
    {
        using var admin = AdminClient();
        using var anonymous = fixture.Api.CreateClient();
        var category = await CreateCategoryAsync(admin);
        var product = await CreateProductAsync(admin, category, $"Ví {UniqueToken()}");
        var url = await UploadAsync(admin, product, _png, "a.png", "image/png");
        (await PublicDetailAsync(anonymous, product)).ImageUrl().ShouldBe(url);

        using var file = new ByteArrayContent([0x4D, 0x5A, 0x90, 0x00, 0x03, 0x00]);
        file.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
        using var form = new MultipartFormDataContent { { file, "file", "virus.jpg" } };
        using var rejected = await admin.PostAsync($"{_adminProducts}/{product}/image", form, _ct);

        rejected.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await PublicDetailAsync(anonymous, product)).ImageUrl().ShouldBe(url);
        (await admin.GetFromJsonAsync<JsonElement>($"{_adminProducts}/{product}", _ct)).ImageUrl().ShouldBe(url);
        (await anonymous.GetAsync(url, _ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    // ── Phân trang biên của danh sách admin ─────────────────────────────────────────────────────

    [Fact]
    public async Task Admin_product_list_page_after_the_last_is_empty_and_max_page_size_100_is_accepted()
    {
        using var admin = AdminClient();
        var category = await CreateCategoryAsync(admin);
        await CreateProductAsync(admin, category, $"Áo {UniqueToken()}");
        var first = await AdminPageAsync(admin, $"{_adminProducts}?page=1&pageSize=100");

        var beyond = await AdminPageAsync(admin, $"{_adminProducts}?page={first.TotalPages + 1}&pageSize=100");

        first.PageSize.ShouldBe(100);
        first.TotalPages.ShouldBe((first.TotalCount + 99) / 100);
        beyond.Items.ShouldBeEmpty();
        beyond.Page.ShouldBe(first.TotalPages + 1);
        beyond.TotalCount.ShouldBe(first.TotalCount);
        beyond.TotalPages.ShouldBe(first.TotalPages);
    }

    [Fact]
    public async Task Admin_product_list_last_page_holds_the_remainder()
    {
        using var admin = AdminClient();
        var category = await CreateCategoryAsync(admin);
        await CreateProductAsync(admin, category, $"Quần {UniqueToken()}");
        var probe = await AdminPageAsync(admin, $"{_adminProducts}?page=1&pageSize=1");
        // Chọn pageSize sao cho trang cuối KHÔNG đầy (dư ≥ 1) — luôn có vì TotalCount ≥ 1.
        var pageSize = probe.TotalCount + 1 > 100 ? 7 : probe.TotalCount + 1;
        if (probe.TotalCount % pageSize == 0)
        {
            pageSize++;
        }

        var meta = await AdminPageAsync(admin, $"{_adminProducts}?page=1&pageSize={pageSize}");
        var last = await AdminPageAsync(admin, $"{_adminProducts}?page={meta.TotalPages}&pageSize={pageSize}");

        meta.TotalPages.ShouldBe((meta.TotalCount + pageSize - 1) / pageSize);
        last.Items.Count.ShouldBe(meta.TotalCount - ((meta.TotalPages - 1) * pageSize));
    }

    [Fact]
    public async Task Soft_deleted_product_is_not_counted_in_admin_list_but_hidden_product_is()
    {
        using var admin = AdminClient();
        var category = await CreateCategoryAsync(admin);
        var before = (await AdminPageAsync(admin, $"{_adminProducts}?pageSize=1")).TotalCount;
        var hidden = await CreateProductAsync(admin, category, $"Ẩn {UniqueToken()}", isVisible: false);
        var deleted = await CreateProductAsync(admin, category, $"Xoá {UniqueToken()}");
        (await admin.DeleteAsync($"{_adminProducts}/{deleted}", _ct)).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        var after = await AdminPageAsync(admin, $"{_adminProducts}?pageSize=100");

        after.TotalCount.ShouldBe(before + 1);
        after.Items.Select(i => i.GetProperty("id").GetGuid()).ShouldContain(hidden);
        after.Items.Select(i => i.GetProperty("id").GetGuid()).ShouldNotContain(deleted);
    }

    [Fact]
    public async Task Admin_category_list_page_after_the_last_is_empty_and_max_page_size_100_is_accepted()
    {
        using var admin = AdminClient();
        await CreateCategoryAsync(admin);
        var first = await AdminPageAsync(admin, $"{_adminCategories}?page=1&pageSize=100");

        var beyond = await AdminPageAsync(admin, $"{_adminCategories}?page={first.TotalPages + 1}&pageSize=100");

        first.PageSize.ShouldBe(100);
        first.Items.Count.ShouldBe(Math.Min(first.TotalCount, 100));
        beyond.Items.ShouldBeEmpty();
        beyond.TotalCount.ShouldBe(first.TotalCount);
    }

    // ── Helpers ─────────────────────────────────────────────────────────────────────────────────

    private static string UniqueToken() => Guid.NewGuid().ToString("N")[..12];

    private HttpClient AdminClient()
    {
        var tokens = fixture.Api.Services.GetRequiredService<ITokenService>();
        var token = tokens.CreateAccessToken(new AuthenticatedUser(Guid.CreateVersion7(), "admin-g3@test.local", "Admin", ["Admin"]));
        var client = fixture.Api.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token.Token);
        return client;
    }

    private async Task<Guid> CreateCategoryAsync(HttpClient admin)
    {
        using var response = await admin.PostAsJsonAsync(_adminCategories, new { name = $"Danh mục {UniqueToken()}" }, _ct);
        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        return (await response.Content.ReadFromJsonAsync<JsonElement>(_ct)).GetProperty("id").GetGuid();
    }

    private async Task<Guid> CreateProductAsync(HttpClient admin, Guid categoryId, string name, bool isVisible = true)
    {
        using var response = await admin.PostAsJsonAsync(_adminProducts, new { name, price = 120_000, categoryId, isVisible }, _ct);
        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        return (await response.Content.ReadFromJsonAsync<JsonElement>(_ct)).GetProperty("id").GetGuid();
    }

    private async Task<string> UploadAsync(HttpClient admin, Guid productId, byte[] bytes, string fileName, string contentType)
    {
        using var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        using var form = new MultipartFormDataContent { { file, "file", fileName } };
        using var response = await admin.PostAsync($"{_adminProducts}/{productId}/image", form, _ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var url = (await response.Content.ReadFromJsonAsync<JsonElement>(_ct)).ImageUrl();
        url.ShouldNotBeNull();
        return url;
    }

    private async Task<List<Guid>> ListIdsAsync(HttpClient client, string url)
    {
        var page = await client.GetFromJsonAsync<JsonElement>(url, _ct);
        return [.. page.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("id").GetGuid())];
    }

    private async Task<JsonElement> PublicDetailAsync(HttpClient client, Guid productId) =>
        await client.GetFromJsonAsync<JsonElement>($"/api/v1/products/{productId}", _ct);

    private async Task<JsonElement> PublicListItemAsync(HttpClient client, Guid categoryId, Guid productId)
    {
        var page = await client.GetFromJsonAsync<JsonElement>($"/api/v1/products?categoryId={categoryId}", _ct);
        return page.GetProperty("items").EnumerateArray().Single(i => i.GetProperty("id").GetGuid() == productId);
    }

    private async Task<PageJson> AdminPageAsync(HttpClient admin, string url)
    {
        using var response = await admin.GetAsync(url, _ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, url);
        return (await response.Content.ReadFromJsonAsync<PageJson>(_ct))!;
    }

    private sealed record PageJson(List<JsonElement> Items, int Page, int PageSize, int TotalCount, int TotalPages);
}

internal static class G3JsonExtensions
{
    /// <summary>API bỏ thuộc tính null khỏi JSON — vắng mặt hay <c>null</c> đều nghĩa là "chưa có ảnh".</summary>
    public static string? ImageUrl(this JsonElement element) =>
        element.TryGetProperty("imageUrl", out var url) && url.ValueKind == JsonValueKind.String ? url.GetString() : null;
}
