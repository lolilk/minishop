using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using MiniShop.Domain.Catalog;
using MiniShop.Domain.Ordering;
using MiniShop.Infrastructure.Identity;

namespace MiniShop.Infrastructure.Persistence;

public sealed class AppDbContext(DbContextOptions<AppDbContext> options)
    : IdentityDbContext<AppUser, IdentityRole<Guid>, Guid>(options)
{
    public DbSet<Category> Categories => Set<Category>();
    public DbSet<Product> Products => Set<Product>();
    public DbSet<Order> Orders => Set<Order>();
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder); // bắt buộc với IdentityDbContext
        builder.HasPostgresExtension("pg_trgm"); // index trigram cho tìm sản phẩm theo tên (ProductConfiguration)
        // Tên danh mục unique không phân biệt hoa thường (CategoryConfiguration).
        builder.HasCollation(Collations.CaseInsensitive, locale: Collations.CaseInsensitiveLocale, provider: "icu", deterministic: false);
        builder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);
        SnakeCaseNaming.Apply(builder.Model);
    }
}
