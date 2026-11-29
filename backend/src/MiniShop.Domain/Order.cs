namespace MiniShop.Domain;

public enum OrderStatus { New, Confirmed, Completed, Cancelled }

public sealed class OrderItem
{
    private OrderItem() { } // cho EF Core

    internal OrderItem(Product product, int quantity)
    {
        ProductId = product.Id;
        ProductName = product.Name;
        UnitPrice = product.Price; // Quy tắc 1: chốt giá lúc đặt
        Quantity = quantity;
    }

    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid ProductId { get; private set; }
    public string ProductName { get; private set; } = string.Empty;
    public Money UnitPrice { get; private set; } = Money.Vnd(0);
    public int Quantity { get; private set; }
}

public sealed class Order
{
    private readonly List<OrderItem> _items = [];

    private Order() { } // cho EF Core

    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid CustomerId { get; private set; }
    public OrderStatus Status { get; private set; } = OrderStatus.New;
    public DateTimeOffset CreatedAt { get; private set; } = DateTimeOffset.UtcNow;
    public IReadOnlyList<OrderItem> Items => _items;
    public Money Total => _items.Aggregate(Money.Vnd(0), (sum, i) => sum + i.UnitPrice.Times(i.Quantity));

    public static Order Create(Guid customerId, IEnumerable<(Product Product, int Quantity)> lines)
    {
        var order = new Order { CustomerId = customerId };
        foreach (var (product, quantity) in lines)
        {
            if (product.IsHidden) throw new DomainException($"Sản phẩm '{product.Name}' đã ngừng bán."); // Quy tắc 3
            if (quantity <= 0) throw new DomainException("Số lượng phải lớn hơn 0.");
            order._items.Add(new OrderItem(product, quantity));
        }
        return order._items.Count == 0 ? throw new DomainException("Đơn phải có ít nhất 1 sản phẩm.") : order;
    }

    // State machine: Mới → Đã xác nhận → Hoàn thành; Mới → Đã huỷ. Sai luồng → DomainException (409).
    public void Confirm() => MoveTo(OrderStatus.Confirmed, from: OrderStatus.New);
    public void Complete() => MoveTo(OrderStatus.Completed, from: OrderStatus.Confirmed);
    public void Cancel() => MoveTo(OrderStatus.Cancelled, from: OrderStatus.New);

    private void MoveTo(OrderStatus to, OrderStatus from)
    {
        if (Status != from) throw new DomainException($"Không thể chuyển đơn từ {Status} sang {to}.");
        Status = to;
    }
}
