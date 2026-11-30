namespace MiniShop.Domain;

public sealed class Product : AuditableEntity
{
    private Product() { } // cho EF Core

    public Guid Id { get; private set; } = Guid.NewGuid();
    public string Name { get; private set; } = string.Empty;
    public string Description { get; private set; } = string.Empty;
    public Money Price { get; private set; } = Money.Vnd(0);
    public Guid CategoryId { get; private set; }
    public string? ImageUrl { get; private set; }
    public bool IsHidden { get; private set; }
    public bool IsDeleted { get; private set; }

    public static Product Create(string name, string description, Money price, Guid categoryId)
    {
        var product = new Product();
        product.Update(name, description, price, categoryId);
        return product;
    }

    public void Update(string name, string description, Money price, Guid categoryId)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new DomainException("Tên sản phẩm là bắt buộc.");
        Name = name.Trim();
        Description = description.Trim();
        Price = price;
        CategoryId = categoryId;
    }

    public void SetImage(string url) => ImageUrl = url;
    public void Hide() => IsHidden = true;
    public void Show() => IsHidden = false;
    public void Delete() => IsDeleted = true; // xoá mềm
}
