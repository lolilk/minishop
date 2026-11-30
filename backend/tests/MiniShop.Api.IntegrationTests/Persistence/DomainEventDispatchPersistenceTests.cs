using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MiniShop.Application.Common;
using MiniShop.Domain.Catalog;
using MiniShop.Domain.Ordering;
using MiniShop.Domain.ValueObjects;
using MiniShop.Infrastructure.Identity;
using MiniShop.Infrastructure.Persistence.Repositories;

namespace MiniShop.Api.IntegrationTests.Persistence;

/// <summary>
/// N2/N8 trên PostgreSQL thật: <c>UnitOfWork</c> chỉ dispatch domain event (<see cref="OrderPlaced"/>,
/// <see cref="OrderStatusChanged"/>) SAU khi commit, đúng một lần, và không dispatch khi lưu lỗi.
/// </summary>
public sealed class DomainEventDispatchPersistenceTests(PostgresFixture fx) : IClassFixture<PostgresFixture>
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    [Fact]
    public async Task Order_placed_is_dispatched_after_commit_so_the_handler_already_sees_the_row()
    {
        var (customer, product) = await SeedAsync();
        var order = NewOrder(customer.Id, product);
        var handler = new CommitCheckingHandler(fx);
        await using var db = fx.CreateContext();

        new OrderRepository(db).Add(order);
        await PostgresFixture.CreateUnitOfWork(db, Handlers(handler)).SaveChangesAsync(_ct);

        var received = handler.Received.ShouldHaveSingleItem();
        received.ShouldBe(new OrderPlaced(order.Id, customer.Id, Money.Vnd(30_000)));
        handler.RowExistedWhenHandled.ShouldBe([true]); // context KHÁC thấy đơn → transaction đã commit
        order.DomainEvents.ShouldBeEmpty();
    }

    [Fact]
    public async Task Saving_again_does_not_dispatch_the_same_event_twice()
    {
        var (customer, product) = await SeedAsync();
        var order = NewOrder(customer.Id, product);
        var handler = new CommitCheckingHandler(fx);
        var statusHandler = new StatusCommitCheckingHandler(fx);
        await using var db = fx.CreateContext();
        var unitOfWork = PostgresFixture.CreateUnitOfWork(db, Handlers(handler, statusHandler));

        new OrderRepository(db).Add(order);
        await unitOfWork.SaveChangesAsync(_ct);
        // Confirm raise OrderStatusChanged (N8) — event MỚI; OrderPlaced đã bị xoá sau lần lưu đầu nên không phát lại.
        order.Confirm(DateTimeOffset.UtcNow);
        await unitOfWork.SaveChangesAsync(_ct);
        await unitOfWork.SaveChangesAsync(_ct); // không còn gì để dispatch

        handler.Received.Count.ShouldBe(1);
        statusHandler.Received.ShouldHaveSingleItem().Status.ShouldBe(OrderStatus.Confirmed);
    }

    [Fact]
    public async Task Order_status_changed_is_dispatched_after_commit_so_the_handler_sees_the_new_status()
    {
        var (customer, product) = await SeedAsync();
        var order = NewOrder(customer.Id, product);
        var statusHandler = new StatusCommitCheckingHandler(fx);
        await using var db = fx.CreateContext();
        var unitOfWork = PostgresFixture.CreateUnitOfWork(db, Handlers(new CommitCheckingHandler(fx), statusHandler));
        new OrderRepository(db).Add(order);
        await unitOfWork.SaveChangesAsync(_ct);
        var at = new DateTimeOffset(2026, 11, 22, 8, 30, 0, TimeSpan.Zero);

        order.Confirm(at);
        await unitOfWork.SaveChangesAsync(_ct);

        statusHandler.Received.ShouldBe([new OrderStatusChanged(order.Id, customer.Id, OrderStatus.Confirmed, at)]);
        statusHandler.StatusInDbWhenHandled.ShouldBe([OrderStatus.Confirmed]); // kết nối KHÁC thấy trạng thái mới
    }

    [Fact]
    public async Task Failed_save_dispatches_nothing_and_keeps_the_event_on_the_aggregate()
    {
        var (_, product) = await SeedAsync();
        var order = NewOrder(Guid.CreateVersion7(), product); // khách không tồn tại → vi phạm khoá ngoại
        var handler = new CommitCheckingHandler(fx);
        await using var db = fx.CreateContext();

        new OrderRepository(db).Add(order);
        await Should.ThrowAsync<PersistenceConflictException>(
            () => PostgresFixture.CreateUnitOfWork(db, Handlers(handler)).SaveChangesAsync(_ct));

        handler.Received.ShouldBeEmpty();
        order.DomainEvents.ShouldHaveSingleItem().ShouldBeOfType<OrderPlaced>();
    }

    private static ServiceProvider Handlers(
        IDomainEventHandler<OrderPlaced> handler, IDomainEventHandler<OrderStatusChanged>? statusHandler = null)
    {
        var services = new ServiceCollection().AddSingleton(handler);
        if (statusHandler is not null)
        {
            services.AddSingleton(statusHandler);
        }

        return services.BuildServiceProvider();
    }

    private static Order NewOrder(Guid customerId, Product product) =>
        Order.Create(customerId, ShippingInfo.Create("Lê Văn C", "0901234567", "3 Nguyễn Huệ, Q1"), [OrderLine.From(product, 3)]);

    private async Task<(AppUser Customer, Product Product)> SeedAsync()
    {
        var category = Category.Create($"Cat {Guid.NewGuid():N}");
        var product = Product.Create("Bút bi", null, Money.Vnd(10_000), category.Id);
        var customer = new AppUser { UserName = $"c{Guid.NewGuid():N}@test.local", Email = "c@test.local" };

        await using var db = fx.CreateContext();
        db.Users.Add(customer);
        db.Categories.Add(category);
        new ProductRepository(db).Add(product);
        await PostgresFixture.CreateUnitOfWork(db).SaveChangesAsync(_ct);
        return (customer, product);
    }

    /// <summary>Ghi lại event và kiểm bằng một DbContext/kết nối riêng xem đơn đã nằm trong DB chưa.</summary>
    private sealed class CommitCheckingHandler(PostgresFixture fx) : IDomainEventHandler<OrderPlaced>
    {
        public List<OrderPlaced> Received { get; } = [];

        public List<bool> RowExistedWhenHandled { get; } = [];

        public async ValueTask HandleAsync(OrderPlaced domainEvent, CancellationToken cancellationToken)
        {
            Received.Add(domainEvent);
            await using var other = fx.CreateContext();
            RowExistedWhenHandled.Add(await other.Orders.AnyAsync(o => o.Id == domainEvent.OrderId, cancellationToken));
        }
    }

    /// <summary>Ghi lại <see cref="OrderStatusChanged"/> và trạng thái đơn đọc bằng một kết nối riêng lúc handler chạy.</summary>
    private sealed class StatusCommitCheckingHandler(PostgresFixture fx) : IDomainEventHandler<OrderStatusChanged>
    {
        public List<OrderStatusChanged> Received { get; } = [];

        public List<OrderStatus> StatusInDbWhenHandled { get; } = [];

        public async ValueTask HandleAsync(OrderStatusChanged domainEvent, CancellationToken cancellationToken)
        {
            Received.Add(domainEvent);
            await using var other = fx.CreateContext();
            StatusInDbWhenHandled.Add(await other.Orders
                .Where(o => o.Id == domainEvent.OrderId).Select(o => o.Status).SingleAsync(cancellationToken));
        }
    }
}
