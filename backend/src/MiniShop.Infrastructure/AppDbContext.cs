using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using MiniShop.Application;
using MiniShop.Domain;

namespace MiniShop.Infrastructure;

/// <summary>Người dùng của ASP.NET Core Identity (băm mật khẩu, role). Nằm ở Infrastructure, Domain không biết.</summary>
public sealed class AppUser : IdentityUser<Guid>
{
    public string FullName { get; set; } = string.Empty;
}

/// <summary>Refresh token: chỉ lưu bản BĂM (SHA-256), không lưu token gốc.</summary>
public sealed class RefreshToken
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid UserId { get; set; }
    public string TokenHash { get; set; } = string.Empty;
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? RevokedAt { get; set; }
}

public sealed class AppDbContext(DbContextOptions<AppDbContext> options)
    : IdentityDbContext<AppUser, IdentityRole<Guid>, Guid>(options), IUnitOfWork
{
    public DbSet<Category> Categories => Set<Category>();
    public DbSet<Product> Products => Set<Product>();
    public DbSet<Order> Orders => Set<Order>();
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();

    async Task IUnitOfWork.SaveChangesAsync(CancellationToken ct) => await SaveChangesAsync(ct);

    protected override void OnModelCreating(ModelBuilder b)
    {
        base.OnModelCreating(b); // bảng của Identity

        b.Entity<Category>(c =>
        {
            c.ToTable("categories");
            c.Property(x => x.Name).HasMaxLength(100).IsRequired();
            c.HasIndex(x => x.Name).IsUnique();
        });

        b.Entity<Product>(p =>
        {
            p.ToTable("products");
            p.Property(x => x.Name).HasMaxLength(200).IsRequired();
            p.Property(x => x.Description).HasMaxLength(2000);
            p.Property(x => x.ImageUrl).HasMaxLength(300);
            p.Property(x => x.Price).HasConversion(m => m.Amount, v => Money.Vnd(v)).HasPrecision(18, 0);
            p.HasOne<Category>().WithMany().HasForeignKey(x => x.CategoryId).OnDelete(DeleteBehavior.Restrict);
            p.HasQueryFilter(x => !x.IsDeleted); // xoá mềm bằng global query filter
        });

        b.Entity<Order>(o =>
        {
            o.ToTable("orders");
            o.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            o.Property(x => x.Total).HasConversion(m => m.Amount, v => Money.Vnd(v)).HasPrecision(18, 0);
            o.HasIndex(x => x.CustomerId);
            o.ComplexProperty(x => x.Shipping, s =>
            {
                s.Property(x => x.RecipientName).HasColumnName("recipient_name").HasMaxLength(100);
                s.Property(x => x.Phone).HasColumnName("phone").HasMaxLength(20);
                s.Property(x => x.Address).HasColumnName("address").HasMaxLength(300);
            });
            o.OwnsMany(x => x.Items, i =>
            {
                i.ToTable("order_items");
                i.WithOwner().HasForeignKey("OrderId");
                i.HasKey(x => x.Id);
                i.Property(x => x.ProductName).HasMaxLength(200);
                i.Property(x => x.UnitPrice).HasConversion(m => m.Amount, v => Money.Vnd(v)).HasPrecision(18, 0);
                i.Ignore(x => x.LineTotal);
            });
            o.Navigation(x => x.Items).UsePropertyAccessMode(PropertyAccessMode.Field);
        });

        b.Entity<RefreshToken>(t =>
        {
            t.ToTable("refresh_tokens");
            t.Property(x => x.TokenHash).HasMaxLength(64);
            t.HasIndex(x => x.TokenHash).IsUnique();
        });
    }
}
