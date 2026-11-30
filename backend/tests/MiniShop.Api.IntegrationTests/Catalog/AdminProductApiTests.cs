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
using MiniShop.Infrastructure.Persistence;

namespace MiniShop.Api.IntegrationTests.Catalog;

/// <summary>
/// T3.4 — Admin CRUD sản phẩm, ẩn/hiện, upload ảnh (F16) qua HTTP thật + PostgreSQL + Redis thật (HybridCache L1+L2).
/// Mỗi test tự tạo danh mục/sản phẩm tên ngẫu nhiên nên không phụ thuộc seed hay thứ tự chạy. Kho file của host trỏ vào
/// thư mục tạm riêng (<see cref="Api.ApiFactory.UploadsRoot"/>).
/// </summary>
public sealed class AdminProductApiTests(CatalogCacheFixture fixture) : IClassFixture<CatalogCacheFixture>
{
    private const string _base = "/api/v1/admin/products";

    /// <summary>PNG 1×1 hợp lệ (ảnh thật, mở được bằng mọi trình xem ảnh).</summary>
    private static readonly byte[] _png = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==");

    private static readonly byte[] _jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, .. "JFIF"u8, 0x00, 0x01, 0x01, 0x00, 0xFF, 0xD9];

    private static readonly byte[] _webp = [.. "RIFF"u8, 0x1A, 0x00, 0x00, 0x00, .. "WEBPVP8L"u8, 0x0D, 0x00, 0x00, 0x00, 0x2F, 0x00, 0x00, 0x00, 0x10, 0x07, 0x10, 0x11, 0x11, 0x88, 0x88, 0xFE, 0x07, 0x00];

    /// <summary>Đầu file PE/EXE của Windows ("MZ" + DOS stub).</summary>
    private static readonly byte[] _exe = [0x4D, 0x5A, 0x90, 0x00, 0x03, 0x00, 0x00, 0x00, .. "This program cannot be run in DOS mode."u8];

    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    // ── Tạo ─────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Create_returns_201_with_location_and_version()
    {
        using var client = AdminClient();
        var category = await CreateCategoryAsync(client);
        var name = $"Áo khoác {UniqueToken()}";

        using var response = await client.PostAsJsonAsync(
            _base, new { name = $"  {name}  ", description = "  Gió  ", price = 450_000, categoryId = category }, _ct);

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        var created = (await response.Content.ReadFromJsonAsync<AdminProductJson>(_ct))!;
        created.Name.ShouldBe(name);
        created.Description.ShouldBe("Gió");
        created.Price.ShouldBe(450_000m);
        created.CategoryId.ShouldBe(category);
        created.CategoryName.ShouldStartWith("Danh mục ");
        created.IsVisible.ShouldBeTrue();
        created.ImageUrl.ShouldBeNull();
        created.Version.ShouldNotBe(0u);
        response.Headers.Location!.OriginalString.ShouldBe($"{_base}/{created.Id}");

        var fetched = await client.GetFromJsonAsync<AdminProductJson>(response.Headers.Location, _ct);
        fetched!.Id.ShouldBe(created.Id);
        fetched.Version.ShouldBe(created.Version);
    }

    [Fact]
    public async Task Created_visible_product_shows_up_in_public_list_immediately()
    {
        using var client = AdminClient();
        using var anonymous = fixture.Api.CreateClient();
        var category = await CreateCategoryAsync(client);
        (await PublicListAsync(anonymous, category)).ShouldBeEmpty(); // làm nóng cache public

        var product = await CreateProductAsync(client, category);

        (await PublicListAsync(anonymous, category)).ShouldContain(p => p.Id == product.Id);
    }

    [Fact]
    public async Task Create_with_unknown_category_returns_400_on_category_field_not_500()
    {
        using var client = AdminClient();

        using var response = await client.PostAsJsonAsync(
            _base, new { name = "Áo", price = 100_000, categoryId = Guid.NewGuid() }, _ct);

        var problem = await ShouldBeProblemAsync(response, HttpStatusCode.BadRequest);
        problem.GetProperty("errors").GetProperty("categoryId")[0].GetString()
            .ShouldBe("Danh mục không tồn tại. Vui lòng chọn danh mục khác.");
    }

    [Fact]
    public async Task Category_deleted_after_the_existence_check_still_returns_400_not_500()
    {
        // Đường đua tất định: repository "mù" nói danh mục có tồn tại → chỉ còn khoá ngoại chặn khi lưu.
        await using var blind = WithCategoryExistenceAlwaysTrue();
        using var client = AdminClient(blind);

        using var response = await client.PostAsJsonAsync(
            _base, new { name = "Áo", price = 100_000, categoryId = Guid.NewGuid() }, _ct);

        var problem = await ShouldBeProblemAsync(response, HttpStatusCode.BadRequest);
        problem.GetProperty("errors").GetProperty("categoryId").GetArrayLength().ShouldBe(1);
    }

    [Theory]
    [InlineData("", 100_000, "name", "Vui lòng nhập tên sản phẩm.")]
    [InlineData("Áo", 0, "price", "Giá phải lớn hơn 0.")]
    [InlineData("Áo", -1, "price", "Giá phải lớn hơn 0.")]
    [InlineData("Áo", 1000.5, "price", "Giá phải là số nguyên đồng (VND không có số lẻ).")]
    [InlineData("Áo", 1_000_000_001, "price", "Giá tối đa 1.000.000.000 ₫.")]
    public async Task Create_with_invalid_data_returns_400_with_field_error(string name, double price, string field, string message)
    {
        using var client = AdminClient();
        var category = await CreateCategoryAsync(client);

        using var response = await client.PostAsJsonAsync(_base, new { name, price, categoryId = category }, _ct);

        var problem = await ShouldBeProblemAsync(response, HttpStatusCode.BadRequest);
        var errors = problem.GetProperty("errors");
        errors.EnumerateObject().Select(e => e.Name).ShouldBe([field]);
        errors.GetProperty(field)[0].GetString().ShouldBe(message);
    }

    [Fact]
    public async Task Create_with_too_long_name_or_description_returns_400()
    {
        using var client = AdminClient();
        var category = await CreateCategoryAsync(client);

        using var response = await client.PostAsJsonAsync(_base, new
        {
            name = new string('x', Product.NameMaxLength + 1),
            description = new string('y', Product.DescriptionMaxLength + 1),
            price = 1,
            categoryId = category,
        }, _ct);

        var problem = await ShouldBeProblemAsync(response, HttpStatusCode.BadRequest);
        problem.GetProperty("errors").EnumerateObject().Select(e => e.Name).ShouldBe(["name", "description"], ignoreOrder: true);
    }

    // ── Ẩn/hiện + admin list ────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Hidden_product_disappears_from_public_at_once_but_stays_in_admin_list()
    {
        using var client = AdminClient();
        using var anonymous = fixture.Api.CreateClient();
        var category = await CreateCategoryAsync(client);
        var product = await CreateProductAsync(client, category);
        (await PublicListAsync(anonymous, category)).ShouldContain(p => p.Id == product.Id); // vào cache public
        (await anonymous.GetAsync($"/api/v1/products/{product.Id}", _ct)).StatusCode.ShouldBe(HttpStatusCode.OK);

        using var hide = await client.PostAsJsonAsync($"{_base}/{product.Id}/visibility", new { isVisible = false }, _ct);

        hide.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await PublicListAsync(anonymous, category)).ShouldBeEmpty();
        (await anonymous.GetAsync($"/api/v1/products/{product.Id}", _ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);

        var adminList = await AdminListAsync(client, page: 1, pageSize: 100);
        adminList.Items.ShouldContain(p => p.Id == product.Id && !p.IsVisible);
        (await client.GetFromJsonAsync<AdminProductJson>($"{_base}/{product.Id}", _ct))!.IsVisible.ShouldBeFalse();

        using var show = await client.PostAsJsonAsync($"{_base}/{product.Id}/visibility", new { isVisible = true }, _ct);

        show.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await PublicListAsync(anonymous, category)).ShouldContain(p => p.Id == product.Id);
    }

    [Fact]
    public async Task Product_created_hidden_is_only_visible_to_admin()
    {
        using var client = AdminClient();
        using var anonymous = fixture.Api.CreateClient();
        var category = await CreateCategoryAsync(client);

        var product = await CreateProductAsync(client, category, isVisible: false);

        product.IsVisible.ShouldBeFalse();
        (await PublicListAsync(anonymous, category)).ShouldBeEmpty();
        (await anonymous.GetAsync($"/api/v1/products/{product.Id}", _ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await AdminListAsync(client, 1, 100)).Items.ShouldContain(p => p.Id == product.Id);
    }

    [Fact]
    public async Task Admin_list_is_paginated_newest_first_and_counts_hidden_products()
    {
        using var client = AdminClient();
        var category = await CreateCategoryAsync(client);
        var older = await CreateProductAsync(client, category, isVisible: false);
        var newest = await CreateProductAsync(client, category);
        // Ghim created_at (như AdminOrdersApiTests): created_at lấy từ đồng hồ hệ thống, mà đồng hồ VM Colima có lúc bị
        // chỉnh lùi vài chục ms giữa hai test → SP của test TRƯỚC (cùng DB fixture) có created_at lớn hơn và chen lên
        // trang 1 (cổng G5: 1/15 lượt, Id v7 của SP test trước lớn hơn Id `newest` 75 ms). Hai SP này phải đứng đầu.
        await using (var scope = fixture.Api.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.Database.ExecuteSqlAsync(
                $"UPDATE products SET created_at = '2099-01-01T00:00:00Z' WHERE id = {older.Id}", _ct);
            await db.Database.ExecuteSqlAsync(
                $"UPDATE products SET created_at = '2099-01-02T00:00:00Z' WHERE id = {newest.Id}", _ct);
        }

        var page1 = await AdminListAsync(client, page: 1, pageSize: 1);
        var page2 = await AdminListAsync(client, page: 2, pageSize: 1);

        page1.Items.Single().Id.ShouldBe(newest.Id);
        page2.Items.Single().Id.ShouldBe(older.Id);
        page1.PageSize.ShouldBe(1);
        page1.TotalCount.ShouldBe(await CountProductsAsync(includeHidden: true));
        page1.TotalCount.ShouldBeGreaterThan(await CountProductsAsync(includeHidden: false));
        page1.TotalPages.ShouldBe(page1.TotalCount);

        var defaultPage = await AdminListAsync(client);
        defaultPage.PageSize.ShouldBe(20);
    }

    [Theory]
    [InlineData("page=0")]
    [InlineData("pageSize=0")]
    [InlineData("pageSize=101")]
    public async Task Admin_list_with_invalid_paging_returns_400(string query)
    {
        using var client = AdminClient();

        using var response = await client.GetAsync($"{_base}?{query}", _ct);

        await ShouldBeProblemAsync(response, HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Visibility_of_unknown_product_returns_404()
    {
        using var client = AdminClient();

        using var response = await client.PostAsJsonAsync($"{_base}/{Guid.NewGuid()}/visibility", new { isVisible = true }, _ct);

        await ShouldBeProblemAsync(response, HttpStatusCode.NotFound);
    }

    // ── Sửa + concurrency xmin ──────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Update_changes_details_returns_new_version_and_refreshes_public_cache()
    {
        using var client = AdminClient();
        using var anonymous = fixture.Api.CreateClient();
        var category = await CreateCategoryAsync(client);
        var otherCategory = await CreateCategoryAsync(client);
        var product = await CreateProductAsync(client, category);
        await anonymous.GetFromJsonAsync<JsonElement>($"/api/v1/products/{product.Id}", _ct); // vào cache public

        var newName = $"Đổi tên {UniqueToken()}";
        using var response = await client.PutAsJsonAsync($"{_base}/{product.Id}", new
        {
            name = newName,
            description = (string?)null,
            price = 99_000,
            categoryId = otherCategory,
            version = product.Version,
        }, _ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var updated = (await response.Content.ReadFromJsonAsync<AdminProductJson>(_ct))!;
        updated.Name.ShouldBe(newName);
        updated.Description.ShouldBeNull();
        updated.Price.ShouldBe(99_000m);
        updated.CategoryId.ShouldBe(otherCategory);
        updated.Version.ShouldNotBe(product.Version);
        updated.UpdatedAt.ShouldNotBeNull();

        var publicDetail = await anonymous.GetFromJsonAsync<JsonElement>($"/api/v1/products/{product.Id}", _ct);
        publicDetail.GetProperty("name").GetString().ShouldBe(newName);
        publicDetail.GetProperty("price").GetDecimal().ShouldBe(99_000m);
        (await PublicListAsync(anonymous, category)).ShouldBeEmpty();
        (await PublicListAsync(anonymous, otherCategory)).ShouldContain(p => p.Id == product.Id);
    }

    [Fact]
    public async Task Update_with_stale_version_returns_409_and_keeps_the_first_write()
    {
        using var client = AdminClient();
        var category = await CreateCategoryAsync(client);
        var product = await CreateProductAsync(client, category);

        // Admin A và B cùng mở sản phẩm (cùng version). A lưu trước.
        using var first = await client.PutAsJsonAsync($"{_base}/{product.Id}",
            UpdateBody("Bản của A", 111_000, category, product.Version), _ct);
        first.StatusCode.ShouldBe(HttpStatusCode.OK);

        using var second = await client.PutAsJsonAsync($"{_base}/{product.Id}",
            UpdateBody("Bản của B", 222_000, category, product.Version), _ct);

        var problem = await ShouldBeProblemAsync(second, HttpStatusCode.Conflict);
        problem.GetProperty("code").GetString().ShouldBe("concurrency_conflict");
        var current = (await client.GetFromJsonAsync<AdminProductJson>($"{_base}/{product.Id}", _ct))!;
        current.Name.ShouldBe("Bản của A");
        current.Price.ShouldBe(111_000m);

        // Tải lại (version mới) rồi lưu → được.
        using var retry = await client.PutAsJsonAsync($"{_base}/{product.Id}",
            UpdateBody("Bản của B", 222_000, category, current.Version), _ct);
        retry.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Hiding_a_product_changes_its_version_so_an_open_edit_form_gets_409()
    {
        using var client = AdminClient();
        var category = await CreateCategoryAsync(client);
        var product = await CreateProductAsync(client, category);

        (await client.PostAsJsonAsync($"{_base}/{product.Id}/visibility", new { isVisible = false }, _ct))
            .StatusCode.ShouldBe(HttpStatusCode.NoContent);
        using var response = await client.PutAsJsonAsync($"{_base}/{product.Id}",
            UpdateBody("Sửa sau khi bị ẩn", 1_000, category, product.Version), _ct);

        (await ShouldBeProblemAsync(response, HttpStatusCode.Conflict)).GetProperty("code").GetString()
            .ShouldBe("concurrency_conflict");
    }

    [Fact]
    public async Task Update_to_unknown_category_returns_400_and_unknown_product_returns_404()
    {
        using var client = AdminClient();
        var category = await CreateCategoryAsync(client);
        var product = await CreateProductAsync(client, category);

        using var badCategory = await client.PutAsJsonAsync($"{_base}/{product.Id}",
            UpdateBody("Áo", 1_000, Guid.NewGuid(), product.Version), _ct);
        using var unknown = await client.PutAsJsonAsync($"{_base}/{Guid.NewGuid()}",
            UpdateBody("Áo", 1_000, category, product.Version), _ct);

        (await ShouldBeProblemAsync(badCategory, HttpStatusCode.BadRequest)).GetProperty("errors")
            .GetProperty("categoryId").GetArrayLength().ShouldBe(1);
        await ShouldBeProblemAsync(unknown, HttpStatusCode.NotFound);
    }

    // ── Xoá mềm ─────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Delete_soft_deletes_product_everywhere_and_later_calls_return_404()
    {
        using var client = AdminClient();
        using var anonymous = fixture.Api.CreateClient();
        var category = await CreateCategoryAsync(client);
        var product = await CreateProductAsync(client, category);
        (await PublicListAsync(anonymous, category)).ShouldNotBeEmpty();

        using var delete = await client.DeleteAsync($"{_base}/{product.Id}", _ct);

        delete.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await PublicListAsync(anonymous, category)).ShouldBeEmpty();
        (await anonymous.GetAsync($"/api/v1/products/{product.Id}", _ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await client.GetAsync($"{_base}/{product.Id}", _ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await AdminListAsync(client, 1, 100)).Items.ShouldNotContain(p => p.Id == product.Id);
        (await client.DeleteAsync($"{_base}/{product.Id}", _ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await client.PostAsJsonAsync($"{_base}/{product.Id}/visibility", new { isVisible = true }, _ct))
            .StatusCode.ShouldBe(HttpStatusCode.NotFound);

        // Bản ghi vẫn còn (xoá mềm), đã ẩn.
        await using var scope = fixture.Api.Services.CreateAsyncScope();
        var row = await scope.ServiceProvider.GetRequiredService<AppDbContext>().Products
            .IgnoreQueryFilters([QueryFilters.SoftDelete]).AsNoTracking().SingleAsync(p => p.Id == product.Id, _ct);
        row.IsDeleted.ShouldBeTrue();
        row.IsVisible.ShouldBeFalse();
    }

    // ── Upload ảnh ──────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Uploaded_real_image_is_served_from_its_static_url()
    {
        using var client = AdminClient();
        using var anonymous = fixture.Api.CreateClient();
        var category = await CreateCategoryAsync(client);
        var product = await CreateProductAsync(client, category);

        using var response = await UploadAsync(client, product.Id, _png, "anh-goc.png", "image/png");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var updated = (await response.Content.ReadFromJsonAsync<AdminProductJson>(_ct))!;
        updated.ImageUrl.ShouldNotBeNull();
        updated.ImageUrl.ShouldMatch("^/uploads/products/[0-9a-f]{32}\\.png$"); // tên GUID, không dùng tên client
        updated.Version.ShouldNotBe(product.Version);

        using var image = await anonymous.GetAsync(updated.ImageUrl, _ct); // không cần token
        image.StatusCode.ShouldBe(HttpStatusCode.OK);
        image.Content.Headers.ContentType!.MediaType.ShouldBe("image/png");
        image.Headers.GetValues("X-Content-Type-Options").ShouldBe(["nosniff"]);
        image.Headers.CacheControl!.ToString().ShouldContain("immutable");
        (await image.Content.ReadAsByteArrayAsync(_ct)).ShouldBe(_png);

        var publicDetail = await anonymous.GetFromJsonAsync<JsonElement>($"/api/v1/products/{product.Id}", _ct);
        publicDetail.GetProperty("imageUrl").GetString().ShouldBe(updated.ImageUrl);
    }

    [Theory]
    [InlineData("jpeg", ".jpg", "image/jpeg")]
    [InlineData("webp", ".webp", "image/webp")]
    public async Task Upload_accepts_jpeg_and_webp_by_content(string kind, string extension, string mediaType)
    {
        using var client = AdminClient();
        var category = await CreateCategoryAsync(client);
        var product = await CreateProductAsync(client, category);
        var bytes = kind == "jpeg" ? _jpeg : _webp;

        // Tên và Content-Type cố ý sai: server chỉ tin magic bytes.
        using var response = await UploadAsync(client, product.Id, bytes, "anh.png", "application/octet-stream");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var updated = (await response.Content.ReadFromJsonAsync<AdminProductJson>(_ct))!;
        updated.ImageUrl!.ShouldEndWith(extension);
        using var image = await fixture.Api.CreateClient().GetAsync(updated.ImageUrl, _ct);
        image.Content.Headers.ContentType!.MediaType.ShouldBe(mediaType);
    }

    [Fact]
    public async Task Exe_renamed_to_jpg_is_rejected_with_400_and_nothing_is_stored()
    {
        using var client = AdminClient();
        var category = await CreateCategoryAsync(client);
        var product = await CreateProductAsync(client, category);
        var filesBefore = StoredProductFiles();

        using var response = await UploadAsync(client, product.Id, _exe, "anh-dep.jpg", "image/jpeg");

        var problem = await ShouldBeProblemAsync(response, HttpStatusCode.BadRequest);
        problem.GetProperty("errors").GetProperty("file")[0].GetString().ShouldBe("Chỉ nhận ảnh JPEG, PNG hoặc WebP.");
        StoredProductFiles().ShouldBe(filesBefore);
        (await client.GetFromJsonAsync<AdminProductJson>($"{_base}/{product.Id}", _ct))!.ImageUrl.ShouldBeNull();
    }

    [Theory]
    [InlineData("svg")]
    [InlineData("gif")]
    [InlineData("riff-wave")]
    [InlineData("truncated-png")]
    public async Task Other_formats_are_rejected_with_400(string kind)
    {
        using var client = AdminClient();
        var category = await CreateCategoryAsync(client);
        var product = await CreateProductAsync(client, category);
        byte[] bytes = kind switch
        {
            "svg" => "<svg xmlns=\"http://www.w3.org/2000/svg\"><script>alert(1)</script></svg>"u8.ToArray(),
            "gif" => "GIF89a\u0001\u0000\u0001\u0000"u8.ToArray(),
            "riff-wave" => [.. "RIFF"u8, 0x24, 0x00, 0x00, 0x00, .. "WAVEfmt "u8],
            _ => _png[..4],
        };

        using var response = await UploadAsync(client, product.Id, bytes, "anh.jpg", "image/jpeg");

        (await ShouldBeProblemAsync(response, HttpStatusCode.BadRequest)).GetProperty("errors").GetProperty("file")
            .GetArrayLength().ShouldBe(1);
    }

    [Fact]
    public async Task Image_over_2_mb_is_rejected_with_400_but_exactly_2_mb_is_accepted()
    {
        using var client = AdminClient();
        var category = await CreateCategoryAsync(client);
        var product = await CreateProductAsync(client, category);
        const int limit = 2 * 1024 * 1024;

        using var tooLarge = await UploadAsync(client, product.Id, PaddedJpeg(limit + 1), "lon.jpg", "image/jpeg");
        using var exact = await UploadAsync(client, product.Id, PaddedJpeg(limit), "vua.jpg", "image/jpeg");

        (await ShouldBeProblemAsync(tooLarge, HttpStatusCode.BadRequest)).GetProperty("errors").GetProperty("file")[0]
            .GetString().ShouldBe("Ảnh tối đa 2 MB.");
        exact.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Upload_without_file_returns_400_on_file_field()
    {
        using var client = AdminClient();
        var category = await CreateCategoryAsync(client);
        var product = await CreateProductAsync(client, category);
        using var form = new MultipartFormDataContent { { new StringContent("x"), "other" } };

        using var response = await client.PostAsync($"{_base}/{product.Id}/image", form, _ct);

        (await ShouldBeProblemAsync(response, HttpStatusCode.BadRequest)).GetProperty("errors").GetProperty("file")[0]
            .GetString().ShouldBe("Vui lòng chọn ảnh.");
    }

    [Fact]
    public async Task Replacing_image_deletes_the_old_file()
    {
        using var client = AdminClient();
        using var anonymous = fixture.Api.CreateClient();
        var category = await CreateCategoryAsync(client);
        var product = await CreateProductAsync(client, category);

        using var first = await UploadAsync(client, product.Id, _png, "a.png", "image/png");
        var firstUrl = (await first.Content.ReadFromJsonAsync<AdminProductJson>(_ct))!.ImageUrl!;
        using var second = await UploadAsync(client, product.Id, _jpeg, "b.jpg", "image/jpeg");
        var secondUrl = (await second.Content.ReadFromJsonAsync<AdminProductJson>(_ct))!.ImageUrl!;

        secondUrl.ShouldNotBe(firstUrl);
        (await anonymous.GetAsync(firstUrl, _ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await anonymous.GetAsync(secondUrl, _ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        File.Exists(Path.Combine(fixture.Api.UploadsRoot, firstUrl["/uploads/".Length..])).ShouldBeFalse();
    }

    [Fact]
    public async Task Upload_to_unknown_product_returns_404_and_stores_nothing()
    {
        using var client = AdminClient();
        var filesBefore = StoredProductFiles();

        using var response = await UploadAsync(client, Guid.NewGuid(), _png, "a.png", "image/png");

        await ShouldBeProblemAsync(response, HttpStatusCode.NotFound);
        StoredProductFiles().ShouldBe(filesBefore);
    }

    [Fact]
    public async Task Static_uploads_do_not_serve_non_image_files()
    {
        Directory.CreateDirectory(Path.Combine(fixture.Api.UploadsRoot, "products"));
        await File.WriteAllTextAsync(Path.Combine(fixture.Api.UploadsRoot, "products", "lot.html"), "<script>1</script>", _ct);
        using var anonymous = fixture.Api.CreateClient();

        using var response = await anonymous.GetAsync("/uploads/products/lot.html", _ct);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    // ── Phân quyền ──────────────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("GET", _base)]
    [InlineData("GET", _base + "/00000000-0000-0000-0000-000000000001")]
    [InlineData("POST", _base)]
    [InlineData("PUT", _base + "/00000000-0000-0000-0000-000000000001")]
    [InlineData("POST", _base + "/00000000-0000-0000-0000-000000000001/visibility")]
    [InlineData("POST", _base + "/00000000-0000-0000-0000-000000000001/image")]
    [InlineData("DELETE", _base + "/00000000-0000-0000-0000-000000000001")]
    public async Task Admin_product_endpoints_reject_anonymous_with_401_and_customer_with_403(string method, string url)
    {
        using var anonymous = fixture.Api.CreateClient();
        using var customer = ClientWithRole("Customer");

        using var noToken = await anonymous.SendAsync(new HttpRequestMessage(new HttpMethod(method), url), _ct);
        using var wrongRole = await customer.SendAsync(new HttpRequestMessage(new HttpMethod(method), url), _ct);

        noToken.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        wrongRole.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    // ── OpenAPI (contract cho FE) ───────────────────────────────────────────────────────────────

    [Fact]
    public async Task OpenApi_describes_upload_as_multipart_and_product_dto_with_version()
    {
        using var client = fixture.Api.CreateClient();

        var document = await client.GetFromJsonAsync<JsonElement>("/openapi/v1.json", _ct);

        var upload = document.GetProperty("paths").GetProperty("/api/v1/admin/products/{id}/image").GetProperty("post");
        upload.GetProperty("operationId").GetString().ShouldBe("UploadProductImage");
        upload.GetProperty("requestBody").GetProperty("content").TryGetProperty("multipart/form-data", out _).ShouldBeTrue();
        upload.GetProperty("tags")[0].GetString().ShouldBe("AdminProducts");
        var dto = document.GetProperty("components").GetProperty("schemas").GetProperty("AdminProductDto");
        dto.GetProperty("properties").EnumerateObject().Select(p => p.Name).ShouldBe(
            ["id", "name", "description", "price", "imageUrl", "categoryId", "categoryName", "isVisible", "version", "createdAt", "updatedAt"],
            ignoreOrder: true);
    }

    // ── Helpers ─────────────────────────────────────────────────────────────────────────────────

    private static object UpdateBody(string name, decimal price, Guid categoryId, uint version) =>
        new { name, description = "Mô tả", price, categoryId, version };

    private static byte[] PaddedJpeg(int length)
    {
        var bytes = new byte[length];
        _jpeg.CopyTo(bytes, 0);
        return bytes;
    }

    private static string UniqueToken() => Guid.NewGuid().ToString("N")[..12];

    private string[] StoredProductFiles()
    {
        var folder = Path.Combine(fixture.Api.UploadsRoot, "products");
        return Directory.Exists(folder) ? [.. Directory.GetFiles(folder).Order(StringComparer.Ordinal)] : [];
    }

    private async Task<HttpResponseMessage> UploadAsync(HttpClient client, Guid productId, byte[] bytes, string fileName, string contentType)
    {
        using var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        using var form = new MultipartFormDataContent { { file, "file", fileName } };
        return await client.PostAsync($"{_base}/{productId}/image", form, _ct);
    }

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

    /// <summary>Host cùng DB/Redis nhưng <see cref="ICategoryRepository.ExistsAsync"/> luôn trả true.</summary>
    private WebApplicationFactory<Program> WithCategoryExistenceAlwaysTrue() => fixture.Api.WithWebHostBuilder(builder =>
        builder.ConfigureTestServices(services =>
        {
            var original = services.Single(d => d.ServiceType == typeof(ICategoryRepository)).ImplementationType!;
            services.AddScoped(original);
            services.AddScoped<ICategoryRepository>(sp => new AlwaysExistingCategories((ICategoryRepository)sp.GetRequiredService(original)));
        }));

    private async Task<Guid> CreateCategoryAsync(HttpClient client)
    {
        using var response = await client.PostAsJsonAsync("/api/v1/admin/categories", new { name = $"Danh mục {UniqueToken()}" }, _ct);
        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        return (await response.Content.ReadFromJsonAsync<JsonElement>(_ct)).GetProperty("id").GetGuid();
    }

    private async Task<AdminProductJson> CreateProductAsync(HttpClient client, Guid categoryId, bool isVisible = true)
    {
        using var response = await client.PostAsJsonAsync(
            _base, new { name = $"Sản phẩm {UniqueToken()}", price = 150_000, categoryId, isVisible }, _ct);
        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        return (await response.Content.ReadFromJsonAsync<AdminProductJson>(_ct))!;
    }

    private async Task<AdminPageJson> AdminListAsync(HttpClient client, int? page = null, int? pageSize = null)
    {
        var query = page is null ? string.Empty : $"?page={page}&pageSize={pageSize}";
        return (await client.GetFromJsonAsync<AdminPageJson>(_base + query, _ct))!;
    }

    private async Task<List<PublicProductJson>> PublicListAsync(HttpClient client, Guid categoryId) =>
        (await client.GetFromJsonAsync<PublicPageJson>($"/api/v1/products?categoryId={categoryId}", _ct))!.Items;

    private async Task<int> CountProductsAsync(bool includeHidden)
    {
        await using var scope = fixture.Api.Services.CreateAsyncScope();
        var products = scope.ServiceProvider.GetRequiredService<AppDbContext>().Products.AsNoTracking();
        return includeHidden ? await products.CountAsync(_ct) : await products.CountAsync(p => p.IsVisible, _ct);
    }

    private async Task<JsonElement> ShouldBeProblemAsync(HttpResponseMessage response, HttpStatusCode status)
    {
        response.StatusCode.ShouldBe(status);
        response.Content.Headers.ContentType!.MediaType.ShouldBe("application/problem+json");
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(_ct);
        problem.GetProperty("status").GetInt32().ShouldBe((int)status);
        return problem;
    }

    private sealed record AdminProductJson(
        Guid Id,
        string Name,
        string? Description,
        decimal Price,
        string? ImageUrl,
        Guid CategoryId,
        string CategoryName,
        bool IsVisible,
        uint Version,
        DateTimeOffset CreatedAt,
        DateTimeOffset? UpdatedAt);

    private sealed record AdminPageJson(List<AdminProductJson> Items, int Page, int PageSize, int TotalCount, int TotalPages);

    private sealed record PublicProductJson(Guid Id, string Name);

    private sealed record PublicPageJson(List<PublicProductJson> Items);

    private sealed class AlwaysExistingCategories(ICategoryRepository inner) : ICategoryRepository
    {
        public Task<Category?> GetByIdAsync(Guid id, CancellationToken cancellationToken) => inner.GetByIdAsync(id, cancellationToken);

        public Task<bool> ExistsAsync(Guid id, CancellationToken cancellationToken) => Task.FromResult(true);

        public Task<bool> NameExistsAsync(string name, Guid? excludeId, CancellationToken cancellationToken) =>
            inner.NameExistsAsync(name, excludeId, cancellationToken);

        public Task<CategoryProductUsage> CountProductsAsync(Guid categoryId, CancellationToken cancellationToken) =>
            inner.CountProductsAsync(categoryId, cancellationToken);

        public void Add(Category category) => inner.Add(category);

        public void Remove(Category category) => inner.Remove(category);
    }
}
