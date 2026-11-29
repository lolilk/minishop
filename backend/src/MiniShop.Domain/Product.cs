namespace MiniShop.Domain;

public sealed class Product
{
    private Product() { } // cho EF Core

    public Guid Id { get; private set; } = Guid.NewGuid();
    public string Name { get; private set; } = string.Empty;
    public Money Price { get; private set; } = Money.Vnd(0);
    public bool IsHidden { get; private set; }
    public bool IsDeleted { get; private set; }

    public static Product Create(string name, Money price)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new DomainException("Tên sản phẩm là bắt buộc.");
        return new Product { Name = name.Trim(), Price = price };
    }

    public void Hide() => IsHidden = true;
    public void ChangePrice(Money price) => Price = price;
    public void Delete() => IsDeleted = true; // xoá mềm
}
