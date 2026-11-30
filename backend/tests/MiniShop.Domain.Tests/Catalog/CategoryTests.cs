using MiniShop.Domain.Catalog;
using MiniShop.Domain.Common;

namespace MiniShop.Domain.Tests.Catalog;

public sealed class CategoryTests
{
    [Fact]
    public void Create_trims_name_and_assigns_id()
    {
        var category = Category.Create("  Áo thun  ");

        category.Name.ShouldBe("Áo thun");
        category.Id.ShouldNotBe(Guid.Empty);
    }

    [Fact]
    public void Rename_changes_name()
    {
        var category = Category.Create("Áo");

        category.Rename("Quần");

        category.Name.ShouldBe("Quần");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Rename_to_blank_name_throws(string? name)
    {
        var category = Category.Create("Áo");

        Should.Throw<DomainException>(() => category.Rename(name!)).Code.ShouldBe("category.invalid_name");
        category.Name.ShouldBe("Áo");
    }

    [Fact]
    public void Create_with_too_long_name_throws()
    {
        var name = new string('x', Category.NameMaxLength + 1);

        Should.Throw<DomainException>(() => Category.Create(name)).Code.ShouldBe("category.invalid_name");
    }
}
