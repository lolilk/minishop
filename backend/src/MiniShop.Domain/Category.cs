namespace MiniShop.Domain;

public sealed class Category : AuditableEntity
{
    private Category() { } // cho EF Core

    public Guid Id { get; private set; } = Guid.NewGuid();
    public string Name { get; private set; } = string.Empty;

    public static Category Create(string name)
    {
        var category = new Category();
        category.Rename(name);
        return category;
    }

    public void Rename(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new DomainException("Tên danh mục là bắt buộc.");
        Name = name.Trim();
    }
}
