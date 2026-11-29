using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using MiniShop.Application;
using MiniShop.Domain;

namespace MiniShop.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration config)
    {
        services.AddDbContext<AppDbContext>(o => o.UseNpgsql(config.GetConnectionString("Postgres")));
        services.AddScoped<IUnitOfWork>(sp => sp.GetRequiredService<AppDbContext>());
        services.AddScoped<IProductReader, ProductReader>();
        services.AddScoped<IOrderRepository, OrderRepository>();
        return services;
    }

    /// <summary>Áp migration rồi seed dữ liệu mẫu (idempotent: đã có thì bỏ qua).</summary>
    public static async Task MigrateAndSeedAsync(this IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.MigrateAsync();
        if (await db.Products.IgnoreQueryFilters().AnyAsync()) return;

        var shirt = Product.Create("Áo thun cotton basic", Money.Vnd(199_000));
        var shoes = Product.Create("Giày sneaker trắng", Money.Vnd(890_000));
        var polo = Product.Create("Áo polo phối viền", Money.Vnd(350_000));
        var old = Product.Create("Mũ lưỡi trai cũ", Money.Vnd(99_000));
        db.Products.AddRange(shirt, shoes, polo, old);

        var newOrder = Order.Create(Guid.NewGuid(), [(shirt, 2), (shoes, 1)]);
        var confirmed = Order.Create(Guid.NewGuid(), [(shoes, 1)]);
        confirmed.Confirm();
        db.Orders.AddRange(newOrder, confirmed);

        polo.Hide();   // sản phẩm ẩn: không hiện với khách
        old.Delete();  // xoá mềm: biến mất khỏi mọi truy vấn
        await db.SaveChangesAsync();
    }
}
