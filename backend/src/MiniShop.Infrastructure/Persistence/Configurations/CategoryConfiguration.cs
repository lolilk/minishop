using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using MiniShop.Domain.Catalog;

namespace MiniShop.Infrastructure.Persistence.Configurations;

internal sealed class CategoryConfiguration : IEntityTypeConfiguration<Category>
{
    public void Configure(EntityTypeBuilder<Category> builder)
    {
        builder.ToTable("categories");
        builder.ConfigureAuditableAggregate();

        builder.Property(c => c.Name).HasMaxLength(Category.NameMaxLength).IsRequired();

        // Unique KHÔNG phân biệt hoa thường ("Áo" và "áo" là một danh mục): index trên name COLLATE case_insensitive.
        // Là chốt chặn cuối khi hai request tạo/đổi tên chạy đua (handler dịch lỗi unique → 409 category.name_conflict).
        builder.HasIndex(c => c.Name).IsUnique().UseCollation(Collations.CaseInsensitive);
    }
}
