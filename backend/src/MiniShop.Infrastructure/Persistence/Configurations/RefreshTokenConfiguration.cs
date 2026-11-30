using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using MiniShop.Infrastructure.Identity;

namespace MiniShop.Infrastructure.Persistence.Configurations;

internal sealed class RefreshTokenConfiguration : IEntityTypeConfiguration<RefreshToken>
{
    public void Configure(EntityTypeBuilder<RefreshToken> builder)
    {
        builder.ToTable("refresh_tokens");
        builder.HasKey(t => t.Id);
        builder.Property(t => t.Id).ValueGeneratedNever();

        builder.Property(t => t.TokenHash).HasMaxLength(RefreshToken.HashLength).IsFixedLength().IsRequired();
        builder.Property(t => t.ReplacedByHash).HasMaxLength(RefreshToken.HashLength).IsFixedLength();

        builder.HasIndex(t => t.TokenHash).IsUnique();   // tra cứu khi refresh/đăng xuất
        builder.HasIndex(t => t.FamilyId);               // thu hồi cả family khi phát hiện dùng lại (T2.3)
        builder.HasIndex(t => t.UserId);

        // Xoá user thì xoá luôn token của user đó.
        builder.HasOne<AppUser>().WithMany().HasForeignKey(t => t.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}
