using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using MiniShop.Infrastructure.Persistence;

namespace MiniShop.Api.IntegrationTests.Persistence;

/// <summary>
/// Helper <see cref="SnakeCaseNaming"/> (việc tồn cổng G1): quy tắc đổi tên, và MỌI định danh trong schema thật là
/// snake_case chữ thường, không quá 63 ký tự (PostgreSQL cắt cụt định danh dài hơn NAMEDATALEN-1 = 63).
/// </summary>
public sealed partial class SnakeCaseNamingTests
{
    private const int _postgresMaxIdentifierLength = 63;

    [Theory]
    [InlineData("Products", "products")]
    [InlineData("OrderItems", "order_items")]
    [InlineData("AspNetUsers", "asp_net_users")]
    [InlineData("PK_OrderItems", "pk_order_items")]
    [InlineData("IX_Products_CategoryId", "ix_products_category_id")]
    [InlineData("FK_OrderItems_Orders_OrderId", "fk_order_items_orders_order_id")]
    [InlineData("HTTPStatus", "http_status")]
    [InlineData("Line2Address", "line2_address")]
    [InlineData("xmin", "xmin")]
    [InlineData("unit_price", "unit_price")]
    public void ToSnakeCase_converts_pascal_case_and_keeps_snake_case(string input, string expected) =>
        SnakeCaseNaming.ToSnakeCase(input).ShouldBe(expected);

    [Fact]
    public void Every_identifier_in_model_is_lowercase_snake_case_within_postgres_limit()
    {
        using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql("Host=localhost;Database=model_only")
            .Options);
        var tables = db.Model.GetRelationalModel().Tables.ToList();
        var identifiers = tables
            .SelectMany(t => new[] { t.Name }
                .Concat(t.Columns.Select(c => c.Name))
                .Concat(t.UniqueConstraints.Select(u => u.Name))
                .Concat(t.ForeignKeyConstraints.Select(f => f.Name))
                .Concat(t.Indexes.Select(i => i.Name)))
            .Distinct()
            .ToList();

        tables.Count.ShouldBeGreaterThan(4);   // không "pass rỗng": có cả bảng nghiệp vụ lẫn Identity
        identifiers.Where(n => !SnakeCase().IsMatch(n)).ShouldBeEmpty();
        identifiers.Where(n => n.Length > _postgresMaxIdentifierLength).ShouldBeEmpty();
    }

    [GeneratedRegex("^[a-z][a-z0-9_]*$")]
    private static partial Regex SnakeCase();
}
