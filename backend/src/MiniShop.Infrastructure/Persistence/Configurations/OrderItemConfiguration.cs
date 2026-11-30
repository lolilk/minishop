using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using MiniShop.Domain.Catalog;
using MiniShop.Domain.Ordering;

namespace MiniShop.Infrastructure.Persistence.Configurations;

/// <summary>
/// Dòng đơn là snapshot (Quy tắc 1): lưu tên + đơn giá lúc đặt; KHÔNG có FK sang <c>products</c>
/// vì sản phẩm có thể bị sửa giá hoặc xoá mềm sau đó.
/// </summary>
internal sealed class OrderItemConfiguration : IEntityTypeConfiguration<OrderItem>
{
    public void Configure(EntityTypeBuilder<OrderItem> builder)
    {
        builder.ToTable("order_items");
        builder.HasKey(i => i.Id);
        builder.Property(i => i.Id).ValueGeneratedNever();

        builder.Property(i => i.ProductId).IsRequired();
        builder.Property(i => i.ProductName).HasMaxLength(Product.NameMaxLength).IsRequired();
        builder.Property(i => i.Quantity).IsRequired();
        builder.ComplexProperty(i => i.UnitPrice, money =>
            money.Property(m => m.Amount).HasColumnName("unit_price").HasPrecision(18, 0));
        builder.Ignore(i => i.LineTotal); // tính toán, không lưu

        builder.ToTable(t => t.HasCheckConstraint("ck_order_items_quantity_positive", "quantity > 0"));
    }
}
