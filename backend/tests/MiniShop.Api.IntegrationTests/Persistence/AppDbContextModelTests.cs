using Microsoft.EntityFrameworkCore;
using MiniShop.Infrastructure.Persistence;

namespace MiniShop.Api.IntegrationTests.Persistence;

/// <summary>
/// Kiểm model EF Core dựng được và DDL sinh ra đúng ý đồ (không cần kết nối DB:
/// <c>GenerateCreateScript</c> chỉ dùng model + provider Npgsql).
/// </summary>
public sealed class AppDbContextModelTests
{
    private static readonly string _ddl = CreateScript();

    [Theory]
    [InlineData("CREATE TABLE categories")]
    [InlineData("CREATE TABLE products")]
    [InlineData("CREATE TABLE orders")]
    [InlineData("CREATE TABLE order_items")]
    [InlineData("CREATE TABLE asp_net_users")]
    public void Tables_use_snake_case_names(string fragment) => _ddl.ShouldContain(fragment);

    [Theory]
    [InlineData("price numeric(18,0) NOT NULL")]
    [InlineData("total numeric(18,0) NOT NULL")]
    [InlineData("unit_price numeric(18,0) NOT NULL")]
    public void Money_maps_to_numeric_18_0(string fragment) => _ddl.ShouldContain(fragment);

    [Theory]
    [InlineData("shipping_recipient_name character varying(100) NOT NULL")]
    [InlineData("shipping_phone character varying(16) NOT NULL")]
    [InlineData("shipping_address character varying(500) NOT NULL")]
    public void Shipping_info_columns_are_prefixed(string fragment) => _ddl.ShouldContain(fragment);

    [Fact]
    public void Xmin_concurrency_token_is_system_column_not_created() =>
        _ddl.ShouldNotContain("xmin");

    [Fact]
    public void Order_items_cascade_with_order_and_have_no_fk_to_products()
    {
        _ddl.ShouldContain("REFERENCES orders (id) ON DELETE CASCADE");
        _ddl.ShouldNotContain("FOREIGN KEY (product_id)");
    }

    [Fact]
    public void Product_name_search_uses_trigram_gin_index()
    {
        // ILIKE '%từ khoá%' không dùng được B-tree; GIN + pg_trgm thì dùng được (T3.1).
        _ddl.ShouldContain("CREATE EXTENSION IF NOT EXISTS pg_trgm");
        _ddl.ShouldContain("CREATE INDEX ix_products_name ON products USING gin (name gin_trgm_ops)");
    }

    [Fact]
    public void Category_name_is_unique_case_insensitively()
    {
        // "Áo" và "áo" là một danh mục; index là chốt chặn khi hai request chạy đua (T3.3).
        _ddl.ShouldContain("CREATE COLLATION case_insensitive (LOCALE = 'und-u-ks-level2',");
        _ddl.ShouldContain("CREATE UNIQUE INDEX ix_categories_name ON categories (name COLLATE case_insensitive)");
    }

    [Fact]
    public void Migrations_are_in_sync_with_model()
    {
        using var db = CreateContext();

        db.Database.HasPendingModelChanges().ShouldBeFalse("Model đổi mà chưa tạo migration mới.");
    }

    [Fact]
    public void Products_soft_delete_filter_is_named()
    {
        using var db = CreateContext();
        var product = db.Model.FindEntityType(typeof(Domain.Catalog.Product))!;

        product.GetDeclaredQueryFilters().Select(f => f.Key).ShouldContain(QueryFilters.SoftDelete);
    }

    private static AppDbContext CreateContext() => new(new DbContextOptionsBuilder<AppDbContext>()
        .UseNpgsql("Host=localhost;Database=model_only")
        .Options);

    private static string CreateScript()
    {
        using var db = CreateContext();
        return db.Database.GenerateCreateScript();
    }
}
