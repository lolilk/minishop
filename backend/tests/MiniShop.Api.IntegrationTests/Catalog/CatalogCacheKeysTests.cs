using MiniShop.Application.Features.Catalog;
using MiniShop.Infrastructure.Caching;

namespace MiniShop.Api.IntegrationTests.Catalog;

/// <summary>Khoá cache: đủ mọi tham số public, có tiền tố phiên bản, từ khoá không phá được cấu trúc khoá.</summary>
public sealed class CatalogCacheKeysTests
{
    private static readonly Guid _category = Guid.Parse("11111111-1111-1111-1111-111111111111");

    [Fact]
    public void Every_public_parameter_changes_the_list_key()
    {
        var baseline = new ProductListCriteria(1, 12, _category, "áo", ProductSort.Newest);
        ProductListCriteria[] variants =
        [
            baseline with { Page = 2 },
            baseline with { PageSize = 24 },
            baseline with { CategoryId = null },
            baseline with { CategoryId = Guid.NewGuid() },
            baseline with { Search = null },
            baseline with { Search = "Áo" },
            baseline with { Sort = ProductSort.PriceAsc },
        ];

        var keys = variants.Prepend(baseline).Select(CatalogCacheKeys.ProductList).ToList();

        keys.Distinct(StringComparer.Ordinal).Count().ShouldBe(keys.Count);
        keys.ShouldAllBe(k => k.StartsWith("catalog:v1:products:list:", StringComparison.Ordinal));
    }

    [Fact]
    public void Equivalent_criteria_share_one_key()
    {
        var a = new ProductListCriteria(3, 12, null, "thun", ProductSort.NameAsc);
        var b = new ProductListCriteria(3, 12, null, "thun", ProductSort.NameAsc);

        CatalogCacheKeys.ProductList(a).ShouldBe(CatalogCacheKeys.ProductList(b));
        CatalogCacheKeys.ProductList(a).ShouldBe("catalog:v1:products:list:c=all:s=NameAsc:p=3:n=12:q=thun");
    }

    [Fact]
    public void Search_is_percent_encoded_so_it_cannot_inject_key_segments()
    {
        var tricky = new ProductListCriteria(1, 12, null, "a:p=9:n=50 \n%", ProductSort.Newest);

        var key = CatalogCacheKeys.ProductList(tricky);

        key.ShouldBe("catalog:v1:products:list:c=all:s=Newest:p=1:n=12:q=a%3Ap%3D9%3An%3D50%20%0A%25");
        key.ShouldNotContain('\n');
    }

    [Fact]
    public void Detail_key_and_tags_follow_the_product_id()
    {
        var id = Guid.Parse("22222222-2222-2222-2222-222222222222");

        CatalogCacheKeys.ProductDetail(id).ShouldBe($"catalog:v1:products:detail:{id}");
        CatalogCacheKeys.DetailTags(id).ShouldBe(["products", $"product:{id}"]);
        CatalogCacheKeys.ListTags.ShouldBe(["products"]);
        CatalogCacheKeys.CategoryListTags.ShouldBe(["categories"]);
    }
}
