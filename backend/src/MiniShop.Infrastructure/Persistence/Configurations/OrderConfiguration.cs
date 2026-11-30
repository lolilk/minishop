using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using MiniShop.Domain.Ordering;
using MiniShop.Domain.ValueObjects;
using MiniShop.Infrastructure.Identity;

namespace MiniShop.Infrastructure.Persistence.Configurations;

internal sealed class OrderConfiguration : IEntityTypeConfiguration<Order>
{
    public void Configure(EntityTypeBuilder<Order> builder)
    {
        builder.ToTable("orders");
        builder.ConfigureAuditableAggregate();
        builder.HasXminConcurrencyToken();

        builder.Property(o => o.Status).HasConversion<string>().HasMaxLength(16).IsRequired();

        builder.ComplexProperty(o => o.Total, money =>
            money.Property(m => m.Amount).HasColumnName("total").HasPrecision(18, 0));

        builder.ComplexProperty(o => o.Shipping, shipping =>
        {
            shipping.Property(s => s.RecipientName).HasColumnName("shipping_recipient_name")
                .HasMaxLength(ShippingInfo.RecipientNameMaxLength).IsRequired();
            shipping.Property(s => s.Phone).HasColumnName("shipping_phone")
                .HasMaxLength(ShippingInfo.PhoneMaxLength).IsRequired();
            shipping.Property(s => s.Address).HasColumnName("shipping_address")
                .HasMaxLength(ShippingInfo.AddressMaxLength).IsRequired();
        });

        builder.HasOne<AppUser>()
            .WithMany()
            .HasForeignKey(o => o.CustomerId)
            .OnDelete(DeleteBehavior.Restrict);

        // OrderItem chỉ sống trong Order: xoá đơn thì xoá dòng. Map vào field _items (collection chỉ đọc).
        builder.HasMany(o => o.Items)
            .WithOne()
            .HasForeignKey("OrderId")
            .IsRequired()
            .OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(o => o.Items).UsePropertyAccessMode(PropertyAccessMode.Field);

        // "Đơn của tôi" sắp theo ngày; admin lọc theo trạng thái.
        builder.HasIndex(o => new { o.CustomerId, o.CreatedAt });
        builder.HasIndex(o => new { o.Status, o.CreatedAt });
    }
}
