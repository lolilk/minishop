using MiniShop.Domain.Catalog;
using MiniShop.Domain.Common;
using MiniShop.Domain.ValueObjects;

namespace MiniShop.Domain.Tests.Catalog;

public sealed class ProductTests
{
    private static Product NewProduct(bool isVisible = true) =>
        Product.Create("Áo thun", "Cotton 100%", Money.Vnd(150_000), Guid.NewGuid(), isVisible);

    [Fact]
    public void Create_is_visible_and_available_by_default()
    {
        var product = NewProduct();

        product.IsVisible.ShouldBeTrue();
        product.IsDeleted.ShouldBeFalse();
        product.IsAvailableForSale.ShouldBeTrue();
        product.Price.ShouldBe(Money.Vnd(150_000));
    }

    [Fact]
    public void Create_with_empty_category_throws()
    {
        Should.Throw<DomainException>(() => Product.Create("Áo", null, Money.Vnd(1), Guid.Empty))
            .Code.ShouldBe("product.invalid_category");
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Create_with_blank_name_throws(string name)
    {
        Should.Throw<DomainException>(() => Product.Create(name, null, Money.Vnd(1), Guid.NewGuid()))
            .Code.ShouldBe("product.invalid_name");
    }

    [Fact]
    public void Hide_makes_product_unavailable_for_sale()
    {
        var product = NewProduct();

        product.Hide();

        product.IsVisible.ShouldBeFalse();
        product.IsAvailableForSale.ShouldBeFalse();
    }

    [Fact]
    public void Show_makes_hidden_product_available_again()
    {
        var product = NewProduct(isVisible: false);

        product.Show();

        product.IsVisible.ShouldBeTrue();
        product.IsAvailableForSale.ShouldBeTrue();
    }

    [Fact]
    public void Delete_marks_deleted_and_hides_product()
    {
        var product = NewProduct();

        product.Delete();

        product.IsDeleted.ShouldBeTrue();
        product.IsVisible.ShouldBeFalse();
        product.IsAvailableForSale.ShouldBeFalse();
    }

    [Fact]
    public void Delete_twice_is_idempotent()
    {
        var product = NewProduct();
        product.Delete();

        Should.NotThrow(product.Delete);
        product.IsDeleted.ShouldBeTrue();
    }

    [Fact]
    public void Show_after_delete_throws_and_keeps_product_hidden()
    {
        var product = NewProduct();
        product.Delete();

        Should.Throw<DomainException>(product.Show).Code.ShouldBe("product.deleted");
        product.IsAvailableForSale.ShouldBeFalse();
    }

    [Fact]
    public void ChangePrice_updates_price()
    {
        var product = NewProduct();

        product.ChangePrice(Money.Vnd(99_000));

        product.Price.ShouldBe(Money.Vnd(99_000));
    }

    [Fact]
    public void ChangePrice_after_delete_throws()
    {
        var product = NewProduct();
        product.Delete();

        Should.Throw<DomainException>(() => product.ChangePrice(Money.Vnd(1))).Code.ShouldBe("product.deleted");
    }

    [Fact]
    public void SetImage_sets_and_clears_image_url()
    {
        var product = NewProduct();

        product.SetImage("/uploads/products/ao.webp");
        product.ImageUrl.ShouldBe("/uploads/products/ao.webp");

        product.SetImage(null);
        product.ImageUrl.ShouldBeNull();
    }

    [Fact]
    public void Create_hidden_product_is_not_available_for_sale()
    {
        var product = NewProduct(isVisible: false);

        product.IsVisible.ShouldBeFalse();
        product.IsAvailableForSale.ShouldBeFalse();
    }

    [Fact]
    public void SetImage_after_delete_throws()
    {
        var product = NewProduct();
        product.Delete();

        Should.Throw<DomainException>(() => product.SetImage("/uploads/products/x.webp")).Code.ShouldBe("product.deleted");
        product.ImageUrl.ShouldBeNull();
    }

    [Fact]
    public void Hide_after_delete_keeps_product_deleted_and_hidden()
    {
        var product = NewProduct();
        product.Delete();

        product.Hide();

        product.IsDeleted.ShouldBeTrue();
        product.IsAvailableForSale.ShouldBeFalse();
    }

    [Fact]
    public void Create_with_name_at_max_length_succeeds_and_one_more_throws()
    {
        var categoryId = Guid.NewGuid();

        Product.Create(new string('x', Product.NameMaxLength), null, Money.Vnd(1), categoryId).Name.Length
            .ShouldBe(Product.NameMaxLength);
        Should.Throw<DomainException>(() => Product.Create(new string('x', Product.NameMaxLength + 1), null, Money.Vnd(1), categoryId))
            .Code.ShouldBe("product.invalid_name");
    }

    [Fact]
    public void Update_replaces_sales_details_with_trimmed_text()
    {
        var product = NewProduct();
        var categoryId = Guid.NewGuid();

        product.Update("  Áo thun mới  ", "   ", Money.Vnd(199_000), categoryId);

        product.Name.ShouldBe("Áo thun mới");
        product.Description.ShouldBeNull();
        product.Price.ShouldBe(Money.Vnd(199_000));
        product.CategoryId.ShouldBe(categoryId);
        product.IsVisible.ShouldBeTrue();
    }

    [Fact]
    public void Update_with_invalid_field_throws_and_leaves_product_unchanged()
    {
        var product = NewProduct();
        var categoryId = product.CategoryId;

        Should.Throw<DomainException>(() => product.Update("Tên mới", "Mô tả mới", Money.Vnd(1), Guid.Empty))
            .Code.ShouldBe("product.invalid_category");

        product.Name.ShouldBe("Áo thun");
        product.Description.ShouldBe("Cotton 100%");
        product.Price.ShouldBe(Money.Vnd(150_000));
        product.CategoryId.ShouldBe(categoryId);
    }

    [Fact]
    public void Update_after_delete_throws()
    {
        var product = NewProduct();
        product.Delete();

        Should.Throw<DomainException>(() => product.Update("Áo", null, Money.Vnd(1), Guid.NewGuid()))
            .Code.ShouldBe("product.deleted");
    }
}
