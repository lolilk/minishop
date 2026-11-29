using Microsoft.EntityFrameworkCore;
using MiniShop.Application;
using MiniShop.Domain;

namespace MiniShop.Infrastructure;

public sealed class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options), IUnitOfWork
{
    public DbSet<Product> Products => Set<Product>();
    public DbSet<Order> Orders => Set<Order>();

    async Task IUnitOfWork.SaveChangesAsync(CancellationToken ct) => await SaveChangesAsync(ct);

    // Fluent API (không dùng attribute trên entity: Domain không biết EF).
    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<Product>(p =>
        {
            p.ToTable("products");
            p.Property(x => x.Name).HasMaxLength(200).IsRequired();
            p.Property(x => x.Price).HasConversion(m => m.Amount, v => Money.Vnd(v)).HasPrecision(18, 0);
            p.HasQueryFilter(x => !x.IsDeleted); // xoá mềm bằng global query filter
        });

        b.Entity<Order>(o =>
        {
            o.ToTable("orders");
            o.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            o.Ignore(x => x.Total);
            o.OwnsMany(x => x.Items, i =>
            {
                i.ToTable("order_items");
                i.WithOwner().HasForeignKey("OrderId");
                i.HasKey(x => x.Id);
                i.Property(x => x.ProductName).HasMaxLength(200);
                i.Property(x => x.UnitPrice).HasConversion(m => m.Amount, v => Money.Vnd(v)).HasPrecision(18, 0);
            });
            o.Navigation(x => x.Items).UsePropertyAccessMode(PropertyAccessMode.Field);
        });
    }
}
