namespace MiniShop.Domain;

public enum OrderStatus { New, Confirmed, Completed, Cancelled }

/// <summary>Value object: người nhận, số điện thoại, địa chỉ.</summary>
public sealed record ShippingInfo(string RecipientName, string Phone, string Address);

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
    public Money LineTotal => UnitPrice.Times(Quantity);
}

public sealed class Order : AuditableEntity
{
    private readonly List<OrderItem> _items = [];

    private Order() { } // cho EF Core

    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid CustomerId { get; private set; }
    public ShippingInfo Shipping { get; private set; } = new(string.Empty, string.Empty, string.Empty);
    public OrderStatus Status { get; private set; } = OrderStatus.New;
    public Money Total { get; private set; } = Money.Vnd(0);
    public IReadOnlyList<OrderItem> Items => _items;

    public static Order Create(Guid customerId, ShippingInfo shipping, IEnumerable<(Product Product, int Quantity)> lines)
    {
        var order = new Order { CustomerId = customerId, Shipping = shipping };
        foreach (var (product, quantity) in lines)
        {
            if (product.IsHidden || product.IsDeleted)
            {
                throw new DomainException($"Sản phẩm '{product.Name}' đã ngừng bán."); // Quy tắc 3
            }
            if (quantity <= 0) throw new DomainException("Số lượng phải lớn hơn 0.");
            order._items.Add(new OrderItem(product, quantity));
        }
        if (order._items.Count == 0) throw new DomainException("Giỏ hàng đang trống.");
        order.Total = order._items.Aggregate(Money.Vnd(0), (sum, item) => sum + item.LineTotal);
        return order;
    }

    // State machine: Mới → Đã xác nhận → Hoàn thành; Mới → Đã huỷ. Sai luồng → DomainException (409).
    public void Confirm() => MoveTo(OrderStatus.Confirmed, from: OrderStatus.New);
    public void Complete() => MoveTo(OrderStatus.Completed, from: OrderStatus.Confirmed);
    public void Cancel() => MoveTo(OrderStatus.Cancelled, from: OrderStatus.New);

    private void MoveTo(OrderStatus to, OrderStatus from)
    {
        if (Status != from) throw new DomainException($"Không thể chuyển đơn từ \"{Label(Status)}\" sang \"{Label(to)}\".");
        Status = to;
    }

    private static string Label(OrderStatus status) => status switch
    {
        OrderStatus.New => "Mới",
        OrderStatus.Confirmed => "Đã xác nhận",
        OrderStatus.Completed => "Hoàn thành",
        _ => "Đã huỷ",
    };
}
