using MiniShop.Domain.Catalog;
using MiniShop.Domain.Common;
using MiniShop.Domain.Ordering;
using MiniShop.Domain.ValueObjects;
using static MiniShop.Domain.Tests.Ordering.OrderTestData;

namespace MiniShop.Domain.Tests.Ordering;

/// <summary>
/// Tạo đơn (snapshot giá — quy tắc 1), khách huỷ đơn (F13, quy tắc 2) và domain event. Bảng 12 ô chuyển trạng thái
/// nằm ở <see cref="OrderStateMachineTests"/>.
/// </summary>
public sealed class OrderTests
{
    [Fact]
    public void Create_computes_total_from_unit_price_times_quantity()
    {
        // 100.000 × 2 + 50.000 × 3 = 350.000 — kỳ vọng tính tay, không lấy từ code.
        var order = Order.Create(Guid.NewGuid(), Shipping, [Line("Áo", 100_000, 2), Line("Mũ", 50_000, 3)]);

        order.Total.ShouldBe(Money.Vnd(350_000));
        order.Items.Count.ShouldBe(2);
    }

    [Fact]
    public void Create_snapshots_name_and_price_which_stay_after_products_change()
    {
        // Quy tắc 1: đổi giá, ẩn, xoá sản phẩm sau khi đặt không ảnh hưởng dòng nào và tổng.
        var categoryId = Guid.NewGuid();
        var shirt = Product.Create("Áo thun", null, Money.Vnd(120_000), categoryId);
        var hat = Product.Create("Mũ", null, Money.Vnd(45_000), categoryId);
        var order = Order.Create(Guid.NewGuid(), Shipping, [OrderLine.From(shirt, 2), OrderLine.From(hat, 4)]);

        shirt.ChangePrice(Money.Vnd(1));
        shirt.Hide();
        hat.ChangePrice(Money.Vnd(999_000));
        hat.Delete();

        var shirtLine = order.Items.Single(i => i.ProductId == shirt.Id);
        shirtLine.ProductName.ShouldBe("Áo thun");
        shirtLine.UnitPrice.ShouldBe(Money.Vnd(120_000));
        shirtLine.LineTotal.ShouldBe(Money.Vnd(240_000));
        var hatLine = order.Items.Single(i => i.ProductId == hat.Id);
        hatLine.ProductName.ShouldBe("Mũ");
        hatLine.UnitPrice.ShouldBe(Money.Vnd(45_000));
        hatLine.LineTotal.ShouldBe(Money.Vnd(180_000));
        // 120.000 × 2 + 45.000 × 4 = 420.000
        order.Total.ShouldBe(Money.Vnd(420_000));
    }

    [Fact]
    public void Create_keeps_customer_and_shipping_and_starts_in_status_new()
    {
        var customerId = Guid.NewGuid();

        var order = Order.Create(customerId, Shipping, [Line("Áo", 1_000, 1)]);

        order.CustomerId.ShouldBe(customerId);
        order.Shipping.ShouldBe(Shipping);
        order.Id.ShouldNotBe(Guid.Empty);
        order.Status.ShouldBe(OrderStatus.New);
    }

    [Fact]
    public void Create_raises_order_placed_event()
    {
        var order = Order.Create(Guid.NewGuid(), Shipping, [Line("Áo", 100_000, 1)]);

        var placed = order.DomainEvents.ShouldHaveSingleItem().ShouldBeOfType<OrderPlaced>();
        placed.ShouldBe(new OrderPlaced(order.Id, order.CustomerId, Money.Vnd(100_000)));
    }

    [Fact]
    public void Create_with_empty_cart_throws()
    {
        Should.Throw<DomainException>(() => Order.Create(Guid.NewGuid(), Shipping, []))
            .Code.ShouldBe("order.empty");
    }

    [Theory]
    [InlineData(false, false)] // ẩn
    [InlineData(true, true)]   // đã xoá
    [InlineData(false, true)]  // ẩn và đã xoá
    public void Create_with_hidden_or_deleted_product_throws(bool isVisible, bool isDeleted)
    {
        OrderLine[] lines = [Line("Áo", 100_000, 1), Line("Ẩn", 50_000, 1, isVisible, isDeleted)];

        Should.Throw<DomainException>(() => Order.Create(Guid.NewGuid(), Shipping, lines))
            .Code.ShouldBe("order.product_unavailable");
    }

    [Theory]
    [InlineData(false)] // Product.Hide()
    [InlineData(true)]  // Product.Delete()
    public void Create_from_hidden_or_deleted_product_throws(bool delete)
    {
        // OrderLine.From phải chép đúng cờ ẩn/xoá của sản phẩm (quy tắc 3).
        var product = Product.Create("Áo", null, Money.Vnd(100_000), Guid.NewGuid());
        if (delete)
        {
            product.Delete();
        }
        else
        {
            product.Hide();
        }

        Should.Throw<DomainException>(() => Order.Create(Guid.NewGuid(), Shipping, [OrderLine.From(product, 1)]))
            .Code.ShouldBe("order.product_unavailable");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Create_with_non_positive_quantity_throws(int quantity)
    {
        Should.Throw<DomainException>(() => Order.Create(Guid.NewGuid(), Shipping, [Line("Áo", 100_000, quantity)]))
            .Code.ShouldBe("order.invalid_quantity");
    }

    [Fact]
    public void Create_with_same_product_twice_throws()
    {
        var line = Line("Áo", 100_000, 1);

        Should.Throw<DomainException>(() => Order.Create(Guid.NewGuid(), Shipping, [line, line with { Quantity = 2 }]))
            .Code.ShouldBe("order.duplicate_product");
    }

    [Fact]
    public void Create_without_customer_throws()
    {
        Should.Throw<DomainException>(() => Order.Create(Guid.Empty, Shipping, [Line("Áo", 1_000, 1)]))
            .Code.ShouldBe("order.invalid_customer");
    }

    [Fact]
    public void Create_trims_snapshot_product_name()
    {
        var order = Order.Create(Guid.NewGuid(), Shipping, [Line("  Áo thun  ", 1_000, 1)]);

        order.Items.ShouldHaveSingleItem().ProductName.ShouldBe("Áo thun");
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Create_with_blank_product_name_throws(string name)
    {
        Should.Throw<DomainException>(() => Order.Create(Guid.NewGuid(), Shipping, [Line(name, 1_000, 1)]))
            .Code.ShouldBe("order.invalid_product_name");
    }

    [Fact]
    public void CancelByCustomer_by_owner_of_new_order_cancels_it_and_raises_status_changed()
    {
        var customerId = Guid.NewGuid();
        var order = InStatus(OrderStatus.New, customerId);
        order.ClearDomainEvents();

        order.CancelByCustomer(customerId, At);

        order.Status.ShouldBe(OrderStatus.Cancelled);
        order.DomainEvents.ShouldHaveSingleItem()
            .ShouldBe(new OrderStatusChanged(order.Id, customerId, OrderStatus.Cancelled, At));
    }

    [Theory]
    [InlineData(OrderStatus.Confirmed)]
    [InlineData(OrderStatus.Completed)]
    [InlineData(OrderStatus.Cancelled)]
    public void CancelByCustomer_by_owner_on_non_new_order_throws_invalid_transition_and_keeps_status(OrderStatus status)
    {
        var customerId = Guid.NewGuid();
        var order = InStatus(status, customerId);
        order.ClearDomainEvents();

        var ex = Should.Throw<InvalidOrderStateTransitionException>(() => order.CancelByCustomer(customerId, At));

        ex.Code.ShouldBe(InvalidOrderStateTransitionException.ErrorCode);
        ex.From.ShouldBe(status);
        order.Status.ShouldBe(status);
        order.DomainEvents.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(OrderStatus.New)]
    [InlineData(OrderStatus.Confirmed)]
    [InlineData(OrderStatus.Completed)]
    [InlineData(OrderStatus.Cancelled)]
    public void CancelByCustomer_by_other_customer_reports_not_owned_in_every_status(OrderStatus status)
    {
        // Quy tắc 2: không tiết lộ trạng thái đơn của người khác — luôn not_owned (→ 404), không bao giờ 409,
        // kể cả khi đơn ở trạng thái mà chủ đơn cũng không huỷ được (kiểm quyền sở hữu trước).
        var order = InStatus(status);
        order.ClearDomainEvents();

        var ex = Should.Throw<OrderNotOwnedException>(() => order.CancelByCustomer(Guid.NewGuid(), At));

        ex.Code.ShouldBe(OrderNotOwnedException.ErrorCode);
        ex.OrderId.ShouldBe(order.Id);
        order.Status.ShouldBe(status);
        order.DomainEvents.ShouldBeEmpty();
    }

    [Fact]
    public void Clearing_domain_events_through_IHasDomainEvents_empties_the_aggregate_list()
    {
        // Infrastructure chỉ thấy IHasDomainEvents (không biết TId): gom event, xoá, rồi mới dispatch (N2).
        var order = Order.Create(Guid.NewGuid(), Shipping, [Line("Áo", 1_000, 1)]);
        var aggregate = order.ShouldBeAssignableTo<IHasDomainEvents>();
        aggregate.DomainEvents.ShouldHaveSingleItem().ShouldBeOfType<OrderPlaced>();

        aggregate.ClearDomainEvents();

        order.DomainEvents.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(typeof(OrderPlaced), new[] { "OrderId", "CustomerId", "Total" })]                          // được log ở handler
    [InlineData(typeof(OrderStatusChanged), new[] { "OrderId", "CustomerId", "Status", "OccurredAt" })]  // đẩy qua SignalR
    public void Order_events_carry_no_shipping_information(Type eventType, string[] expectedProperties)
    {
        // Event không được mang dữ liệu cá nhân của người nhận: chỉ định danh, trạng thái, số tiền, thời điểm.
        eventType.GetProperties().Select(p => p.Name).ShouldBe(expectedProperties, ignoreOrder: true);
    }
}
