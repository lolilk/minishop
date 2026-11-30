using Microsoft.EntityFrameworkCore;
using MiniShop.Domain.Catalog;
using MiniShop.Domain.Common;
using MiniShop.Domain.Ordering;
using MiniShop.Domain.ValueObjects;
using MiniShop.Infrastructure.Identity;
using MiniShop.Infrastructure.Persistence;
using MiniShop.Infrastructure.Persistence.Repositories;

namespace MiniShop.Api.IntegrationTests.Persistence;

/// <summary>
/// Quy tắc nghiệp vụ G1 kiểm trên PostgreSQL thật (Cổng G1):
/// R1 snapshot giá sống sót qua lưu/đọc DB, R3 sản phẩm ẩn/xoá đọc từ repository không đặt được,
/// và <c>xmin</c> của Order chặn hai thao tác chuyển trạng thái đồng thời.
/// </summary>
public sealed class OrderRulesPersistenceTests(PostgresFixture fx) : IClassFixture<PostgresFixture>
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    [Fact]
    public async Task R1_price_and_name_change_after_order_is_saved_do_not_change_stored_order()
    {
        var (customer, product) = await SeedAsync(price: 100_000m);
        var order = Order.Create(customer.Id, Shipping(), [OrderLine.From(product, 3)]);
        await using (var db = fx.CreateContext())
        {
            new OrderRepository(db).Add(order);
            await PostgresFixture.CreateUnitOfWork(db).SaveChangesAsync(_ct);
        }

        // Admin sửa giá, đổi ý ẩn sản phẩm rồi xoá hẳn — sau khi đơn đã được lưu.
        await using (var db = fx.CreateContext())
        {
            var tracked = (await new ProductRepository(db).GetByIdAsync(product.Id, _ct))!;
            tracked.ChangePrice(Money.Vnd(250_000m));
            tracked.Hide();
            tracked.Delete();
            await PostgresFixture.CreateUnitOfWork(db).SaveChangesAsync(_ct);
        }

        await using var verify = fx.CreateContext();
        var loaded = (await new OrderRepository(verify).GetByIdAsync(order.Id, _ct))!;
        var item = loaded.Items.ShouldHaveSingleItem();
        item.ProductId.ShouldBe(product.Id);
        item.ProductName.ShouldBe("Áo thun R1");
        item.UnitPrice.ShouldBe(Money.Vnd(100_000m));
        item.LineTotal.ShouldBe(Money.Vnd(300_000m));
        loaded.Total.ShouldBe(Money.Vnd(300_000m)); // 100.000 × 3, không phải 250.000 × 3

        // Cột order_items.unit_price trong DB đúng là giá cũ (không tính lại qua join products).
        var storedUnitPrice = await verify.Database
            .SqlQuery<decimal>($"SELECT unit_price AS \"Value\" FROM order_items WHERE product_id = {product.Id}")
            .SingleAsync(_ct);
        storedUnitPrice.ShouldBe(100_000m);
    }

    [Fact]
    public async Task R3_hidden_product_loaded_from_repository_cannot_be_ordered()
    {
        var (customer, product) = await SeedAsync(price: 50_000m);
        await using (var db = fx.CreateContext())
        {
            (await new ProductRepository(db).GetByIdAsync(product.Id, _ct))!.Hide();
            await PostgresFixture.CreateUnitOfWork(db).SaveChangesAsync(_ct);
        }

        await using var verify = fx.CreateContext();
        var loaded = await new ProductRepository(verify).GetByIdAsync(product.Id, _ct);

        // Sản phẩm ẩn vẫn đọc được (chỉ xoá mềm mới bị filter) nhưng cờ IsVisible đã lưu đúng → domain chặn.
        loaded.ShouldNotBeNull();
        loaded.IsVisible.ShouldBeFalse();
        Should.Throw<DomainException>(() => Order.Create(customer.Id, Shipping(), [OrderLine.From(loaded, 1)]))
            .Code.ShouldBe("order.product_unavailable");
    }

    [Fact]
    public async Task R3_soft_deleted_product_is_flagged_deleted_when_filter_ignored_and_cannot_be_ordered()
    {
        var (customer, product) = await SeedAsync(price: 50_000m);
        await using (var db = fx.CreateContext())
        {
            (await new ProductRepository(db).GetByIdAsync(product.Id, _ct))!.Delete();
            await PostgresFixture.CreateUnitOfWork(db).SaveChangesAsync(_ct);
        }

        await using var verify = fx.CreateContext();
        var raw = await verify.Products.IgnoreQueryFilters([QueryFilters.SoftDelete])
            .SingleAsync(p => p.Id == product.Id, _ct);

        raw.IsDeleted.ShouldBeTrue();
        raw.IsVisible.ShouldBeFalse();
        Should.Throw<DomainException>(() => Order.Create(customer.Id, Shipping(), [OrderLine.From(raw, 1)]))
            .Code.ShouldBe("order.product_unavailable");
    }

    [Fact]
    public async Task Concurrent_confirm_and_customer_cancel_on_same_order_throws_concurrency_exception()
    {
        var (customer, product) = await SeedAsync(price: 10_000m);
        var order = Order.Create(customer.Id, Shipping(), [OrderLine.From(product, 1)]);
        await using (var db = fx.CreateContext())
        {
            new OrderRepository(db).Add(order);
            await PostgresFixture.CreateUnitOfWork(db).SaveChangesAsync(_ct);
        }

        await using var admin = fx.CreateContext();
        await using var customerDb = fx.CreateContext();
        var adminView = (await new OrderRepository(admin).GetByIdAsync(order.Id, _ct))!;
        var customerView = (await new OrderRepository(customerDb).GetByIdAsync(order.Id, _ct))!;

        adminView.Confirm(DateTimeOffset.UtcNow);
        await PostgresFixture.CreateUnitOfWork(admin).SaveChangesAsync(_ct);
        customerView.CancelByCustomer(customer.Id, DateTimeOffset.UtcNow); // vẫn thấy New trong bộ nhớ → domain cho qua

        await Should.ThrowAsync<DbUpdateConcurrencyException>(() => PostgresFixture.CreateUnitOfWork(customerDb).SaveChangesAsync(_ct));

        await using var verify = fx.CreateContext();
        (await new OrderRepository(verify).GetByIdAsync(order.Id, _ct))!.Status.ShouldBe(OrderStatus.Confirmed);
    }

    [Fact]
    public async Task Order_status_is_stored_as_text_and_status_change_sets_updated_audit()
    {
        var (customer, product) = await SeedAsync(price: 10_000m);
        var order = Order.Create(customer.Id, Shipping(), [OrderLine.From(product, 1)]);
        var createdAt = fx.Clock.Now;
        await using (var db = fx.CreateContext())
        {
            new OrderRepository(db).Add(order);
            await PostgresFixture.CreateUnitOfWork(db).SaveChangesAsync(_ct);
        }

        await using (var db = fx.CreateContext())
        {
            (await new OrderRepository(db).GetByIdAsync(order.Id, _ct))!.Cancel(DateTimeOffset.UtcNow);
            await PostgresFixture.CreateUnitOfWork(db).SaveChangesAsync(_ct);
        }

        await using var verify = fx.CreateContext();
        var loaded = (await new OrderRepository(verify).GetByIdAsync(order.Id, _ct))!;
        loaded.Status.ShouldBe(OrderStatus.Cancelled);
        loaded.CreatedAt.ShouldBe(createdAt);
        loaded.UpdatedAt.ShouldBe(fx.Clock.Now);
        var storedStatus = await verify.Database
            .SqlQuery<string>($"SELECT status AS \"Value\" FROM orders WHERE id = {order.Id}")
            .SingleAsync(_ct);
        storedStatus.ShouldBe("Cancelled");
    }

    private static ShippingInfo Shipping() => ShippingInfo.Create("Lê Văn C", "0987 654 321", "3 Nguyễn Huệ, Q1");

    private async Task<(AppUser Customer, Product Product)> SeedAsync(decimal price)
    {
        var category = Category.Create($"Cat {Guid.NewGuid():N}");
        var product = Product.Create("Áo thun R1", null, Money.Vnd(price), category.Id);
        var customer = new AppUser { UserName = $"c{Guid.NewGuid():N}@test.local", Email = "c@test.local" };

        await using var db = fx.CreateContext();
        db.Users.Add(customer);
        db.Categories.Add(category);
        new ProductRepository(db).Add(product);
        await PostgresFixture.CreateUnitOfWork(db).SaveChangesAsync(_ct);
        return (customer, product);
    }
}
