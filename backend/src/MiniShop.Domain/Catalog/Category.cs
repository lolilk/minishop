using MiniShop.Domain.Common;

namespace MiniShop.Domain.Catalog;

/// <summary>Danh mục sản phẩm. Product tham chiếu Category bằng <c>CategoryId</c>.</summary>
public sealed class Category : AuditableAggregateRoot<Guid>
{
    public const int NameMaxLength = 100;

    private Category() { } // EF Core

    public string Name { get; private set; } = default!;

    public static Category Create(string name) => new()
    {
        Id = Guid.CreateVersion7(),
        Name = ValidName(name),
    };

    public void Rename(string name) => Name = ValidName(name);

    private static string ValidName(string? name) =>
        Guard.RequiredText(name, NameMaxLength, "category.invalid_name", "Category name");
}
