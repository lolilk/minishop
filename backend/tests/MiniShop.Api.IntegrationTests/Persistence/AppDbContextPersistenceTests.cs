using Microsoft.EntityFrameworkCore;
using MiniShop.Domain.Catalog;
using MiniShop.Domain.Ordering;
using MiniShop.Domain.ValueObjects;
using MiniShop.Infrastructure.Identity;
using MiniShop.Infrastructure.Persistence;

namespace MiniShop.Api.IntegrationTests.Persistence;

/// <summary>Round-trip trên PostgreSQL thật: value object, audit, soft delete filter, xmin.</summary>
public sealed class AppDbContextPersistenceTests(PostgresFixture fx) : IClassFixture<PostgresFixture>
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    [Fact]
    public async Task Product_round_trips_money_and_audit_created_at()
    {
        var product = await SeedProductAsync(150_000m);

        await using var db = fx.CreateContext();
        var loaded = await db.Products.SingleAsync(p => p.Id == product.Id, _ct);

        loaded.Price.ShouldBe(Money.Vnd(150_000m));
        loaded.CreatedAt.ShouldBe(fx.Clock.Now);
        loaded.UpdatedAt.ShouldBeNull();
    }

    [Fact]
    public async Task Modifying_product_sets_updated_at()
    {
        var product = await SeedProductAsync(10_000m);
        var later = fx.Clock.Now.AddHours(1);

        await using (var db = fx.CreateContext())
        {
            var tracked = await db.Products.SingleAsync(p => p.Id == product.Id, _ct);
            fx.Clock.Now = later;
            tracked.ChangePrice(Money.Vnd(12_000m));
            await db.SaveChangesAsync(_ct);
        }

        await using var verify = fx.CreateContext();
        (await verify.Products.SingleAsync(p => p.Id == product.Id, _ct)).UpdatedAt.ShouldBe(later);
    }

    [Fact]
    public async Task Soft_deleted_product_is_hidden_unless_named_filter_is_ignored()
    {
        var product = await SeedProductAsync(5_000m);
        await using (var db = fx.CreateContext())
        {
            (await db.Products.SingleAsync(p => p.Id == product.Id, _ct)).Delete();
            await db.SaveChangesAsync(_ct);
        }

        await using var verify = fx.CreateContext();
        (await verify.Products.AnyAsync(p => p.Id == product.Id, _ct)).ShouldBeFalse();
        (await verify.Products.IgnoreQueryFilters([QueryFilters.SoftDelete])
            .AnyAsync(p => p.Id == product.Id, _ct)).ShouldBeTrue();
    }

    [Fact]
    public async Task Concurrent_product_update_throws_concurrency_exception()
    {
        var product = await SeedProductAsync(20_000m);
        await using var first = fx.CreateContext();
        await using var second = fx.CreateContext();
        var a = await first.Products.SingleAsync(p => p.Id == product.Id, _ct);
        var b = await second.Products.SingleAsync(p => p.Id == product.Id, _ct);

        a.ChangePrice(Money.Vnd(21_000m));
        await first.SaveChangesAsync(_ct);
        b.ChangePrice(Money.Vnd(22_000m));

        await Should.ThrowAsync<DbUpdateConcurrencyException>(() => second.SaveChangesAsync(_ct));
    }

    [Fact]
    public async Task Order_round_trips_shipping_items_and_snapshot()
    {
        var product = await SeedProductAsync(30_000m);
        var customer = new AppUser { UserName = $"c{Guid.NewGuid():N}@test.local", Email = "c@test.local" };
        var order = Order.Create(
            customer.Id,
            ShippingInfo.Create("Nguyễn Văn A", "0901 234 567", "1 Lê Lợi, Q1"),
            [OrderLine.From(product, 2)]);

        await using (var db = fx.CreateContext())
        {
            db.Users.Add(customer);
            db.Orders.Add(order);
            await db.SaveChangesAsync(_ct);
        }

        await using var verify = fx.CreateContext();
        var loaded = await verify.Orders.Include(o => o.Items).SingleAsync(o => o.Id == order.Id, _ct);
        loaded.Status.ShouldBe(OrderStatus.New);
        loaded.Shipping.ShouldBe(order.Shipping);
        loaded.Total.ShouldBe(Money.Vnd(60_000m));
        var item = loaded.Items.ShouldHaveSingleItem();
        item.ProductName.ShouldBe(product.Name);
        item.UnitPrice.ShouldBe(Money.Vnd(30_000m));
        item.Quantity.ShouldBe(2);
    }

    private async Task<Product> SeedProductAsync(decimal price)
    {
        var category = Category.Create($"Cat {Guid.NewGuid():N}");
        var product = Product.Create("Áo thun", "Cotton", Money.Vnd(price), category.Id);
        await using var db = fx.CreateContext();
        db.Categories.Add(category);
        db.Products.Add(product);
        await db.SaveChangesAsync(_ct);
        return product;
    }
}
