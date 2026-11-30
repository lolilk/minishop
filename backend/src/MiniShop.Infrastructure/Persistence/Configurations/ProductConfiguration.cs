using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using MiniShop.Domain.Catalog;

namespace MiniShop.Infrastructure.Persistence.Configurations;

internal sealed class ProductConfiguration : IEntityTypeConfiguration<Product>
{
    public void Configure(EntityTypeBuilder<Product> builder)
    {
        builder.ToTable("products");
        builder.ConfigureAuditableAggregate();
        builder.HasXminConcurrencyToken();

        builder.Property(p => p.Name).HasMaxLength(Product.NameMaxLength).IsRequired();
        builder.Property(p => p.Description).HasMaxLength(Product.DescriptionMaxLength);
        builder.Property(p => p.ImageUrl).HasMaxLength(Product.ImageUrlMaxLength);
        builder.Property(p => p.IsVisible).IsRequired();
        builder.Property(p => p.IsDeleted).IsRequired();
        builder.Ignore(p => p.IsAvailableForSale); // tính từ IsVisible/IsDeleted

        // Money (VND, số nguyên đồng) → 1 cột numeric(18,0).
        builder.ComplexProperty(p => p.Price, money =>
            money.Property(m => m.Amount).HasColumnName("price").HasPrecision(18, 0));

        builder.HasOne<Category>()
            .WithMany()
            .HasForeignKey(p => p.CategoryId)
            .OnDelete(DeleteBehavior.Restrict);

        // Xoá mềm (Quy tắc 3): admin muốn thấy hàng đã xoá thì IgnoreQueryFilters([QueryFilters.SoftDelete]).
        builder.HasQueryFilter(QueryFilters.SoftDelete, p => !p.IsDeleted);

        // Truy vấn thật: lọc danh mục + chỉ hàng đang hiện.
        builder.HasIndex(p => new { p.CategoryId, p.IsVisible });

        // Tìm theo tên là ILIKE '%từ khoá%' (chuỗi con, không phân biệt hoa thường) → B-tree vô dụng. GIN + pg_trgm
        // (extension khai báo ở AppDbContext) phục vụ được LIKE/ILIKE có wildcard hai đầu khi từ khoá ≥ 3 ký tự.
        builder.HasIndex(p => p.Name)
            .HasMethod("gin")
            .HasOperators("gin_trgm_ops");
    }
}
