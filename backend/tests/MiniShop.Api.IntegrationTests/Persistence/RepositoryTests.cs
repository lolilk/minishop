using MiniShop.Domain.Catalog;
using MiniShop.Domain.Ordering;
using MiniShop.Domain.ValueObjects;
using MiniShop.Infrastructure.Identity;
using MiniShop.Infrastructure.Persistence.Repositories;

namespace MiniShop.Api.IntegrationTests.Persistence;

/// <summary>Repository + UnitOfWork trên PostgreSQL thật (T1.6).</summary>
public sealed class RepositoryTests(PostgresFixture fx) : IClassFixture<PostgresFixture>
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    [Fact]
    public async Task OrderRepository_add_then_get_by_id_returns_aggregate_with_items()
    {
        var (customer, products) = await SeedAsync(2);
        var order = Order.Create(
            customer.Id,
            ShippingInfo.Create("Trần Thị B", "0912 345 678", "2 Hai Bà Trưng, Q1"),
            [OrderLine.From(products[0], 1), OrderLine.From(products[1], 3)]);

        await using (var db = fx.CreateContext())
        {
            new OrderRepository(db).Add(order);
            await PostgresFixture.CreateUnitOfWork(db).SaveChangesAsync(_ct);
        }

        await using var verify = fx.CreateContext();
        var loaded = await new OrderRepository(verify).GetByIdAsync(order.Id, _ct);

        loaded.ShouldNotBeNull();
        loaded.CustomerId.ShouldBe(customer.Id);
        loaded.Total.ShouldBe(order.Total);
        loaded.Items.Count.ShouldBe(2);
        loaded.Items.Select(i => (i.ProductId, i.ProductName, i.UnitPrice, i.Quantity))
            .ShouldBe(order.Items.Select(i => (i.ProductId, i.ProductName, i.UnitPrice, i.Quantity)), ignoreOrder: true);
    }

    [Fact]
    public async Task OrderRepository_get_by_id_returns_tracked_aggregate_so_state_change_is_saved()
    {
        var (customer, products) = await SeedAsync(1);
        var order = Order.Create(customer.Id, ShippingInfo.Create("C", "0901234567", "Addr"), [OrderLine.From(products[0], 1)]);
        await using (var db = fx.CreateContext())
        {
            new OrderRepository(db).Add(order);
            await PostgresFixture.CreateUnitOfWork(db).SaveChangesAsync(_ct);
        }

        await using (var db = fx.CreateContext())
        {
            (await new OrderRepository(db).GetByIdAsync(order.Id, _ct))!.Confirm(DateTimeOffset.UtcNow);
            await PostgresFixture.CreateUnitOfWork(db).SaveChangesAsync(_ct);
        }

        await using var verify = fx.CreateContext();
        (await new OrderRepository(verify).GetByIdAsync(order.Id, _ct))!.Status.ShouldBe(OrderStatus.Confirmed);
    }

    [Fact]
    public async Task OrderRepository_get_by_unknown_id_returns_null()
    {
        await using var db = fx.CreateContext();

        (await new OrderRepository(db).GetByIdAsync(Guid.CreateVersion7(), _ct)).ShouldBeNull();
    }

    [Fact]
    public async Task ProductRepository_excludes_soft_deleted_products()
    {
        var (_, products) = await SeedAsync(2);
        await using (var db = fx.CreateContext())
        {
            (await new ProductRepository(db).GetByIdAsync(products[1].Id, _ct))!.Delete();
            await PostgresFixture.CreateUnitOfWork(db).SaveChangesAsync(_ct);
        }

        await using var verify = fx.CreateContext();
        var repository = new ProductRepository(verify);
        var found = await repository.GetByIdsAsync([products[0].Id, products[1].Id, Guid.CreateVersion7()], _ct);

        found.Select(p => p.Id).ShouldBe([products[0].Id]);
        (await repository.GetByIdAsync(products[1].Id, _ct)).ShouldBeNull();
    }

    [Fact]
    public async Task ProductRepository_get_by_ids_with_empty_input_returns_empty()
    {
        await using var db = fx.CreateContext();

        (await new ProductRepository(db).GetByIdsAsync([], _ct)).ShouldBeEmpty();
    }

    private async Task<(AppUser Customer, Product[] Products)> SeedAsync(int productCount)
    {
        var category = Category.Create($"Cat {Guid.NewGuid():N}");
        var products = Enumerable.Range(1, productCount)
            .Select(i => Product.Create($"Sản phẩm {i}", null, Money.Vnd(10_000m * i), category.Id))
            .ToArray();
        var customer = new AppUser { UserName = $"c{Guid.NewGuid():N}@test.local", Email = "c@test.local" };

        await using var db = fx.CreateContext();
        db.Users.Add(customer);
        db.Categories.Add(category);
        var repository = new ProductRepository(db);
        foreach (var product in products)
        {
            repository.Add(product);
        }

        await PostgresFixture.CreateUnitOfWork(db).SaveChangesAsync(_ct);
        return (customer, products);
    }
}
