using MiniShop.Domain.Common;
using MiniShop.Domain.ValueObjects;

namespace MiniShop.Domain.Catalog;

/// <summary>
/// Sản phẩm. Quy tắc 3: chỉ bán được khi đang hiện và chưa bị xoá (<see cref="IsAvailableForSale"/>).
/// Xoá là xoá mềm; sản phẩm đã xoá không thể hiện lại, đổi giá hay đổi ảnh.
/// </summary>
public sealed class Product : AuditableAggregateRoot<Guid>, ISoftDeletable
{
    public const int NameMaxLength = 200;
    public const int DescriptionMaxLength = 2000;
    public const int ImageUrlMaxLength = 500;

    private Product() { } // EF Core

    public string Name { get; private set; } = default!;
    public string? Description { get; private set; }
    public Money Price { get; private set; }
    public Guid CategoryId { get; private set; }
    public string? ImageUrl { get; private set; }
    public bool IsVisible { get; private set; }
    public bool IsDeleted { get; private set; }

    public bool IsAvailableForSale => IsVisible && !IsDeleted;

    /// <summary>Tạo sản phẩm mới, mặc định đang hiện (<paramref name="isVisible"/> = true).</summary>
    public static Product Create(string name, string? description, Money price, Guid categoryId, bool isVisible = true) => new()
    {
        Id = Guid.CreateVersion7(),
        Name = Guard.RequiredText(name, NameMaxLength, "product.invalid_name", "Product name"),
        Description = Guard.OptionalText(description, DescriptionMaxLength, "product.invalid_description", "Description"),
        Price = price,
        CategoryId = Guard.RequiredId(categoryId, "product.invalid_category", "Category"),
        IsVisible = isVisible,
    };

    /// <summary>
    /// Admin sửa thông tin bán hàng (F16). Cùng invariant với <see cref="Create"/>; sản phẩm đã xoá thì không sửa được.
    /// Đơn đã đặt không bị ảnh hưởng vì <c>OrderItem</c> giữ snapshot tên + giá (Quy tắc 1).
    /// </summary>
    public void Update(string name, string? description, Money price, Guid categoryId)
    {
        EnsureNotDeleted();

        // Kiểm hết rồi mới gán: một trường sai thì sản phẩm giữ nguyên, không bị sửa dở dang.
        var validName = Guard.RequiredText(name, NameMaxLength, "product.invalid_name", "Product name");
        var validDescription = Guard.OptionalText(description, DescriptionMaxLength, "product.invalid_description", "Description");
        var validCategoryId = Guard.RequiredId(categoryId, "product.invalid_category", "Category");

        Name = validName;
        Description = validDescription;
        Price = price;
        CategoryId = validCategoryId;
    }

    public void Show()
    {
        EnsureNotDeleted();
        IsVisible = true;
    }

    public void Hide() => IsVisible = false;

    public void ChangePrice(Money price)
    {
        EnsureNotDeleted();
        Price = price;
    }

    /// <summary>Gán (hoặc gỡ khi truyền null/rỗng) đường dẫn ảnh đã lưu.</summary>
    public void SetImage(string? imageUrl)
    {
        EnsureNotDeleted();
        ImageUrl = Guard.OptionalText(imageUrl, ImageUrlMaxLength, "product.invalid_image", "Image URL");
    }

    /// <summary>Xoá mềm: ẩn luôn sản phẩm. Gọi lại nhiều lần không lỗi.</summary>
    public void Delete()
    {
        IsDeleted = true;
        IsVisible = false;
    }

    private void EnsureNotDeleted()
    {
        if (IsDeleted)
        {
            throw new DomainException("product.deleted", $"Product {Id} has been deleted.");
        }
    }
}
