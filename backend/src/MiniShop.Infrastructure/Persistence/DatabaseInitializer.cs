using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MiniShop.Infrastructure.Persistence.Seed;

namespace MiniShop.Infrastructure.Persistence;

public static class DatabaseInitializer
{
    /// <summary>
    /// Áp migration còn thiếu rồi seed idempotent. Chỉ gọi ở môi trường dev/compose (1 instance);
    /// nhiều replica thì chuyển sang migration bundle chạy trước khi app khởi động.
    /// </summary>
    public static async Task MigrateAndSeedAsync(this IServiceProvider services, CancellationToken ct = default)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.MigrateAsync(ct);
        await scope.ServiceProvider.GetRequiredService<DataSeeder>().SeedAsync(ct);
    }
}
