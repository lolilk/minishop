using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.Internal;
using MiniShop.Application.Abstractions;
using MiniShop.Infrastructure;
using MiniShop.Infrastructure.Identity;
using MiniShop.Infrastructure.Persistence;

namespace MiniShop.Api.IntegrationTests.Persistence;

/// <summary>Migrate + seed chạy 2 lần trên DB thật không nhân đôi dữ liệu (T1.5).</summary>
public sealed class DataSeederTests(PostgresFixture fx) : IClassFixture<PostgresFixture>
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    [Fact]
    public async Task MigrateAndSeed_twice_is_idempotent()
    {
        await using var provider = BuildProvider();

        await provider.MigrateAndSeedAsync(_ct);
        var first = await CountAsync(provider);
        await provider.MigrateAndSeedAsync(_ct);
        var second = await CountAsync(provider);

        first.ShouldBe((Roles: 2, Users: 2, UserRoles: 2, Categories: 5, Products: 20, Hidden: 2));
        second.ShouldBe(first);
    }

    [Fact]
    public async Task Seeded_admin_can_sign_in_with_configured_password_and_has_admin_role()
    {
        await using var provider = BuildProvider();
        await provider.MigrateAndSeedAsync(_ct);

        await using var scope = provider.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var admin = await users.FindByEmailAsync("admin@minishop.local");

        admin.ShouldNotBeNull();
        (await users.CheckPasswordAsync(admin, "Test@Admin1")).ShouldBeTrue();
        (await users.IsInRoleAsync(admin, AppRoles.Admin)).ShouldBeTrue();
    }

    [Fact]
    public async Task Seeded_customer_can_sign_in_and_has_only_customer_role()
    {
        await using var provider = BuildProvider();
        await provider.MigrateAndSeedAsync(_ct);

        await using var scope = provider.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var customer = await users.FindByEmailAsync("customer@minishop.local");

        customer.ShouldNotBeNull();
        (await users.CheckPasswordAsync(customer, "Test@Customer1")).ShouldBeTrue();
        (await users.GetRolesAsync(customer)).ShouldBe([AppRoles.Customer]);
    }

    [Fact]
    public async Task Seeded_catalog_has_unique_product_names_positive_prices_and_hidden_items()
    {
        await using var provider = BuildProvider();
        await provider.MigrateAndSeedAsync(_ct);

        await using var scope = provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var products = await db.Products.ToListAsync(_ct);
        var categoryIds = await db.Categories.Select(c => c.Id).ToListAsync(_ct);

        products.Select(p => p.Name).Distinct().Count().ShouldBe(products.Count);
        products.ShouldAllBe(p => p.Price.Amount > 0 && categoryIds.Contains(p.CategoryId));
        products.Count(p => !p.IsAvailableForSale).ShouldBeGreaterThan(0); // có hàng ẩn để demo R3
    }

    private ServiceProvider BuildProvider()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Postgres"] = fx.ConnectionString,
                ["Seed:AdminPassword"] = "Test@Admin1",
                ["Seed:CustomerPassword"] = "Test@Customer1",
            })
            .Build();

        return new ServiceCollection()
            .AddLogging()
            .AddInfrastructure(configuration)
            .AddSingleton<IHostEnvironment>(new HostingEnvironment { EnvironmentName = Environments.Production })
            .AddScoped<ICurrentUser, FakeCurrentUser>()
            .BuildServiceProvider();
    }

    private static async Task<(int Roles, int Users, int UserRoles, int Categories, int Products, int Hidden)> CountAsync(
        IServiceProvider provider)
    {
        await using var scope = provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return (
            await db.Roles.CountAsync(),
            await db.Users.CountAsync(),
            await db.UserRoles.CountAsync(),
            await db.Categories.CountAsync(),
            await db.Products.CountAsync(),
            await db.Products.CountAsync(p => !p.IsVisible));
    }
}
