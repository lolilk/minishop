using Microsoft.AspNetCore.Identity;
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
        services.AddScoped<AuditInterceptor>();
        services.AddDbContext<AppDbContext>((sp, o) => o
            .UseNpgsql(config.GetConnectionString("Postgres"))
            .AddInterceptors(sp.GetRequiredService<AuditInterceptor>()));
        services.AddScoped<IUnitOfWork>(sp => sp.GetRequiredService<AppDbContext>());

        services.AddIdentityCore<AppUser>(o =>
            {
                o.User.RequireUniqueEmail = true;
                o.Password.RequiredLength = 8;
                o.Password.RequireNonAlphanumeric = false;
                o.Password.RequireUppercase = false;
            })
            .AddRoles<IdentityRole<Guid>>()
            .AddEntityFrameworkStores<AppDbContext>();
        services.Configure<JwtOptions>(config.GetSection("Jwt"));

        // Redis: giỏ hàng + tầng 2 của HybridCache (tầng 1 là bộ nhớ trong của API)
        services.AddStackExchangeRedisCache(o =>
        {
            o.Configuration = config.GetConnectionString("Redis");
            o.InstanceName = "minishop:";
        });
        services.AddHybridCache();

        services.AddScoped<ICatalogReader, CatalogReader>();
        services.AddScoped<ICatalogCache, CatalogCache>();
        services.AddScoped<IOrderReader, OrderReader>();
        services.AddScoped<ICategoryRepository, CategoryRepository>();
        services.AddScoped<IProductRepository, ProductRepository>();
        services.AddScoped<IOrderRepository, OrderRepository>();
        services.AddScoped<ICartStore, RedisCartStore>();
        services.AddSingleton<IImageStorage, LocalImageStorage>();
        services.AddScoped<IAuthService, AuthService>();
        return services;
    }

    /// <summary>Áp migration rồi seed (idempotent: đã có dữ liệu thì bỏ qua).</summary>
    public static async Task MigrateAndSeedAsync(this IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var sp = scope.ServiceProvider;
        var db = sp.GetRequiredService<AppDbContext>();
        await db.Database.MigrateAsync();
        if (await db.Categories.AnyAsync()) return;

        var roles = sp.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
        foreach (var role in new[] { Roles.Admin, Roles.Customer }) await roles.CreateAsync(new IdentityRole<Guid>(role));
        var users = sp.GetRequiredService<UserManager<AppUser>>();
        var admin = new AppUser { UserName = "admin@minishop.local", Email = "admin@minishop.local", FullName = "Quản trị viên" };
        await users.CreateAsync(admin, "Admin@123");
        await users.AddToRoleAsync(admin, Roles.Admin);
        var customer = new AppUser { UserName = "khach@minishop.local", Email = "khach@minishop.local", FullName = "Nguyễn Văn Khách" };
        await users.CreateAsync(customer, "Khach@123");
        await users.AddToRoleAsync(customer, Roles.Customer);

        var shirts = Category.Create("Áo");
        var shoes = Category.Create("Giày");
        var accessories = Category.Create("Phụ kiện");
        db.Categories.AddRange(shirts, shoes, accessories);

        Product P(string name, decimal price, Category c, string description) =>
            Product.Create(name, description, Money.Vnd(price), c.Id);
        var tee = P("Áo thun cotton basic", 199_000, shirts, "Cotton 100%, form regular, nhiều màu.");
        var sneaker = P("Giày sneaker trắng", 890_000, shoes, "Đế cao su, phối được mọi trang phục.");
        var hidden = P("Áo polo phối viền", 350_000, shirts, "Mẫu cũ, đang tạm ẩn.");
        hidden.Hide();
        db.Products.AddRange(tee, sneaker, hidden,
            P("Áo sơ mi oxford", 420_000, shirts, "Vải oxford dày dặn, ít nhăn."),
            P("Áo khoác gió", 550_000, shirts, "Chống nước nhẹ, có mũ."),
            P("Giày chạy bộ", 1_250_000, shoes, "Đệm êm, thoáng khí."),
            P("Dép quai ngang", 150_000, shoes, "Nhẹ, chống trơn."),
            P("Mũ lưỡi trai", 120_000, accessories, "Vải kaki, khoá điều chỉnh."),
            P("Balo laptop 15 inch", 690_000, accessories, "Ngăn chống sốc, nhiều ngăn."),
            P("Ví da nam", 320_000, accessories, "Da bò thật, nhỏ gọn."));
        await db.SaveChangesAsync();

        // 2 đơn mẫu của khách để admin có dữ liệu demo
        var shipping = new ShippingInfo("Nguyễn Văn Khách", "0901234567", "12 Lê Lợi, Quận 1, TP.HCM");
        var confirmed = Order.Create(customer.Id, shipping, [(sneaker, 1)]);
        confirmed.Confirm();
        db.Orders.AddRange(Order.Create(customer.Id, shipping, [(tee, 2), (sneaker, 1)]), confirmed);
        await db.SaveChangesAsync();
    }
}
